using ClockIn.Api.Domain;

namespace ClockIn.Api.Projections;

public sealed class SchoolConfigRow
{
    public const int SingletonId = 1;

    public int Id { get; set; } = SingletonId;
    public TimeOnly ClockInWindowStart { get; set; }
    public TimeOnly ClockInWindowEnd { get; set; }
    public TimeOnly LateThreshold { get; set; }
    public TimeOnly ClockOutTime { get; set; }
    public string WorkDays { get; set; } = "";
    public string TimeZoneId { get; set; } = SchoolTime.DefaultTimeZoneId;
}
