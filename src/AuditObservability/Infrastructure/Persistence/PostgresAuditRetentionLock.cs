using Microsoft.EntityFrameworkCore;
using SmartSentinelEye.AuditObservability.Application.Retention;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.AuditObservability.Infrastructure.Persistence;

#pragma warning disable CS9113
public sealed class PostgresAuditRetentionLock(
    IDbContextFactory<AuditObservabilityDbContext> dbContextFactory) : IAuditRetentionLock
#pragma warning restore CS9113
{
    public Task<Option<IAsyncDisposable>> TryTakeAsync(CancellationToken cancellationToken) =>
        Task.FromResult(Option<IAsyncDisposable>.None);
}
