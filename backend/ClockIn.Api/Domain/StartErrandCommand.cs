namespace ClockIn.Api.Domain;

public sealed record StartErrandCommand(string Reason, DateTimeOffset OccurredAt);
