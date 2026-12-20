using ClockIn.Api.Events;

namespace ClockIn.Api.Domain;

public static class SchoolTime
{
    public const string DefaultTimeZoneId = SchoolConfigured.DefaultTimeZoneId;

    public static DateTimeOffset Normalize(DateTimeOffset timestamp, string? timeZoneId)
    {
        var id = string.IsNullOrWhiteSpace(timeZoneId) ? DefaultTimeZoneId : timeZoneId.Trim();
        if (TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone) && zone is not null)
        {
            return TimeZoneInfo.ConvertTime(timestamp, zone);
        }

        // Preserve legacy/corrupt persisted ids by falling back to the pilot default.
        if (TimeZoneInfo.TryFindSystemTimeZoneById(DefaultTimeZoneId, out var defaultZone)
            && defaultZone is not null)
        {
            return TimeZoneInfo.ConvertTime(timestamp, defaultZone);
        }

        // Africa/Harare is UTC+02:00 year-round; preserve the pilot default without tzdata.
        return timestamp.ToOffset(TimeSpan.FromHours(2));
    }
}
