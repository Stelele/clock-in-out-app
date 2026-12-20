using ClockIn.Api.Data;
using ClockIn.Api.Domain;
using ClockIn.Api.Events;
using ClockIn.Api.Projections;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ClockIn.Api.Tests;

public class ProjectorTests
{
    private static readonly DateTimeOffset ClockInAt =
        new(2026, 12, 19, 7, 10, 0, TimeSpan.FromHours(2));

    private static readonly DateTimeOffset ErrandOutAt =
        new(2026, 12, 19, 10, 30, 0, TimeSpan.FromHours(2));

    private static readonly DateTimeOffset ErrandBackAt =
        new(2026, 12, 19, 11, 5, 0, TimeSpan.FromHours(2));

    private static readonly DateTimeOffset ClockOutAt =
        new(2026, 12, 19, 16, 35, 0, TimeSpan.FromHours(2));

    private sealed class TestDb : IDisposable
    {
        private readonly SqliteConnection _connection;

        public TestDb()
        {
            _connection = new SqliteConnection("Data Source=:memory:");
            _connection.Open();
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite(_connection)
                .Options;
            Db = new AppDbContext(options);
            Db.Database.EnsureCreated();
        }

        public AppDbContext Db { get; }

        public void Dispose()
        {
            Db.Dispose();
            _connection.Dispose();
        }
    }

    // ---------- StaffAggregate ----------

    [Fact]
    public void Staff_register_returns_staff_registered_event()
    {
        var aggregate = StaffAggregate.FromEvents([]);

        var evt = aggregate.RegisterStaff("00312", "P. Moyo", "Teacher");

        Assert.Equal(new StaffRegistered("00312", "P. Moyo", "Teacher"), evt);
        Assert.True(aggregate.IsRegistered);
        Assert.True(aggregate.IsActive);
        Assert.Equal("00312", aggregate.EcNumber);
        Assert.Equal("P. Moyo", aggregate.Name);
        Assert.Equal("Teacher", aggregate.Position);
    }

    [Fact]
    public void Staff_registering_two_staff_with_same_ec_throws()
    {
        var aggregate = StaffAggregate.FromEvents([]);
        aggregate.RegisterStaff("00312", "P. Moyo", "Teacher");

        var ex = Assert.Throws<DuplicateEcNumberException>(() =>
            aggregate.RegisterStaff("00312", "Someone Else", "Teacher"));

        Assert.Equal("00312", ex.EcNumber);
        Assert.IsAssignableFrom<InvalidOperationException>(ex);
        Assert.Equal("P. Moyo", aggregate.Name);
    }

    [Fact]
    public void Staff_replay_rejects_second_registration_for_same_ec()
    {
        var ex = Assert.Throws<DuplicateEcNumberException>(() =>
            StaffAggregate.FromEvents(
            [
                new StaffRegistered("00312", "P. Moyo", "Teacher"),
                new StaffRegistered("00312", "Someone Else", "Teacher"),
            ]));

        Assert.Equal("00312", ex.EcNumber);
    }

    [Fact]
    public void Staff_deactivate_returns_deactivated_and_replay_marks_inactive()
    {
        var aggregate = StaffAggregate.FromEvents([]);
        var registered = aggregate.RegisterStaff("00312", "P. Moyo", "Teacher");

        var deactivated = aggregate.DeactivateStaff();

        Assert.Equal(new StaffDeactivated(), deactivated);
        Assert.True(aggregate.IsRegistered);
        Assert.False(aggregate.IsActive);

        var replayed = StaffAggregate.FromEvents([registered, deactivated]);
        Assert.True(replayed.IsRegistered);
        Assert.False(replayed.IsActive);
        Assert.Equal("00312", replayed.EcNumber);
    }

    [Fact]
    public void Staff_deactivate_before_register_throws()
    {
        var aggregate = StaffAggregate.FromEvents([]);

        Assert.Throws<InvalidOperationException>(() => aggregate.DeactivateStaff());
    }

    [Fact]
    public void Staff_deactivate_twice_throws()
    {
        var aggregate = StaffAggregate.FromEvents(
            [new StaffRegistered("00312", "P. Moyo", "Teacher")]);
        aggregate.DeactivateStaff();

        Assert.Throws<InvalidOperationException>(() => aggregate.DeactivateStaff());
    }

    // ---------- SchoolAggregate ----------

