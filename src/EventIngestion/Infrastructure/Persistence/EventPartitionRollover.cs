using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Persistence;

public sealed class EventPartitionRollover(
    IDbContextFactory<EventIngestionDbContext> contexts,
    ILogger<EventPartitionRollover> logger)
{
    private const int MonthsAhead = 2;

    public async Task RollAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);

        var fabPartitions = await DiscoverFabPartitionsAsync(context, cancellationToken);
        if (fabPartitions.Length == 0)
        {
            logger.NoFabPartitions();
            return;
        }

        foreach (var fabPartition in fabPartitions)
        {
            foreach (var month in MonthsToEnsure(now))
            {
                var (monthlyTable, fromBound, toBound) = Bounds(fabPartition, month);

                // S2077 flags the interpolated DDL. Suppressed: table and
                // partition names cannot be parameterised in Postgres, and
                // nothing here is attacker-reachable. `fabPartition` comes
                // from `pg_class.relname` via DiscoverFabPartitionsAsync, a
                // constant catalog query, so it can only name a table that
                // already exists; both bounds are invariant-formatted dates.
#pragma warning disable S2077
                await context.Database.ExecuteSqlRawAsync(
                    BuildStatement(fabPartition, monthlyTable, fromBound, toBound),
                    cancellationToken);
#pragma warning restore S2077
                logger.EnsuredPartition(monthlyTable, fromBound, toBound);
            }
        }
    }

    public static IReadOnlyList<string> BuildMonthlyPartitionDdl(string fabPartition, DateTimeOffset now)
        => [.. MonthsToEnsure(now).Select(month =>
        {
            var (monthlyTable, fromBound, toBound) = Bounds(fabPartition, month);
            return BuildStatement(fabPartition, monthlyTable, fromBound, toBound);
        })];

    private static IEnumerable<DateTime> MonthsToEnsure(DateTimeOffset now)
    {
        var utc = now.UtcDateTime;
        DateTime currentMonth = new(utc.Year, utc.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        for (var offset = 0; offset <= MonthsAhead; offset++)
        {
            yield return currentMonth.AddMonths(offset);
        }
    }

    private static (string Table, string From, string To) Bounds(string fabPartition, DateTime month)
        => ($"{fabPartition}_{month:yyyyMM}",
            month.ToString("yyyy-MM-01", CultureInfo.InvariantCulture),
            month.AddMonths(1).ToString("yyyy-MM-01", CultureInfo.InvariantCulture));

    // Quoted, because a fab name may be kebab-style: events_munich-north
    // unquoted is a syntax error, and one such fab would fail every fab.
    private static string BuildStatement(string fabPartition, string monthlyTable, string from, string to)
        => $"CREATE TABLE IF NOT EXISTS \"{monthlyTable}\" PARTITION OF \"{fabPartition}\" " +
           $"FOR VALUES FROM ('{from}') TO ('{to}');";

    private static async Task<string[]> DiscoverFabPartitionsAsync(
        EventIngestionDbContext context, CancellationToken cancellationToken)
    {
        // Child tables of `events` that are themselves partitioned (per-fab
        // list partitions); their range partitions are the months rolled here.
        const string discoverySql = """
            SELECT child.relname
            FROM pg_inherits
            JOIN pg_class parent ON pg_inherits.inhparent = parent.oid
            JOIN pg_class child ON pg_inherits.inhrelid = child.oid
            WHERE parent.relname = 'events'
              AND child.relkind = 'p';
            """;

        await using var command = context.Database.GetDbConnection().CreateCommand();
        command.CommandText = discoverySql;
        await context.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            List<string> names = [];
            while (await reader.ReadAsync(cancellationToken))
            {
                names.Add(reader.GetString(0));
            }
            return [.. names];
        }
        finally
        {
            await context.Database.CloseConnectionAsync();
        }
    }
}
