namespace ClockIn.Api.Projections;

public sealed class StaffStatsRow
{
    public string EcNumber { get; set; } = "";
    public TimeOnly AverageInTime { get; set; }
    public int LateCount { get; set; }
    public int DaysCounted { get; set; }
}
