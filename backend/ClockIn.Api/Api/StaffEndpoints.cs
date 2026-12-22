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

public sealed class CreateStaffRequest
{
    public string? EcNumber { get; set; }
    public string? Name { get; set; }
    public string? Position { get; set; }
}

public sealed class UpdateStaffRequest
{
    public string? Name { get; set; }
    public string? Position { get; set; }
}

public sealed record StaffError(string Code, string Message);

public sealed record StaffOutcome(int StatusCode, StaffDto? Response, StaffError? Error)
{
    public static StaffOutcome Success(StaffDto staff) => new(200, staff, null);

    public static StaffOutcome Created(StaffDto staff) => new(201, staff, null);

    public static StaffOutcome Rejected(int statusCode, string code, string message) =>
        new(statusCode, null, new StaffError(code, message));
}

/// <summary>
/// Staff directory commands. Each one appends to the staff stream (per EC number) with the
/// stream head as expected version, so concurrent admins get a conflict instead of a lost update.
/// </summary>
public sealed class StaffCommandHandler(
    AppDbContext db,
    EventStoreService eventStore,
    Projectors projectors)
{
    public async Task<StaffOutcome> CreateAsync(
        CreateStaffRequest? request,
        string actor,
        CancellationToken ct)
    {
        var ecNumber = request?.EcNumber?.Trim();
        var name = request?.Name?.Trim();
        var position = request?.Position?.Trim();

        if (string.IsNullOrEmpty(ecNumber))
        {
            return StaffOutcome.Rejected(400, "invalid_ec_number", "EC number is required.");
        }

        if (string.IsNullOrEmpty(name))
        {
            return StaffOutcome.Rejected(400, "invalid_name", "Name is required.");
        }

        if (string.IsNullOrEmpty(position))
        {
            return StaffOutcome.Rejected(400, "invalid_position", "Position is required.");
        }

        var streamId = new StaffStreamId(ecNumber).Value;
        var stored = await eventStore.ReadStreamAsync(streamId, ct);
        if (stored.Count > 0)
        {
            return StaffOutcome.Rejected(
                409,
                "duplicate_ec",
                $"Staff with EC number '{ecNumber}' already exists.");
        }

        var registered = StaffAggregate.FromEvents([]).RegisterStaff(ecNumber, name, position);
        return await AppendAsync(streamId, expectedVersion: 0, registered, actor, ct);
    }

    public async Task<StaffOutcome> UpdateAsync(
        string ecNumber,
        UpdateStaffRequest? request,
        string actor,
        CancellationToken ct)
    {
        var name = request?.Name?.Trim();
        var position = request?.Position?.Trim();

        if (string.IsNullOrEmpty(name))
        {
            return StaffOutcome.Rejected(400, "invalid_name", "Name is required.");
        }

        if (string.IsNullOrEmpty(position))
        {
            return StaffOutcome.Rejected(400, "invalid_position", "Position is required.");
        }

        var (streamId, aggregate, head) = await LoadAsync(ecNumber, ct);
        if (aggregate is null)
        {
            return Unknown(ecNumber);
        }

        var updated = aggregate.UpdateStaff(name, position);
        return await AppendAsync(streamId, head, updated, actor, ct);
    }

    public async Task<StaffOutcome> DeactivateAsync(string ecNumber, string actor, CancellationToken ct)
    {
        var (streamId, aggregate, head) = await LoadAsync(ecNumber, ct);
        if (aggregate is null)
        {
            return Unknown(ecNumber);
        }

        StaffDeactivated deactivated;
        try
        {
            deactivated = aggregate.DeactivateStaff();
        }
        catch (InvalidOperationException ex)
        {
            return StaffOutcome.Rejected(409, "already_inactive", ex.Message);
        }

        return await AppendAsync(streamId, head, deactivated, actor, ct);
    }

    public async Task<StaffOutcome> ReactivateAsync(string ecNumber, string actor, CancellationToken ct)
    {
        var (streamId, aggregate, head) = await LoadAsync(ecNumber, ct);
        if (aggregate is null)
        {
            return Unknown(ecNumber);
        }

        StaffReactivated reactivated;
        try
        {
            reactivated = aggregate.ReactivateStaff();
        }
        catch (InvalidOperationException ex)
        {
            return StaffOutcome.Rejected(409, "already_active", ex.Message);
        }

        return await AppendAsync(streamId, head, reactivated, actor, ct);
    }

    private async Task<(string StreamId, StaffAggregate? Aggregate, long Head)> LoadAsync(
        string rawEcNumber,
        CancellationToken ct)
    {
        var ecNumber = rawEcNumber.Trim();
        var streamId = new StaffStreamId(ecNumber).Value;
        var stored = await eventStore.ReadStreamAsync(streamId, ct);
        if (stored.Count == 0)
        {
            return (streamId, null, 0);
        }

        var events = stored.Select(e => EventSerializer.Deserialize(e.Type, e.Payload));
        return (streamId, StaffAggregate.FromEvents(events), stored[^1].Version);
    }

    private async Task<StaffOutcome> AppendAsync(
        string streamId,
        long expectedVersion,
        object evt,
        string actor,
        CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        try
        {
            var serialized = EventSerializer.Serialize(evt);
            await eventStore.AppendAsync(
                streamId,
                expectedVersion,
                [serialized],
                Guid.CreateVersion7(),
                DateTimeOffset.UtcNow,
                actor,
                deviceId: null,
                clockSkewed: false,
                ct: ct);
            projectors.Apply(streamId, evt);
            await transaction.CommitAsync(ct);
        }
        catch (ConcurrencyException ex)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            db.ChangeTracker.Clear();
            return StaffOutcome.Rejected(409, "staff_conflict", ex.Message);
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            db.ChangeTracker.Clear();
            throw;
        }

        var aggregate = StaffAggregate.FromEvents(
            (await eventStore.ReadStreamAsync(streamId, ct))
                .Select(e => EventSerializer.Deserialize(e.Type, e.Payload)));
        var dto = new StaffDto(
            aggregate.EcNumber!,
            aggregate.Name!,
            aggregate.Position!,
            aggregate.IsActive);
        return expectedVersion == 0
            ? StaffOutcome.Created(dto)
            : StaffOutcome.Success(dto);
    }

    private static StaffOutcome Unknown(string ecNumber) =>
        StaffOutcome.Rejected(404, "unknown_ec", $"Unknown EC number '{ecNumber.Trim()}'.");
}

