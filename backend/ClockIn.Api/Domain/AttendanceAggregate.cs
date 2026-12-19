using ClockIn.Api.Events;

namespace ClockIn.Api.Domain;

public sealed class AttendanceAggregate
{
    private readonly List<ErrandPeriod> _errands = [];

    private AttendanceAggregate()
    {
    }

    public AttendanceState State { get; private set; } = AttendanceState.Out;
    public DateTimeOffset? ClockedInAt { get; private set; }
    public DateTimeOffset? ClockedOutAt { get; private set; }
    public IReadOnlyList<ErrandPeriod> Errands => _errands;

    public static AttendanceAggregate FromEvents(IEnumerable<object> events)
    {
        ArgumentNullException.ThrowIfNull(events);

        var aggregate = new AttendanceAggregate();
        foreach (var evt in events)
        {
            aggregate.Apply(evt);
        }

        return aggregate;
    }

    public DecideResult Decide(object command)
    {
        ArgumentNullException.ThrowIfNull(command);

        return command switch
        {
            ClockInCommand clockIn => DecideClockIn(clockIn),
            StartErrandCommand startErrand => DecideStartErrand(startErrand),
            EndErrandCommand endErrand => DecideEndErrand(endErrand),
            ClockOutCommand clockOut => DecideClockOut(clockOut),
            CorrectPunchCommand correctPunch => DecideCorrectPunch(correctPunch),
            _ => DecideResult.Failure(
                "unsupported_command",
                $"Unsupported command type '{command.GetType().Name}'."),
        };
    }

    private DecideResult DecideClockIn(ClockInCommand command)
    {
        if (State == AttendanceState.Done)
        {
            return DecideResult.Failure(
                "day_ended",
                "Cannot clock in after the day has been clocked out.");
        }

        if (State != AttendanceState.Out)
        {
            return DecideResult.Failure(
                "already_clocked_in",
                $"Cannot clock in while state is {State}.");
        }

        return DecideResult.Success(
            new ClockedIn(command.OccurredAt, command.PhotoKey, command.DeviceId));
    }

    private DecideResult DecideStartErrand(StartErrandCommand command)
    {
        if (State == AttendanceState.Done)
        {
            return DecideResult.Failure(
                "day_ended",
                "Cannot start an errand after the day has been clocked out.");
        }

        if (State != AttendanceState.In)
        {
            return DecideResult.Failure(
                "not_clocked_in",
                $"Cannot start an errand while state is {State}.");
        }

        return DecideResult.Success(new ErrandStarted(command.Reason, command.OccurredAt));
    }

    private DecideResult DecideEndErrand(EndErrandCommand command)
    {
        if (State == AttendanceState.Done)
        {
            return DecideResult.Failure(
                "day_ended",
                "Cannot end an errand after the day has been clocked out.");
        }

        if (State != AttendanceState.Errand)
        {
            return DecideResult.Failure(
                "not_on_errand",
                $"Cannot end an errand while state is {State}.");
        }

        return DecideResult.Success(new ErrandEnded(command.OccurredAt));
    }

    private DecideResult DecideClockOut(ClockOutCommand command)
    {
        if (State == AttendanceState.Done)
        {
            return DecideResult.Failure(
                "day_ended",
                "Cannot clock out after the day has already been clocked out.");
        }

        if (State == AttendanceState.Out)
        {
            return DecideResult.Failure(
                "not_clocked_in",
                "Cannot clock out while state is Out.");
        }

        return DecideResult.Success(new ClockedOut(command.OccurredAt));
    }

    private static DecideResult DecideCorrectPunch(CorrectPunchCommand command)
    {
        return DecideResult.Success(
            new PunchCorrected(
                command.TargetEventId,
                command.Kind,
                command.IntendedTime,
                command.Reason,
                command.CorrectedBy));
    }

    private void Apply(object evt)
    {
        ArgumentNullException.ThrowIfNull(evt);

        switch (evt)
        {
            case ClockedIn clockedIn:
                RequireState(AttendanceState.Out, nameof(ClockedIn));
                State = AttendanceState.In;
                ClockedInAt = clockedIn.OccurredAt;
                break;

            case ErrandStarted errandStarted:
                RequireState(AttendanceState.In, nameof(ErrandStarted));
                _errands.Add(new ErrandPeriod(errandStarted.ReasonCode, errandStarted.OccurredAt));
                State = AttendanceState.Errand;
                break;

            case ErrandEnded errandEnded:
                RequireState(AttendanceState.Errand, nameof(ErrandEnded));
                _errands[^1] = _errands[^1] with { EndedAt = errandEnded.OccurredAt };
                State = AttendanceState.In;
                break;

            case ClockedOut clockedOut:
                if (State is not (AttendanceState.In or AttendanceState.Errand))
                {
                    throw new InvalidOperationException(
                        $"Cannot apply ClockedOut while state is {State}.");
                }

                State = AttendanceState.Done;
                ClockedOutAt = clockedOut.OccurredAt;
                break;

            case PunchCorrected:
                break;

            default:
                throw new ArgumentException(
                    $"Unsupported attendance event type '{evt.GetType().Name}'.",
                    nameof(evt));
        }
    }

    private void RequireState(AttendanceState expected, string eventName)
    {
        if (State != expected)
        {
            throw new InvalidOperationException(
                $"Cannot apply {eventName} while state is {State}; expected {expected}.");
        }
    }
}
