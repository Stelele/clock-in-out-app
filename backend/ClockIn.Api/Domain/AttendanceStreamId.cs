using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace ClockIn.Api.Domain;

public sealed record AttendanceStreamId : StreamId
{
    public const string Prefix = "attendance-";
    public const string DateFormat = "yyyy-MM-dd";

    public AttendanceStreamId(string ecNumber, DateOnly date)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ecNumber);
        EcNumber = ecNumber;
        Date = date;
    }

    public string EcNumber { get; }
    public DateOnly Date { get; }
    public override string Value =>
        $"{Prefix}{EcNumber}-{Date.ToString(DateFormat, CultureInfo.InvariantCulture)}";

    public static bool TryParse(
        string? value,
        [NotNullWhen(true)] out AttendanceStreamId? streamId)
    {
        streamId = null;
        if (value is null || !value.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return false;
        }

        var remainder = value[Prefix.Length..];
        if (remainder.Length <= 11 || remainder[^11] != '-')
        {
            return false;
        }

        var datePart = remainder[^10..];
        if (!DateOnly.TryParseExact(
                datePart,
                DateFormat,
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var date))
        {
            return false;
        }

        var ecNumber = remainder[..^11];
        if (string.IsNullOrWhiteSpace(ecNumber))
        {
            return false;
        }

        streamId = new AttendanceStreamId(ecNumber, date);
        return true;
    }

    public static new AttendanceStreamId Parse(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (!TryParse(value, out var streamId))
        {
            throw new FormatException(
                $"Invalid attendance stream id '{value}'. " +
                $"Expected '{Prefix}{{ecNumber}}-{{yyyy-MM-dd}}'.");
        }

        return streamId;
    }
}
