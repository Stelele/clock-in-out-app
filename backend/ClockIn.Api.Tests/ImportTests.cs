using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ClosedXML.Excel;
using ClockIn.Api.Data;
using ClockIn.Api.Domain;
using ClockIn.Api.Events;
using ClockIn.Api.Projections;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using EventStoreService = ClockIn.Api.EventStore.EventStore;

namespace ClockIn.Api.Tests;

public class ImportTests : IDisposable
{
    private static readonly Guid SeededCommandId = Guid.CreateVersion7();

    private readonly string _tempDir;
    private readonly ImportApiFactory _factory;

    public ImportTests()
    {
        _tempDir = Path.Combine(
            Path.GetTempPath(),
            "clockin-import-tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _factory = new ImportApiFactory(Path.Combine(_tempDir, "test.db"));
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
    public async Task Csv_preview_flags_duplicate_and_missing_column_rows_without_persisting()
    {
        using var client = _factory.CreateClient();
        await TestAuth.AuthenticateAsync(client);
        await SeedStaffAsync("00312", "P. Moyo", "Teacher", SeededCommandId);

        const string csv = """
            EC number,Name,Position
            00418,T. Ncube,Teacher
            00312,P. Moyo,Teacher
            00551,R. Dube,
            00418,T. Ncube,Teacher
            """;

        var response = await UploadAsync(client, "staff.csv", csv, "text/csv");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var rows = await response.Content.ReadFromJsonAsync<List<ImportRowDto>>();
        Assert.NotNull(rows);
        Assert.Collection(
            rows!,
            row =>
            {
                Assert.Equal(2, row.Row);
                Assert.Equal("00418", row.EcNumber);
                Assert.Equal("T. Ncube", row.Name);
                Assert.Equal("Teacher", row.Position);
                Assert.Equal("ready", row.Status);
            },
            row =>
            {
                Assert.Equal(3, row.Row);
                Assert.Equal("00312", row.EcNumber);
                Assert.Equal("P. Moyo", row.Name);
                Assert.Equal("Teacher", row.Position);
                Assert.Equal("duplicate", row.Status);
            },
            row =>
            {
                Assert.Equal(4, row.Row);
                Assert.Equal("00551", row.EcNumber);
                Assert.Equal("R. Dube", row.Name);
                Assert.Null(row.Position);
                Assert.Equal("missing-columns", row.Status);
            },
            row =>
            {
                Assert.Equal(5, row.Row);
                Assert.Equal("00418", row.EcNumber);
                Assert.Equal("T. Ncube", row.Name);
                Assert.Equal("Teacher", row.Position);
                Assert.Equal("duplicate", row.Status);
            });

        // Preview must not persist anything, not even the row flagged ready.
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var staff = await db.StaffList.OrderBy(s => s.EcNumber).ToListAsync();
        var staffRow = Assert.Single(staff);
        Assert.Equal("00312", staffRow.EcNumber);
        var storedEvent = Assert.Single(await db.Events.ToListAsync());
        Assert.Equal(SeededCommandId, EventStoreService.ReadCommandId(storedEvent.Metadata));
    }

    [Fact]
    public async Task Csv_confirm_registers_only_ready_rows_and_never_imports_flagged_rows()
    {
        using var client = _factory.CreateClient();
        await TestAuth.AuthenticateAsync(client);
        await SeedStaffAsync("00312", "P. Moyo", "Teacher", SeededCommandId);

        const string csv = """
            EC number,Name,Position
            00418,T. Ncube,Teacher
            00312,P. Moyo,Teacher
            00551,R. Dube,
            00418,T. Ncube,Teacher
            """;

        var preview = await UploadAsync(client, "staff.csv", csv, "text/csv");
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        var previewRows = await preview.Content.ReadFromJsonAsync<List<ImportRowDto>>();
        Assert.NotNull(previewRows);

        var confirm = await client.PostAsJsonAsync(
            "/api/staff/import/confirm",
            new { rows = previewRows });
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);
        var confirmBody = await confirm.Content.ReadFromJsonAsync<ConfirmResponseDto>();
        Assert.NotNull(confirmBody);
        Assert.Equal(1, confirmBody!.Imported);
        Assert.NotNull(confirmBody.Rows);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var staff = await db.StaffList.OrderBy(s => s.EcNumber).ToListAsync();
        Assert.Collection(
            staff,
            row =>
            {
                Assert.Equal("00312", row.EcNumber);
                Assert.Equal("P. Moyo", row.Name);
            },
            row =>
            {
                Assert.Equal("00418", row.EcNumber);
                Assert.Equal("T. Ncube", row.Name);
                Assert.Equal("Teacher", row.Position);
                Assert.True(row.IsActive);
            });

        var events = await db.Events.OrderBy(e => e.StreamId).ToListAsync();
        var importedEvent = events.Single(e => e.StreamId == "staff-00418");
        Assert.Equal("StaffRegistered", importedEvent.Type);
        Assert.Equal(1, importedEvent.Version);
        var registered = Assert.IsType<StaffRegistered>(
            EventSerializer.Deserialize(importedEvent.Type, importedEvent.Payload));
        Assert.Equal(new StaffRegistered("00418", "T. Ncube", "Teacher"), registered);
        Assert.Equal(2, events.Count);
    }

    [Fact]
    public async Task Confirm_rolls_back_every_row_when_one_ready_row_fails()
    {
        using var client = _factory.CreateClient();
        await TestAuth.AuthenticateAsync(client);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Database.ExecuteSqlRawAsync(
                """
                CREATE TRIGGER fail_staff_00209 BEFORE INSERT ON staff_list
                WHEN NEW.ec_number = '00209'
                BEGIN
                    SELECT RAISE(ABORT, 'simulated insert failure');
                END;
                """);
        }

        var response = await ConfirmAsync(
            client,
            new[]
            {
                new ConfirmRowDto(1, "00312", "P. Moyo", "Teacher"),
                new ConfirmRowDto(2, "00209", "S. Chirwa", "Teacher"),
            });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("import_failed", await ReadErrorCodeAsync(response));

        using var verifyScope = _factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(0, await verifyDb.StaffList.CountAsync());
        Assert.Equal(0, await verifyDb.Events.CountAsync());
    }