    [Fact]
    public void School_defaults_match_spec()
    {
        var aggregate = SchoolAggregate.FromEvents([]);

        Assert.Equal(new TimeOnly(7, 0), aggregate.ClockInWindowStart);
        Assert.Equal(new TimeOnly(8, 0), aggregate.ClockInWindowEnd);
        Assert.Equal(new TimeOnly(7, 30), aggregate.LateThreshold);
        Assert.Equal(new TimeOnly(16, 30), aggregate.ClockOutTime);
        Assert.Equal("Mon,Tue,Wed,Thu,Fri", aggregate.WorkDays);
        Assert.Equal("Africa/Harare", aggregate.TimeZoneId);
        Assert.Empty(aggregate.NonWorkingDays);
    }

    [Fact]
    public void School_configure_returns_event_updates_settings_and_replays()
    {
        var aggregate = SchoolAggregate.FromEvents([]);

        var evt = aggregate.ConfigureSchool(
            new TimeOnly(7, 15),
            new TimeOnly(8, 15),
            new TimeOnly(7, 45),
            new TimeOnly(16, 0),
            "Mon,Tue,Wed,Thu",
            "Asia/Kolkata");

        var expected = new SchoolConfigured(
            new TimeOnly(7, 15),
            new TimeOnly(8, 15),
            new TimeOnly(7, 45),
            new TimeOnly(16, 0),
            "Mon,Tue,Wed,Thu")
        {
            TimeZoneId = "Asia/Kolkata",
        };
        Assert.Equal(expected, evt);
        Assert.Equal(new TimeOnly(7, 15), aggregate.ClockInWindowStart);
        Assert.Equal(new TimeOnly(8, 15), aggregate.ClockInWindowEnd);
        Assert.Equal(new TimeOnly(7, 45), aggregate.LateThreshold);
        Assert.Equal(new TimeOnly(16, 0), aggregate.ClockOutTime);
        Assert.Equal("Mon,Tue,Wed,Thu", aggregate.WorkDays);
        Assert.Equal("Asia/Kolkata", aggregate.TimeZoneId);

        var replayed = SchoolAggregate.FromEvents([evt]);
        Assert.Equal(new TimeOnly(7, 45), replayed.LateThreshold);
        Assert.Equal("Mon,Tue,Wed,Thu", replayed.WorkDays);
        Assert.Equal("Asia/Kolkata", replayed.TimeZoneId);
    }

    [Fact]
    public void School_configure_rejects_inverted_window()
    {
        var aggregate = SchoolAggregate.FromEvents([]);

        Assert.Throws<ArgumentException>(() =>
            aggregate.ConfigureSchool(
                new TimeOnly(8, 0),
                new TimeOnly(7, 0),
                new TimeOnly(7, 30),
                new TimeOnly(16, 30),
                "Mon,Tue,Wed,Thu,Fri"));
    }

    [Fact]
    public void School_configure_rejects_unknown_time_zone_as_argument_error()
    {
        var aggregate = SchoolAggregate.FromEvents([]);

        Assert.Throws<ArgumentException>(() =>
            aggregate.ConfigureSchool(
                new TimeOnly(7, 0),
                new TimeOnly(8, 0),
                new TimeOnly(7, 30),
                new TimeOnly(16, 30),
                "Mon,Tue,Wed,Thu,Fri",
                "Not/A_Real_Zone"));
    }

    [Fact]
    public void School_mark_non_working_day_records_day_and_replays()
    {
        var aggregate = SchoolAggregate.FromEvents([]);
        var date = new DateOnly(2026, 12, 25);

        var evt = aggregate.MarkNonWorkingDay(date, "holiday");

        Assert.Equal(new NonWorkingDayMarked(date, "holiday"), evt);
        Assert.Equal("holiday", aggregate.NonWorkingDays[date]);

        var replayed = SchoolAggregate.FromEvents([evt]);
        Assert.Equal("holiday", replayed.NonWorkingDays[date]);
    }

    // ---------- Projectors: staff list ----------

    [Fact]
    public void Project_staff_registered_adds_staff_list_row()
    {
        using var test = new TestDb();
        var projectors = new Projectors(test.Db);

        projectors.Apply(new StaffRegistered("00312", "P. Moyo", "Teacher"));

        var row = Assert.Single(test.Db.StaffList.AsNoTracking().ToList());
        Assert.Equal("00312", row.EcNumber);
        Assert.Equal("P. Moyo", row.Name);
        Assert.Equal("Teacher", row.Position);
        Assert.True(row.IsActive);
    }

