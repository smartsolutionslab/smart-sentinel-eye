using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Logging;
using SmartSentinelEye.AuditObservability.Domain.AuditEvent;

namespace SmartSentinelEye.AuditObservability.Application;

[ExcludeFromCodeCoverage]
internal static partial class Log
{
    [LoggerMessage(Level = LogLevel.Debug, Message = "Audited {EventKind} {EventIdentifier} (resource: {ResourceKind}/{ResourceIdentifier}).")]
    public static partial void Audited(this ILogger logger, string eventKind, EventIdentifier eventIdentifier, string resourceKind, string resourceIdentifier);

    [LoggerMessage(Level = LogLevel.Information, Message = "Audit retention worker started with window {Window} and tick interval {Interval}.")]
    public static partial void RetentionWorkerStarted(this ILogger logger, TimeSpan window, TimeSpan interval);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No audit archive is configured, so audit rows past their retention stay in the database.")]
    public static partial void AuditRetentionWithoutArchive(this ILogger logger);

    [LoggerMessage(Level = LogLevel.Error, Message = "The access to the audit archive is set wrongly, so audit rows past their retention stay in the database until it is corrected and the service restarted.")]
    public static partial void AuditArchiveSetWrongly(this ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "Another process is archiving audit rows. This one tries again within the hour.")]
    public static partial void AuditRetentionRunsElsewhere(this ILogger logger);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Retention sweep at {Boundary}: no chunks past the boundary.")]
    public static partial void RetentionSweepNoChunks(this ILogger logger, DateTimeOffset boundary);

    [LoggerMessage(Level = LogLevel.Information, Message = "Retention sweep at {Boundary}: {ChunkCount} chunk(s) to archive.")]
    public static partial void RetentionSweepChunksToArchive(this ILogger logger, DateTimeOffset boundary, int chunkCount);

    [LoggerMessage(Level = LogLevel.Information, Message = "Archived chunk {ChunkIdentifier} ({RowCount} rows, already-archived={AlreadyArchived}) to {ObjectKey}.")]
    public static partial void ArchivedChunk(this ILogger logger, Guid chunkIdentifier, int rowCount, bool alreadyArchived, string objectKey);

    [LoggerMessage(Level = LogLevel.Error, Message = "Failed to archive chunk {ChunkIdentifier}; leaving it in place for the next sweep.")]
    public static partial void ArchiveChunkFailed(this ILogger logger, Exception exception, Guid chunkIdentifier);

    [LoggerMessage(Level = LogLevel.Error, Message = "Retention sweep failed; the worker keeps running and retries within the hour.")]
    public static partial void RetentionSweepFailed(this ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "Retention sweep interrupted by shutdown; the next start continues it.")]
    public static partial void RetentionSweepInterrupted(this ILogger logger, Exception exception);
}
