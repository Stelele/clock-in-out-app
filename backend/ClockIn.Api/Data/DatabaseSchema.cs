using ClockIn.Api.Domain;
using ClockIn.Api.Projections;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace ClockIn.Api.Data;

public static class DatabaseSchema
{
    public static async Task EnsureSchoolTimeZoneColumnAsync(AppDbContext db)
    {
        await db.Database.OpenConnectionAsync();
        try
        {
            var connection = db.Database.GetDbConnection();
            if (!await HasTimeZoneColumnAsync(connection))
            {
                await using var transaction =
                    ((SqliteConnection)connection).BeginTransaction(deferred: false);
                if (!await HasTimeZoneColumnAsync(connection, transaction))
                {
                    await using var addColumn = connection.CreateCommand();
                    addColumn.Transaction = transaction;
                    var defaultTimeZoneId =
                        SchoolTime.DefaultTimeZoneId.Replace("'", "''", StringComparison.Ordinal);
                    // SQLite requires a literal constant in ADD COLUMN DEFAULT; escape the fixed id.
                    addColumn.CommandText =
                        $"ALTER TABLE school_config ADD COLUMN time_zone_id TEXT NOT NULL DEFAULT '{defaultTimeZoneId}'";
                    await addColumn.ExecuteNonQueryAsync();
                }

                await transaction.CommitAsync();
            }

            // Conversion is idempotent, so this also repairs rows written by an earlier build
            // that already added the timezone column but had not normalized its projections.
            await NormalizeLegacyAttendanceProjectionsAsync(db, connection);
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    private static async Task<bool> HasTimeZoneColumnAsync(
        System.Data.Common.DbConnection connection,
        System.Data.Common.DbTransaction? transaction = null)
    {
        await using var checkColumn = connection.CreateCommand();
        checkColumn.Transaction = transaction;
        checkColumn.CommandText =
            "SELECT COUNT(*) FROM pragma_table_info('school_config') WHERE name = 'time_zone_id'";
        return Convert.ToInt32(await checkColumn.ExecuteScalarAsync()) > 0;
    }

    private static async Task NormalizeLegacyAttendanceProjectionsAsync(
        AppDbContext db,
        System.Data.Common.DbConnection connection)
    {
        await using var checkTable = connection.CreateCommand();
        checkTable.CommandText =
            "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'today_board'";
        if (Convert.ToInt32(await checkTable.ExecuteScalarAsync()) == 0)
        {
            return;
        }

        var config = await db.SchoolConfig
            .AsNoTracking()
            .FirstOrDefaultAsync(row => row.Id == SchoolConfigRow.SingletonId);
        var timeZoneId = config?.TimeZoneId ?? SchoolTime.DefaultTimeZoneId;
        var lateThreshold = config?.LateThreshold ?? SchoolAggregate.DefaultLateThreshold;
        var boardRows = await db.TodayBoard.ToListAsync();

        foreach (var row in boardRows)
        {
            row.ClockedInAt = Normalize(row.ClockedInAt, timeZoneId);
            row.ErrandStartedAt = Normalize(row.ErrandStartedAt, timeZoneId);
            row.ErrandEndedAt = Normalize(row.ErrandEndedAt, timeZoneId);
            row.ClockedOutAt = Normalize(row.ClockedOutAt, timeZoneId);
            if (row.ClockedInAt is { } clockedInAt)
            {
                row.IsLate = TimeOnly.FromDateTime(clockedInAt.DateTime) > lateThreshold;
            }
        }

        var statsRows = await db.StaffStats.ToDictionaryAsync(row => row.EcNumber);
        foreach (var group in boardRows
            .Where(row => row.ClockedInAt is not null)
            .GroupBy(row => row.EcNumber))
        {
            var window = group
                .OrderByDescending(row => row.Date)
                .Take(30)
                .ToList();
            var totalTicks = window.Sum(row => row.ClockedInAt.GetValueOrDefault().TimeOfDay.Ticks);
            var averageTicks = (long)Math.Round(totalTicks / (double)window.Count);

            if (!statsRows.TryGetValue(group.Key, out var stats))
            {
                stats = new StaffStatsRow { EcNumber = group.Key };
                db.StaffStats.Add(stats);
            }

            stats.AverageInTime = TimeOnly.FromTimeSpan(TimeSpan.FromTicks(averageTicks));
            stats.LateCount = window.Count(row => row.IsLate);
            stats.DaysCounted = window.Count;
        }

        await db.SaveChangesAsync();
    }

    private static DateTimeOffset? Normalize(DateTimeOffset? timestamp, string timeZoneId) =>
        timestamp is { } value ? SchoolTime.Normalize(value, timeZoneId) : null;
}
