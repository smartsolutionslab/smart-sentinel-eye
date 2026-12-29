using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.EventIngestion.Application.Retention;

/// <summary>
/// Lets one process at a time archive and remove. During a rollout the old and the new one overlap,
/// and one could rewrite a day while the other removes its month.
/// </summary>
public interface IEventRetentionLock
{
    /// <summary>Holds the lock until the result is disposed. None when another process has it.</summary>
    Task<Option<IAsyncDisposable>> TryTakeAsync(CancellationToken cancellationToken);
}
