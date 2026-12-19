using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ClockIn.Api.Domain;
using ClockIn.Api.EventStore;
using ClockIn.Api.Events;
using ClockIn.Api.Projections;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using EventStoreService = ClockIn.Api.EventStore.EventStore;

namespace ClockIn.Api.Tests;

public class ReadApiTests : IDisposable
{
    private readonly string _tempDir;
    private readonly ReadApiFactory _factory;

    public ReadApiTests()
    {
        _tempDir = Path.Combine(
            Path.GetTempPath(),
            "clockin-read-tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _factory = new ReadApiFactory(Path.Combine(_tempDir, "test.db"));
    }

    public void Dispose()
    {
        _factory.Dispose();
        try
        {
            Directory.Delete(_tempDir, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Now);

    private static DateTimeOffset At(DateOnly date, int hour, int minute) =>
        new(date.Year, date.Month, date.Day, hour, minute, 0, TimeSpan.FromHours(2));

    [Fact]
    public async Task Dashboard_today_returns_counts_and_staff_for_today_only()
    {
        using var client = _factory.CreateClient();
        await TestAuth.AuthenticateAsync(client);
        var today = Today;
        var yesterday = today.AddDays(-1);

        await SeedStaffAsync("00312", "P. Moyo", "Teacher");
        await SeedStaffAsync("00418", "T. Ncube", "Teacher");
        await SeedStaffAsync("00209", "S. Chirwa", "Teacher");
        await SeedStaffAsync("00551", "R. Dube", "HOD — Maths");
        await SeedStaffAsync("00197", "L. Banda", "Teacher");
        await SeedStaffAsync("00999", "A. Inactive", "Teacher", active: false);

        // Yesterday history must not leak into today's board.
        await SeedAttendanceAsync(
            "00312",
            yesterday,
            new ClockedIn(At(yesterday, 8, 30), null, "kiosk-01"),
            new ErrandStarted("school", At(yesterday, 10, 0)));

        await SeedAttendanceAsync(
            "00312",
            today,
            new ClockedIn(At(today, 7, 15), null, "kiosk-01"));
        await SeedAttendanceAsync(
            "00418",
            today,
            new ClockedIn(At(today, 7, 45), null, "kiosk-01"));
        await SeedAttendanceAsync(
            "00209",
            today,
            new ClockedIn(At(today, 7, 5), null, "kiosk-01"),
            new ErrandStarted("school", At(today, 10, 30)));
        await SeedAttendanceAsync(
            "00197",
            today,
            new ClockedIn(At(today, 7, 0), null, "kiosk-01"),
            new ClockedOut(At(today, 16, 0)));
        await SeedAttendanceAsync(
            "00999",
            today,
            new ClockedIn(At(today, 7, 10), null, "kiosk-01"));

        var response = await client.GetAsync("/api/dashboard/today");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<DashboardDto>();
        Assert.NotNull(body);
        Assert.Equal(4, body!.Present);
        Assert.Equal(1, body.Late);
        Assert.Equal(1, body.Errand);
        Assert.Equal(1, body.NotIn);
        Assert.Equal(5, body.Staff.Count);

        Assert.Collection(
            body.Staff,
            row =>
            {
                Assert.Equal("00197", row.EcNumber);
                Assert.Equal("L. Banda", row.Name);
                Assert.Equal("Teacher", row.Position);
                Assert.Equal(At(today, 7, 0), row.In);
                Assert.Null(row.ErrandOut);
                Assert.Null(row.ErrandBack);
                Assert.Equal(At(today, 16, 0), row.Out);
                Assert.Equal("Clocked out", row.Status);
            },
            row =>
            {
                Assert.Equal("00209", row.EcNumber);
                Assert.Equal("S. Chirwa", row.Name);
                Assert.Equal(At(today, 7, 5), row.In);
                Assert.Equal(At(today, 10, 30), row.ErrandOut);
                Assert.Null(row.ErrandBack);
                Assert.Null(row.Out);
                Assert.Equal("On errand", row.Status);
            },
            row =>
            {
                Assert.Equal("00312", row.EcNumber);
                Assert.Equal("P. Moyo", row.Name);
                Assert.Equal(At(today, 7, 15), row.In);
                Assert.Null(row.ErrandOut);
                Assert.Null(row.Out);
                Assert.Equal("Present", row.Status);
            },
            row =>
            {
                Assert.Equal("00418", row.EcNumber);
                Assert.Equal("T. Ncube", row.Name);
                Assert.Equal(At(today, 7, 45), row.In);
                Assert.Null(row.ErrandOut);
                Assert.Null(row.Out);
                Assert.Equal("Late", row.Status);
            },
            row =>
            {
                Assert.Equal("00551", row.EcNumber);
                Assert.Equal("R. Dube", row.Name);
                Assert.Null(row.In);
                Assert.Null(row.ErrandOut);
                Assert.Null(row.ErrandBack);
                Assert.Null(row.Out);
                Assert.Equal("Not in", row.Status);
            });
    }

    [Fact]
    public async Task Dashboard_today_returns_zero_counts_when_no_staff_or_punches()
    {
        using var client = _factory.CreateClient();
        await TestAuth.AuthenticateAsync(client);

        var response = await client.GetAsync("/api/dashboard/today");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<DashboardDto>();
        Assert.NotNull(body);
        Assert.Equal(0, body!.Present);
        Assert.Equal(0, body.Late);
        Assert.Equal(0, body.Errand);
        Assert.Equal(0, body.NotIn);
        Assert.Empty(body.Staff);
    }

    [Fact]
    public async Task Sheet_returns_register_rows_for_requested_date_and_defaults_to_today()
    {
        using var client = _factory.CreateClient();
        await TestAuth.AuthenticateAsync(client);
        var today = Today;
        var yesterday = today.AddDays(-1);

        await SeedStaffAsync("00312", "P. Moyo", "Teacher");
        await SeedStaffAsync("00418", "T. Ncube", "Teacher");
        await SeedStaffAsync("00209", "S. Chirwa", "Teacher");
        await SeedStaffAsync("00551", "R. Dube", "HOD — Maths");
        await SeedStaffAsync("00999", "A. Inactive", "Teacher", active: false);

        await SeedAttendanceAsync(
            "00312",
            today,
            new ClockedIn(At(today, 7, 15), null, "kiosk-01"),
            new ErrandStarted("school", At(today, 10, 30)),
            new ErrandEnded(At(today, 11, 5)),
            new ClockedOut(At(today, 16, 20)));
        await SeedAttendanceAsync(
            "00418",
            today,
            new ClockedIn(At(today, 7, 45), null, "kiosk-01"));
        await SeedAttendanceAsync(
            "00209",
            yesterday,
            new ClockedIn(At(yesterday, 8, 0), null, "kiosk-01"),
            new ErrandStarted("school", At(yesterday, 9, 0)));
        await SeedAttendanceAsync(
            "00999",
            today,
            new ClockedIn(At(today, 7, 10), null, "kiosk-01"));

        var todayResponse = await client.GetAsync($"/api/sheet?date={today:yyyy-MM-dd}");
        Assert.Equal(HttpStatusCode.OK, todayResponse.StatusCode);
        var todayRows = await todayResponse.Content.ReadFromJsonAsync<List<SheetRowDto>>();
        Assert.NotNull(todayRows);
        Assert.Equal(4, todayRows!.Count);

        Assert.Collection(
            todayRows,
            row =>
            {
                Assert.Equal("00209", row.EcNumber);
                Assert.Equal("S. Chirwa", row.Name);
                Assert.Equal("Teacher", row.Position);
                Assert.Null(row.In);
                Assert.Null(row.ErrandOut);
                Assert.Null(row.ErrandBack);
                Assert.Null(row.Out);
                Assert.Equal("Not in", row.Status);
                Assert.Null(row.Remarks);
            },
            row =>
            {
                Assert.Equal("00312", row.EcNumber);
                Assert.Equal("P. Moyo", row.Name);
                Assert.Equal("Teacher", row.Position);
                Assert.Equal(At(today, 7, 15), row.In);
                Assert.Equal(At(today, 10, 30), row.ErrandOut);
                Assert.Equal(At(today, 11, 5), row.ErrandBack);
                Assert.Equal(At(today, 16, 20), row.Out);
                Assert.Equal("Clocked out", row.Status);
                Assert.Null(row.Remarks);
            },
            row =>
            {
                Assert.Equal("00418", row.EcNumber);
                Assert.Equal("T. Ncube", row.Name);
                Assert.Equal(At(today, 7, 45), row.In);
                Assert.Equal("Late", row.Status);
            },
            row =>
            {
                Assert.Equal("00551", row.EcNumber);
                Assert.Equal("R. Dube", row.Name);
                Assert.Equal("HOD — Maths", row.Position);
                Assert.Null(row.In);
                Assert.Equal("Not in", row.Status);
            });

        var defaultResponse = await client.GetAsync("/api/sheet");
        Assert.Equal(HttpStatusCode.OK, defaultResponse.StatusCode);
        var defaultRows = await defaultResponse.Content.ReadFromJsonAsync<List<SheetRowDto>>();
        Assert.NotNull(defaultRows);
        Assert.Equal(todayRows, defaultRows);

        var yesterdayResponse = await client.GetAsync($"/api/sheet?date={yesterday:yyyy-MM-dd}");
        Assert.Equal(HttpStatusCode.OK, yesterdayResponse.StatusCode);
        var yesterdayRows = await yesterdayResponse.Content.ReadFromJsonAsync<List<SheetRowDto>>();
        Assert.NotNull(yesterdayRows);
        Assert.Equal(4, yesterdayRows!.Count);

        var chirwa = Assert.Single(yesterdayRows, r => r.EcNumber == "00209");
        Assert.Equal(At(yesterday, 8, 0), chirwa.In);
        Assert.Equal(At(yesterday, 9, 0), chirwa.ErrandOut);
        Assert.Null(chirwa.ErrandBack);
        Assert.Null(chirwa.Out);
        Assert.Equal("On errand", chirwa.Status);

        var moyo = Assert.Single(yesterdayRows, r => r.EcNumber == "00312");
        Assert.Null(moyo.In);
        Assert.Equal("Not in", moyo.Status);
    }

    [Fact]
    public async Task Sheet_rejects_invalid_date_with_400()
    {
        using var client = _factory.CreateClient();
        await TestAuth.AuthenticateAsync(client);

        var response = await client.GetAsync("/api/sheet?date=not-a-date");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("invalid_date", document.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Staff_returns_all_staff_with_active_flag_ordered_by_ec_number()
    {
        using var client = _factory.CreateClient();
        await TestAuth.AuthenticateAsync(client);
        await SeedStaffAsync("00418", "T. Ncube", "Teacher");
        await SeedStaffAsync("00197", "L. Banda", "Teacher");
        await SeedStaffAsync("00999", "A. Inactive", "HOD — Science", active: false);

        var response = await client.GetAsync("/api/staff");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<List<StaffDto>>();
        Assert.NotNull(body);
        Assert.Collection(
            body!,
            staff =>
            {
                Assert.Equal("00197", staff.EcNumber);
                Assert.Equal("L. Banda", staff.Name);
                Assert.Equal("Teacher", staff.Position);
                Assert.True(staff.Active);
            },
            staff =>
            {
                Assert.Equal("00418", staff.EcNumber);
                Assert.Equal("T. Ncube", staff.Name);
                Assert.Equal("Teacher", staff.Position);
                Assert.True(staff.Active);
            },
            staff =>
            {
                Assert.Equal("00999", staff.EcNumber);
                Assert.Equal("A. Inactive", staff.Name);
                Assert.Equal("HOD — Science", staff.Position);
                Assert.False(staff.Active);
            });
    }

    [Fact]
    public async Task Staff_lookup_includes_todays_status_and_defaults_to_out()
    {
        using var client = _factory.CreateClient();
        var today = Today;
        var yesterday = today.AddDays(-1);

        await SeedStaffAsync("00001", "A. Out", "Teacher");
        await SeedStaffAsync("00002", "B. In", "Teacher");
        await SeedStaffAsync("00003", "C. Errand", "Teacher");
        await SeedStaffAsync("00004", "D. Done", "Teacher");
        await SeedStaffAsync("00005", "E. Never", "Teacher");

        // Yesterday's punches must not leak into today's kiosk status.
        await SeedAttendanceAsync(
            "00001",
            yesterday,
            new ClockedIn(At(yesterday, 7, 0), null, "kiosk-01"));
        await SeedAttendanceAsync(
            "00002",
            today,
            new ClockedIn(At(today, 7, 0), null, "kiosk-01"));
        await SeedAttendanceAsync(
            "00003",
            today,
            new ClockedIn(At(today, 7, 0), null, "kiosk-01"),
            new ErrandStarted("school", At(today, 10, 0)));
        await SeedAttendanceAsync(
            "00004",
            today,
            new ClockedIn(At(today, 7, 0), null, "kiosk-01"),
            new ClockedOut(At(today, 16, 0)));

        foreach (var (ecNumber, expectedStatus) in new[]
                 {
                     ("00001", "out"),
                     ("00002", "in"),
                     ("00003", "errand"),
                     ("00004", "done"),
                     ("00005", "out"),
                 })
        {
            var response = await client.GetAsync($"/api/staff/lookup?ec={ecNumber}");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var body = await response.Content.ReadFromJsonAsync<StaffLookupDto>();
            Assert.NotNull(body);
            Assert.Equal(expectedStatus, body!.Status);
        }
    }

    private async Task SeedStaffAsync(
        string ecNumber,
        string name,
        string position,
        bool active = true)
    {
        using var scope = _factory.Services.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<EventStoreService>();
        var projectors = scope.ServiceProvider.GetRequiredService<Projectors>();

        var streamId = new StaffStreamId(ecNumber).Value;
        var registered = new StaffRegistered(ecNumber, name, position);
        await AppendAsync(store, streamId, expectedVersion: 0, registered);
        projectors.Apply(registered);

        if (!active)
        {
            var deactivated = new StaffDeactivated();
            await AppendAsync(store, streamId, expectedVersion: 1, deactivated);
            projectors.Apply(streamId, deactivated);
        }
    }

    private async Task SeedAttendanceAsync(string ecNumber, DateOnly date, params object[] events)
    {
        using var scope = _factory.Services.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<EventStoreService>();
        var projectors = scope.ServiceProvider.GetRequiredService<Projectors>();

        var streamId = new AttendanceStreamId(ecNumber, date).Value;
        var serialized = events.Select(e => EventSerializer.Serialize(e)).ToList();
        await store.AppendAsync(
            streamId,
            expectedVersion: 0,
            serialized,
            Guid.CreateVersion7(),
            DateTimeOffset.UtcNow,
            actor: "test",
            deviceId: "kiosk-01",
            clockSkewed: false,
            CancellationToken.None);
        foreach (var evt in events)
        {
            projectors.Apply(streamId, evt);
        }
    }

    private static async Task AppendAsync(
        EventStoreService store,
        string streamId,
        long expectedVersion,
        object evt)
    {
        var serialized = EventSerializer.Serialize(evt);
        await store.AppendAsync(
            streamId,
            expectedVersion,
            [serialized],
            Guid.CreateVersion7(),
            DateTimeOffset.UtcNow,
            actor: "test",
            deviceId: null,
            clockSkewed: false,
            CancellationToken.None);
    }

    private sealed record DashboardDto(
        int Present,
        int Late,
        int Errand,
        int NotIn,
        List<DashboardStaffDto> Staff);

    private sealed record DashboardStaffDto(
        string Name,
        string EcNumber,
        string Position,
        DateTimeOffset? In,
        DateTimeOffset? ErrandOut,
        DateTimeOffset? ErrandBack,
        DateTimeOffset? Out,
        string Status);

    private sealed record SheetRowDto(
        string Name,
        string EcNumber,
        string Position,
        DateTimeOffset? In,
        DateTimeOffset? ErrandOut,
        DateTimeOffset? ErrandBack,
        DateTimeOffset? Out,
        string Status,
        string? Remarks);

    private sealed record StaffDto(
        string EcNumber,
        string Name,
        string Position,
        bool Active);

    private sealed record StaffLookupDto(
        string EcNumber,
        string Name,
        string Position,
        string Status);

    private sealed class ReadApiFactory(string dbPath) : WebApplicationFactory<global::Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("ConnectionStrings:Default", $"Data Source={dbPath}");
            builder.UseSetting(
                "Storage:UploadsDirectory",
                Path.Combine(Path.GetDirectoryName(dbPath)!, "uploads"));
        }
    }
}
