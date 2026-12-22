using ClockIn.Api.Data;
using ClockIn.Api.Domain;
using ClockIn.Api.Events;
using Microsoft.EntityFrameworkCore;

namespace ClockIn.Api.Projections;

// Ratified interface:
// - Apply(string streamId, object e) is for attendance events (staff/date identity lives in the stream id).
// - Apply(object e) is for self-contained staff/school events.
public sealed class Projectors(AppDbContext db)
{
    private const int StatsWindowRecordedDays = 30;
    private SchoolConfigRow? schoolConfigCache;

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
                ApplyStaffDeactivated(ParseStaffStreamId(streamId).EcNumber);
                break;

            case StaffUpdated updated:
                ApplyStaffUpdated(ParseStaffStreamId(streamId).EcNumber, updated);
                break;

            case StaffReactivated:
                ApplyStaffReactivated(ParseStaffStreamId(streamId).EcNumber);
                break;

            case ClockedIn clockedIn:
            {
                var attendance = ParseAttendanceStreamId(streamId);
                ApplyClockedIn(attendance.EcNumber, attendance.Date, clockedIn);
                break;
            }

            case ErrandStarted errandStarted:
            {
                var attendance = ParseAttendanceStreamId(streamId);
                ApplyErrandStarted(attendance.EcNumber, attendance.Date, errandStarted);
                break;
            }

            case ErrandEnded errandEnded:
            {
                var attendance = ParseAttendanceStreamId(streamId);
                ApplyErrandEnded(attendance.EcNumber, attendance.Date, errandEnded);
                break;
            }

            case ClockedOut clockedOut:
            {
                var attendance = ParseAttendanceStreamId(streamId);
                ApplyClockedOut(attendance.EcNumber, attendance.Date, clockedOut);
                break;
            }

            case SchoolConfigured configured:
                ApplySchoolConfigured(configured);
                break;

            case NonWorkingDayMarked marked:
                ApplyNonWorkingDay(marked);
                break;

            case PunchCorrected corrected:
            {
                var attendance = ParseAttendanceStreamId(streamId);
                ApplyPunchCorrected(attendance.EcNumber, attendance.Date, corrected);
                break;
            }

