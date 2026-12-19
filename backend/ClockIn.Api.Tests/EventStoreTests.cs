using ClockIn.Api.Data;
using ClockIn.Api.EventStore;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ClockIn.Api.Tests;

public class EventStoreTests
{
    private static readonly DateTimeOffset OccurredAt =
        new(2026, 12, 19, 7, 15, 0, TimeSpan.Zero);

    private static (ClockIn.Api.EventStore.EventStore Store, AppDbContext Db, SqliteConnection Connection) CreateStore()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options;

        var db = new AppDbContext(options);
        db.Database.EnsureCreated();

        return (new ClockIn.Api.EventStore.EventStore(db), db, connection);
    }

    [Fact]
    public async Task Append_assigns_monotonic_versions()
    {
        var (store, db, connection) = CreateStore();
        await using var _ = connection;
        await using var __ = db;

        var events = new List<(string Type, string Payload)>
        {
            ("ClockedIn", "{\"photoKey\":null}"),
            ("ErrandStarted", "{\"reasonCode\":\"school\"}"),
        };

        var stored = await store.AppendAsync(
            "attendance-staff-1-2026-12-19",
            expectedVersion: 0,
            events,
            commandId: Guid.CreateVersion7(),
            occurredAt: OccurredAt,
            actor: "kiosk",
            deviceId: "kiosk-01",
            clockSkewed: false,
            ct: CancellationToken.None);

        Assert.Equal(AppendStatus.Stored, stored.Status);
        Assert.False(stored.IsReplay);
        var storedEvents = stored.Events;
        Assert.Equal(2, storedEvents.Count);
        Assert.Equal([1L, 2L], storedEvents.Select(e => e.Version));
        Assert.All(storedEvents, e => Assert.NotEqual(Guid.Empty, e.Id));
        Assert.Equal(2, storedEvents.Select(e => e.Id).Distinct().Count());
        Assert.All(storedEvents, e => Assert.Equal(7, e.Id.Version));
        Assert.All(storedEvents, e => Assert.NotEqual(default, e.ReceivedAt));
        Assert.Equal("ClockedIn", storedEvents[0].Type);
        Assert.Equal("{\"photoKey\":null}", storedEvents[0].Payload);
        Assert.Contains("commandId", storedEvents[0].Metadata);

        Assert.Equal(2, await db.Events.CountAsync());
    }

    [Fact]
    public async Task Append_replay_same_command_is_noop()
    {
        var (store, db, connection) = CreateStore();
        await using var _ = connection;
        await using var __ = db;

        var streamId = "attendance-staff-1-2026-12-19";
        var commandId = Guid.CreateVersion7();
        var events = new List<(string Type, string Payload)> { ("ClockedIn", "{}") };

        var first = await store.AppendAsync(
            streamId, 0, events, commandId, OccurredAt, "kiosk", "kiosk-01", false, CancellationToken.None);

        var second = await store.AppendAsync(
            streamId, 0, events, commandId, OccurredAt, "kiosk", "kiosk-01", false, CancellationToken.None);

        Assert.Equal(AppendStatus.Stored, first.Status);
        Assert.Equal(AppendStatus.Replay, second.Status);
        Assert.True(second.IsReplay);

        var firstEvent = Assert.Single(first.Events);
        var secondEvent = Assert.Single(second.Events);
        Assert.Equal(firstEvent.Id, secondEvent.Id);
        Assert.Equal(firstEvent.Version, secondEvent.Version);
        Assert.Equal(1, await db.Events.CountAsync());
    }

    [Fact]
    public async Task Append_duplicate_command_id_reports_replay_without_storing()
    {
        var (store, db, connection) = CreateStore();
        await using var _ = connection;
        await using var __ = db;

        var streamId = "attendance-staff-1-2026-12-19";
        var commandId = Guid.CreateVersion7();

        var stored = await store.AppendAsync(
            streamId,
            expectedVersion: 0,
            [("ClockedIn", "{}")],
            commandId,
            OccurredAt,
            "kiosk",
            "kiosk-01",
            false,
            CancellationToken.None);
        var replayed = await store.AppendAsync(
            streamId,
            expectedVersion: 0,
            [("ClockedIn", "{\"different\":true}")],
            commandId,
            OccurredAt,
            "kiosk",
            "kiosk-01",
            false,
            CancellationToken.None);

        Assert.False(stored.IsReplay);
        Assert.True(replayed.IsReplay);
        Assert.Equal(AppendStatus.Replay, replayed.Status);
        Assert.Equal(Assert.Single(stored.Events).Id, Assert.Single(replayed.Events).Id);
        Assert.Equal("{}", Assert.Single(replayed.Events).Payload);
        Assert.Equal(1, await db.Events.CountAsync());
    }

    [Fact]
    public async Task Append_wrong_expected_version_throws()
    {
        var (store, db, connection) = CreateStore();
        await using var _ = connection;
        await using var __ = db;

        var streamId = "attendance-staff-1-2026-12-19";
        await store.AppendAsync(
            streamId,
            expectedVersion: 0,
            [("ClockedIn", "{}"), ("ErrandStarted", "{}")],
            Guid.CreateVersion7(),
            OccurredAt,
            "kiosk",
            "kiosk-01",
            false,
            CancellationToken.None);

        await Assert.ThrowsAsync<ConcurrencyException>(() =>
            store.AppendAsync(
                streamId,
                expectedVersion: 1,
                [("ErrandEnded", "{}")],
                Guid.CreateVersion7(),
                OccurredAt,
                "kiosk",
                "kiosk-01",
                false,
                CancellationToken.None));

        Assert.Equal(2, await db.Events.CountAsync());
    }
}