    [Fact]
    public void Project_duplicate_staff_registered_throws_duplicate_ec_exception()
    {
        using var test = new TestDb();
        var projectors = new Projectors(test.Db);
        projectors.Apply(new StaffRegistered("00312", "P. Moyo", "Teacher"));

        var ex = Assert.Throws<DuplicateEcNumberException>(() =>
            projectors.Apply(new StaffRegistered("00312", "Someone Else", "Teacher")));

        Assert.Equal("00312", ex.EcNumber);
        var row = Assert.Single(test.Db.StaffList.AsNoTracking().ToList());
        Assert.Equal("P. Moyo", row.Name);
    }

    [Fact]
    public void Staff_list_unique_index_rejects_duplicate_ec()
    {
        using var test = new TestDb();
        test.Db.StaffList.Add(new StaffListRow
        {
            EcNumber = "00312",
            Name = "P. Moyo",
            Position = "Teacher",
        });
        test.Db.SaveChanges();
        test.Db.ChangeTracker.Clear();
        test.Db.StaffList.Add(new StaffListRow
        {
            EcNumber = "00312",
            Name = "Someone Else",
            Position = "Teacher",
        });

        Assert.Throws<DbUpdateException>(() => test.Db.SaveChanges());
    }

    [Fact]
    public void Project_staff_deactivated_marks_staff_inactive()
    {
        using var test = new TestDb();
        var projectors = new Projectors(test.Db);
        projectors.Apply(new StaffRegistered("00312", "P. Moyo", "Teacher"));

        projectors.Apply("staff-00312", new StaffDeactivated());

        var row = Assert.Single(test.Db.StaffList.AsNoTracking().ToList());
        Assert.False(row.IsActive);
    }

    // ---------- Projectors: today board ----------

    [Fact]
    public void Project_clocked_in_and_clocked_out_updates_today_board_to_done_with_both_times()
    {
        using var test = new TestDb();
        var projectors = new Projectors(test.Db);
        const string streamId = "attendance-00312-2026-12-19";

        projectors.Apply(streamId, new ClockedIn(ClockInAt, "photos/a.jpg", "kiosk-01"));
        projectors.Apply(streamId, new ClockedOut(ClockOutAt));

        var row = Assert.Single(test.Db.TodayBoard.AsNoTracking().ToList());
        Assert.Equal("00312", row.EcNumber);
        Assert.Equal(new DateOnly(2026, 12, 19), row.Date);
        Assert.Equal(AttendanceState.Done, row.Status);
        Assert.Equal(ClockInAt, row.ClockedInAt);
        Assert.Equal(ClockOutAt, row.ClockedOutAt);
    }

    [Fact]
    public void Project_errand_events_update_today_board_and_clock_out_sets_done()
    {
        using var test = new TestDb();
        var projectors = new Projectors(test.Db);
        const string streamId = "attendance-00312-2026-12-19";

        projectors.Apply(streamId, new ClockedIn(ClockInAt, null, null));
        projectors.Apply(streamId, new ErrandStarted("hospital", ErrandOutAt));

        var onErrand = Assert.Single(test.Db.TodayBoard.AsNoTracking().ToList());
        Assert.Equal(AttendanceState.Errand, onErrand.Status);
        Assert.Equal(ErrandOutAt, onErrand.ErrandStartedAt);
        Assert.Null(onErrand.ErrandEndedAt);

        projectors.Apply(streamId, new ErrandEnded(ErrandBackAt));
        projectors.Apply(streamId, new ClockedOut(ClockOutAt));

        var done = Assert.Single(test.Db.TodayBoard.AsNoTracking().ToList());
        Assert.Equal(AttendanceState.Done, done.Status);
        Assert.Equal(ClockInAt, done.ClockedInAt);
        Assert.Equal(ErrandOutAt, done.ErrandStartedAt);
        Assert.Equal(ErrandBackAt, done.ErrandEndedAt);
        Assert.Equal(ClockOutAt, done.ClockedOutAt);
    }

    [Fact]
    public void Project_attendance_event_without_stream_id_throws()
    {
        using var test = new TestDb();
        var projectors = new Projectors(test.Db);

        Assert.Throws<ArgumentException>(() =>
            projectors.Apply(new ClockedIn(ClockInAt, null, null)));
    }

    // ---------- Projectors: staff stats + school config ----------

