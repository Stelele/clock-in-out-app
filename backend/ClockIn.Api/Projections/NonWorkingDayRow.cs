namespace ClockIn.Api.Projections;

public sealed class NonWorkingDayRow
{
    public DateOnly Date { get; set; }
    public string Kind { get; set; } = "";
}
