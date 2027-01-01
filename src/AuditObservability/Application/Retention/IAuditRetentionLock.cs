using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.AuditObservability.Application.Retention;

/// <summary>
/// Lets one process at a time archive and drop. During a rollout the old and the new one overlap, and one
/// could write an older reading of a chunk over the archive after the other has dropped the chunk.
/// </summary>
public interface IAuditRetentionLock
{
    /// <summary>Holds the lock until the result is disposed. None when another process has it.</summary>
    Task<Option<IAsyncDisposable>> TryTakeAsync(CancellationToken cancellationToken);
}
