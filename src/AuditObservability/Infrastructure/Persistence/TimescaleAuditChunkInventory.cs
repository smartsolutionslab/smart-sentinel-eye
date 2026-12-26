using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using SmartSentinelEye.AuditObservability.Application.Retention;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.AuditObservability.Infrastructure.Persistence;

/// <summary>
/// Production <see cref="IAuditChunkInventory"/> backed by
/// TimescaleDB's <c>timescaledb_information.chunks</c> view +
/// <c>drop_chunks</c> stored procedure. Each Timescale chunk is
/// surfaced as one <see cref="AuditChunk"/> with its closed/open
/// time range so the archiver can stream just the rows in that
/// window.
/// </summary>
public sealed class TimescaleAuditChunkInventory(
    IDbContextFactory<AuditObservabilityDbContext> dbContextFactory,
    ILogger<TimescaleAuditChunkInventory> logger) : IAuditChunkInventory
{
    public async Task<IReadOnlyList<AuditChunk>> ListChunksOlderThanAsync(
        DateTimeOffset boundary, CancellationToken cancellationToken)
    {
        await using var context =
            await dbContextFactory.CreateDbContextAsync(cancellationToken);

        // `range_end` is exclusive in TimescaleDB's chunk view —
        // a chunk has fully aged out only once it's strictly
        // less than the retention boundary.
        IReadOnlyList<ChunkRow> rows = await context.Database
            .SqlQuery<ChunkRow>(
                $"""
                SELECT
                    chunk_name AS "ChunkName",
                    range_start AS "RangeStart",
                    range_end AS "RangeEnd"
                FROM timescaledb_information.chunks
                WHERE hypertable_name = 'audit_events'
                  AND range_end <= {boundary}
                ORDER BY range_end ASC
                """)
            .ToListAsync(cancellationToken);

        return [.. rows.Select(row => new AuditChunk(
            DeterministicChunkIdentifier(row.ChunkName),
            row.RangeStart,
            row.RangeEnd))];
    }

    public async Task<bool> DropChunkAsync(AuditChunk chunk, int archivedRowCount, CancellationToken cancellationToken)
    {
        Ensure.That(chunk).IsNotNull();

        await using var context =
            await dbContextFactory.CreateDbContextAsync(cancellationToken);

        // Read committed gives the count its own snapshot, taken after the lock, so it sees every insert the lock waited for.
        await using var transaction =
            await context.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        try
        {
            if (!await TryLockAgainstInsertsAsync(context, chunk, cancellationToken))
            {
                logger.ChunkAlreadyDropped(chunk.ChunkIdentifier, chunk.OccurredFrom, chunk.OccurredUntil);
                return true;
            }

            var rowCount = await context.AuditEvents.LongCountAsync(
                auditEvent => auditEvent.OccurredAt >= chunk.OccurredFrom && auditEvent.OccurredAt < chunk.OccurredUntil,
                cancellationToken);
            if (rowCount != archivedRowCount)
            {
                logger.ChunkKeptRowCountChanged(chunk.ChunkIdentifier, rowCount, archivedRowCount);
                return false;
            }

            var dropped = await DropWindowAsync(context, chunk, cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            LogDropped(chunk, dropped);
            return true;
        }
        catch (Exception exception) when (IsLockTimeout(exception))
        {
            logger.ChunkKeptLocked(chunk.ChunkIdentifier);
            return false;
        }
    }

    private static async Task<bool> TryLockAgainstInsertsAsync(
        AuditObservabilityDbContext context, AuditChunk chunk, CancellationToken cancellationToken)
    {
        // Late inserts queue behind each lock request, so the wait bounds how long ingestion can stall on it.
        await context.Database.ExecuteSqlRawAsync("SET LOCAL lock_timeout = '2s'", cancellationToken);

        IReadOnlyList<LockableChunkRow> candidates = await context.Database
            .SqlQuery<LockableChunkRow>(
                $"""
                SELECT
                    chunk_name AS "ChunkName",
                    format('LOCK TABLE %I.%I IN SHARE ROW EXCLUSIVE MODE', chunk_schema, chunk_name) AS "LockStatement"
                FROM timescaledb_information.chunks
                WHERE hypertable_name = 'audit_events'
                  AND range_start = {chunk.OccurredFrom}
                  AND range_end = {chunk.OccurredUntil}
                """)
            .ToListAsync(cancellationToken);

        // A late row after a drop creates a new chunk with the same range and another name; that one is not archived.
        var target = candidates.FirstOrDefault(
            row => DeterministicChunkIdentifier(row.ChunkName) == chunk.ChunkIdentifier);
        if (target is null)
        {
            return false;
        }

        await context.Database.ExecuteSqlRawAsync(target.LockStatement, cancellationToken);
        return true;
    }

    private static async Task<IReadOnlyList<DroppedChunkRow>> DropWindowAsync(
        AuditObservabilityDbContext context, AuditChunk chunk, CancellationToken cancellationToken) =>
        // Both bounds: `older_than` alone would also drop every older chunk.
        await context.Database
            .SqlQuery<DroppedChunkRow>(
                $"""
                SELECT drop_chunks(
                    'audit_events',
                    older_than => {chunk.OccurredUntil},
                    newer_than => {chunk.OccurredFrom})::text AS "ChunkName"
                """)
            .ToListAsync(cancellationToken);

    private void LogDropped(AuditChunk chunk, IReadOnlyList<DroppedChunkRow> dropped)
    {
        if (dropped.Count == 1)
        {
            logger.DroppedChunk(chunk.ChunkIdentifier, dropped[0].ChunkName);
        }
        else
        {
            logger.DroppedMoreThanOneChunk(
                chunk.ChunkIdentifier, dropped.Count, string.Join(", ", dropped.Select(row => row.ChunkName)));
        }
    }

    // EF wraps an error it considers transient, and a lock timeout is one.
    private static bool IsLockTimeout(Exception exception) =>
        (exception as PostgresException ?? exception.InnerException as PostgresException)
            ?.SqlState == PostgresErrorCodes.LockNotAvailable;

    /// <summary>
    /// Stable Guid derived from the Timescale chunk name so the
    /// same chunk surfaces with the same identifier across
    /// retention runs (archive object keys are content-addressed
    /// via this id; we need it deterministic).
    /// </summary>
    private static Guid DeterministicChunkIdentifier(string chunkName)
    {
        var hash = System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(chunkName));
        var guidBytes = new byte[16];
        Array.Copy(hash, guidBytes, 16);
        return new Guid(guidBytes);
    }

    private sealed record ChunkRow(string ChunkName, DateTimeOffset RangeStart, DateTimeOffset RangeEnd);

    private sealed record LockableChunkRow(string ChunkName, string LockStatement);

    private sealed record DroppedChunkRow(string ChunkName);
}