    [Fact]
    public async Task Csv_accepts_lenient_headers_reordered_columns_quotes_and_bom()
    {
        using var client = _factory.CreateClient();
        await TestAuth.AuthenticateAsync(client);
        var csv = "\uFEFFName,EcNumber,Position\r\n"
            + "\"Moyo, P.\",00312,Teacher\r\n"
            + "\"Ncube \"\"T\"\"\",00418,HOD\r\n";

        var response = await UploadAsync(client, "staff.csv", csv, "text/csv");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var rows = await response.Content.ReadFromJsonAsync<List<ImportRowDto>>();
        Assert.NotNull(rows);
        Assert.Collection(
            rows!,
            row =>
            {
                Assert.Equal(2, row.Row);
                Assert.Equal("00312", row.EcNumber);
                Assert.Equal("Moyo, P.", row.Name);
                Assert.Equal("Teacher", row.Position);
                Assert.Equal("ready", row.Status);
            },
            row =>
            {
                Assert.Equal(3, row.Row);
                Assert.Equal("00418", row.EcNumber);
                Assert.Equal("Ncube \"T\"", row.Name);
                Assert.Equal("HOD", row.Position);
                Assert.Equal("ready", row.Status);
            });
    }

    [Fact]
    public async Task Csv_short_header_and_row_without_ec_are_flagged_missing_columns()
    {
        using var client = _factory.CreateClient();
        await TestAuth.AuthenticateAsync(client);
        const string csv = """
            EC,Position
            00312,Teacher
            ,Teacher
            """;

        var response = await UploadAsync(client, "staff.csv", csv, "text/csv");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var rows = await response.Content.ReadFromJsonAsync<List<ImportRowDto>>();
        Assert.NotNull(rows);
        Assert.Collection(
            rows!,
            row =>
            {
                Assert.Equal(2, row.Row);
                Assert.Equal("00312", row.EcNumber);
                Assert.Null(row.Name);
                Assert.Equal("Teacher", row.Position);
                Assert.Equal("missing-columns", row.Status);
            },
            row =>
            {
                Assert.Equal(3, row.Row);
                Assert.Null(row.EcNumber);
                Assert.Null(row.Name);
                Assert.Equal("Teacher", row.Position);
                Assert.Equal("missing-columns", row.Status);
            });
    }

