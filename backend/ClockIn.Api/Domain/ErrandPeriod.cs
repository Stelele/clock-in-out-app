namespace ClockIn.Api.Domain;

public sealed record ErrandPeriod(
    string Reason,
    DateTimeOffset StartedAt,
    DateTimeOffset? EndedAt = null);
