namespace ClockIn.Api.EventStore;

public sealed record StoredEvent(
    Guid Id,
    string StreamId,
    long Version,
    string Type,
    string Payload,
    string Metadata,
    DateTimeOffset ReceivedAt);
