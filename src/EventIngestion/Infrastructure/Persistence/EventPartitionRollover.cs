using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Persistence;

public sealed class EventPartitionRollover(
    IDbContextFactory<EventIngestionDbContext> contexts,
    ILogger<EventPartitionRollover> logger)
{
    private const int MonthsAhead = 2;

    // Gives up rather than queue behind an open transaction: a queued DDL
    // lock blocks every later insert on the fab, and the event-to-overlay-state
    // leg is 200 ms (constitution IV).
    private const string SetLockTimeout = "SET LOCAL lock_timeout = '100ms'";

    public async Task RollAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);

        var fabPartitions = await DiscoverFabPartitionsAsync(context, cancellationToken);
        if (fabPartitions.Length == 0)
        {
            logger.NoFabPartitions();
            return;
        }

        List<Exception> failures = [];
        foreach (var fabPartition in fabPartitions)
        {
            try
            {
                await RollFabAsync(context, fabPartition, now, cancellationToken);
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                logger.EventPartitionRolloverFabFailed(exception, fabPartition);
                failures.Add(exception);
            }
        }

        if (failures.Count > 0)
        {
            throw new EventPartitionRolloverIncompleteException(failures);
        }
    }

    // One transaction per fab so SET LOCAL scopes the lock timeout to this DDL
    // and never reaches the pooled connection afterwards.
    private async Task RollFabAsync(
        EventIngestionDbContext context,
        string fabPartition,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await context.Database.ExecuteSqlRawAsync(SetLockTimeout, cancellationToken);

        foreach (var month in MonthsToEnsure(now))
        {
            var (monthlyTable, fromBound, toBound) = Bounds(fabPartition, month);

            // S2077 flags the interpolated DDL. Suppressed: table and
            // partition names cannot be parameterised in Postgres, and
            // nothing here is attacker-reachable. `fabPartition` comes
            // from `pg_class.relname` via DiscoverFabPartitionsAsync, a
            // constant catalog query, so it can only name a table that
            // already exists; both bounds are invariant-formatted instants.
#pragma warning disable S2077
            await context.Database.ExecuteSqlRawAsync(
                BuildStatement(fabPartition, monthlyTable, fromBound, toBound),
                cancellationToken);
#pragma warning restore S2077
            logger.EnsuredPartition(monthlyTable, fromBound, toBound);
        }

        await transaction.CommitAsync(cancellationToken);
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

    // Invariant: a server culture with another calendar would write another year.
    internal static string MonthSuffix(DateTime month)
        => string.Create(CultureInfo.InvariantCulture, $"_{month:yyyyMM}");

    private static (string Table, string From, string To) Bounds(string fabPartition, DateTime month)
        => ($"{fabPartition}{MonthSuffix(month)}",
            month.ToString("yyyy-MM-01 00:00:00+00", CultureInfo.InvariantCulture),
            month.AddMonths(1).ToString("yyyy-MM-01 00:00:00+00", CultureInfo.InvariantCulture));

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

// Each failure is already logged at Error by the pass; this only says the pass
// as a whole did not finish, so callers need not log the inner exceptions again.
public sealed class EventPartitionRolloverIncompleteException(IEnumerable<Exception> failures)
    : AggregateException("Event partition rollover failed for one or more fabs.", failures);
