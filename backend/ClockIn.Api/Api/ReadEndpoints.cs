using System.Globalization;
using ClockIn.Api.Data;
using ClockIn.Api.Domain;
using ClockIn.Api.Projections;
using Microsoft.EntityFrameworkCore;

namespace ClockIn.Api.Api;

public sealed record DashboardTodayResponse(
    int Present,
    int Late,
    int Errand,
    int NotIn,
    IReadOnlyList<DashboardStaffRow> Staff);

public sealed record DashboardStaffRow(
    string Name,
    string EcNumber,
    string Position,
    DateTimeOffset? In,
    DateTimeOffset? ErrandOut,
    DateTimeOffset? ErrandBack,
    DateTimeOffset? Out,
    string Status);

public sealed record SheetRow(
    string Name,
    string EcNumber,
    string Position,
    DateTimeOffset? In,
    DateTimeOffset? ErrandOut,
    DateTimeOffset? ErrandBack,
    DateTimeOffset? Out,
    string Status,
    string? Remarks);

public sealed record StaffDto(
    string EcNumber,
    string Name,
    string Position,
    bool Active);

public sealed record StaffLookupResponse(
    string EcNumber,
    string Name,
    string Position,
    string Status);

public sealed record ReadError(string Code, string Message);

public sealed class ReadQueryHandler(AppDbContext db)
{
    private const string DateFormat = "yyyy-MM-dd";

    public async Task<DashboardTodayResponse> GetDashboardTodayAsync(CancellationToken ct)
    {
        var date = DateOnly.FromDateTime(DateTime.Now);
        var staff = await LoadActiveStaffAsync(ct);
        var boardByEc = await LoadBoardAsync(date, ct);

        var staffRows = new List<DashboardStaffRow>(staff.Count);
        var present = 0;
        var late = 0;
        var errand = 0;

        foreach (var member in staff)
        {
            boardByEc.TryGetValue(member.EcNumber, out var board);
            var clockedIn = board is not null && board.Status != AttendanceState.Out;

            if (clockedIn)
            {
                present++;
            }

            if (board?.IsLate == true)
            {
                late++;
            }

            if (board?.Status == AttendanceState.Errand)
            {
                errand++;
            }

            staffRows.Add(new DashboardStaffRow(
                member.Name,
                member.EcNumber,
                member.Position,
                board?.ClockedInAt,
                board?.ErrandStartedAt,
                board?.ErrandEndedAt,
                board?.ClockedOutAt,
                ToDisplayStatus(board)));
        }

        return new DashboardTodayResponse(
            present,
            late,
            errand,
            staff.Count - present,
            staffRows);
    }

    public async Task<IReadOnlyList<SheetRow>> GetSheetAsync(DateOnly date, CancellationToken ct)
    {
        var staff = await LoadActiveStaffAsync(ct);
        var boardByEc = await LoadBoardAsync(date, ct);

        return staff
            .Select(member =>
            {
                boardByEc.TryGetValue(member.EcNumber, out var board);
                return new SheetRow(
                    member.Name,
                    member.EcNumber,
                    member.Position,
                    board?.ClockedInAt,
                    board?.ErrandStartedAt,
                    board?.ErrandEndedAt,
                    board?.ClockedOutAt,
                    ToDisplayStatus(board),
                    Remarks: board?.IsCorrected == true ? "corrected" : null);
            })
            .ToList();
    }

    public async Task<IReadOnlyList<StaffDto>> GetStaffAsync(CancellationToken ct)
    {
        var rows = await db.StaffList
            .AsNoTracking()
            .OrderBy(s => s.EcNumber)
            .ToListAsync(ct);

        return rows
            .Select(s => new StaffDto(s.EcNumber, s.Name, s.Position, s.IsActive))
            .ToList();
    }

    public async Task<StaffLookupResponse?> LookupStaffAsync(
        string ecNumber,
        CancellationToken ct)
    {
        var normalized = ecNumber.Trim();
        var staff = await db.StaffList
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.EcNumber == normalized && s.IsActive, ct);

        if (staff is null)
        {
            return null;
        }

        var date = DateOnly.FromDateTime(DateTime.Now);
        var board = await db.TodayBoard
            .AsNoTracking()
            .FirstOrDefaultAsync(b => b.EcNumber == normalized && b.Date == date, ct);

