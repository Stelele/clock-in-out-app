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
    public const int MaxPhotoBytes = 5 * 1024 * 1024;
    private static readonly TimeSpan ClockSkewThreshold = TimeSpan.FromMinutes(5);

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

        var config = await db.SchoolConfig
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == SchoolConfigRow.SingletonId, ct);
        var timeZoneId = config?.TimeZoneId ?? SchoolTime.DefaultTimeZoneId;
        var occurredAt = SchoolTime.Normalize(request.OccurredAt, timeZoneId);
        var receivedAt = DateTimeOffset.UtcNow;
        var clockSkewed = (receivedAt - request.OccurredAt).Duration() > ClockSkewThreshold;
        var date = DateOnly.FromDateTime(occurredAt.DateTime);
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

        if (request.Photo is { Length: > 0 } photo)
        {
            if (request.Kind != "clockin")
            {
                return PunchOutcome.Rejected(400, "photo_not_allowed", "Photo is only accepted for clockin.");
            }

            if (photo.Length > MaxPhotoBytes)
            {
                return PunchOutcome.Rejected(
                    StatusCodes.Status413RequestEntityTooLarge,
                    "photo_too_large",
                    $"Photo must not exceed {MaxPhotoBytes} bytes.");
            }

            if (!await IsValidImageAsync(photo, ct))
            {
                return PunchOutcome.Rejected(400, "invalid_photo", "Photo must be a valid JPEG, PNG, or WebP image.");
            }
        }

        string? photoKey = null;
        if (request.Kind == "clockin" && request.Photo is { Length: > 0 })
        {
            photoKey = BuildPhotoKey(request.Photo);
        }

        object command = request.Kind switch
        {
            "clockin" => new ClockInCommand(occurredAt, photoKey, request.DeviceId),
            "errandout" => new StartErrandCommand(request.Reason!.Trim(), occurredAt),
            "errandback" => new EndErrandCommand(occurredAt),
            "clockout" => new ClockOutCommand(occurredAt),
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
                    occurredAt,
                    KioskActor,
                    request.DeviceId,
                    clockSkewed,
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

    internal static async Task<bool> IsValidImageAsync(IFormFile photo, CancellationToken ct)
    {
        var contentType = GetImageContentType(photo);
        var header = new byte[16];
        await using var stream = photo.OpenReadStream();
        var bytesRead = 0;
        while (bytesRead < header.Length)
        {
            var read = await stream.ReadAsync(header.AsMemory(bytesRead), ct);
            if (read == 0)
            {
                break;
            }

            bytesRead += read;
        }

        if (contentType.Equals("image/jpeg", StringComparison.OrdinalIgnoreCase))
        {
            if (bytesRead < header.Length
                || header[0] != 0xFF
                || header[1] != 0xD8
                || header[2] != 0xFF
                || !stream.CanSeek)
            {
                return false;
            }

            stream.Seek(-2, SeekOrigin.End);
            var trailer = new byte[2];
            var isValid = await ReadExactlyAsync(stream, trailer, ct)
                && trailer[0] == 0xFF
                && trailer[1] == 0xD9;
            stream.Seek(0, SeekOrigin.Begin);
            return isValid;
        }

        if (contentType.Equals("image/png", StringComparison.OrdinalIgnoreCase))
        {
            if (bytesRead < header.Length
                || !header.AsSpan(0, 8).SequenceEqual(
                    new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A })
                || !header.AsSpan(12, 4).SequenceEqual(new byte[] { 0x49, 0x48, 0x44, 0x52 })
                || !stream.CanSeek
                || photo.Length < 12)
            {
                return false;
            }

            stream.Seek(-12, SeekOrigin.End);
            var trailer = new byte[12];
            var isValid = await ReadExactlyAsync(stream, trailer, ct)
                && trailer.AsSpan(0, 4).SequenceEqual(new byte[4])
                && trailer.AsSpan(4, 4).SequenceEqual(new byte[] { 0x49, 0x45, 0x4E, 0x44 });
            stream.Seek(0, SeekOrigin.Begin);
            return isValid;
        }

        if (contentType.Equals("image/webp", StringComparison.OrdinalIgnoreCase)
            && bytesRead >= header.Length
            && stream.CanSeek
            && photo.Length >= 20
            && header.AsSpan(0, 4).SequenceEqual(new byte[] { 0x52, 0x49, 0x46, 0x46 })
            && header.AsSpan(8, 4).SequenceEqual(new byte[] { 0x57, 0x45, 0x42, 0x50 })
            && BitConverter.ToUInt32(header, 4) == photo.Length - 8)
        {
            if (stream.CanSeek)
            {
                stream.Seek(0, SeekOrigin.Begin);
            }

            return true;
        }

        return false;
    }

    private static async Task<bool> ReadExactlyAsync(
        Stream stream,
        byte[] buffer,
        CancellationToken ct)
    {
        try
        {
            await stream.ReadExactlyAsync(buffer.AsMemory(), ct);
            return true;
        }
        catch (EndOfStreamException)
        {
            return false;
        }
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
        var extension = GetImageContentType(photo).ToLowerInvariant() switch
        {
            "image/jpeg" => ".jpg",
            "image/png" => ".png",
            "image/webp" => ".webp",
            _ => "",
        };

        return $"{Guid.CreateVersion7():N}{extension}";
    }

    private static string GetImageContentType(IFormFile photo)
    {
        return photo.ContentType.Split(';', 2)[0].Trim();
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
