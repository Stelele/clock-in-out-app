namespace ClockIn.Api.Domain;

public abstract record StreamId
{
    public abstract string Value { get; }

    public override string ToString() => Value;

    public static StreamId Parse(string streamId)
    {
        ArgumentNullException.ThrowIfNull(streamId);

        if (StaffStreamId.TryParse(streamId, out var staff))
        {
            return staff;
        }

        if (AttendanceStreamId.TryParse(streamId, out var attendance))
        {
            return attendance;
        }

        throw new FormatException(
            $"Unrecognised stream id '{streamId}'. " +
            $"Expected '{StaffStreamId.Prefix}{{ecNumber}}' or " +
            $"'{AttendanceStreamId.Prefix}{{ecNumber}}-{{yyyy-MM-dd}}'.");
    }
}