            default:
                throw new ArgumentException(
                    $"Unsupported projector event type '{e.GetType().Name}'.",
                    nameof(e));
        }

        // One save per Apply: every mutation from this projector call commits as a single unit.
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

    private void ApplyStaffUpdated(string ecNumber, StaffUpdated updated)
    {
        var staff = db.StaffList.Find(ecNumber)
            ?? throw new InvalidOperationException(
                $"Cannot update unknown staff with EC number '{ecNumber}'.");
        staff.Name = updated.Name;
        staff.Position = updated.Position;
    }

    private void ApplyStaffReactivated(string ecNumber)
    {
        var staff = db.StaffList.Find(ecNumber)
            ?? throw new InvalidOperationException(
                $"Cannot reactivate unknown staff with EC number '{ecNumber}'.");
        staff.IsActive = true;
    }

    private void ApplyClockedIn(string ecNumber, DateOnly date, ClockedIn clockedIn)
    {
        var config = LoadSchoolConfig();
        var occurredAt = SchoolTime.Normalize(clockedIn.OccurredAt, config.TimeZoneId);
        var isLate = TimeOnly.FromDateTime(occurredAt.DateTime) > config.LateThreshold;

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
        board.ClockedInAt = occurredAt;
        board.ErrandStartedAt = null;
        board.ErrandEndedAt = null;
        board.ClockedOutAt = null;

        RecomputeStaffStats(ecNumber);
    }

    private void ApplyErrandStarted(string ecNumber, DateOnly date, ErrandStarted errandStarted)
    {
        var occurredAt = SchoolTime.Normalize(errandStarted.OccurredAt, LoadSchoolConfig().TimeZoneId);
        var board = FindTodayBoard(ecNumber, date, nameof(ErrandStarted));
        board.Status = AttendanceState.Errand;
        board.ErrandStartedAt = occurredAt;
        board.ErrandEndedAt = null;
    }

    private void ApplyErrandEnded(string ecNumber, DateOnly date, ErrandEnded errandEnded)
    {
        var occurredAt = SchoolTime.Normalize(errandEnded.OccurredAt, LoadSchoolConfig().TimeZoneId);
        var board = FindTodayBoard(ecNumber, date, nameof(ErrandEnded));
        board.Status = AttendanceState.In;
        board.ErrandEndedAt = occurredAt;
    }

    private void ApplyClockedOut(string ecNumber, DateOnly date, ClockedOut clockedOut)
    {
        var occurredAt = SchoolTime.Normalize(clockedOut.OccurredAt, LoadSchoolConfig().TimeZoneId);
        var board = FindTodayBoard(ecNumber, date, nameof(ClockedOut));
        board.Status = AttendanceState.Done;
        board.ClockedOutAt = occurredAt;
    }

    private void ApplyPunchCorrected(string ecNumber, DateOnly date, PunchCorrected corrected)
    {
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

        var config = LoadSchoolConfig();
        var intendedTime = SchoolTime.Normalize(corrected.IntendedTime, config.TimeZoneId);
        switch (corrected.Kind.ToLowerInvariant())
        {
            case "clockin":
            {
                board.ClockedInAt = intendedTime;
                board.IsLate =
                    TimeOnly.FromDateTime(intendedTime.DateTime) > config.LateThreshold;
                break;
            }

            case "errandout":
                if (corrected.TargetEventId == Guid.Empty)
                {
                    board.ErrandEndedAt = null;
                }

                board.ErrandStartedAt = intendedTime;
                break;

            case "errandback":
                if (board.ErrandStartedAt is not null)
                {
                    board.ErrandEndedAt = intendedTime;
                }

                break;

            case "clockout":
                board.ClockedOutAt = intendedTime;
                break;

            default:
                throw new InvalidOperationException(
                    $"Unsupported correction kind '{corrected.Kind}'.");
        }

        board.IsCorrected = true;
        board.CorrectionReason = corrected.Reason;
        board.Status = DeriveStatus(board);
        RecomputeStaffStats(ecNumber);
    }

    private static AttendanceState DeriveStatus(TodayBoardRow board)
    {
        if (board.ClockedOutAt is not null)
        {
            return AttendanceState.Done;
        }

        if (board.ErrandStartedAt is not null && board.ErrandEndedAt is null)
        {
            return AttendanceState.Errand;
        }

        if (board.ClockedInAt is not null || board.ErrandStartedAt is not null)
        {
            return AttendanceState.In;
        }

        return AttendanceState.Out;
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
        row.TimeZoneId = configured.TimeZoneId;
        schoolConfigCache = row;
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
        if (schoolConfigCache is not null)
        {
            return schoolConfigCache;
        }

        schoolConfigCache = db.SchoolConfig
            .AsNoTracking()
            .FirstOrDefault(c => c.Id == SchoolConfigRow.SingletonId)
            ?? new SchoolConfigRow
            {
                Id = SchoolConfigRow.SingletonId,
                ClockInWindowStart = SchoolAggregate.DefaultClockInWindowStart,
                ClockInWindowEnd = SchoolAggregate.DefaultClockInWindowEnd,
                LateThreshold = SchoolAggregate.DefaultLateThreshold,
                ClockOutTime = SchoolAggregate.DefaultClockOutTime,
                WorkDays = SchoolAggregate.DefaultWorkDays,
                TimeZoneId = SchoolTime.DefaultTimeZoneId,
            };
        return schoolConfigCache;
    }

    // "Last 30 workdays" = the staff member's last 30 recorded attendance days (days present in
    // the ledger); simpler and matches intent.
    private void RecomputeStaffStats(string ecNumber)
    {
        // Merge pending change-tracker rows with persisted rows so a single SaveChanges at the
        // end of Apply persists both the board row and its recalculated stats atomically.
        var byDate = new Dictionary<DateOnly, TodayBoardRow>();

        foreach (var entry in db.ChangeTracker.Entries<TodayBoardRow>())
        {
            if (entry.State == EntityState.Deleted)
            {
                continue;
            }

            var row = entry.Entity;
            if (row.EcNumber == ecNumber && row.ClockedInAt is not null)
            {
                byDate[row.Date] = row;
            }
        }

        var persisted = db.TodayBoard
            .AsNoTracking()
            .Where(r => r.EcNumber == ecNumber && r.ClockedInAt != null)
            .ToList();
        foreach (var row in persisted)
        {
            byDate.TryAdd(row.Date, row);
        }

        var window = byDate.Values
            .OrderByDescending(r => r.Date)
            .Take(StatsWindowRecordedDays)
            .ToList();

        long totalTicks = 0;
        var daysCounted = 0;
        var lateCount = 0;
        foreach (var row in window)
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

    private static StaffStreamId ParseStaffStreamId(string? streamId)
    {
        if (streamId is null)
        {
            throw new ArgumentException(
                "StaffDeactivated requires a stream id; call Apply(streamId, e).",
                nameof(streamId));
        }

        try
        {
            return StaffStreamId.Parse(streamId);
        }
        catch (FormatException ex)
        {
            throw new ArgumentException(ex.Message, nameof(streamId), ex);
        }
    }

    private static AttendanceStreamId ParseAttendanceStreamId(string? streamId)
    {
        if (streamId is null)
        {
            throw new ArgumentException(
                "Attendance events require a stream id; call Apply(streamId, e).",
                nameof(streamId));
        }

        try
        {
            return AttendanceStreamId.Parse(streamId);
        }
        catch (FormatException ex)
        {
            throw new ArgumentException(ex.Message, nameof(streamId), ex);
        }
    }
}
