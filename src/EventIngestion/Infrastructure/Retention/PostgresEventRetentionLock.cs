using SmartSentinelEye.EventIngestion.Application.Retention;
using SmartSentinelEye.EventIngestion.Infrastructure.Persistence;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Retention;

public sealed class PostgresEventRetentionLock(EventIngestionDbContext context) : IEventRetentionLock
{
    public Task<Option<IAsyncDisposable>> TryTakeAsync(CancellationToken cancellationToken) =>
        Task.FromResult(Option<IAsyncDisposable>.Some(context));
}
