using ClockIn.Api.Domain;
using ClockIn.Api.Events;
using Xunit;

namespace ClockIn.Api.Tests;

public class AttendanceAggregateTests
{
    private static readonly DateTimeOffset ClockInAt =
        new(2026, 12, 19, 7, 10, 0, TimeSpan.FromHours(2));

    private static readonly DateTimeOffset ErrandOutAt =
        new(2026, 12, 19, 10, 0, 0, TimeSpan.FromHours(2));

    private static readonly DateTimeOffset ErrandBackAt =
        new(2026, 12, 19, 10, 25, 0, TimeSpan.FromHours(2));

    private static readonly DateTimeOffset ClockOutAt =
        new(2026, 12, 19, 16, 35, 0, TimeSpan.FromHours(2));

    [Fact]
    public void FromEvents_with_no_events_starts_out()
    {
        var aggregate = AttendanceAggregate.FromEvents([]);

        Assert.Equal(AttendanceState.Out, aggregate.State);
        Assert.Null(aggregate.ClockedInAt);
        Assert.Null(aggregate.ClockedOutAt);
        Assert.Empty(aggregate.Errands);
    }

    [Fact]
    public void Given_clocked_in_decide_clock_in_returns_error()
    {
        var aggregate = AttendanceAggregate.FromEvents(
            [new ClockedIn(ClockInAt, "photos/a.jpg", "kiosk-01")]);

        var result = aggregate.Decide(new ClockInCommand(ClockInAt.AddMinutes(1)));

        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);
        Assert.Empty(result.Events);
    }

    [Fact]
    public void Decide_clock_in_from_out_returns_clocked_in_event()
    {
        var aggregate = AttendanceAggregate.FromEvents([]);

        var result = aggregate.Decide(new ClockInCommand(ClockInAt, "photos/a.jpg", "kiosk-01"));

        Assert.True(result.IsSuccess);
        var evt = Assert.IsType<ClockedIn>(Assert.Single(result.Events));
        Assert.Equal(new ClockedIn(ClockInAt, "photos/a.jpg", "kiosk-01"), evt);
    }

    [Fact]
    public void Decide_start_errand_from_out_is_rejected()
    {
        var aggregate = AttendanceAggregate.FromEvents([]);

        var result = aggregate.Decide(new StartErrandCommand("hospital", ErrandOutAt));

        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);
        Assert.Empty(result.Events);
    }

    [Fact]
    public void Decide_start_errand_from_in_returns_errand_started_event()
    {
        var aggregate = AttendanceAggregate.FromEvents([new ClockedIn(ClockInAt, null, null)]);

        var result = aggregate.Decide(new StartErrandCommand("hospital", ErrandOutAt));

        Assert.True(result.IsSuccess);
        var evt = Assert.IsType<ErrandStarted>(Assert.Single(result.Events));
        Assert.Equal(new ErrandStarted("hospital", ErrandOutAt), evt);
    }

    [Fact]
    public void Decide_start_errand_while_already_on_errand_is_rejected()
    {
        var aggregate = AttendanceAggregate.FromEvents(
        [
            new ClockedIn(ClockInAt, null, null),
            new ErrandStarted("hospital", ErrandOutAt),
        ]);

        var result = aggregate.Decide(new StartErrandCommand("school", ErrandOutAt.AddMinutes(1)));

        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);
        Assert.Empty(result.Events);
    }

    [Fact]
    public void Decide_end_errand_before_errand_started_is_rejected()
    {
        var outAggregate = AttendanceAggregate.FromEvents([]);
        var inAggregate = AttendanceAggregate.FromEvents([new ClockedIn(ClockInAt, null, null)]);

        var fromOut = outAggregate.Decide(new EndErrandCommand(ErrandBackAt));
        var fromIn = inAggregate.Decide(new EndErrandCommand(ErrandBackAt));

        Assert.False(fromOut.IsSuccess);
        Assert.NotNull(fromOut.Error);
        Assert.Empty(fromOut.Events);
        Assert.False(fromIn.IsSuccess);
        Assert.NotNull(fromIn.Error);
        Assert.Empty(fromIn.Events);
    }

    [Fact]
    public void Decide_end_errand_from_errand_returns_errand_ended_event()
    {
        var aggregate = AttendanceAggregate.FromEvents(
        [
            new ClockedIn(ClockInAt, null, null),
            new ErrandStarted("hospital", ErrandOutAt),
        ]);

        var result = aggregate.Decide(new EndErrandCommand(ErrandBackAt));

        Assert.True(result.IsSuccess);
        var evt = Assert.IsType<ErrandEnded>(Assert.Single(result.Events));
        Assert.Equal(new ErrandEnded(ErrandBackAt), evt);
    }

    [Fact]
    public void Decide_clock_out_when_out_is_rejected()
    {
        var aggregate = AttendanceAggregate.FromEvents([]);

        var result = aggregate.Decide(new ClockOutCommand(ClockOutAt));

        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);
        Assert.Empty(result.Events);
    }

    [Fact]
    public void Decide_clock_out_from_in_returns_clocked_out_event()
    {
        var aggregate = AttendanceAggregate.FromEvents([new ClockedIn(ClockInAt, null, null)]);

        var result = aggregate.Decide(new ClockOutCommand(ClockOutAt));

        Assert.True(result.IsSuccess);
        var evt = Assert.IsType<ClockedOut>(Assert.Single(result.Events));
        Assert.Equal(new ClockedOut(ClockOutAt), evt);
    }

    [Fact]
    public void Decide_clock_out_from_errand_returns_clocked_out_event()
    {
        var aggregate = AttendanceAggregate.FromEvents(
        [
            new ClockedIn(ClockInAt, null, null),
            new ErrandStarted("hospital", ErrandOutAt),
        ]);

        var result = aggregate.Decide(new ClockOutCommand(ClockOutAt));

        Assert.True(result.IsSuccess);
        var evt = Assert.IsType<ClockedOut>(Assert.Single(result.Events));
        Assert.Equal(new ClockedOut(ClockOutAt), evt);
    }

    [Fact]
    public void Decide_correct_punch_returns_punch_corrected_event()
    {
        var targetEventId = Guid.CreateVersion7();
        var aggregate = AttendanceAggregate.FromEvents(
        [
            new ClockedIn(ClockInAt, null, null),
            new ClockedOut(ClockOutAt),
        ]);
        var command = new CorrectPunchCommand(
            targetEventId,
            "clockout",
            ClockOutAt.AddMinutes(-10),
            "Forgot to clock out on time",
            "head@school");

        var result = aggregate.Decide(command);

        Assert.True(result.IsSuccess);
        var evt = Assert.IsType<PunchCorrected>(Assert.Single(result.Events));
        Assert.Equal(
            new PunchCorrected(
                targetEventId,
                "clockout",
                ClockOutAt.AddMinutes(-10),
                "Forgot to clock out on time",
                "head@school"),
            evt);
    }

    [Fact]
    public void Full_day_in_errand_back_out_replays_to_done_with_correct_times()
    {
        var aggregate = AttendanceAggregate.FromEvents([]);
        var events = new List<object>();

        void Apply(object command)
        {
            var decision = aggregate.Decide(command);
            Assert.True(decision.IsSuccess);
            events.AddRange(decision.Events);
            aggregate = AttendanceAggregate.FromEvents(events);
        }

        Apply(new ClockInCommand(ClockInAt, "photos/a.jpg", "kiosk-01"));
        Assert.Equal(AttendanceState.In, aggregate.State);

        Apply(new StartErrandCommand("hospital", ErrandOutAt));
        Assert.Equal(AttendanceState.Errand, aggregate.State);

        Apply(new EndErrandCommand(ErrandBackAt));
        Assert.Equal(AttendanceState.In, aggregate.State);

        Apply(new ClockOutCommand(ClockOutAt));

        Assert.Equal(AttendanceState.Done, aggregate.State);
        Assert.Equal(ClockInAt, aggregate.ClockedInAt);
        Assert.Equal(ClockOutAt, aggregate.ClockedOutAt);
        var errand = Assert.Single(aggregate.Errands);
        Assert.Equal("hospital", errand.Reason);
        Assert.Equal(ErrandOutAt, errand.StartedAt);
        Assert.Equal(ErrandBackAt, errand.EndedAt);

        Assert.Collection(
            events,
            e => Assert.Equal(
                new ClockedIn(ClockInAt, "photos/a.jpg", "kiosk-01"),
                Assert.IsType<ClockedIn>(e)),
            e => Assert.Equal(
                new ErrandStarted("hospital", ErrandOutAt),
                Assert.IsType<ErrandStarted>(e)),
            e => Assert.Equal(
                new ErrandEnded(ErrandBackAt),
                Assert.IsType<ErrandEnded>(e)),
            e => Assert.Equal(
                new ClockedOut(ClockOutAt),
                Assert.IsType<ClockedOut>(e)));
    }

    [Fact]
    public void Replay_applies_missing_clock_in_correction_to_effective_state()
    {
        var intendedClockIn = ClockInAt.AddMinutes(5);
        var aggregate = AttendanceAggregate.FromEvents(
        [
            new PunchCorrected(
                Guid.Empty,
                "clockin",
                intendedClockIn,
                "Corrected",
                "head@school"),
        ]);

        Assert.Equal(AttendanceState.In, aggregate.State);
        Assert.Equal(intendedClockIn, aggregate.ClockedInAt);
        Assert.Null(aggregate.ClockedOutAt);

        var nextClockIn = aggregate.Decide(new ClockInCommand(ClockOutAt));
        Assert.False(nextClockIn.IsSuccess);
        Assert.Equal("already_clocked_in", nextClockIn.Error?.Code);
    }

    [Fact]
    public void Replay_applies_clock_out_correction_to_effective_timestamp()
    {
        var correctedClockOut = ClockOutAt.AddMinutes(-10);
        var aggregate = AttendanceAggregate.FromEvents(
        [
            new ClockedIn(ClockInAt, null, null),
            new ClockedOut(ClockOutAt),
            new PunchCorrected(
                Guid.CreateVersion7(),
                "clockout",
                correctedClockOut,
                "Corrected",
                "head@school"),
        ]);

        Assert.Equal(AttendanceState.Done, aggregate.State);
        Assert.Equal(correctedClockOut, aggregate.ClockedOutAt);
    }

    [Fact]
    public void Decide_rejects_clock_in_correction_after_clock_out()
    {
        var aggregate = AttendanceAggregate.FromEvents(
        [
            new ClockedIn(ClockInAt, null, null),
            new ClockedOut(ClockOutAt),
        ]);

        var result = aggregate.Decide(new CorrectPunchCommand(
            Guid.CreateVersion7(),
            "clockin",
            ClockOutAt.AddMinutes(1),
            "Corrected time",
            "head@school"));

        Assert.False(result.IsSuccess);
        Assert.Equal("invalid_correction_time", result.Error?.Code);
    }

    [Fact]
    public void Replay_legacy_errand_back_correction_before_errand_out_does_not_wedge_attendance()
    {
        var correctedBackAt = ErrandOutAt.AddMinutes(-1);
        var aggregate = AttendanceAggregate.FromEvents(
        [
            new ClockedIn(ClockInAt, null, null),
            new ErrandStarted("hospital", ErrandOutAt),
            new PunchCorrected(
                Guid.CreateVersion7(),
                "errandback",
                correctedBackAt,
                "Legacy correction",
                "head@school"),
        ]);

        Assert.Equal(AttendanceState.In, aggregate.State);
        Assert.Equal(correctedBackAt, Assert.Single(aggregate.Errands).EndedAt);
        Assert.True(aggregate.Decide(
            new StartErrandCommand("school", ClockOutAt.AddHours(-1))).IsSuccess);
    }

    [Fact]
    public void Decide_rejects_errand_back_correction_without_an_open_errand()
    {
        var aggregate = AttendanceAggregate.FromEvents([new ClockedIn(ClockInAt, null, null)]);

        var result = aggregate.Decide(new CorrectPunchCommand(
            Guid.Empty,
            "errandback",
            ErrandBackAt,
            "Missing errand",
            "head@school"));

        Assert.False(result.IsSuccess);
        Assert.Equal("invalid_correction_time", result.Error?.Code);
    }

    [Fact]
    public void Decide_rejects_targeted_errand_back_correction_when_no_errand_exists()
    {
        var aggregate = AttendanceAggregate.FromEvents([new ClockedIn(ClockInAt, null, null)]);

        var result = aggregate.Decide(new CorrectPunchCommand(
            Guid.CreateVersion7(),
            "errandback",
            ErrandBackAt,
            "No errand exists",
            "head@school"));

        Assert.False(result.IsSuccess);
        Assert.Equal("invalid_correction_time", result.Error?.Code);
    }

    [Fact]
    public void Decide_rejects_targeted_errand_out_correction_when_no_errand_exists()
    {
        var aggregate = AttendanceAggregate.FromEvents([new ClockedIn(ClockInAt, null, null)]);

        var result = aggregate.Decide(new CorrectPunchCommand(
            Guid.CreateVersion7(),
            "errandout",
            ErrandOutAt,
            "Corrected errand start",
            "head@school"));

        Assert.False(result.IsSuccess);
        Assert.Equal("invalid_correction_time", result.Error?.Code);
    }

    [Fact]
    public void Decide_rejects_clock_in_correction_inside_an_earlier_errand()
    {
        var aggregate = AttendanceAggregate.FromEvents(
        [
            new ClockedIn(ClockInAt, null, null),
            new ErrandStarted("hospital", ErrandOutAt),
            new ErrandEnded(ErrandBackAt),
            new ErrandStarted("school", ClockOutAt.AddHours(-2)),
            new ErrandEnded(ClockOutAt.AddHours(-1)),
        ]);

        var result = aggregate.Decide(new CorrectPunchCommand(
            Guid.CreateVersion7(),
            "clockin",
            ErrandOutAt.AddMinutes(15),
            "Incorrect clock-in",
            "head@school"));

        Assert.False(result.IsSuccess);
        Assert.Equal("invalid_correction_time", result.Error?.Code);
    }

    [Fact]
    public void Decide_rejects_missing_clock_out_when_day_has_no_clock_in()
    {
        var aggregate = AttendanceAggregate.FromEvents([]);

        var result = aggregate.Decide(new CorrectPunchCommand(
            Guid.Empty,
            "clockout",
            ClockOutAt,
            "No clock-in recorded",
            "head@school"));

        Assert.False(result.IsSuccess);
        Assert.Equal("invalid_correction_time", result.Error?.Code);
    }

    [Fact]
    public void Decide_rejects_missing_clock_in_correction_when_clock_in_already_exists()
    {
        var aggregate = AttendanceAggregate.FromEvents([new ClockedIn(ClockInAt, null, null)]);

        var result = aggregate.Decide(new CorrectPunchCommand(
            Guid.Empty,
            "clockin",
            ClockInAt.AddMinutes(-5),
            "Duplicate missing clock-in",
            "head@school"));

        Assert.False(result.IsSuccess);
        Assert.Equal("invalid_correction_time", result.Error?.Code);
    }

    [Fact]
    public void Decide_rejects_missing_clock_out_correction_when_clock_out_already_exists()
    {
        var aggregate = AttendanceAggregate.FromEvents(
        [
            new ClockedIn(ClockInAt, null, null),
            new ClockedOut(ClockOutAt),
        ]);

        var result = aggregate.Decide(new CorrectPunchCommand(
            Guid.Empty,
            "clockout",
            ClockOutAt.AddMinutes(-5),
            "Duplicate missing clock-out",
            "head@school"));

        Assert.False(result.IsSuccess);
        Assert.Equal("invalid_correction_time", result.Error?.Code);
    }

    [Fact]
    public void Replay_missing_errand_out_correction_appends_a_new_errand_period()
    {
        var firstErrandBackAt = ErrandBackAt;
        var missingErrandOutAt = firstErrandBackAt.AddMinutes(20);
        object[] events =
        [
            new ClockedIn(ClockInAt, null, null),
            new ErrandStarted("hospital", ErrandOutAt),
            new ErrandEnded(firstErrandBackAt),
        ];
        var aggregate = AttendanceAggregate.FromEvents(events);

        var decision = aggregate.Decide(new CorrectPunchCommand(
            Guid.Empty,
            "errandout",
            missingErrandOutAt,
            "Forgot to record errand out",
            "head@school"));

        Assert.True(decision.IsSuccess);
        var replayed = AttendanceAggregate.FromEvents(events.Concat(decision.Events));

        Assert.Equal(AttendanceState.Errand, replayed.State);
        Assert.Collection(
            replayed.Errands,
            first =>
            {
                Assert.Equal(ErrandOutAt, first.StartedAt);
                Assert.Equal(firstErrandBackAt, first.EndedAt);
            },
            second =>
            {
                Assert.Equal(missingErrandOutAt, second.StartedAt);
                Assert.Null(second.EndedAt);
            });
    }

    [Fact]
    public void Decide_clock_in_after_same_day_clock_out_is_rejected()
    {
        var aggregate = AttendanceAggregate.FromEvents(
        [
            new ClockedIn(ClockInAt, null, null),
            new ClockedOut(ClockOutAt),
        ]);

        var result = aggregate.Decide(new ClockInCommand(ClockOutAt.AddHours(1)));

        Assert.False(result.IsSuccess);
        Assert.NotNull(result.Error);
        Assert.Empty(result.Events);
    }

    [Fact]
    public void Decide_further_punches_after_clock_out_are_rejected()
    {
        var aggregate = AttendanceAggregate.FromEvents(
        [
            new ClockedIn(ClockInAt, null, null),
            new ClockedOut(ClockOutAt),
        ]);

        var startErrand = aggregate.Decide(new StartErrandCommand("school", ClockOutAt.AddMinutes(1)));
        var endErrand = aggregate.Decide(new EndErrandCommand(ClockOutAt.AddMinutes(2)));
        var clockOut = aggregate.Decide(new ClockOutCommand(ClockOutAt.AddMinutes(3)));

        Assert.False(startErrand.IsSuccess);
        Assert.NotNull(startErrand.Error);
        Assert.Empty(startErrand.Events);
        Assert.False(endErrand.IsSuccess);
        Assert.NotNull(endErrand.Error);
        Assert.Empty(endErrand.Events);
        Assert.False(clockOut.IsSuccess);
        Assert.NotNull(clockOut.Error);
        Assert.Empty(clockOut.Events);
    }

    [Fact]
    public void Replay_rejects_errand_ended_before_errand_started()
    {
        Assert.Throws<InvalidOperationException>(() =>
            AttendanceAggregate.FromEvents([new ErrandEnded(ErrandBackAt)]));
    }

    [Fact]
    public void Replay_rejects_clock_in_while_already_in()
    {
        Assert.Throws<InvalidOperationException>(() =>
            AttendanceAggregate.FromEvents(
            [
                new ClockedIn(ClockInAt, null, null),
                new ClockedIn(ClockInAt.AddMinutes(1), null, null),
            ]));
    }

    [Fact]
    public void Replay_rejects_clock_in_after_clock_out()
    {
        Assert.Throws<InvalidOperationException>(() =>
            AttendanceAggregate.FromEvents(
            [
                new ClockedIn(ClockInAt, null, null),
                new ClockedOut(ClockOutAt),
                new ClockedIn(ClockOutAt.AddHours(1), null, null),
            ]));
    }
}
