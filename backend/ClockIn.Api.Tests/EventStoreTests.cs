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
            ct: CancellationToken.None);

        Assert.Equal(2, stored.Count);
        Assert.Equal([1L, 2L], stored.Select(e => e.Version));
        Assert.All(stored, e => Assert.NotEqual(Guid.Empty, e.Id));
        Assert.Equal(2, stored.Select(e => e.Id).Distinct().Count());
        Assert.All(stored, e => Assert.Equal(7, e.Id.Version));
        Assert.All(stored, e => Assert.NotEqual(default, e.ReceivedAt));
        Assert.Equal("ClockedIn", stored[0].Type);
        Assert.Equal("{\"photoKey\":null}", stored[0].Payload);
        Assert.Contains("commandId", stored[0].Metadata);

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
            streamId, 0, events, commandId, OccurredAt, "kiosk", "kiosk-01", CancellationToken.None);

        var second = await store.AppendAsync(
            streamId, 0, events, commandId, OccurredAt, "kiosk", "kiosk-01", CancellationToken.None);

        var firstEvent = Assert.Single(first);
        var secondEvent = Assert.Single(second);
        Assert.Equal(firstEvent.Id, secondEvent.Id);
        Assert.Equal(firstEvent.Version, secondEvent.Version);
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
                CancellationToken.None));

        Assert.Equal(2, await db.Events.CountAsync());
    }
}
