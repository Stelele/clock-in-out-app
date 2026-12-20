namespace ClockIn.Api.Events;

public sealed class UnknownEventTypeException : Exception
{
    public UnknownEventTypeException(string eventType)
        : base($"Unknown event type '{eventType}'.")
    {
        EventType = eventType;
    }

    public string EventType { get; }
}
