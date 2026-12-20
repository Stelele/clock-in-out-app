namespace ClockIn.Api.Projections;

public sealed class StaffListRow
{
    public string EcNumber { get; set; } = "";
    public string Name { get; set; } = "";
    public string Position { get; set; } = "";
    public bool IsActive { get; set; } = true;
}
