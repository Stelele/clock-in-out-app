using ClockIn.Api.Data;
using ClockIn.Api.Domain;
using ClockIn.Api.EventStore;
using ClockIn.Api.Events;
using ClockIn.Api.Projections;
using Microsoft.EntityFrameworkCore;
using EventStoreService = ClockIn.Api.EventStore.EventStore;

namespace ClockIn.Api.Api;

public sealed class PunchRequest
{
    public Guid CommandId { get; set; }
    public string EcNumber { get; set; } = "";
    public string Kind { get; set; } = "";
    public string? Reason { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
    public string? DeviceId { get; set; }
    public IFormFile? Photo { get; set; }
}

public sealed record PunchResponse(Guid PunchId, string Status);

public sealed record PunchError(string Code, string Message);

public sealed record PunchOutcome(int StatusCode, PunchResponse? Response, PunchError? Error)
{
    public static PunchOutcome Success(Guid punchId, string status) =>
        new(200, new PunchResponse(punchId, status), null);

    public static PunchOutcome Rejected(int statusCode, string code, string message) =>
        new(statusCode, null, new PunchError(code, message));
}

public sealed class PunchCommandHandler(
    AppDbContext db,
    EventStoreService eventStore,
    Projectors projectors,
    IWebHostEnvironment environment,
    IConfiguration configuration)
{
    private const string KioskActor = "kiosk";

    public async Task<PunchOutcome> HandleAsync(PunchRequest request, CancellationToken ct)
    {
        if (request.CommandId == Guid.Empty)
        {
            return PunchOutcome.Rejected(400, "invalid_command_id", "CommandId is required.");
        }

        var ecNumber = request.EcNumber?.Trim();
        if (string.IsNullOrEmpty(ecNumber))
        {
            return PunchOutcome.Rejected(400, "invalid_ec_number", "EcNumber is required.");
        }

        if (request.OccurredAt == default)
        {
            return PunchOutcome.Rejected(400, "invalid_occurred_at", "OccurredAt is required.");
        }

        if (request.Kind is not ("clockin" or "errandout" or "errandback" or "clockout"))
        {
            return PunchOutcome.Rejected(
                400,
                "invalid_kind",
                $"Unsupported punch kind '{request.Kind}'.");
        }

        if (request.Kind == "errandout" && string.IsNullOrWhiteSpace(request.Reason))
        {
            return PunchOutcome.Rejected(
                400,
                "reason_required",
                "Reason is required for errandout.");
        }

        var staff = await db.StaffList
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.EcNumber == ecNumber, ct);
        if (staff is null || !staff.IsActive)
        {
            return PunchOutcome.Rejected(404, "unknown_ec", $"Unknown EC number '{ecNumber}'.");
        }

        var date = DateOnly.FromDateTime(request.OccurredAt.Date);
        var streamName = new AttendanceStreamId(ecNumber, date).Value;

        var stored = await eventStore.ReadStreamAsync(streamName, ct);
        var existingEvents = stored
            .Select(e => EventSerializer.Deserialize(e.Type, e.Payload))
            .ToList();

        // Replays are resolved before Decide: the stream has already moved past this command's
        // transition, but the client still expects the original punch id and resulting status.
        for (var i = 0; i < stored.Count; i++)
        {
            if (EventStoreService.ReadCommandId(stored[i].Metadata) == request.CommandId)
            {
                var upToEvent = AttendanceAggregate.FromEvents(existingEvents.Take(i + 1));
                return PunchOutcome.Success(stored[i].Id, upToEvent.State.ToString());
            }
        }

        string? photoKey = null;
        if (request.Kind == "clockin" && request.Photo is { Length: > 0 })
        {
            photoKey = BuildPhotoKey(request.Photo);
        }

        object command = request.Kind switch
        {
            "clockin" => new ClockInCommand(request.OccurredAt, photoKey, request.DeviceId),
            "errandout" => new StartErrandCommand(request.Reason!.Trim(), request.OccurredAt),
            "errandback" => new EndErrandCommand(request.OccurredAt),
            "clockout" => new ClockOutCommand(request.OccurredAt),
            _ => throw new InvalidOperationException($"Unhandled punch kind '{request.Kind}'."),
        };

        var aggregate = AttendanceAggregate.FromEvents(existingEvents);
        var decision = aggregate.Decide(command);
        if (!decision.IsSuccess)
        {
            return PunchOutcome.Rejected(409, decision.Error!.Code, decision.Error.Message);
        }

        var serialized = decision.Events
            .Select(e => EventSerializer.Serialize(e))
            .ToList();
        var expectedVersion = stored.Count == 0 ? 0 : stored[^1].Version;

        string? savedPhotoPath = null;
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct);

