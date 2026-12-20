using ClockIn.Api.EventStore;
using ClockIn.Api.Domain;
using ClockIn.Api.Projections;
using Microsoft.EntityFrameworkCore;

namespace ClockIn.Api.Data;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<StoredEvent> Events => Set<StoredEvent>();
    public DbSet<StaffListRow> StaffList => Set<StaffListRow>();
    public DbSet<TodayBoardRow> TodayBoard => Set<TodayBoardRow>();
    public DbSet<StaffStatsRow> StaffStats => Set<StaffStatsRow>();
    public DbSet<SchoolConfigRow> SchoolConfig => Set<SchoolConfigRow>();
    public DbSet<NonWorkingDayRow> NonWorkingDays => Set<NonWorkingDayRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var events = modelBuilder.Entity<StoredEvent>();

        events.ToTable("events");
        events.HasKey(e => e.Id);
        events.Property(e => e.Id)
            .HasColumnName("id")
            .HasColumnType("TEXT")
            .HasConversion(v => v.ToString(), v => Guid.Parse(v));
        events.HasIndex(e => e.Id).IsUnique();
        events.Property(e => e.StreamId).HasColumnName("stream_id").HasColumnType("TEXT").IsRequired();
        events.Property(e => e.Version).HasColumnName("version").HasColumnType("INTEGER").IsRequired();
        events.Property(e => e.Type).HasColumnName("type").HasColumnType("TEXT").IsRequired();
        events.Property(e => e.Payload).HasColumnName("payload").HasColumnType("TEXT").IsRequired();
        events.Property(e => e.Metadata).HasColumnName("metadata").HasColumnType("TEXT").IsRequired();
        events.Property(e => e.ReceivedAt).HasColumnName("received_at").HasColumnType("TEXT").IsRequired();

        events.HasIndex(e => new { e.StreamId, e.Version }).IsUnique();

        var staffList = modelBuilder.Entity<StaffListRow>();
        staffList.ToTable("staff_list");
        staffList.HasKey(s => s.EcNumber);
        staffList.Property(s => s.EcNumber).HasColumnName("ec_number").HasColumnType("TEXT").IsRequired();
        staffList.HasIndex(s => s.EcNumber).IsUnique();
        staffList.Property(s => s.Name).HasColumnName("name").HasColumnType("TEXT").IsRequired();
        staffList.Property(s => s.Position).HasColumnName("position").HasColumnType("TEXT").IsRequired();
        staffList.Property(s => s.IsActive).HasColumnName("is_active").HasColumnType("INTEGER").IsRequired();

        var todayBoard = modelBuilder.Entity<TodayBoardRow>();
        todayBoard.ToTable("today_board");
        todayBoard.HasKey(b => new { b.EcNumber, b.Date });
        todayBoard.Property(b => b.EcNumber).HasColumnName("ec_number").HasColumnType("TEXT").IsRequired();
        todayBoard.Property(b => b.Date).HasColumnName("date").HasColumnType("TEXT").IsRequired();
        todayBoard.Property(b => b.Status)
            .HasColumnName("status")
            .HasColumnType("TEXT")
            .HasConversion<string>()
            .IsRequired();
        todayBoard.Property(b => b.IsLate).HasColumnName("is_late").HasColumnType("INTEGER").IsRequired();
        todayBoard.Property(b => b.ClockedInAt).HasColumnName("clocked_in_at").HasColumnType("TEXT");
        todayBoard.Property(b => b.ErrandStartedAt).HasColumnName("errand_started_at").HasColumnType("TEXT");
        todayBoard.Property(b => b.ErrandEndedAt).HasColumnName("errand_ended_at").HasColumnType("TEXT");
        todayBoard.Property(b => b.ClockedOutAt).HasColumnName("clocked_out_at").HasColumnType("TEXT");
        todayBoard.Property(b => b.IsCorrected).HasColumnName("is_corrected").HasColumnType("INTEGER").IsRequired();
        todayBoard.Property(b => b.CorrectionReason).HasColumnName("correction_reason").HasColumnType("TEXT");

        var staffStats = modelBuilder.Entity<StaffStatsRow>();
        staffStats.ToTable("staff_stats");
        staffStats.HasKey(s => s.EcNumber);
        staffStats.Property(s => s.EcNumber).HasColumnName("ec_number").HasColumnType("TEXT").IsRequired();
        staffStats.Property(s => s.AverageInTime)
            .HasColumnName("average_in_time")
            .HasColumnType("TEXT")
            .IsRequired();
        staffStats.Property(s => s.LateCount).HasColumnName("late_count").HasColumnType("INTEGER").IsRequired();
        staffStats.Property(s => s.DaysCounted).HasColumnName("days_counted").HasColumnType("INTEGER").IsRequired();

        var schoolConfig = modelBuilder.Entity<SchoolConfigRow>();
        schoolConfig.ToTable("school_config");
        schoolConfig.HasKey(c => c.Id);
        schoolConfig.Property(c => c.Id).HasColumnName("id").HasColumnType("INTEGER");
        schoolConfig.Property(c => c.ClockInWindowStart)
            .HasColumnName("clock_in_window_start")
            .HasColumnType("TEXT")
            .IsRequired();
        schoolConfig.Property(c => c.ClockInWindowEnd)
            .HasColumnName("clock_in_window_end")
            .HasColumnType("TEXT")
            .IsRequired();
        schoolConfig.Property(c => c.LateThreshold)
            .HasColumnName("late_threshold")
            .HasColumnType("TEXT")
            .IsRequired();
        schoolConfig.Property(c => c.ClockOutTime)
            .HasColumnName("clock_out_time")
            .HasColumnType("TEXT")
            .IsRequired();
        schoolConfig.Property(c => c.WorkDays).HasColumnName("work_days").HasColumnType("TEXT").IsRequired();
        schoolConfig.Property(c => c.TimeZoneId)
            .HasColumnName("time_zone_id")
            .HasColumnType("TEXT")
            .HasDefaultValue(SchoolTime.DefaultTimeZoneId)
            .IsRequired();

        var nonWorkingDays = modelBuilder.Entity<NonWorkingDayRow>();
        nonWorkingDays.ToTable("non_working_days");
        nonWorkingDays.HasKey(d => d.Date);
        nonWorkingDays.Property(d => d.Date).HasColumnName("date").HasColumnType("TEXT");
        nonWorkingDays.Property(d => d.Kind).HasColumnName("kind").HasColumnType("TEXT").IsRequired();
    }
}
