using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Logging;

namespace SmartSentinelEye.AuditObservability.Infrastructure;

[ExcludeFromCodeCoverage]
internal static partial class Log
{
    [LoggerMessage(Level = LogLevel.Information, Message = "Audit chunk {ChunkIdentifier} already archived at {ObjectKey}; skipping upload.")]
    public static partial void ChunkAlreadyArchived(this ILogger logger, Guid chunkIdentifier, string objectKey);

    [LoggerMessage(Level = LogLevel.Information, Message = "Archived audit chunk {ChunkIdentifier} ({RowCount} rows) to {ObjectKey}.")]
    public static partial void ArchivedAuditChunk(this ILogger logger, Guid chunkIdentifier, int rowCount, string objectKey);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The archive of audit chunk {ChunkIdentifier} at {ObjectKey} holds {ArchivedRowCount} rows, the database {RowCount}. Both stay as they are until a person decides.")]
    public static partial void ArchiveHoldsMore(this ILogger logger, Guid chunkIdentifier, string objectKey, long archivedRowCount, long rowCount);

    [LoggerMessage(Level = LogLevel.Information, Message = "Dropped audit chunk {ChunkIdentifier} ({ChunkName}) from TimescaleDB.")]
    public static partial void DroppedChunk(this ILogger logger, Guid chunkIdentifier, string chunkName);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Audit chunk {ChunkIdentifier} ({OccurredFrom} - {OccurredUntil}) was already dropped from TimescaleDB.")]
    public static partial void ChunkAlreadyDropped(this ILogger logger, Guid chunkIdentifier, DateTimeOffset occurredFrom, DateTimeOffset occurredUntil);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Audit chunk {ChunkIdentifier} holds {RowCount} rows but {ArchivedRowCount} were archived; keeping it, the next sweep archives it again.")]
    public static partial void ChunkKeptRowCountChanged(this ILogger logger, Guid chunkIdentifier, long rowCount, int archivedRowCount);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Audit chunk {ChunkIdentifier} is in use and could not be locked in time; keeping it for the next sweep.")]
    public static partial void ChunkKeptLocked(this ILogger logger, Guid chunkIdentifier);

    [LoggerMessage(Level = LogLevel.Error, Message = "Dropping audit chunk {ChunkIdentifier} removed {Count} TimescaleDB chunks instead of exactly one: {ChunkNames}. The drop has already committed; this indicates the chunk window no longer isolates a single chunk.")]
    public static partial void DroppedMoreThanOneChunk(this ILogger logger, Guid chunkIdentifier, int count, string chunkNames);

    [LoggerMessage(Level = LogLevel.Information, Message = "Applying AuditObservability EF Core migrations.")]
    public static partial void ApplyingMigrations(this ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "AuditObservability migrations applied.")]
    public static partial void MigrationsApplied(this ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Audit URL redaction dry run: examined {Examined} stored camera rows; {RegisteredCount} registered, {AddressChangedCount} address-changed and {RetiredCount} retired rows still carry more than their origin (oldest {Oldest}, newest {Newest}). No row was changed. Applying is irreversible; set the AuditUrlRedactionApply parameter to true to apply.")]
    public static partial void UrlRedactionDryRun(this ILogger logger, int examined, int registeredCount, int addressChangedCount, int retiredCount, DateTimeOffset? oldest, DateTimeOffset? newest);

    [LoggerMessage(Level = LogLevel.Information, Message = "Audit URL redaction applied: examined {Examined} stored camera rows; {CountBefore} were unredacted, {Rewritten} rewritten, {CountAfter} remain. Rewritten events: {RewrittenEventIdentifiers}.")]
    public static partial void UrlRedactionApplied(this ILogger logger, int examined, int countBefore, int rewritten, int countAfter, string rewrittenEventIdentifiers);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The lock for archiving audit rows could not be given back. Its database session was probably lost, and the lock with it.")]
    public static partial void RetentionLockSessionLost(this ILogger logger, Exception exception);
}
