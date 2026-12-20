namespace ClockIn.Api.Domain;

public sealed record ClockInCommand(
    DateTimeOffset OccurredAt,
    string? PhotoKey = null,
    string? DeviceId = null);