            if (photoKey is not null)
            {
                savedPhotoPath = await SavePhotoAsync(request.Photo!, photoKey, ct);
            }

            AppendResult appendResult;
            try
            {
                appendResult = await eventStore.AppendAsync(
                    streamName,
                    expectedVersion,
                    serialized,
                    request.CommandId,
                    request.OccurredAt,
                    KioskActor,
                    request.DeviceId,
                    ct);
            }
            catch (ConcurrencyException ex)
            {
                await transaction.RollbackAsync(CancellationToken.None);
                DeletePhoto(savedPhotoPath);
                savedPhotoPath = null;
                return PunchOutcome.Rejected(409, "concurrency", ex.Message);
            }

            if (appendResult.IsReplay)
            {
                await transaction.CommitAsync(ct);
                DeletePhoto(savedPhotoPath);
                savedPhotoPath = null;

                var winnerEvent = appendResult.Events[0];
                var winnerState = await StateAfterEventAsync(streamName, winnerEvent.Id, ct);
                return PunchOutcome.Success(winnerEvent.Id, winnerState);
            }

            for (var i = 0; i < appendResult.Events.Count; i++)
            {
                projectors.Apply(streamName, decision.Events[i]);
            }

            await transaction.CommitAsync(ct);

            var resultingState = AttendanceAggregate.FromEvents(
                existingEvents.Concat(decision.Events)).State;
            return PunchOutcome.Success(appendResult.Events[0].Id, resultingState.ToString());
        }
        catch
        {
            DeletePhoto(savedPhotoPath);
            throw;
        }
    }

    private async Task<string> StateAfterEventAsync(
        string streamName,
        Guid eventId,
        CancellationToken ct)
    {
        var stream = await eventStore.ReadStreamAsync(streamName, ct);
        var events = new List<object>();
        foreach (var storedEvent in stream)
        {
            events.Add(EventSerializer.Deserialize(storedEvent.Type, storedEvent.Payload));
            if (storedEvent.Id == eventId)
            {
                return AttendanceAggregate.FromEvents(events).State.ToString();
            }
        }

        throw new InvalidOperationException(
            $"Event '{eventId}' was not found in stream '{streamName}'.");
    }

    private string GetUploadsDirectory()
    {
        var configured = configuration["Storage:UploadsDirectory"];
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return Path.GetFullPath(configured, environment.ContentRootPath);
        }

        var webRoot = environment.WebRootPath;
        if (string.IsNullOrWhiteSpace(webRoot))
        {
            webRoot = Path.Combine(environment.ContentRootPath, "wwwroot");
        }

        return Path.Combine(webRoot, "uploads");
    }

    private async Task<string> SavePhotoAsync(IFormFile photo, string photoKey, CancellationToken ct)
    {
        var directory = GetUploadsDirectory();
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, photoKey);

        await using var stream = new FileStream(
            path,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None);
        await photo.CopyToAsync(stream, ct);
        return path;
    }

    private static string BuildPhotoKey(IFormFile photo)
    {
        var extension = Path.GetExtension(photo.FileName);
        if (string.IsNullOrWhiteSpace(extension)
            || extension.Length > 10
            || extension.Any(c => !char.IsLetterOrDigit(c) && c != '.'))
        {
            extension = "";
        }

        return $"{Guid.CreateVersion7():N}{extension.ToLowerInvariant()}";
    }

    private static void DeletePhoto(string? path)
    {
        if (path is null)
        {
            return;
        }

        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
