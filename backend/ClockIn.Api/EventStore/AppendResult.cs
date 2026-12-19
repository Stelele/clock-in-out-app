namespace ClockIn.Api.EventStore;

public enum AppendStatus
{
    Stored,
    Replay,
}

public sealed record AppendResult(AppendStatus Status, IReadOnlyList<StoredEvent> Events)
{
    public bool IsReplay => Status == AppendStatus.Replay;
    public bool IsStored => Status == AppendStatus.Stored;
}
