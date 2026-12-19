using ClockIn.Api.Events;

namespace ClockIn.Api.Domain;

public sealed class SchoolAggregate
{
    public static readonly TimeOnly DefaultClockInWindowStart = new(7, 0);
    public static readonly TimeOnly DefaultClockInWindowEnd = new(8, 0);
    public static readonly TimeOnly DefaultLateThreshold = new(7, 30);
    public static readonly TimeOnly DefaultClockOutTime = new(16, 30);
    public const string DefaultWorkDays = "Mon,Tue,Wed,Thu,Fri";

    private readonly Dictionary<DateOnly, string> _nonWorkingDays = [];

    private SchoolAggregate()
    {
    }

    public TimeOnly ClockInWindowStart { get; private set; } = DefaultClockInWindowStart;
    public TimeOnly ClockInWindowEnd { get; private set; } = DefaultClockInWindowEnd;
    public TimeOnly LateThreshold { get; private set; } = DefaultLateThreshold;
    public TimeOnly ClockOutTime { get; private set; } = DefaultClockOutTime;
    public string WorkDays { get; private set; } = DefaultWorkDays;
    public string TimeZoneId { get; private set; } = SchoolTime.DefaultTimeZoneId;
    public IReadOnlyDictionary<DateOnly, string> NonWorkingDays => _nonWorkingDays;

    public static SchoolAggregate FromEvents(IEnumerable<object> events)
    {
        ArgumentNullException.ThrowIfNull(events);

        var aggregate = new SchoolAggregate();
        foreach (var evt in events)
        {
            aggregate.Apply(evt);
        }

        return aggregate;
    }

    public SchoolConfigured ConfigureSchool(
        TimeOnly clockInWindowStart,
        TimeOnly clockInWindowEnd,
        TimeOnly lateThreshold,
        TimeOnly clockOutTime,
        string workDays,
        string timeZoneId = SchoolTime.DefaultTimeZoneId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workDays);
        if (clockInWindowStart >= clockInWindowEnd)
        {
            throw new ArgumentException(
                "Clock-in window start must be before window end.",
                nameof(clockInWindowStart));
        }

        if (lateThreshold < clockInWindowStart || lateThreshold > clockInWindowEnd)
        {
            throw new ArgumentOutOfRangeException(
                nameof(lateThreshold),
                "Late threshold must fall within the clock-in window.");
        }

        if (string.IsNullOrWhiteSpace(timeZoneId)
            || !TimeZoneInfo.TryFindSystemTimeZoneById(timeZoneId, out _))
        {
            throw new ArgumentException(
                $"Unknown time zone '{timeZoneId}'.",
                nameof(timeZoneId));
        }

        var evt = new SchoolConfigured(
            clockInWindowStart,
            clockInWindowEnd,
            lateThreshold,
            clockOutTime,
            workDays)
        {
            TimeZoneId = timeZoneId,
        };
        Apply(evt);
        return evt;
    }

    public NonWorkingDayMarked MarkNonWorkingDay(DateOnly date, string kind)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(kind);

        var evt = new NonWorkingDayMarked(date, kind);
        Apply(evt);
        return evt;
    }

    private void Apply(object evt)
    {
        ArgumentNullException.ThrowIfNull(evt);

        switch (evt)
        {
            case SchoolConfigured configured:
                ClockInWindowStart = configured.ClockInWindowStart;
                ClockInWindowEnd = configured.ClockInWindowEnd;
                LateThreshold = configured.LateThreshold;
                ClockOutTime = configured.ClockOutTime;
                WorkDays = configured.WorkDays;
                TimeZoneId = configured.TimeZoneId;
                break;

            case NonWorkingDayMarked marked:
                _nonWorkingDays[marked.Date] = marked.Kind;
                break;

            default:
                throw new ArgumentException(
                    $"Unsupported school event type '{evt.GetType().Name}'.",
                    nameof(evt));
        }
    }
}
