using System.Diagnostics.CodeAnalysis;

namespace ClockIn.Api.Domain;

public sealed record StaffStreamId : StreamId
{
    public const string Prefix = "staff-";

    public StaffStreamId(string ecNumber)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ecNumber);
        EcNumber = ecNumber;
    }

    public string EcNumber { get; }
    public override string Value => $"{Prefix}{EcNumber}";

    public static bool TryParse(
        string? value,
        [NotNullWhen(true)] out StaffStreamId? streamId)
    {
        streamId = null;
        if (value is null || !value.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return false;
        }

        var ecNumber = value[Prefix.Length..];
        if (string.IsNullOrWhiteSpace(ecNumber))
        {
            return false;
        }

        streamId = new StaffStreamId(ecNumber);
        return true;
    }

    public static new StaffStreamId Parse(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (!TryParse(value, out var streamId))
        {
            throw new FormatException(
                $"Invalid staff stream id '{value}'. Expected '{Prefix}{{ecNumber}}'.");
        }

        return streamId;
    }
}
