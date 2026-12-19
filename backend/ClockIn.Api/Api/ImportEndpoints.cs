using ClockIn.Api.Data;
using ClockIn.Api.Domain;
using ClockIn.Api.Events;
using ClockIn.Api.Projections;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using EventStoreService = ClockIn.Api.EventStore.EventStore;

namespace ClockIn.Api.Api;

public sealed class ConfirmImportRow
{
    public int? Row { get; set; }
    public string? EcNumber { get; set; }
    public string? Name { get; set; }
    public string? Position { get; set; }
    public string? Status { get; set; }
    public string? Warning { get; set; }
}

public sealed class ConfirmImportRequest
{
    public List<ConfirmImportRow>? Rows { get; set; }
}

public sealed class StaffImportUploadRequest
{
    public IFormFile? File { get; set; }
}

public sealed record ConfirmImportResponse(int Imported, IReadOnlyList<StaffImportRow> Rows);

public sealed record ImportError(string Code, string Message);

public sealed record ImportPreviewOutcome(
    IReadOnlyList<StaffImportRow>? Rows,
    ImportError? Error,
    int StatusCode)
{
    public static ImportPreviewOutcome Success(IReadOnlyList<StaffImportRow> rows) =>
        new(rows, null, 200);

    public static ImportPreviewOutcome Rejected(int statusCode, string code, string message) =>
        new(null, new ImportError(code, message), statusCode);
}

public sealed record ImportConfirmOutcome(
    ConfirmImportResponse? Response,
    ImportError? Error,
    int StatusCode)
{
    public static ImportConfirmOutcome Success(ConfirmImportResponse response) =>
        new(response, null, 200);

    public static ImportConfirmOutcome Rejected(int statusCode, string code, string message) =>
        new(null, new ImportError(code, message), statusCode);
}

