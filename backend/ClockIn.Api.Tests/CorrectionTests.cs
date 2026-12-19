using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ClockIn.Api.Data;
using ClockIn.Api.Domain;
using ClockIn.Api.EventStore;
using ClockIn.Api.Events;
using ClockIn.Api.Projections;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using EventStoreService = ClockIn.Api.EventStore.EventStore;

namespace ClockIn.Api.Tests;

public class CorrectionTests : IDisposable
{
    private static readonly DateTimeOffset IntendedClockIn =
        new(2026, 12, 19, 7, 10, 0, TimeSpan.FromHours(2));

    private readonly string _tempDir;
    private readonly CorrectionApiFactory _factory;

    public CorrectionTests()
    {
        _tempDir = Path.Combine(
            Path.GetTempPath(),
            "clockin-correction-tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);

        _factory = new CorrectionApiFactory(Path.Combine(_tempDir, "test.db"));
        SeedStaff("00312", "P. Moyo", "Teacher");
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

    [Fact]
    public async Task Correcting_missing_clock_in_appends_correction_and_flips_day_to_present()
    {
        using var client = _factory.CreateClient();
        await TestAuth.AuthenticateAsync(client);

        var response = await PostCorrectionAsync(client, new
        {
            commandId = Guid.CreateVersion7(),
            ecNumber = "00312",
            date = "2026-12-19",
            kind = "clockin",
            intendedTime = IntendedClockIn,
            reason = "Forgot to clock in",
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<CorrectionResponseDto>();
        Assert.NotNull(body);
        Assert.NotEqual(Guid.Empty, body!.CorrectionId);
        Assert.Equal("In", body.Status);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var stored = await db.Events.SingleAsync();
        Assert.Equal("PunchCorrected", stored.Type);
        Assert.Equal("attendance-00312-2026-12-19", stored.StreamId);
        Assert.Equal(body.CorrectionId, stored.Id);
        var corrected = Assert.IsType<PunchCorrected>(
            EventSerializer.Deserialize(stored.Type, stored.Payload));
        Assert.Equal(Guid.Empty, corrected.TargetEventId);
        Assert.Equal("clockin", corrected.Kind);
        Assert.Equal(IntendedClockIn, corrected.IntendedTime);
        Assert.Equal("Forgot to clock in", corrected.Reason);
        Assert.Equal(TestAuth.HeadUsername, corrected.CorrectedBy);

        var board = await db.TodayBoard.SingleAsync();
        Assert.Equal("00312", board.EcNumber);
        Assert.Equal(new DateOnly(2026, 12, 19), board.Date);
        Assert.Equal(AttendanceState.In, board.Status);
        Assert.Equal(IntendedClockIn, board.ClockedInAt);
        Assert.False(board.IsLate);

        var stats = await db.StaffStats.SingleAsync();
        Assert.Equal(1, stats.DaysCounted);
        Assert.Equal(0, stats.LateCount);
        Assert.Equal(new TimeOnly(7, 10), stats.AverageInTime);

        var sheetResponse = await client.GetAsync("/api/sheet?date=2026-12-19");
        Assert.Equal(HttpStatusCode.OK, sheetResponse.StatusCode);
        var sheetRows = await sheetResponse.Content.ReadFromJsonAsync<List<SheetRowDto>>();
        Assert.NotNull(sheetRows);
        var row = Assert.Single(sheetRows!);
        Assert.Equal(IntendedClockIn, row.In);
        Assert.Equal("Present", row.Status);
        Assert.Equal("corrected", row.Remarks);
    }

    [Fact]
    public async Task Correcting_missing_clock_in_after_late_threshold_marks_day_late()
    {
        using var client = _factory.CreateClient();
        await TestAuth.AuthenticateAsync(client);
        var lateIntendedTime = new DateTimeOffset(2026, 12, 19, 7, 45, 0, TimeSpan.FromHours(2));

        var response = await PostCorrectionAsync(client, new
        {
            commandId = Guid.CreateVersion7(),
            ecNumber = "00312",
            date = "2026-12-19",
            kind = "clockin",
            intendedTime = lateIntendedTime,
            reason = "Clock was reset",
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<CorrectionResponseDto>();
        Assert.NotNull(body);
        Assert.Equal("In", body!.Status);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var board = await db.TodayBoard.SingleAsync();
        Assert.True(board.IsLate);
        Assert.Equal(AttendanceState.In, board.Status);
        var stats = await db.StaffStats.SingleAsync();
        Assert.Equal(1, stats.LateCount);

        var sheetResponse = await client.GetAsync("/api/sheet?date=2026-12-19");
        var sheetRows = await sheetResponse.Content.ReadFromJsonAsync<List<SheetRowDto>>();
        var row = Assert.Single(Assert.IsType<List<SheetRowDto>>(sheetRows));
        Assert.Equal("Late", row.Status);
        Assert.Equal("corrected", row.Remarks);
    }

    [Fact]
    public async Task Correcting_existing_punch_keeps_original_event_in_stream()
    {
        using var client = _factory.CreateClient();
        await TestAuth.AuthenticateAsync(client);
        var originalClockInAt = new DateTimeOffset(2026, 12, 19, 7, 15, 0, TimeSpan.FromHours(2));
        var punchResponse = await PostPunchAsync(client, originalClockInAt);
        Assert.Equal(HttpStatusCode.OK, punchResponse.StatusCode);
        var punchBody = await punchResponse.Content.ReadFromJsonAsync<PunchResponseDto>();
        Assert.NotNull(punchBody);
        var originalEventId = punchBody!.PunchId;

        var correctedTime = new DateTimeOffset(2026, 12, 19, 7, 5, 0, TimeSpan.FromHours(2));
        var response = await PostCorrectionAsync(client, new
        {
            commandId = Guid.CreateVersion7(),
            targetEventId = originalEventId,
            ecNumber = "00312",
            date = "2026-12-19",
            kind = "clockin",
            intendedTime = correctedTime,
            reason = "Clock-in recorded late by kiosk",
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<CorrectionResponseDto>();
        Assert.NotNull(body);
        Assert.NotEqual(Guid.Empty, body!.CorrectionId);
        Assert.NotEqual(originalEventId, body.CorrectionId);

        using var scope = _factory.Services.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<EventStoreService>();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var stored = await store.ReadStreamAsync("attendance-00312-2026-12-19", CancellationToken.None);
        Assert.Equal(2, stored.Count);
        Assert.Equal(1, stored[0].Version);
        Assert.Equal(2, stored[1].Version);
        Assert.Equal(originalEventId, stored[0].Id);
        Assert.Equal("ClockedIn", stored[0].Type);
        Assert.Equal("PunchCorrected", stored[1].Type);
        Assert.Equal(body.CorrectionId, stored[1].Id);

        var events = stored
            .Select(e => EventSerializer.Deserialize(e.Type, e.Payload))
            .ToList();
        var original = Assert.IsType<ClockedIn>(events[0]);
        Assert.Equal(originalClockInAt, original.OccurredAt);
        var correction = Assert.IsType<PunchCorrected>(events[1]);
        Assert.Equal(originalEventId, correction.TargetEventId);
        Assert.Equal(correctedTime, correction.IntendedTime);

        // Replaying the stream leaves the original event untouched; the correction is additive.
        var replayed = AttendanceAggregate.FromEvents(events);
        Assert.Equal(AttendanceState.In, replayed.State);
        Assert.Equal(originalClockInAt, replayed.ClockedInAt);

        var board = await db.TodayBoard.SingleAsync();
        Assert.Equal(correctedTime, board.ClockedInAt);
        Assert.False(board.IsLate);
        Assert.Equal(AttendanceState.In, board.Status);
    }

    [Fact]
    public async Task Replaying_same_correction_command_id_returns_same_id_and_no_second_event()
    {
        using var client = _factory.CreateClient();
        await TestAuth.AuthenticateAsync(client);
        var commandId = Guid.CreateVersion7();
        var payload = new
        {
            commandId,
            ecNumber = "00312",
            date = "2026-12-19",
            kind = "clockin",
            intendedTime = IntendedClockIn,
            reason = "Forgot to clock in",
        };

        var first = await PostCorrectionAsync(client, payload);
        var second = await PostCorrectionAsync(client, payload);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var firstBody = await first.Content.ReadFromJsonAsync<CorrectionResponseDto>();
        var secondBody = await second.Content.ReadFromJsonAsync<CorrectionResponseDto>();
        Assert.NotNull(firstBody);
        Assert.NotNull(secondBody);
        Assert.Equal(firstBody!.CorrectionId, secondBody!.CorrectionId);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(1, await db.Events.CountAsync());
    }

    [Fact]
    public async Task Correction_validation_errors_return_expected_codes()
    {
        using var client = _factory.CreateClient();
        await TestAuth.AuthenticateAsync(client);

        var unknownEc = await PostCorrectionAsync(client, new
        {
            ecNumber = "99999",
            date = "2026-12-19",
            kind = "clockin",
            intendedTime = IntendedClockIn,
            reason = "Forgot to clock in",
        });
        Assert.Equal(HttpStatusCode.NotFound, unknownEc.StatusCode);
        Assert.Equal("unknown_ec", await ReadErrorCodeAsync(unknownEc));

        var invalidKind = await PostCorrectionAsync(client, new
        {
            ecNumber = "00312",
            date = "2026-12-19",
            kind = "lunch",
            intendedTime = IntendedClockIn,
            reason = "Forgot to clock in",
        });
        Assert.Equal(HttpStatusCode.BadRequest, invalidKind.StatusCode);
        Assert.Equal("invalid_kind", await ReadErrorCodeAsync(invalidKind));

        var missingReason = await PostCorrectionAsync(client, new
        {
            ecNumber = "00312",
            date = "2026-12-19",
            kind = "clockin",
            intendedTime = IntendedClockIn,
            reason = " ",
        });
        Assert.Equal(HttpStatusCode.BadRequest, missingReason.StatusCode);
        Assert.Equal("reason_required", await ReadErrorCodeAsync(missingReason));

        var invalidDate = await PostCorrectionAsync(client, new
        {
            ecNumber = "00312",
            date = "19/12/2026",
            kind = "clockin",
            intendedTime = IntendedClockIn,
            reason = "Forgot to clock in",
        });
        Assert.Equal(HttpStatusCode.BadRequest, invalidDate.StatusCode);
        Assert.Equal("invalid_date", await ReadErrorCodeAsync(invalidDate));

        var unknownTarget = await PostCorrectionAsync(client, new
        {
            targetEventId = Guid.CreateVersion7(),
            ecNumber = "00312",
            date = "2026-12-19",
            kind = "clockin",
            intendedTime = IntendedClockIn,
            reason = "Forgot to clock in",
        });
        Assert.Equal(HttpStatusCode.BadRequest, unknownTarget.StatusCode);
        Assert.Equal("unknown_target_event", await ReadErrorCodeAsync(unknownTarget));

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(0, await db.Events.CountAsync());
    }

    private void SeedStaff(string ecNumber, string name, string position)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.StaffList.Add(new StaffListRow
        {
            EcNumber = ecNumber,
            Name = name,
            Position = position,
            IsActive = true,
        });
        db.SaveChanges();
    }

    private static Task<HttpResponseMessage> PostCorrectionAsync(HttpClient client, object payload)
    {
        return client.PostAsJsonAsync("/api/corrections", payload);
    }

    private static async Task<HttpResponseMessage> PostPunchAsync(
        HttpClient client,
        DateTimeOffset occurredAt)
    {
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(Guid.CreateVersion7().ToString()), "CommandId");
        form.Add(new StringContent("00312"), "EcNumber");
        form.Add(new StringContent("clockin"), "Kind");
        form.Add(new StringContent(occurredAt.ToString("O")), "OccurredAt");
        form.Add(new StringContent("kiosk-01"), "DeviceId");
        return await client.PostAsync("/api/punches", form);
    }

    private static async Task<string?> ReadErrorCodeAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.TryGetProperty("code", out var code)
            ? code.GetString()
            : null;
    }

    private sealed record CorrectionResponseDto(Guid CorrectionId, string Status);

    private sealed record PunchResponseDto(Guid PunchId, string Status);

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

    private sealed class CorrectionApiFactory(string dbPath) : WebApplicationFactory<global::Program>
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
