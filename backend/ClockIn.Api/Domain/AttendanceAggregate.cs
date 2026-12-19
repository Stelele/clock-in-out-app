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

    private DecideResult DecideCorrectPunch(CorrectPunchCommand command)
    {
        var validationError = ValidateCorrectionTime(
            command.Kind,
            command.IntendedTime,
            command.TargetEventId);
        if (validationError is not null)
        {
            return DecideResult.Failure("invalid_correction_time", validationError);
        }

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

            case PunchCorrected corrected:
                ApplyCorrection(corrected);
                break;

            default:
                throw new ArgumentException(
                    $"Unsupported attendance event type '{evt.GetType().Name}'.",
                    nameof(evt));
        }
    }

    private void ApplyCorrection(PunchCorrected corrected)
    {
        switch (corrected.Kind.ToLowerInvariant())
        {
            case "clockin":
                ClockedInAt = corrected.IntendedTime;
                break;

            case "errandout":
                if (corrected.TargetEventId == Guid.Empty || _errands.Count == 0)
                {
                    // Replay stays tolerant of legacy corrections whose target period is absent.
                    // The correction reason explains the admin repair, not the errand's business reason.
                    _errands.Add(new ErrandPeriod("corrected", corrected.IntendedTime));
                }
                else
                {
                    _errands[^1] = _errands[^1] with { StartedAt = corrected.IntendedTime };
                }

                break;

            case "errandback":
                if (_errands.Count > 0)
                {
                    _errands[^1] = _errands[^1] with { EndedAt = corrected.IntendedTime };
                }

                break;

            case "clockout":
                ClockedOutAt = corrected.IntendedTime;
                break;

            default:
                throw new InvalidOperationException(
                    $"Unsupported correction kind '{corrected.Kind}'.");
        }

        State = DeriveState();
    }

    private string? ValidateCorrectionTime(
        string kind,
        DateTimeOffset intendedTime,
        Guid targetEventId)
    {
        var lastErrand = _errands.LastOrDefault();
        switch (kind.ToLowerInvariant())
        {
            case "clockin":
                if (targetEventId == Guid.Empty && ClockedInAt is not null)
                {
                    return "A missing clock-in cannot be corrected when a clock-in already exists.";
                }

                if (ClockedOutAt is { } clockedOutAt && intendedTime > clockedOutAt)
                {
                    return "Corrected clock-in cannot be after clock-out.";
                }

                if (_errands.Any(errand => intendedTime > errand.StartedAt))
                {
                    return "Corrected clock-in cannot be after an errand has started.";
                }

                break;

            case "errandout":
                if (targetEventId != Guid.Empty && lastErrand is null)
                {
                    return "A targeted errand-out correction requires an existing errand.";
                }

                if (targetEventId == Guid.Empty && State != AttendanceState.In)
                {
                    return "A missing errand start can only be corrected while clocked in.";
                }

                if (ClockedInAt is { } clockedInAt && intendedTime < clockedInAt)
                {
                    return "Corrected errand start cannot be before clock-in.";
                }

                if (ClockedOutAt is { } errandClockedOutAt && intendedTime > errandClockedOutAt)
                {
                    return "Corrected errand start cannot be after clock-out.";
                }

                if (lastErrand?.EndedAt is { } endedAt
                    && (targetEventId != Guid.Empty ? intendedTime > endedAt : intendedTime < endedAt))
                {
                    return targetEventId != Guid.Empty
                        ? "Corrected errand start cannot be after errand back."
                        : "A missing errand start cannot be before the previous errand back.";
                }

                break;

            case "errandback":
                if (lastErrand is null)
                {
                    return "An errand-back correction requires an existing errand.";
                }

                if (targetEventId == Guid.Empty && lastErrand.EndedAt is not null)
                {
                    return "A missing errand back requires an open errand.";
                }

                if (lastErrand is { } openOrClosedErrand && intendedTime < openOrClosedErrand.StartedAt)
                {
                    return "Corrected errand back cannot be before errand out.";
                }

                if (ClockedOutAt is { } backClockedOutAt && intendedTime > backClockedOutAt)
                {
                    return "Corrected errand back cannot be after clock-out.";
                }

                break;

            case "clockout":
                if (targetEventId == Guid.Empty && ClockedOutAt is not null)
                {
                    return "A missing clock-out cannot be corrected when a clock-out already exists.";
                }

                if (ClockedInAt is null)
                {
                    return "A missing clock-out requires an existing clock-in.";
                }

                if (ClockedInAt is { } clockInAt && intendedTime < clockInAt)
                {
                    return "Corrected clock-out cannot be before clock-in.";
                }

                if (lastErrand is { } clockOutErrand
                    && intendedTime < (clockOutErrand.EndedAt ?? clockOutErrand.StartedAt))
                {
                    return "Corrected clock-out cannot be before the errand has ended.";
                }

                break;

            default:
                return $"Unsupported correction kind '{kind}'.";
        }

        return null;
    }

    private AttendanceState DeriveState()
    {
        if (ClockedOutAt is not null)
        {
            return AttendanceState.Done;
        }

        if (_errands.LastOrDefault() is { EndedAt: null })
        {
            return AttendanceState.Errand;
        }

        return ClockedInAt is not null || _errands.Count > 0
            ? AttendanceState.In
            : AttendanceState.Out;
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