public sealed class StaffImportHandler(
    AppDbContext db,
    EventStoreService eventStore,
    Projectors projectors)
{
    private const string ImportActor = "import";

    public const long MaxImportBytes = 5 * 1024 * 1024;

    public async Task<ImportPreviewOutcome> PreviewAsync(IFormFile? file, CancellationToken ct)
    {
        if (file is null || string.IsNullOrWhiteSpace(file.FileName))
        {
            return ImportPreviewOutcome.Rejected(
                400,
                "file_required",
                "A .csv or .xlsx file is required.");
        }

        if (!StaffImportParser.IsSupportedFileName(file.FileName))
        {
            var extension = Path.GetExtension(file.FileName);
            return ImportPreviewOutcome.Rejected(
                400,
                "unsupported_file_type",
                $"Unsupported file type '{extension}'. Upload a .csv or .xlsx file.");
        }

        if (file.Length > MaxImportBytes)
        {
            return ImportPreviewOutcome.Rejected(
                413,
                "file_too_large",
                $"The file is too large. Maximum size is {MaxImportBytes} bytes.");
        }

        await using var content = new MemoryStream();
        await file.CopyToAsync(content, ct);
        content.Position = 0;

        var existingEcNumbers = await LoadExistingEcNumbersAsync(ct);
        try
        {
            var rows = StaffImportParser.Parse(file.FileName, content, existingEcNumbers);
            return ImportPreviewOutcome.Success(rows);
        }
        catch (UnsupportedImportFileException ex)
        {
            return ImportPreviewOutcome.Rejected(400, "unsupported_file_type", ex.Message);
        }
        catch (InvalidImportFileException ex)
        {
            return ImportPreviewOutcome.Rejected(400, "invalid_file", ex.Message);
        }
    }

    public async Task<ImportConfirmOutcome> ConfirmAsync(
        ConfirmImportRequest? request,
        CancellationToken ct)
    {
        if (request?.Rows is null || request.Rows.Count == 0)
        {
            return ImportConfirmOutcome.Rejected(
                400,
                "no_rows",
                "At least one row is required.");
        }

        var existingEcNumbers = await LoadExistingEcNumbersAsync(ct);
        var inputs = request.Rows.Select((row, index) =>
        {
            var needsReview = string.Equals(
                    row.Status,
                    StaffImportParser.StatusNeedsReview,
                    StringComparison.OrdinalIgnoreCase)
                || !string.IsNullOrWhiteSpace(row.Warning);
            return new StaffImportInput(
                row.Row is > 0 ? row.Row.Value : index + 1,
                row.EcNumber,
                row.Name,
                row.Position,
                needsReview);
        });
        var classified = StaffImportParser.ClassifyRows(inputs, existingEcNumbers);
        var readyRows = classified
            .Where(row => row.Status == StaffImportParser.StatusReady)
            .ToList();

        if (readyRows.Count == 0)
        {
            return ImportConfirmOutcome.Success(new ConfirmImportResponse(0, classified));
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        try
        {
            foreach (var row in readyRows)
            {
                var aggregate = StaffAggregate.FromEvents([]);
                var registered = aggregate.RegisterStaff(
                    row.EcNumber!,
                    row.Name!,
                    row.Position!);
                var serialized = EventSerializer.Serialize(registered);
                var appendResult = await eventStore.AppendAsync(
                    new StaffStreamId(row.EcNumber!).Value,
                    expectedVersion: 0,
                    [serialized],
                    Guid.CreateVersion7(),
                    DateTimeOffset.UtcNow,
                    ImportActor,
                    deviceId: null,
                    clockSkewed: false,
                    ct: ct);
                if (appendResult.IsReplay)
                {
                    continue;
                }

                projectors.Apply(registered);
            }

            await transaction.CommitAsync(ct);
            return ImportConfirmOutcome.Success(new ConfirmImportResponse(readyRows.Count, classified));
        }
        catch (DuplicateEcNumberException ex)
        {
            await RollbackAsync(transaction);
            return ImportConfirmOutcome.Rejected(409, "duplicate_ec", ex.Message);
        }
        catch (ClockIn.Api.EventStore.ConcurrencyException ex)
        {
            await RollbackAsync(transaction);
            return ImportConfirmOutcome.Rejected(409, "import_conflict", ex.Message);
        }
        catch (DbUpdateException ex)
        {
            await RollbackAsync(transaction);
            return ImportConfirmOutcome.Rejected(409, "import_failed", ex.Message);
        }
    }

    private async Task<HashSet<string>> LoadExistingEcNumbersAsync(CancellationToken ct)
    {
        var ecNumbers = await db.StaffList
            .AsNoTracking()
            .Select(staff => staff.EcNumber)
            .ToListAsync(ct);
        return ecNumbers.ToHashSet(StringComparer.Ordinal);
    }

    private async Task RollbackAsync(IDbContextTransaction transaction)
    {
        await transaction.RollbackAsync(CancellationToken.None);
        db.ChangeTracker.Clear();
    }
}

public static class ImportEndpoints
{
    public static IEndpointRouteBuilder MapImportEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/staff/import", async (
                HttpRequest request,
                StaffImportHandler handler,
                CancellationToken ct) =>
            {
                if (!request.HasFormContentType)
                {
                    return Results.Json(
                        new ImportError("file_required", "A .csv or .xlsx file is required."),
                        statusCode: 400);
                }

                IFormCollection form;
                try
                {
                    form = await request.ReadFormAsync(ct);
                }
                catch (InvalidDataException)
                {
                    return Results.Json(
                        new ImportError("file_required", "A .csv or .xlsx file is required."),
                        statusCode: 400);
                }

                var file = form.Files.GetFile("file") ?? form.Files.FirstOrDefault();
                var outcome = await handler.PreviewAsync(file, ct);
                return outcome.Rows is not null
                    ? Results.Ok(outcome.Rows)
                    : Results.Json(outcome.Error, statusCode: outcome.StatusCode);
            })
            .Accepts<StaffImportUploadRequest>("multipart/form-data")
            .Produces<IReadOnlyList<StaffImportRow>>(StatusCodes.Status200OK)
            .Produces<ImportError>(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces<ImportError>(StatusCodes.Status413PayloadTooLarge)
            .DisableAntiforgery()
            .RequireAuthorization(AuthPolicies.Admin);

        app.MapPost("/api/staff/import/confirm", async (
                [FromBody] ConfirmImportRequest? request,
                StaffImportHandler handler,
                CancellationToken ct) =>
            {
                var outcome = await handler.ConfirmAsync(request, ct);
                return outcome.Response is not null
                    ? Results.Ok(outcome.Response)
                    : Results.Json(outcome.Error, statusCode: outcome.StatusCode);
            })
            .Produces<ConfirmImportResponse>(StatusCodes.Status200OK)
            .Produces<ImportError>(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces<ImportError>(StatusCodes.Status409Conflict)
            .RequireAuthorization(AuthPolicies.Admin);

        return app;
    }
}
