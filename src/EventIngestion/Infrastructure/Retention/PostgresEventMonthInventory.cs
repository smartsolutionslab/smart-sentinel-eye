using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using SmartSentinelEye.EventIngestion.Application.Retention;
using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.EventIngestion.Infrastructure.Persistence;
using SmartSentinelEye.Shared.Contracts.EventIngestion;
using SmartSentinelEye.Shared.CQRS;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Retention;

public sealed class PostgresEventMonthInventory(
    EventIngestionDbContext context,
    IEventBus events,
    ITransactionalCommit transactionalCommit,
    ILogger<PostgresEventMonthInventory> logger) : IEventMonthInventory
{
    // A drop that queues behind a reader blocks every insert on the fab behind it (constitution IV).
    // The limit counts for each lock, and the drop takes two: the fab's table and the month's.
    private const string SetLockTimeout = "SET LOCAL lock_timeout = '50ms'";

    // Fab and bounds come from the catalog: a table's name proves neither. The bounds are printed and
    // read back in one session, so its time zone does not matter.
    private const string MonthPartitions = """
        SELECT quote_ident(space.nspname) || '.' || quote_ident(leaf.relname) AS "QualifiedName",
               substring(pg_get_expr(fab.relpartbound, fab.oid) FROM '^FOR VALUES IN \(''([a-z][a-z0-9-]{{1,31}})''\)$') AS "Fab",
               substring(pg_get_expr(leaf.relpartbound, leaf.oid) FROM 'FROM \(''([^'']+)''\)')::timestamptz AS "From",
               substring(pg_get_expr(leaf.relpartbound, leaf.oid) FROM 'TO \(''([^'']+)''\)')::timestamptz AS "Until"
        FROM pg_inherits fabs
        JOIN pg_class fab ON fab.oid = fabs.inhrelid
        JOIN pg_inherits leaves ON leaves.inhparent = fab.oid
        JOIN pg_class leaf ON leaf.oid = leaves.inhrelid
        JOIN pg_namespace space ON space.oid = leaf.relnamespace
        WHERE fabs.inhparent = 'events'::regclass
        """;

    public async Task<IReadOnlyList<EventMonth>> ListAsync(CancellationToken cancellationToken)
    {
        List<EventMonth> months = [];
        foreach (var row in await ReadPartitionsAsync(cancellationToken))
        {
            if (MonthOf(row) is { } month)
            {
                months.Add(month);
            }
            else
            {
                logger.EventPartitionSkipped(row.QualifiedName);
            }
        }

        return months;
    }

    public async Task<EventMonthRemoval> RemoveAsync(
        EventMonth month,
        Option<EventMonthArchivedV1> announcement,
        CancellationToken cancellationToken)
    {
        Ensure.That(month).IsNotNull();

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await context.Database.ExecuteSqlRawAsync(SetLockTimeout, cancellationToken);

        var partition = (await ReadPartitionsAsync(cancellationToken)).Find(row => MonthOf(row) == month);
        if (partition is null)
        {
            return EventMonthRemoval.AlreadyGone;
        }

        // Before the drop, so that the lock is held no longer than the commit takes.
        if (announcement.HasValue)
        {
            await events.PublishAsync(announcement.Value, cancellationToken);
        }

        try
        {
            // A table name cannot be a parameter. This one is read from the catalog and quoted there.
#pragma warning disable S2077, EF1002
            await context.Database.ExecuteSqlRawAsync($"DROP TABLE {partition.QualifiedName}", cancellationToken);
#pragma warning restore S2077, EF1002
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.LockNotAvailable)
        {
            return EventMonthRemoval.Blocked;
        }

        // Commits the transaction opened above, then sends.
        await transactionalCommit.CommitAsync(cancellationToken);
        return EventMonthRemoval.Removed;
    }

    private async Task<List<PartitionRow>> ReadPartitionsAsync(CancellationToken cancellationToken) =>
        await context.Database.SqlQueryRaw<PartitionRow>(MonthPartitions).ToListAsync(cancellationToken);

    // Null for anything that is not one fab's calendar month in UTC.
    private static EventMonth? MonthOf(PartitionRow row) =>
        row is { Fab: { } fab, From: { } start, Until: { } until } && IsStartOfMonth(start) && until == start.AddMonths(1)
            ? new EventMonth(FabIdentifier.From(fab), DateOnly.FromDateTime(start.UtcDateTime))
            : null;

    private static bool IsStartOfMonth(DateTimeOffset instant) =>
        instant.UtcDateTime is { Day: 1 } utc && utc.TimeOfDay == TimeSpan.Zero;

    private sealed record PartitionRow(string QualifiedName, string? Fab, DateTimeOffset? From, DateTimeOffset? Until);
}