    [Fact]
    public async Task Xlsx_preview_parses_first_worksheet_rows_and_flags_duplicates()
    {
        using var client = _factory.CreateClient();
        await TestAuth.AuthenticateAsync(client);
        await SeedStaffAsync("00312", "P. Moyo", "Teacher", SeededCommandId);

        var xlsx = BuildXlsx(worksheet =>
        {
            worksheet.Cell(1, 1).Value = "EC number";
            worksheet.Cell(1, 2).Value = "Name";
            worksheet.Cell(1, 3).Value = "Position";

            worksheet.Cell(2, 1).Value = "00418";
            worksheet.Cell(2, 2).Value = "T. Ncube";
            worksheet.Cell(2, 3).Value = "Teacher";

            worksheet.Cell(3, 1).Value = "00312";
            worksheet.Cell(3, 2).Value = "P. Moyo";
            worksheet.Cell(3, 3).Value = "Teacher";

            worksheet.Cell(4, 1).Value = "00551";
            worksheet.Cell(4, 2).Value = "R. Dube";

            worksheet.Cell(5, 1).Value = 418;
            worksheet.Cell(5, 1).Style.NumberFormat.Format = "00000";
            worksheet.Cell(5, 2).Value = "N. Numeric";
            worksheet.Cell(5, 3).Value = "Clerk";

            var other = worksheet.Workbook.Worksheets.Add("Ignored");
            other.Cell(1, 1).Value = "EC";
            other.Cell(1, 2).Value = "Name";
            other.Cell(1, 3).Value = "Position";
            other.Cell(2, 1).Value = "00999";
            other.Cell(2, 2).Value = "Ignored Row";
            other.Cell(2, 3).Value = "Teacher";
        });

        var response = await UploadAsync(
            client,
            "staff.xlsx",
            xlsx,
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var rows = await response.Content.ReadFromJsonAsync<List<ImportRowDto>>();
        Assert.NotNull(rows);
        Assert.Collection(
            rows!,
            row =>
            {
                Assert.Equal(2, row.Row);
                Assert.Equal("00418", row.EcNumber);
                Assert.Equal("T. Ncube", row.Name);
                Assert.Equal("Teacher", row.Position);
                Assert.Equal("ready", row.Status);
            },
            row =>
            {
                Assert.Equal(3, row.Row);
                Assert.Equal("00312", row.EcNumber);
                Assert.Equal("P. Moyo", row.Name);
                Assert.Equal("Teacher", row.Position);
                Assert.Equal("duplicate", row.Status);
            },
            row =>
            {
                Assert.Equal(4, row.Row);
                Assert.Equal("00551", row.EcNumber);
                Assert.Equal("R. Dube", row.Name);
                Assert.Null(row.Position);
                Assert.Equal("missing-columns", row.Status);
            },
            row =>
            {
                Assert.Equal(5, row.Row);
                Assert.Equal("00418", row.EcNumber);
                Assert.Equal("N. Numeric", row.Name);
                Assert.Equal("Clerk", row.Position);
                Assert.Equal("needs-review", row.Status);
                Assert.False(string.IsNullOrWhiteSpace(row.Warning));
            });

        var confirm = await ConfirmAsync(
            client,
            new[]
            {
                new ConfirmRowDto(2, "00418", "T. Ncube", "Teacher"),
                new ConfirmRowDto(3, "00312", "P. Moyo", "Teacher"),
            });
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);
        var confirmBody = await confirm.Content.ReadFromJsonAsync<ConfirmResponseDto>();
        Assert.NotNull(confirmBody);
        Assert.Equal(1, confirmBody!.Imported);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(
            ["00312", "00418"],
            await db.StaffList.OrderBy(s => s.EcNumber).Select(s => s.EcNumber).ToListAsync());
    }

    [Fact]
    public async Task Xlsx_plain_numeric_ec_cell_is_flagged_needs_review_and_never_registered()
    {
        using var client = _factory.CreateClient();
        await TestAuth.AuthenticateAsync(client);
        await SeedStaffAsync("00418", "T. Ncube", "Teacher", SeededCommandId);

        var xlsx = BuildXlsx(worksheet =>
        {
            worksheet.Cell(1, 1).Value = "EC number";
            worksheet.Cell(1, 2).Value = "Name";
            worksheet.Cell(1, 3).Value = "Position";

            // Plain General-format number: Excel stores 00418 as 418, losing the leading zero.
            worksheet.Cell(2, 1).Value = 418;
            worksheet.Cell(2, 2).Value = "T. Ncube";
            worksheet.Cell(2, 3).Value = "Teacher";
        });

        var response = await UploadAsync(
            client,
            "staff.xlsx",
            xlsx,
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var rows = await response.Content.ReadFromJsonAsync<List<ImportRowDto>>();
        Assert.NotNull(rows);
        var row = Assert.Single(rows!);
        Assert.Equal(2, row.Row);
        Assert.Equal("418", row.EcNumber);
        Assert.Equal("needs-review", row.Status);
        Assert.False(string.IsNullOrWhiteSpace(row.Warning));

        // Posting the preview rows verbatim to confirm must not register the flagged row.
        var confirm = await client.PostAsJsonAsync("/api/staff/import/confirm", new { rows });
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);
        var confirmBody = await confirm.Content.ReadFromJsonAsync<ConfirmResponseDto>();
        Assert.NotNull(confirmBody);
        Assert.Equal(0, confirmBody!.Imported);
        var confirmedRow = Assert.Single(confirmBody.Rows!);
        Assert.Equal("needs-review", confirmedRow.Status);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(
            ["00418"],
            await db.StaffList.OrderBy(s => s.EcNumber).Select(s => s.EcNumber).ToListAsync());
        Assert.Equal(1, await db.Events.CountAsync());
    }

