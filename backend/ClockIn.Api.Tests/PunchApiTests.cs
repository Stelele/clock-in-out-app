using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ClockIn.Api.Api;
using ClockIn.Api.Data;
using ClockIn.Api.Domain;
using ClockIn.Api.Events;
using ClockIn.Api.Projections;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ClockIn.Api.Tests;

public class PunchApiTests : IDisposable
{
    private sealed class ChunkingFormFile(byte[] contents) : IFormFile
    {
        public string ContentType => "image/png";
        public string ContentDisposition => "";
        public IHeaderDictionary Headers { get; } = new HeaderDictionary();
        public string Name => "Photo";
        public string FileName => "photo.png";
        public long Length => contents.Length;

        public Stream OpenReadStream() => new ChunkingStream(contents);

        public void CopyTo(Stream target) => target.Write(contents);

        public async Task CopyToAsync(Stream target, CancellationToken cancellationToken = default)
        {
            await target.WriteAsync(contents, cancellationToken);
        }
    }

    private sealed class ChunkingStream(byte[] contents) : MemoryStream(contents)
    {
        public override ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            return base.ReadAsync(buffer[..Math.Min(buffer.Length, 1)], cancellationToken);
        }
    }

    private static readonly DateTimeOffset ClockInAt =
        new(2026, 12, 19, 7, 15, 0, TimeSpan.FromHours(2));

    private readonly string _tempDir;
    private readonly string _uploadsDir;
    private readonly PunchApiFactory _factory;

    public PunchApiTests()
    {
        _tempDir = Path.Combine(
            Path.GetTempPath(),
            "clockin-punch-tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _uploadsDir = Path.Combine(_tempDir, "uploads");

        var dbPath = Path.Combine(_tempDir, "test.db");
        _factory = new PunchApiFactory(dbPath, _uploadsDir);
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
    public async Task Clockin_returns_200_appends_event_and_updates_projection()
    {
        using var client = _factory.CreateClient();
        var commandId = Guid.CreateVersion7();

        var response = await PostPunchAsync(
            client,
            commandId,
            "00312",
            "clockin",
            ClockInAt,
            deviceId: "kiosk-01");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<PunchResponseDto>();
        Assert.NotNull(body);
        Assert.NotEqual(Guid.Empty, body!.PunchId);
        Assert.Equal("In", body.Status);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var stored = await db.Events.SingleAsync();
        Assert.Equal("ClockedIn", stored.Type);
        Assert.Equal("attendance-00312-2026-12-19", stored.StreamId);
        Assert.Equal(body.PunchId, stored.Id);

        var clockedIn = Assert.IsType<ClockedIn>(
            EventSerializer.Deserialize(stored.Type, stored.Payload));
        Assert.Equal(ClockInAt, clockedIn.OccurredAt);
        Assert.Null(clockedIn.PhotoKey);
        Assert.Equal("kiosk-01", clockedIn.DeviceId);

        var board = await db.TodayBoard.SingleAsync();
        Assert.Equal("00312", board.EcNumber);
        Assert.Equal(new DateOnly(2026, 12, 19), board.Date);
        Assert.Equal(AttendanceState.In, board.Status);
    }

    [Fact]
    public async Task Clockin_normalizes_utc_timestamp_to_school_time_before_day_and_lateness()
    {
        using var client = _factory.CreateClient();
        var utcPunch = new DateTimeOffset(2026, 12, 19, 5, 45, 0, TimeSpan.Zero);

        var response = await PostPunchAsync(
            client,
            Guid.CreateVersion7(),
            "00312",
            "clockin",
            utcPunch);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var stored = await db.Events.SingleAsync();
        Assert.Equal("attendance-00312-2026-12-19", stored.StreamId);
        var clockedIn = Assert.IsType<ClockedIn>(
            EventSerializer.Deserialize(stored.Type, stored.Payload));
        Assert.Equal(utcPunch.ToOffset(TimeSpan.FromHours(2)), clockedIn.OccurredAt);

        var board = await db.TodayBoard.SingleAsync();
        Assert.Equal(new DateOnly(2026, 12, 19), board.Date);
        Assert.True(board.IsLate);
    }

    [Fact]
    public async Task Punch_event_metadata_flags_large_clock_skew()
    {
        using var client = _factory.CreateClient();
        var occurredAt = DateTimeOffset.UtcNow.AddMinutes(-10);

        var response = await PostPunchAsync(
            client,
            Guid.CreateVersion7(),
            "00312",
            "clockin",
            occurredAt);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var stored = await db.Events.SingleAsync();
        using var metadata = JsonDocument.Parse(stored.Metadata);
        Assert.True(metadata.RootElement.GetProperty("clockSkewed").GetBoolean());
    }

    [Fact]
    public async Task Replaying_same_command_id_returns_200_same_punch_id_and_no_second_event()
    {
        using var client = _factory.CreateClient();
        var commandId = Guid.CreateVersion7();

        var first = await PostPunchAsync(client, commandId, "00312", "clockin", ClockInAt);
        var second = await PostPunchAsync(client, commandId, "00312", "clockin", ClockInAt);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);

        var firstBody = await first.Content.ReadFromJsonAsync<PunchResponseDto>();
        var secondBody = await second.Content.ReadFromJsonAsync<PunchResponseDto>();
        Assert.NotNull(firstBody);
        Assert.NotNull(secondBody);
        Assert.Equal(firstBody!.PunchId, secondBody!.PunchId);
        Assert.Equal(firstBody.Status, secondBody.Status);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(1, await db.Events.CountAsync());
        Assert.Equal(1, await db.TodayBoard.CountAsync());
    }

    [Fact]
    public async Task Replay_with_different_payload_returns_winner_and_does_not_store_loser_photo()
    {
        using var client = _factory.CreateClient();
        var commandId = Guid.CreateVersion7();
        var winnerPhoto = new byte[]
        {
            0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x04, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            0xFF, 0xD9,
        };
        var loserPhoto = new byte[] { 9, 9, 9 };

        var first = await PostPunchAsync(
            client, commandId, "00312", "clockin", ClockInAt,
            deviceId: "kiosk-01", photo: winnerPhoto);
        var second = await PostPunchAsync(
            client, commandId, "00312", "clockin", ClockInAt.AddMinutes(5),
            deviceId: "kiosk-02", photo: loserPhoto);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var firstBody = await ReadBodyAsync(first);
        var secondBody = await ReadBodyAsync(second);
        Assert.Equal(firstBody.PunchId, secondBody.PunchId);
        Assert.Equal(firstBody.Status, secondBody.Status);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var stored = await db.Events.SingleAsync();
        Assert.Equal(firstBody.PunchId, stored.Id);
        var clockedIn = Assert.IsType<ClockedIn>(
            EventSerializer.Deserialize(stored.Type, stored.Payload));
        Assert.Equal("kiosk-01", clockedIn.DeviceId);
        Assert.Equal(ClockInAt, clockedIn.OccurredAt);

        var files = Directory.GetFiles(_uploadsDir);
        var photo = Assert.Single(files);
        Assert.Equal(winnerPhoto, await File.ReadAllBytesAsync(photo));
    }

    [Fact]
    public async Task Clockin_twice_for_same_ec_returns_409_and_appends_no_second_event()
    {
        using var client = _factory.CreateClient();

        var first = await PostPunchAsync(
            client,
            Guid.CreateVersion7(),
            "00312",
            "clockin",
            ClockInAt);
        var second = await PostPunchAsync(
            client,
            Guid.CreateVersion7(),
            "00312",
            "clockin",
            ClockInAt.AddMinutes(1));

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal("already_clocked_in", await ReadErrorCodeAsync(second));

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(1, await db.Events.CountAsync());
    }

    [Fact]
    public async Task Unknown_ec_returns_404_and_appends_nothing()
    {
        using var client = _factory.CreateClient();

        var response = await PostPunchAsync(
            client,
            Guid.CreateVersion7(),
            "99999",
            "clockin",
            ClockInAt);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("unknown_ec", await ReadErrorCodeAsync(response));

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(0, await db.Events.CountAsync());
    }

    [Fact]
    public async Task Invalid_transition_returns_409()
    {
        using var client = _factory.CreateClient();

        var response = await PostPunchAsync(
            client,
            Guid.CreateVersion7(),
            "00312",
            "errandback",
            ClockInAt);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("not_on_errand", await ReadErrorCodeAsync(response));
    }

    [Fact]
    public async Task Unsupported_kind_returns_400()
    {
        using var client = _factory.CreateClient();

        var response = await PostPunchAsync(
            client,
            Guid.CreateVersion7(),
            "00312",
            "lunch",
            ClockInAt);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_kind", await ReadErrorCodeAsync(response));
    }

    [Fact]
    public async Task Full_day_flow_returns_expected_statuses_and_events()
    {
        using var client = _factory.CreateClient();

        var clockIn = await PostPunchAsync(
            client, Guid.CreateVersion7(), "00312", "clockin", ClockInAt);
        var errandOut = await PostPunchAsync(
            client, Guid.CreateVersion7(), "00312", "errandout", ClockInAt.AddHours(2),
            reason: "school");
        var errandBack = await PostPunchAsync(
            client, Guid.CreateVersion7(), "00312", "errandback", ClockInAt.AddHours(3));
        var clockOut = await PostPunchAsync(
            client, Guid.CreateVersion7(), "00312", "clockout", ClockInAt.AddHours(9));

        Assert.Equal(HttpStatusCode.OK, clockIn.StatusCode);
        Assert.Equal(HttpStatusCode.OK, errandOut.StatusCode);
        Assert.Equal(HttpStatusCode.OK, errandBack.StatusCode);
        Assert.Equal(HttpStatusCode.OK, clockOut.StatusCode);

        Assert.Equal("In", (await ReadBodyAsync(clockIn)).Status);
        Assert.Equal("Errand", (await ReadBodyAsync(errandOut)).Status);
        Assert.Equal("In", (await ReadBodyAsync(errandBack)).Status);
        Assert.Equal("Done", (await ReadBodyAsync(clockOut)).Status);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var types = await db.Events
            .OrderBy(e => e.Version)
            .Select(e => e.Type)
            .ToListAsync();
        Assert.Equal(
            ["ClockedIn", "ErrandStarted", "ErrandEnded", "ClockedOut"],
            types);
        var board = await db.TodayBoard.SingleAsync();
        Assert.Equal(AttendanceState.Done, board.Status);
    }

    [Fact]
    public async Task Clockin_with_photo_stores_file_and_records_photo_key()
    {
        using var client = _factory.CreateClient();
        var photoBytes = new byte[]
        {
            0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x04, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            0xFF, 0xD9,
        };

        var response = await PostPunchAsync(
            client,
            Guid.CreateVersion7(),
            "00312",
            "clockin",
            ClockInAt,
            photo: photoBytes);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var stored = await db.Events.SingleAsync();
        var clockedIn = Assert.IsType<ClockedIn>(
            EventSerializer.Deserialize(stored.Type, stored.Payload));
        Assert.NotNull(clockedIn.PhotoKey);
        Assert.EndsWith(".jpg", clockedIn.PhotoKey);

        var photoPath = Path.Combine(_uploadsDir, clockedIn.PhotoKey!);
        Assert.True(File.Exists(photoPath));
        Assert.Equal(photoBytes, await File.ReadAllBytesAsync(photoPath));
    }

    [Fact]
    public async Task Clockin_accepts_a_well_formed_png_photo()
    {
        using var client = _factory.CreateClient();
        var photoBytes = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGP4z8DwHwAFAAH/iZk9HQAAAABJRU5ErkJggg==");

        var response = await PostPunchAsync(
            client,
            Guid.CreateVersion7(),
            "00312",
            "clockin",
            ClockInAt,
            photo: photoBytes,
            photoContentType: "image/png");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var stored = await db.Events.SingleAsync();
        var clockedIn = Assert.IsType<ClockedIn>(
            EventSerializer.Deserialize(stored.Type, stored.Payload));
        Assert.EndsWith(".png", clockedIn.PhotoKey);
    }

    [Fact]
    public async Task Image_validation_fills_a_png_trailer_from_partial_stream_reads()
    {
        var photoBytes = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGP4z8DwHwAFAAH/iZk9HQAAAABJRU5ErkJggg==");

        Assert.True(await PunchCommandHandler.IsValidImageAsync(
            new ChunkingFormFile(photoBytes),
            CancellationToken.None));
    }

    [Fact]
    public async Task Clockin_accepts_a_well_formed_webp_photo()
    {
        using var client = _factory.CreateClient();
        var photoBytes = Convert.FromBase64String(
            "UklGRiIAAABXRUJQVlA4IBYAAAAwAQCdASoBAAEADsD+JaQAA3AAAAAA");

        var response = await PostPunchAsync(
            client,
            Guid.CreateVersion7(),
            "00312",
            "clockin",
            ClockInAt,
            photo: photoBytes,
            photoContentType: "image/webp");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var stored = await db.Events.SingleAsync();
        var clockedIn = Assert.IsType<ClockedIn>(
            EventSerializer.Deserialize(stored.Type, stored.Payload));
        Assert.EndsWith(".webp", clockedIn.PhotoKey);
    }

    [Fact]
    public async Task Clockin_accepts_mime_parameters_and_uses_normalized_photo_extension()
    {
        using var client = _factory.CreateClient();
        var photoBytes = new byte[]
        {
            0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x04, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            0xFF, 0xD9,
        };

        var response = await PostPunchAsync(
            client,
            Guid.CreateVersion7(),
            "00312",
            "clockin",
            ClockInAt,
            photo: photoBytes,
            photoContentType: "image/jpeg; charset=binary");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var stored = await db.Events.SingleAsync();
        var clockedIn = Assert.IsType<ClockedIn>(
            EventSerializer.Deserialize(stored.Type, stored.Payload));
        Assert.EndsWith(".jpg", clockedIn.PhotoKey);
    }

    [Fact]
    public async Task Clockin_rejects_non_image_photo_content_type()
    {
        using var client = _factory.CreateClient();
        var response = await PostPunchAsync(
            client,
            Guid.CreateVersion7(),
            "00312",
            "clockin",
            ClockInAt,
            photo: "not-an-image"u8.ToArray(),
            photoContentType: "text/plain");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_photo", await ReadErrorCodeAsync(response));
    }

    [Fact]
    public async Task Clockin_rejects_image_content_type_when_file_signature_is_not_an_image()
    {
        using var client = _factory.CreateClient();
        var response = await PostPunchAsync(
            client,
            Guid.CreateVersion7(),
            "00312",
            "clockin",
            ClockInAt,
            photo: "not-an-image"u8.ToArray());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_photo", await ReadErrorCodeAsync(response));
    }

    [Fact]
    public async Task Clockin_rejects_truncated_jpeg_signature()
    {
        using var client = _factory.CreateClient();
        var response = await PostPunchAsync(
            client,
            Guid.CreateVersion7(),
            "00312",
            "clockin",
            ClockInAt,
            photo: [0xFF, 0xD8, 0xFF]);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_photo", await ReadErrorCodeAsync(response));
    }

    [Fact]
    public async Task Non_clockin_punch_rejects_an_attached_photo()
    {
        using var client = _factory.CreateClient();
        await PostPunchAsync(client, Guid.CreateVersion7(), "00312", "clockin", ClockInAt);

        var response = await PostPunchAsync(
            client,
            Guid.CreateVersion7(),
            "00312",
            "clockout",
            ClockInAt.AddHours(9),
            photo: [0xFF, 0xD8, 0xFF]);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("photo_not_allowed", await ReadErrorCodeAsync(response));
    }

    [Fact]
    public async Task Clockin_rejects_photo_larger_than_size_cap()
    {
        using var client = _factory.CreateClient();
        var response = await PostPunchAsync(
            client,
            Guid.CreateVersion7(),
            "00312",
            "clockin",
            ClockInAt,
            photo: new byte[5 * 1024 * 1024 + 1]);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal("photo_too_large", await ReadErrorCodeAsync(response));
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

    private static async Task<HttpResponseMessage> PostPunchAsync(
        HttpClient client,
        Guid commandId,
        string ecNumber,
        string kind,
        DateTimeOffset occurredAt,
        string? reason = null,
        string? deviceId = "kiosk-01",
        byte[]? photo = null,
        string photoContentType = "image/jpeg")
    {
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(commandId.ToString()), "CommandId");
        form.Add(new StringContent(ecNumber), "EcNumber");
        form.Add(new StringContent(kind), "Kind");
        form.Add(new StringContent(occurredAt.ToString("O")), "OccurredAt");
        if (reason is not null)
        {
            form.Add(new StringContent(reason), "Reason");
        }

        if (deviceId is not null)
        {
            form.Add(new StringContent(deviceId), "DeviceId");
        }

        if (photo is not null)
        {
            var file = new ByteArrayContent(photo);
            file.Headers.ContentType = MediaTypeHeaderValue.Parse(photoContentType);
            form.Add(file, "Photo", "punch.jpg");
        }

        return await client.PostAsync("/api/punches", form);
    }

    private static async Task<PunchResponseDto> ReadBodyAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadFromJsonAsync<PunchResponseDto>();
        Assert.NotNull(body);
        return body!;
    }

    private static async Task<string?> ReadErrorCodeAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.TryGetProperty("code", out var code)
            ? code.GetString()
            : null;
    }

    private sealed record PunchResponseDto(Guid PunchId, string Status);

    private sealed class PunchApiFactory(string dbPath, string uploadsDir)
        : WebApplicationFactory<global::Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("ConnectionStrings:Default", $"Data Source={dbPath}");
            builder.UseSetting("Storage:UploadsDirectory", uploadsDir);
        }
    }
}