public static class StaffEndpoints
{
    public static IEndpointRouteBuilder MapStaffEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/staff", async (
                [FromBody] CreateStaffRequest? request,
                ClaimsPrincipal user,
                StaffCommandHandler handler,
                CancellationToken ct) =>
            {
                var actor = user.Identity?.Name;
                if (string.IsNullOrWhiteSpace(actor))
                {
                    return Results.Unauthorized();
                }

                var outcome = await handler.CreateAsync(request, actor, ct);
                return outcome.Response is not null
                    ? Results.Json(outcome.Response, statusCode: outcome.StatusCode)
                    : Results.Json(outcome.Error, statusCode: outcome.StatusCode);
            })
            .Produces<StaffDto>(StatusCodes.Status201Created)
            .Produces<StaffError>(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces<StaffError>(StatusCodes.Status409Conflict)
            .RequireAuthorization(AuthPolicies.Admin);

        app.MapPut("/api/staff/{ecNumber}", async (
                string ecNumber,
                [FromBody] UpdateStaffRequest? request,
                ClaimsPrincipal user,
                StaffCommandHandler handler,
                CancellationToken ct) =>
            {
                var actor = user.Identity?.Name;
                if (string.IsNullOrWhiteSpace(actor))
                {
                    return Results.Unauthorized();
                }

                var outcome = await handler.UpdateAsync(ecNumber, request, actor, ct);
                return outcome.Response is not null
                    ? Results.Json(outcome.Response, statusCode: outcome.StatusCode)
                    : Results.Json(outcome.Error, statusCode: outcome.StatusCode);
            })
            .Produces<StaffDto>(StatusCodes.Status200OK)
            .Produces<StaffError>(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces<StaffError>(StatusCodes.Status404NotFound)
            .Produces<StaffError>(StatusCodes.Status409Conflict)
            .RequireAuthorization(AuthPolicies.Admin);

        app.MapPost("/api/staff/{ecNumber}/deactivate", async (
                string ecNumber,
                ClaimsPrincipal user,
                StaffCommandHandler handler,
                CancellationToken ct) =>
            {
                var actor = user.Identity?.Name;
                if (string.IsNullOrWhiteSpace(actor))
                {
                    return Results.Unauthorized();
                }

                var outcome = await handler.DeactivateAsync(ecNumber, actor, ct);
                return outcome.Response is not null
                    ? Results.Json(outcome.Response, statusCode: outcome.StatusCode)
                    : Results.Json(outcome.Error, statusCode: outcome.StatusCode);
            })
            .Produces<StaffDto>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces<StaffError>(StatusCodes.Status404NotFound)
            .Produces<StaffError>(StatusCodes.Status409Conflict)
            .RequireAuthorization(AuthPolicies.Admin);

        app.MapPost("/api/staff/{ecNumber}/reactivate", async (
                string ecNumber,
                ClaimsPrincipal user,
                StaffCommandHandler handler,
                CancellationToken ct) =>
            {
                var actor = user.Identity?.Name;
                if (string.IsNullOrWhiteSpace(actor))
                {
                    return Results.Unauthorized();
                }

                var outcome = await handler.ReactivateAsync(ecNumber, actor, ct);
                return outcome.Response is not null
                    ? Results.Json(outcome.Response, statusCode: outcome.StatusCode)
                    : Results.Json(outcome.Error, statusCode: outcome.StatusCode);
            })
            .Produces<StaffDto>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces<StaffError>(StatusCodes.Status404NotFound)
            .Produces<StaffError>(StatusCodes.Status409Conflict)
            .RequireAuthorization(AuthPolicies.Admin);

        return app;
    }
}
