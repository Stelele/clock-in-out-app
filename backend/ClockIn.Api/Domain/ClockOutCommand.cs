namespace ClockIn.Api.Domain;

public sealed record ClockOutCommand(DateTimeOffset OccurredAt);
