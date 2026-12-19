using System.Globalization;
using ClockIn.Api.Data;
using ClockIn.Api.Domain;
using ClockIn.Api.Events;
using Microsoft.EntityFrameworkCore;

namespace ClockIn.Api.Projections;

public sealed class Projectors(AppDbContext db)
{
    private const int StatsWindowWorkDays = 30;
    private const string StaffStreamPrefix = "staff-";
    private const string AttendanceStreamPrefix = "attendance-";
    private const string DateFormat = "yyyy-MM-dd";

    public void Apply(object e) => ApplyCore(streamId: null, e);

    public void Apply(string streamId, object e)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(streamId);
        ApplyCore(streamId, e);
    }

    private void ApplyCore(string? streamId, object e)
    {
        ArgumentNullException.ThrowIfNull(e);

        switch (e)
        {
            case StaffRegistered registered:
                ApplyStaffRegistered(registered);
                break;

            case StaffDeactivated:
                ApplyStaffDeactivated(ParseStaffEcNumber(streamId));
                break;

            case ClockedIn clockedIn:
            {
                var (ecNumber, date) = ParseAttendanceStream(streamId);
                ApplyClockedIn(ecNumber, date, clockedIn);
                break;
            }

            case ErrandStarted errandStarted:
            {
                var (ecNumber, date) = ParseAttendanceStream(streamId);
                ApplyErrandStarted(ecNumber, date, errandStarted);
                break;
            }

            case ErrandEnded errandEnded:
            {
                var (ecNumber, date) = ParseAttendanceStream(streamId);
                ApplyErrandEnded(ecNumber, date, errandEnded);
                break;
            }

            case ClockedOut clockedOut:
            {
                var (ecNumber, date) = ParseAttendanceStream(streamId);
                ApplyClockedOut(ecNumber, date, clockedOut);
                break;
            }

            case SchoolConfigured configured:
                ApplySchoolConfigured(configured);
                break;

            case NonWorkingDayMarked marked:
                ApplyNonWorkingDay(marked);
                break;

            case PunchCorrected:
                // Punch corrections are not projected yet; Task 7 recomputes the affected day/flags here.
                break;

            default:
                throw new ArgumentException(
                    $"Unsupported projector event type '{e.GetType().Name}'.",
                    nameof(e));
        }

        db.SaveChanges();
    }

    private void ApplyStaffRegistered(StaffRegistered registered)
    {
        if (db.StaffList.Find(registered.EcNumber) is not null)
        {
            throw new DuplicateEcNumberException(registered.EcNumber);
        }

        db.StaffList.Add(new StaffListRow
        {
            EcNumber = registered.EcNumber,
            Name = registered.Name,
            Position = registered.Position,
            IsActive = true,
        });
    }

    private void ApplyStaffDeactivated(string ecNumber)
    {
        var staff = db.StaffList.Find(ecNumber)
            ?? throw new InvalidOperationException(
                $"Cannot deactivate unknown staff with EC number '{ecNumber}'.");
        staff.IsActive = false;
    }

    private void ApplyClockedIn(string ecNumber, DateOnly date, ClockedIn clockedIn)
    {
        var config = LoadSchoolConfig();
        var isLate = TimeOnly.FromTimeSpan(clockedIn.OccurredAt.TimeOfDay) > config.LateThreshold;

        var board = db.TodayBoard.Find(ecNumber, date);
        if (board is null)
        {
            board = new TodayBoardRow
            {
                EcNumber = ecNumber,
                Date = date,
            };
            db.TodayBoard.Add(board);
        }

        board.Status = AttendanceState.In;
        board.IsLate = isLate;
        board.ClockedInAt = clockedIn.OccurredAt;
        board.ErrandStartedAt = null;
        board.ErrandEndedAt = null;
        board.ClockedOutAt = null;

        db.SaveChanges();
        RecomputeStaffStats(ecNumber);
    }

    private void ApplyErrandStarted(string ecNumber, DateOnly date, ErrandStarted errandStarted)
    {
        var board = FindTodayBoard(ecNumber, date, nameof(ErrandStarted));
        board.Status = AttendanceState.Errand;
        board.ErrandStartedAt = errandStarted.OccurredAt;
        board.ErrandEndedAt = null;
    }

    private void ApplyErrandEnded(string ecNumber, DateOnly date, ErrandEnded errandEnded)
    {
        var board = FindTodayBoard(ecNumber, date, nameof(ErrandEnded));
        board.Status = AttendanceState.In;
        board.ErrandEndedAt = errandEnded.OccurredAt;
    }

    private void ApplyClockedOut(string ecNumber, DateOnly date, ClockedOut clockedOut)
    {
        var board = FindTodayBoard(ecNumber, date, nameof(ClockedOut));
        board.Status = AttendanceState.Done;
        board.ClockedOutAt = clockedOut.OccurredAt;
    }

    private TodayBoardRow FindTodayBoard(string ecNumber, DateOnly date, string eventName)
    {
        return db.TodayBoard.Find(ecNumber, date)
            ?? throw new InvalidOperationException(
                $"Cannot apply {eventName} for staff '{ecNumber}' on {date:yyyy-MM-dd} without a today-board row.");
    }

    private void ApplySchoolConfigured(SchoolConfigured configured)
    {
        var row = db.SchoolConfig.Find(SchoolConfigRow.SingletonId);
        if (row is null)
        {
            row = new SchoolConfigRow { Id = SchoolConfigRow.SingletonId };
            db.SchoolConfig.Add(row);
        }

        row.ClockInWindowStart = configured.ClockInWindowStart;
        row.ClockInWindowEnd = configured.ClockInWindowEnd;
        row.LateThreshold = configured.LateThreshold;
        row.ClockOutTime = configured.ClockOutTime;
        row.WorkDays = configured.WorkDays;
    }

    private void ApplyNonWorkingDay(NonWorkingDayMarked marked)
    {
        var row = db.NonWorkingDays.Find(marked.Date);
        if (row is null)
        {
            row = new NonWorkingDayRow { Date = marked.Date };
            db.NonWorkingDays.Add(row);
        }

        row.Kind = marked.Kind;
    }

    private SchoolConfigRow LoadSchoolConfig()
    {
        return db.SchoolConfig.AsNoTracking().FirstOrDefault(c => c.Id == SchoolConfigRow.SingletonId)
            ?? new SchoolConfigRow
            {
                Id = SchoolConfigRow.SingletonId,
                ClockInWindowStart = SchoolAggregate.DefaultClockInWindowStart,
                ClockInWindowEnd = SchoolAggregate.DefaultClockInWindowEnd,
                LateThreshold = SchoolAggregate.DefaultLateThreshold,
                ClockOutTime = SchoolAggregate.DefaultClockOutTime,
                WorkDays = SchoolAggregate.DefaultWorkDays,
            };
    }

    // Stats window = the staff member's last 30 recorded attendance days (TodayBoard rows with a clock-in).
    private void RecomputeStaffStats(string ecNumber)
    {
        var rows = db.TodayBoard
            .Where(r => r.EcNumber == ecNumber && r.ClockedInAt != null)
            .OrderByDescending(r => r.Date)
            .Take(StatsWindowWorkDays)
            .ToList();

        long totalTicks = 0;
        var daysCounted = 0;
        var lateCount = 0;
        foreach (var row in rows)
        {
            if (row.ClockedInAt is not { } clockedInAt)
            {
                continue;
            }

            totalTicks += clockedInAt.TimeOfDay.Ticks;
            daysCounted++;
            if (row.IsLate)
            {
                lateCount++;
            }
        }

        if (daysCounted == 0)
        {
            return;
        }

        var stats = db.StaffStats.Find(ecNumber);
        if (stats is null)
        {
            stats = new StaffStatsRow { EcNumber = ecNumber };
            db.StaffStats.Add(stats);
        }

        var averageTicks = (long)Math.Round(totalTicks / (double)daysCounted);
        stats.AverageInTime = TimeOnly.FromTimeSpan(TimeSpan.FromTicks(averageTicks));
        stats.LateCount = lateCount;
        stats.DaysCounted = daysCounted;
    }

    private static string ParseStaffEcNumber(string? streamId)
    {
        if (streamId is null || !streamId.StartsWith(StaffStreamPrefix, StringComparison.Ordinal))
        {
            throw new ArgumentException(
                $"StaffDeactivated requires a stream id in the form '{StaffStreamPrefix}{{ecNumber}}'.",
                nameof(streamId));
        }

        var ecNumber = streamId[StaffStreamPrefix.Length..];
        if (string.IsNullOrWhiteSpace(ecNumber))
        {
            throw new ArgumentException(
                $"Staff stream id '{streamId}' is missing an EC number.",
                nameof(streamId));
        }

        return ecNumber;
    }

    private static (string EcNumber, DateOnly Date) ParseAttendanceStream(string? streamId)
    {
        if (streamId is null || !streamId.StartsWith(AttendanceStreamPrefix, StringComparison.Ordinal))
        {
            throw new ArgumentException(
                $"Attendance events require a stream id in the form '{AttendanceStreamPrefix}{{ecNumber}}-{{yyyy-MM-dd}}'.",
                nameof(streamId));
        }

        var remainder = streamId[AttendanceStreamPrefix.Length..];
        if (remainder.Length <= 11 || remainder[^11] != '-')
        {
            throw new ArgumentException(
                $"Attendance stream id '{streamId}' must end with '-yyyy-MM-dd'.",
                nameof(streamId));
        }

        var datePart = remainder[^10..];
        if (!DateOnly.TryParseExact(
                datePart,
                DateFormat,
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var date))
        {
            throw new ArgumentException(
                $"Attendance stream id '{streamId}' has an invalid date '{datePart}'.",
                nameof(streamId));
        }

        var ecNumber = remainder[..^11];
        if (string.IsNullOrWhiteSpace(ecNumber))
        {
            throw new ArgumentException(
                $"Attendance stream id '{streamId}' is missing an EC number.",
                nameof(streamId));
        }

        return (ecNumber, date);
    }
}