        return new StaffLookupResponse(
            staff.EcNumber,
            staff.Name,
            staff.Position,
            ToKioskStatus(board));
    }

    public static bool TryParseDate(string? raw, out DateOnly date)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            date = DateOnly.FromDateTime(DateTime.Now);
            return true;
        }

        return DateOnly.TryParseExact(
            raw,
            DateFormat,
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out date);
    }

    private Task<List<StaffListRow>> LoadActiveStaffAsync(CancellationToken ct)
    {
        return db.StaffList
            .AsNoTracking()
            .Where(s => s.IsActive)
            .OrderBy(s => s.EcNumber)
            .ToListAsync(ct);
    }

    private async Task<Dictionary<string, TodayBoardRow>> LoadBoardAsync(
        DateOnly date,
        CancellationToken ct)
    {
        var rows = await db.TodayBoard
            .AsNoTracking()
            .Where(r => r.Date == date)
            .ToListAsync(ct);
        return rows.ToDictionary(r => r.EcNumber);
    }

    private static string ToKioskStatus(TodayBoardRow? board)
    {
        if (board is null)
        {
            return "out";
        }

        return board.Status switch
        {
            AttendanceState.Out => "out",
            AttendanceState.In => "in",
            AttendanceState.Errand => "errand",
            AttendanceState.Done => "done",
            _ => throw new InvalidOperationException(
                $"Unsupported attendance state '{board.Status}'."),
        };
    }

    private static string ToDisplayStatus(TodayBoardRow? board)
    {
        if (board is null)
        {
            return "Not in";
        }

        return board.Status switch
        {
            AttendanceState.Out => "Not in",
            AttendanceState.In => board.IsLate ? "Late" : "Present",
            AttendanceState.Errand => "On errand",
            AttendanceState.Done => "Clocked out",
            _ => throw new InvalidOperationException(
                $"Unsupported attendance state '{board.Status}'."),
        };
    }
}

public static class ReadEndpoints
{
    public static IEndpointRouteBuilder MapReadEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/dashboard/today", async (
                ReadQueryHandler handler,
                CancellationToken ct) =>
                Results.Ok(await handler.GetDashboardTodayAsync(ct)))
            .Produces<DashboardTodayResponse>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .RequireAuthorization(AuthPolicies.Admin);

        app.MapGet("/api/sheet", async (
                string? date,
                ReadQueryHandler handler,
                CancellationToken ct) =>
            {
                if (!ReadQueryHandler.TryParseDate(date, out var parsedDate))
                {
                    return Results.Json(
                        new ReadError("invalid_date", "Date must be in yyyy-MM-dd format."),
                        statusCode: 400);
                }

                return Results.Ok(await handler.GetSheetAsync(parsedDate, ct));
            })
            .Produces<IReadOnlyList<SheetRow>>(StatusCodes.Status200OK)
            .Produces<ReadError>(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .RequireAuthorization(AuthPolicies.Admin);

        app.MapGet("/api/staff", async (
                ReadQueryHandler handler,
                CancellationToken ct) =>
                Results.Ok(await handler.GetStaffAsync(ct)))
            .Produces<IReadOnlyList<StaffDto>>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .RequireAuthorization(AuthPolicies.Admin);

        app.MapGet("/api/staff/lookup", async (
                string? ec,
                ReadQueryHandler handler,
                CancellationToken ct) =>
            {
                if (string.IsNullOrWhiteSpace(ec))
                {
                    return Results.Json(
                        new ReadError("invalid_ec_number", "EcNumber is required."),
                        statusCode: 400);
                }

                var staff = await handler.LookupStaffAsync(ec, ct);
                return staff is not null
                    ? Results.Ok(staff)
                    : Results.Json(
                        new ReadError("unknown_ec", $"Unknown EC number '{ec.Trim()}'."),
                        statusCode: 404);
            })
            .Produces<StaffLookupResponse>(StatusCodes.Status200OK)
            .Produces<ReadError>(StatusCodes.Status400BadRequest)
            .Produces<ReadError>(StatusCodes.Status404NotFound)
            .AllowAnonymous();

        return app;
    }
}