    [Fact]
    public void Project_late_clock_in_increments_staff_late_count()
    {
        using var test = new TestDb();
        var projectors = new Projectors(test.Db);
        var onTimeAt = new DateTimeOffset(2026, 12, 18, 7, 10, 0, TimeSpan.FromHours(2));
        var lateAt = new DateTimeOffset(2026, 12, 19, 7, 41, 0, TimeSpan.FromHours(2));

        projectors.Apply("attendance-00312-2026-12-18", new ClockedIn(onTimeAt, null, "kiosk-01"));

        var afterOnTime = Assert.Single(test.Db.StaffStats.AsNoTracking().ToList());
        Assert.Equal("00312", afterOnTime.EcNumber);
        Assert.Equal(0, afterOnTime.LateCount);
        Assert.Equal(1, afterOnTime.DaysCounted);
        Assert.Equal(new TimeOnly(7, 10), afterOnTime.AverageInTime);

        projectors.Apply("attendance-00312-2026-12-19", new ClockedIn(lateAt, null, "kiosk-01"));

        var afterLate = Assert.Single(test.Db.StaffStats.AsNoTracking().ToList());
        Assert.Equal(1, afterLate.LateCount);
        Assert.Equal(2, afterLate.DaysCounted);
        Assert.Equal(new TimeOnly(7, 25, 30), afterLate.AverageInTime);

        var lateDay = test.Db.TodayBoard.AsNoTracking()
            .Single(r => r.Date == new DateOnly(2026, 12, 19));
        Assert.True(lateDay.IsLate);
        var onTimeDay = test.Db.TodayBoard.AsNoTracking()
            .Single(r => r.Date == new DateOnly(2026, 12, 18));
        Assert.False(onTimeDay.IsLate);
    }

    [Fact]
    public void Project_clock_in_at_late_threshold_is_not_late()
    {
        using var test = new TestDb();
        var projectors = new Projectors(test.Db);
        var atThreshold = new DateTimeOffset(2026, 12, 19, 7, 30, 0, TimeSpan.FromHours(2));

        projectors.Apply("attendance-00312-2026-12-19", new ClockedIn(atThreshold, null, null));

        var board = Assert.Single(test.Db.TodayBoard.AsNoTracking().ToList());
        Assert.False(board.IsLate);
        Assert.Equal(0, Assert.Single(test.Db.StaffStats.AsNoTracking().ToList()).LateCount);
    }

