namespace ClockIn.Api.Domain;

public sealed record CorrectPunchCommand(
    Guid TargetEventId,
    string Kind,
    DateTimeOffset IntendedTime,
    string Reason,
    string CorrectedBy);
