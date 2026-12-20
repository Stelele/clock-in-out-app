using System.Text.Json;
using ClockIn.Api.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace ClockIn.Api.EventStore;

public sealed class EventStore(AppDbContext db)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<AppendResult> AppendAsync(
        string streamId,
        long expectedVersion,
        IReadOnlyList<(string Type, string Payload)> events,
        Guid commandId,
        DateTimeOffset occurredAt,
        string? actor,
        string? deviceId,
        bool clockSkewed,
        CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(streamId);
        ArgumentNullException.ThrowIfNull(events);
        if (events.Count == 0)
        {
            throw new ArgumentException("At least one event is required.", nameof(events));
        }

        var existing = await LoadStreamAsync(streamId, ct);

        var replay = FindByCommandId(existing, commandId);
        if (replay.Count > 0)
        {
            return new AppendResult(AppendStatus.Replay, replay);
        }

        var head = existing.Count == 0 ? 0 : existing[^1].Version;
        if (expectedVersion != head)
        {
            throw new ConcurrencyException(
                $"Expected stream '{streamId}' at version {expectedVersion}, but head is {head}.");
        }

        var metadata = JsonSerializer.Serialize(
            new { commandId, occurredAt, actor, deviceId, clockSkewed },
            JsonOptions);
        var receivedAt = DateTimeOffset.UtcNow;
        var newEvents = events
            .Select((e, index) => new StoredEvent(
                Guid.CreateVersion7(),
                streamId,
                head + 1 + index,
                e.Type,
                e.Payload,
                metadata,
                receivedAt))
            .ToList();

        // Enlist in an ambient transaction when the caller wants the append and its read-model
        // updates to commit atomically; otherwise own a transaction for the append alone.
        var ownsTransaction = db.Database.CurrentTransaction is null;
        await using var transaction = ownsTransaction
            ? await db.Database.BeginTransactionAsync(ct)
            : null;
        try
        {
            db.Events.AddRange(newEvents);
            await db.SaveChangesAsync(ct);
            if (transaction is not null)
            {
                await transaction.CommitAsync(ct);
            }

            return new AppendResult(AppendStatus.Stored, newEvents);
        }
        catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
        {
            if (transaction is not null)
            {
                await transaction.RollbackAsync(CancellationToken.None);
            }

            db.ChangeTracker.Clear();

            var afterConflict = await LoadStreamAsync(streamId, ct);
            var replayAfterConflict = FindByCommandId(afterConflict, commandId);
            if (replayAfterConflict.Count > 0)
            {
                return new AppendResult(AppendStatus.Replay, replayAfterConflict);
            }

            throw new ConcurrencyException(
                $"Stream '{streamId}' changed while appending; expected version {expectedVersion}.",
                ex);
        }
    }

    public async Task<IReadOnlyList<StoredEvent>> ReadStreamAsync(
        string streamId,
        CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(streamId);
        return await LoadStreamAsync(streamId, ct);
    }

    private async Task<List<StoredEvent>> LoadStreamAsync(string streamId, CancellationToken ct)
    {
        return await db.Events
            .AsNoTracking()
            .Where(e => e.StreamId == streamId)
            .OrderBy(e => e.Version)
            .ToListAsync(ct);
    }

    private static List<StoredEvent> FindByCommandId(List<StoredEvent> streamEvents, Guid commandId)
    {
        return streamEvents.Where(e => ReadCommandId(e.Metadata) == commandId).ToList();
    }

    public static Guid? ReadCommandId(string metadata)
    {
        try
        {
            using var document = JsonDocument.Parse(metadata);
            return document.RootElement.TryGetProperty("commandId", out var value)
                && value.TryGetGuid(out var commandId)
                ? commandId
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool IsUniqueConstraintViolation(DbUpdateException ex)
    {
        return ex.InnerException is SqliteException { SqliteErrorCode: 19 };
    }
}
