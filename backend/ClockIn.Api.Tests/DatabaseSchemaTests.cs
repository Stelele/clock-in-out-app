using ClockIn.Api.Data;
using ClockIn.Api.Domain;
using ClockIn.Api.Projections;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ClockIn.Api.Tests;

public sealed class DatabaseSchemaTests
{
    [Fact]
    public async Task Ensure_school_time_zone_column_upgrades_legacy_school_config()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using (var createLegacySchema = connection.CreateCommand())
        {
            createLegacySchema.CommandText = """
                CREATE TABLE school_config (id INTEGER PRIMARY KEY);
                INSERT INTO school_config (id) VALUES (1);
                """;
            await createLegacySchema.ExecuteNonQueryAsync();
        }

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options;
        await using var db = new AppDbContext(options);

        await DatabaseSchema.EnsureSchoolTimeZoneColumnAsync(db);

        await using var readDefault = connection.CreateCommand();
        readDefault.CommandText = "SELECT time_zone_id FROM school_config WHERE id = 1";
        Assert.Equal("Africa/Harare", await readDefault.ExecuteScalarAsync());
    }

    [Fact]
    public async Task Ensure_school_time_zone_column_normalizes_legacy_attendance_projections()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options;

        await using (var seedDb = new AppDbContext(options))
        {
            seedDb.Database.EnsureCreated();
            seedDb.SchoolConfig.Add(new SchoolConfigRow
            {
                Id = SchoolConfigRow.SingletonId,
                ClockInWindowStart = new TimeOnly(7, 0),
                ClockInWindowEnd = new TimeOnly(8, 0),
                LateThreshold = new TimeOnly(7, 30),
                ClockOutTime = new TimeOnly(16, 30),
                WorkDays = "Mon,Tue,Wed,Thu,Fri",
            });
            seedDb.TodayBoard.Add(new TodayBoardRow
            {
                EcNumber = "00312",
                Date = new DateOnly(2026, 12, 19),
                Status = AttendanceState.In,
                IsLate = false,
                ClockedInAt = new DateTimeOffset(
                    2026, 12, 19, 5, 45, 0, TimeSpan.Zero),
            });
            seedDb.StaffStats.Add(new StaffStatsRow
            {
                EcNumber = "00312",
                AverageInTime = new TimeOnly(5, 45),
                LateCount = 0,
                DaysCounted = 1,
            });
            await seedDb.SaveChangesAsync();
        }

        await using (var restoreLegacyConfig = connection.CreateCommand())
        {
            restoreLegacyConfig.CommandText = """
                CREATE TABLE school_config_legacy (
                    id INTEGER PRIMARY KEY,
                    clock_in_window_start TEXT NOT NULL,
                    clock_in_window_end TEXT NOT NULL,
                    late_threshold TEXT NOT NULL,
                    clock_out_time TEXT NOT NULL,
                    work_days TEXT NOT NULL
                );
                INSERT INTO school_config_legacy (
                    id, clock_in_window_start, clock_in_window_end,
                    late_threshold, clock_out_time, work_days
                )
                SELECT
                    id, clock_in_window_start, clock_in_window_end,
                    late_threshold, clock_out_time, work_days
                FROM school_config;
                DROP TABLE school_config;
                ALTER TABLE school_config_legacy RENAME TO school_config;
                """;
            await restoreLegacyConfig.ExecuteNonQueryAsync();
        }

        await using var db = new AppDbContext(options);
        await DatabaseSchema.EnsureSchoolTimeZoneColumnAsync(db);
        await DatabaseSchema.EnsureSchoolTimeZoneColumnAsync(db);

        var board = await db.TodayBoard.SingleAsync();
        Assert.Equal(
            new DateTimeOffset(2026, 12, 19, 7, 45, 0, TimeSpan.FromHours(2)),
            board.ClockedInAt);
        Assert.True(board.IsLate);

        var stats = await db.StaffStats.SingleAsync();
        Assert.Equal(new TimeOnly(7, 45), stats.AverageInTime);
        Assert.Equal(1, stats.LateCount);
    }
}
