using System.Globalization;
using System.Security.Claims;
using ClockIn.Api.Data;
using ClockIn.Api.Domain;
using ClockIn.Api.EventStore;
using ClockIn.Api.Events;
using ClockIn.Api.Projections;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using EventStoreService = ClockIn.Api.EventStore.EventStore;

namespace ClockIn.Api.Api;

public sealed class CorrectionRequest
{
    public Guid? CommandId { get; set; }
    public string EcNumber { get; set; } = "";
    public string? Date { get; set; }
    public Guid? TargetEventId { get; set; }
    public string Kind { get; set; } = "";
    public DateTimeOffset IntendedTime { get; set; }
    public string? Reason { get; set; }
}

public sealed record CorrectionResponse(Guid CorrectionId, string Status);

public sealed record CorrectionError(string Code, string Message);

public sealed record CorrectionOutcome(
    int StatusCode,
    CorrectionResponse? Response,
    CorrectionError? Error)
{
    public static CorrectionOutcome Success(Guid correctionId, string status) =>
        new(200, new CorrectionResponse(correctionId, status), null);

    public static CorrectionOutcome Rejected(int statusCode, string code, string message) =>
        new(statusCode, null, new CorrectionError(code, message));
}

public sealed class CorrectionCommandHandler(
    AppDbContext db,
    EventStoreService eventStore,
    Projectors projectors)
{
    public async Task<CorrectionOutcome> HandleAsync(
        CorrectionRequest request,
        string correctedBy,
        CancellationToken ct)
    {
        var ecNumber = request.EcNumber?.Trim();
        if (string.IsNullOrEmpty(ecNumber))
        {
            return CorrectionOutcome.Rejected(400, "invalid_ec_number", "EcNumber is required.");
        }

        if (!DateOnly.TryParseExact(
                request.Date,
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var date))
        {
            return CorrectionOutcome.Rejected(400, "invalid_date", "Date must be in yyyy-MM-dd format.");
        }

        if (request.IntendedTime == default)
        {
            return CorrectionOutcome.Rejected(400, "invalid_intended_time", "IntendedTime is required.");
        }

        if (request.Kind is not ("clockin" or "errandout" or "errandback" or "clockout"))
        {
            return CorrectionOutcome.Rejected(
                400,
                "invalid_kind",
                $"Unsupported correction kind '{request.Kind}'.");
        }

        if (string.IsNullOrWhiteSpace(request.Reason))
        {
            return CorrectionOutcome.Rejected(400, "reason_required", "Reason is required.");
        }

        var staff = await db.StaffList
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.EcNumber == ecNumber, ct);
        if (staff is null || !staff.IsActive)
        {
            return CorrectionOutcome.Rejected(404, "unknown_ec", $"Unknown EC number '{ecNumber}'.");
        }

        var commandId = request.CommandId is null || request.CommandId == Guid.Empty
            ? Guid.CreateVersion7()
            : request.CommandId.Value;
        var streamName = new AttendanceStreamId(ecNumber, date).Value;

        var stored = await eventStore.ReadStreamAsync(streamName, ct);
        var existingEvents = stored
            .Select(e => EventSerializer.Deserialize(e.Type, e.Payload))
            .ToList();

        for (var i = 0; i < stored.Count; i++)
        {
            if (EventStoreService.ReadCommandId(stored[i].Metadata) == commandId)
            {
                var replayStatus = await StatusOnDateAsync(ecNumber, date, ct);
                return CorrectionOutcome.Success(stored[i].Id, replayStatus);
            }
        }

        var targetEventId = request.TargetEventId ?? Guid.Empty;
        if (targetEventId != Guid.Empty)
        {
            var targetIndex = stored.ToList().FindIndex(e => e.Id == targetEventId);
            if (targetIndex < 0)
            {
                return CorrectionOutcome.Rejected(
                    400,
                    "unknown_target_event",
                    $"Target event '{targetEventId}' is not in stream '{streamName}'.");
            }

            var target = stored[targetIndex];
            var expectedType = request.Kind switch
            {
                "clockin" => nameof(ClockedIn),
                "errandout" => nameof(ErrandStarted),
                "errandback" => nameof(ErrandEnded),
                "clockout" => nameof(ClockedOut),
                _ => "",
            };
            if (target.Type != expectedType)
            {
                return CorrectionOutcome.Rejected(
                    400,
                    "target_kind_mismatch",
                    $"Correction kind '{request.Kind}' cannot target event type '{target.Type}'.");
            }

            if (request.Kind is "errandout" or "errandback"
                && stored.Skip(targetIndex + 1).Any(e =>
                    e.Type == nameof(ErrandStarted)
                    || e.Type == nameof(PunchCorrected)
                        && EventSerializer.Deserialize(e.Type, e.Payload) is PunchCorrected laterCorrection
                        && laterCorrection.Kind == "errandout"
                        && laterCorrection.TargetEventId == Guid.Empty))
            {
                return CorrectionOutcome.Rejected(
                    409,
                    "correction_target_not_latest",
                    "Only the latest errand can be corrected by this endpoint.");
            }
        }

        var aggregate = AttendanceAggregate.FromEvents(existingEvents);
        var schoolConfig = await db.SchoolConfig
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == SchoolConfigRow.SingletonId, ct);
        var intendedTime = SchoolTime.Normalize(
            request.IntendedTime,
            schoolConfig?.TimeZoneId ?? SchoolTime.DefaultTimeZoneId);
        if (DateOnly.FromDateTime(intendedTime.DateTime) != date)
        {
            return CorrectionOutcome.Rejected(
                422,
                "intended_time_out_of_day",
                $"IntendedTime must fall on {date:yyyy-MM-dd} in the school time zone.");
        }

        if (intendedTime > DateTimeOffset.UtcNow)
        {
            return CorrectionOutcome.Rejected(
                422,
                "intended_time_in_future",
                "IntendedTime cannot be in the future.");
        }

        var decision = aggregate.Decide(new CorrectPunchCommand(
            targetEventId,
            request.Kind,
            intendedTime,
            request.Reason.Trim(),
            correctedBy));
        if (!decision.IsSuccess)
        {
            return CorrectionOutcome.Rejected(409, decision.Error!.Code, decision.Error.Message);
        }

        var serialized = decision.Events
            .Select(e => EventSerializer.Serialize(e))
            .ToList();
        var expectedVersion = stored.Count == 0 ? 0 : stored[^1].Version;

        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        AppendResult appendResult;
        try
        {
            appendResult = await eventStore.AppendAsync(
                streamName,
                expectedVersion,
                serialized,
                commandId,
                DateTimeOffset.UtcNow,
                correctedBy,
                deviceId: null,
                clockSkewed: false,
                ct: ct);
        }
        catch (ConcurrencyException ex)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            return CorrectionOutcome.Rejected(409, "concurrency", ex.Message);
        }

        if (appendResult.IsReplay)
        {
            await transaction.CommitAsync(ct);
            var winnerStatus = await StatusOnDateAsync(ecNumber, date, ct);
            return CorrectionOutcome.Success(appendResult.Events[0].Id, winnerStatus);
        }

        for (var i = 0; i < appendResult.Events.Count; i++)
        {
            projectors.Apply(streamName, decision.Events[i]);
        }

        await transaction.CommitAsync(ct);

        var resultingStatus = await StatusOnDateAsync(ecNumber, date, ct);
        return CorrectionOutcome.Success(appendResult.Events[0].Id, resultingStatus);
    }

    private async Task<string> StatusOnDateAsync(string ecNumber, DateOnly date, CancellationToken ct)
    {
        var board = await db.TodayBoard
            .AsNoTracking()
            .FirstOrDefaultAsync(b => b.EcNumber == ecNumber && b.Date == date, ct);
        return (board?.Status ?? AttendanceState.Out).ToString();
    }
}

public static class CorrectionEndpoints
{
    public static IEndpointRouteBuilder MapCorrectionEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/corrections", async (
                [FromBody] CorrectionRequest request,
                ClaimsPrincipal user,
                CorrectionCommandHandler handler,
                CancellationToken ct) =>
            {
                var correctedBy = user.Identity?.Name;
                if (string.IsNullOrWhiteSpace(correctedBy))
                {
                    return Results.Unauthorized();
                }

                var outcome = await handler.HandleAsync(request, correctedBy, ct);
                return outcome.Response is not null
                    ? Results.Ok(outcome.Response)
                    : Results.Json(outcome.Error, statusCode: outcome.StatusCode);
            })
            .Produces<CorrectionResponse>(StatusCodes.Status200OK)
            .Produces<CorrectionError>(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces<CorrectionError>(StatusCodes.Status404NotFound)
            .Produces<CorrectionError>(StatusCodes.Status409Conflict)
            .RequireAuthorization(AuthPolicies.Admin);

        return app;
    }
}
