using ClockIn.Api.Domain;

namespace ClockIn.Api.Projections;

public sealed class TodayBoardRow
{
    public string EcNumber { get; set; } = "";
    public DateOnly Date { get; set; }
    public AttendanceState Status { get; set; }
    public bool IsLate { get; set; }
    public DateTimeOffset? ClockedInAt { get; set; }
    public DateTimeOffset? ErrandStartedAt { get; set; }
    public DateTimeOffset? ErrandEndedAt { get; set; }
    public DateTimeOffset? ClockedOutAt { get; set; }
    public bool IsCorrected { get; set; }
    public string? CorrectionReason { get; set; }
}