    [Fact]
    public void Project_staff_stats_covers_last_30_recorded_workdays()
    {
        using var test = new TestDb();
        var projectors = new Projectors(test.Db);
        var date = new DateOnly(2026, 10, 5);
        var recorded = 0;
        var isFirstDay = true;

        while (recorded < 31)
        {
            if (date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
            {
                date = date.AddDays(1);
                continue;
            }

            var time = isFirstDay ? new TimeOnly(8, 30) : new TimeOnly(7, 0);
            var occurredAt = new DateTimeOffset(date.ToDateTime(time), TimeSpan.FromHours(2));
            projectors.Apply(
                $"attendance-00312-{date:yyyy-MM-dd}",
                new ClockedIn(occurredAt, null, null));

            isFirstDay = false;
            recorded++;
            date = date.AddDays(1);
        }

        var stats = Assert.Single(test.Db.StaffStats.AsNoTracking().ToList());
        Assert.Equal(30, stats.DaysCounted);
        Assert.Equal(0, stats.LateCount);
        Assert.Equal(new TimeOnly(7, 0), stats.AverageInTime);
    }

    [Fact]
    public void Project_school_configured_sets_late_threshold_used_by_clock_ins()
    {
        using var test = new TestDb();
        var projectors = new Projectors(test.Db);
        projectors.Apply(new SchoolConfigured(
            new TimeOnly(7, 0),
            new TimeOnly(8, 0),
            new TimeOnly(7, 15),
            new TimeOnly(16, 30),
            "Mon,Tue,Wed,Thu,Fri")
        {
            TimeZoneId = "Asia/Kolkata",
        });
        var afterThreshold = new DateTimeOffset(2026, 12, 19, 1, 50, 0, TimeSpan.Zero);

        projectors.Apply(
            "attendance-00312-2026-12-19",
            new ClockedIn(afterThreshold, null, null));

        var config = Assert.Single(test.Db.SchoolConfig.AsNoTracking().ToList());
        Assert.Equal(new TimeOnly(7, 15), config.LateThreshold);
        Assert.Equal("Asia/Kolkata", config.TimeZoneId);
        Assert.True(Assert.Single(test.Db.TodayBoard.AsNoTracking().ToList()).IsLate);
        Assert.Equal(
            afterThreshold.ToOffset(TimeSpan.FromHours(5.5)),
            Assert.Single(test.Db.TodayBoard.AsNoTracking().ToList()).ClockedInAt);
        Assert.Equal(1, Assert.Single(test.Db.StaffStats.AsNoTracking().ToList()).LateCount);
    }

    [Fact]
    public void Project_non_working_day_marked_records_day()
    {
        using var test = new TestDb();
        var projectors = new Projectors(test.Db);
        var date = new DateOnly(2026, 12, 25);

        projectors.Apply(new NonWorkingDayMarked(date, "holiday"));

        var row = Assert.Single(test.Db.NonWorkingDays.AsNoTracking().ToList());
        Assert.Equal(date, row.Date);
        Assert.Equal("holiday", row.Kind);
    }

    [Fact]
    public void Project_punch_corrected_for_missing_clock_in_creates_board_row_and_stats()
    {
        using var test = new TestDb();
        var projectors = new Projectors(test.Db);
        var corrected = new PunchCorrected(
            Guid.Empty,
            "clockin",
            ClockInAt,
            "Forgot to clock in",
            "admin");

        projectors.Apply("attendance-00312-2026-12-19", corrected);

        var board = Assert.Single(test.Db.TodayBoard.AsNoTracking().ToList());
        Assert.Equal(AttendanceState.In, board.Status);
        Assert.Equal(ClockInAt, board.ClockedInAt);
        Assert.False(board.IsLate);

        var stats = Assert.Single(test.Db.StaffStats.AsNoTracking().ToList());
        Assert.Equal(1, stats.DaysCounted);
        Assert.Equal(0, stats.LateCount);
        Assert.Equal(new TimeOnly(7, 10), stats.AverageInTime);
    }

    [Fact]
    public void Project_punch_corrected_recomputes_late_flag_and_stats()
    {
        using var test = new TestDb();
        var projectors = new Projectors(test.Db);
        const string streamId = "attendance-00312-2026-12-19";
        var lateAt = new DateTimeOffset(2026, 12, 19, 7, 45, 0, TimeSpan.FromHours(2));

        projectors.Apply(streamId, new ClockedIn(lateAt, null, "kiosk-01"));
        Assert.True(Assert.Single(test.Db.TodayBoard.AsNoTracking().ToList()).IsLate);

        projectors.Apply(
            streamId,
            new PunchCorrected(Guid.Empty, "clockin", ClockInAt, "Kiosk clock was fast", "admin"));

        var board = Assert.Single(test.Db.TodayBoard.AsNoTracking().ToList());
        Assert.Equal(AttendanceState.In, board.Status);
        Assert.Equal(ClockInAt, board.ClockedInAt);
        Assert.False(board.IsLate);

        var stats = Assert.Single(test.Db.StaffStats.AsNoTracking().ToList());
        Assert.Equal(1, stats.DaysCounted);
        Assert.Equal(0, stats.LateCount);
        Assert.Equal(new TimeOnly(7, 10), stats.AverageInTime);
    }

    [Fact]
    public void Project_punch_corrected_clock_out_marks_day_done()
    {
        using var test = new TestDb();
        var projectors = new Projectors(test.Db);
        const string streamId = "attendance-00312-2026-12-19";

        projectors.Apply(streamId, new ClockedIn(ClockInAt, null, "kiosk-01"));
        projectors.Apply(
            streamId,
            new PunchCorrected(Guid.Empty, "clockout", ClockOutAt, "Forgot to clock out", "admin"));

        var board = Assert.Single(test.Db.TodayBoard.AsNoTracking().ToList());
        Assert.Equal(AttendanceState.Done, board.Status);
        Assert.Equal(ClockOutAt, board.ClockedOutAt);
    }

    [Fact]
    public void Project_missing_errand_out_after_a_closed_errand_clears_previous_return_time()
    {
        using var test = new TestDb();
        var projectors = new Projectors(test.Db);
        const string streamId = "attendance-00312-2026-12-19";
        var firstErrandBackAt = ErrandBackAt;
        var missingErrandOutAt = firstErrandBackAt.AddMinutes(20);

        projectors.Apply(streamId, new ClockedIn(ClockInAt, null, null));
        projectors.Apply(streamId, new ErrandStarted("hospital", ErrandOutAt));
        projectors.Apply(streamId, new ErrandEnded(firstErrandBackAt));
        projectors.Apply(
            streamId,
            new PunchCorrected(
                Guid.Empty,
                "errandout",
                missingErrandOutAt,
                "Forgot to record errand out",
                "admin"));

        var board = Assert.Single(test.Db.TodayBoard.AsNoTracking().ToList());
        Assert.Equal(AttendanceState.Errand, board.Status);
        Assert.Equal(missingErrandOutAt, board.ErrandStartedAt);
        Assert.Null(board.ErrandEndedAt);
    }

    [Fact]
    public void Project_missing_errand_back_without_an_errand_does_not_add_a_return_time()
    {
        using var test = new TestDb();
        var projectors = new Projectors(test.Db);

        projectors.Apply(
            "attendance-00312-2026-12-19",
            new PunchCorrected(
                Guid.Empty,
                "errandback",
                ErrandBackAt,
                "Legacy correction without an errand start",
                "admin"));

        var board = Assert.Single(test.Db.TodayBoard.AsNoTracking().ToList());
        Assert.Equal(AttendanceState.Out, board.Status);
        Assert.Null(board.ErrandStartedAt);
        Assert.Null(board.ErrandEndedAt);
    }

    [Fact]
    public void Project_legacy_errand_back_before_errand_out_closes_errand_without_wedging_status()
    {
        using var test = new TestDb();
        var projectors = new Projectors(test.Db);
        const string streamId = "attendance-00312-2026-12-19";
        var correctedBackAt = ErrandOutAt.AddMinutes(-1);

        projectors.Apply(streamId, new ClockedIn(ClockInAt, null, null));
        projectors.Apply(streamId, new ErrandStarted("hospital", ErrandOutAt));
        projectors.Apply(
            streamId,
            new PunchCorrected(
                Guid.CreateVersion7(),
                "errandback",
                correctedBackAt,
                "Legacy correction",
                "admin"));

        var board = Assert.Single(test.Db.TodayBoard.AsNoTracking().ToList());
        Assert.Equal(AttendanceState.In, board.Status);
        Assert.Equal(ErrandOutAt, board.ErrandStartedAt);
        Assert.Equal(correctedBackAt, board.ErrandEndedAt);
    }

    [Fact]
    public void Project_punch_corrected_without_stream_id_throws()
    {
        using var test = new TestDb();
        var projectors = new Projectors(test.Db);
        var corrected = new PunchCorrected(
            Guid.CreateVersion7(),
            "clockin",
            ClockInAt,
            "Forgot to clock in",
            "admin");

        Assert.Throws<ArgumentException>(() => projectors.Apply(corrected));
        Assert.Empty(test.Db.TodayBoard.AsNoTracking().ToList());
    }

    [Fact]
    public void Project_clocked_in_saves_board_and_stats_in_a_single_save_changes_call()
    {
        using var test = new TestDb();
        var projectors = new Projectors(test.Db);
        var saveCount = 0;
        test.Db.SavedChanges += (_, _) => saveCount++;

        projectors.Apply("attendance-00312-2026-12-19", new ClockedIn(ClockInAt, null, null));

        Assert.Equal(1, saveCount);
        Assert.Single(test.Db.TodayBoard.AsNoTracking().ToList());
        Assert.Single(test.Db.StaffStats.AsNoTracking().ToList());
        Assert.False(test.Db.ChangeTracker.HasChanges());
    }

    // ---------- StreamId value objects ----------

    [Fact]
    public void StreamId_formats_and_parses_staff_and_attendance_streams()
    {
        var staff = new StaffStreamId("00312");
        var attendance = new AttendanceStreamId("00312", new DateOnly(2026, 12, 19));

        Assert.Equal("staff-00312", staff.Value);
        Assert.Equal("attendance-00312-2026-12-19", attendance.Value);

        var parsedStaff = Assert.IsType<StaffStreamId>(StreamId.Parse("staff-00312"));
        Assert.Equal("00312", parsedStaff.EcNumber);

        var parsedAttendance = Assert.IsType<AttendanceStreamId>(
            StreamId.Parse("attendance-00312-2026-12-19"));
        Assert.Equal("00312", parsedAttendance.EcNumber);
        Assert.Equal(new DateOnly(2026, 12, 19), parsedAttendance.Date);
    }

    [Fact]
    public void StreamId_rejects_malformed_values()
    {
        Assert.False(StaffStreamId.TryParse("staff-", out _));
        Assert.False(AttendanceStreamId.TryParse("attendance-00312-2026-13-40", out _));
        Assert.False(AttendanceStreamId.TryParse("attendance--2026-12-19", out _));
        Assert.Throws<FormatException>(() => StreamId.Parse("unknown-1"));
        Assert.Throws<FormatException>(() => AttendanceStreamId.Parse("attendance-00312"));
    }
}
