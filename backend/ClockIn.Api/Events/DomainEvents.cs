namespace ClockIn.Api.Events;

public sealed record StaffRegistered(string EcNumber, string Name, string Position);

public sealed record StaffDeactivated;

public sealed record StaffUpdated(string Name, string Position);

public sealed record StaffReactivated;

public sealed record ClockedIn(DateTimeOffset OccurredAt, string? PhotoKey, string? DeviceId);

public sealed record ErrandStarted(string ReasonCode, DateTimeOffset OccurredAt);

public sealed record ErrandEnded(DateTimeOffset OccurredAt);

public sealed record ClockedOut(DateTimeOffset OccurredAt);

public sealed record PunchCorrected(
    Guid TargetEventId,
    string Kind,
    DateTimeOffset IntendedTime,
    string Reason,
    string CorrectedBy);

public sealed record SchoolConfigured(
    TimeOnly ClockInWindowStart,
    TimeOnly ClockInWindowEnd,
    TimeOnly LateThreshold,
    TimeOnly ClockOutTime,
    string WorkDays)
{
    public const string DefaultTimeZoneId = "Africa/Harare";
    public string TimeZoneId { get; init; } = DefaultTimeZoneId;
}

public sealed record NonWorkingDayMarked(DateOnly Date, string Kind);