    [Fact]
    public async Task Upload_rejects_oversized_file_and_unsupported_extension_before_reading_content()
    {
        using var client = _factory.CreateClient();
        await TestAuth.AuthenticateAsync(client);
        var oversized = new byte[6 * 1024 * 1024];

        var bigCsv = await UploadAsync(client, "staff.csv", oversized, "text/csv");
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, bigCsv.StatusCode);
        Assert.Equal("file_too_large", await ReadErrorCodeAsync(bigCsv));

        var bigUnsupported = await UploadAsync(client, "staff.txt", oversized, "text/plain");
        Assert.Equal(HttpStatusCode.BadRequest, bigUnsupported.StatusCode);
        Assert.Equal("unsupported_file_type", await ReadErrorCodeAsync(bigUnsupported));
    }

    [Fact]
    public async Task Upload_rejects_missing_file_unsupported_extension_and_corrupt_xlsx()
    {
        using var client = _factory.CreateClient();
        await TestAuth.AuthenticateAsync(client);

        using (var emptyForm = new MultipartFormDataContent())
        {
            var missing = await client.PostAsync("/api/staff/import", emptyForm);
            Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
            Assert.Equal("file_required", await ReadErrorCodeAsync(missing));
        }

        var unsupported = await UploadAsync(client, "staff.txt", "EC,Name,Position", "text/plain");
        Assert.Equal(HttpStatusCode.BadRequest, unsupported.StatusCode);
        Assert.Equal("unsupported_file_type", await ReadErrorCodeAsync(unsupported));

        var corrupt = await UploadAsync(client, "staff.xlsx", "not a workbook", "application/octet-stream");
        Assert.Equal(HttpStatusCode.BadRequest, corrupt.StatusCode);
        Assert.Equal("invalid_file", await ReadErrorCodeAsync(corrupt));
    }

    private async Task SeedStaffAsync(string ecNumber, string name, string position, Guid commandId)
    {
        using var scope = _factory.Services.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<EventStoreService>();
        var projectors = scope.ServiceProvider.GetRequiredService<Projectors>();

        var registered = new StaffRegistered(ecNumber, name, position);
        var serialized = EventSerializer.Serialize(registered);
        await store.AppendAsync(
            new StaffStreamId(ecNumber).Value,
            expectedVersion: 0,
            [serialized],
            commandId,
            DateTimeOffset.UtcNow,
            actor: "test",
            deviceId: null,
            clockSkewed: false,
            CancellationToken.None);
        projectors.Apply(registered);
    }

    private static async Task<HttpResponseMessage> UploadAsync(
        HttpClient client,
        string fileName,
        string content,
        string contentType)
    {
        return await UploadAsync(client, fileName, Encoding.UTF8.GetBytes(content), contentType);
    }

    private static async Task<HttpResponseMessage> UploadAsync(
        HttpClient client,
        string fileName,
        byte[] content,
        string contentType)
    {
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        form.Add(file, "file", fileName);
        return await client.PostAsync("/api/staff/import", form);
    }

    private static async Task<HttpResponseMessage> ConfirmAsync(
        HttpClient client,
        IEnumerable<ConfirmRowDto> rows)
    {
        return await client.PostAsJsonAsync("/api/staff/import/confirm", new { rows });
    }

    private static byte[] BuildXlsx(Action<IXLWorksheet> populate)
    {
        using var workbook = new XLWorkbook();
        var worksheet = workbook.Worksheets.Add("Staff");
        populate(worksheet);
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    private static async Task<string?> ReadErrorCodeAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.TryGetProperty("code", out var code)
            ? code.GetString()
            : null;
    }

    private sealed record ImportRowDto(
        int Row,
        string? EcNumber,
        string? Name,
        string? Position,
        string Status,
        string? Warning = null);

    private sealed record ConfirmRowDto(
        int Row,
        string? EcNumber,
        string? Name,
        string? Position,
        string? Status = "ready");

    private sealed record ConfirmResponseDto(int Imported, List<ImportRowDto>? Rows);

    private sealed class ImportApiFactory(string dbPath) : WebApplicationFactory<global::Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("ConnectionStrings:Default", $"Data Source={dbPath}");
        }
    }
}
