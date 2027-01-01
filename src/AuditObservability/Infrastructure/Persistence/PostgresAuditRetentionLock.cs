using Microsoft.EntityFrameworkCore;
using SmartSentinelEye.AuditObservability.Application.Retention;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.AuditObservability.Infrastructure.Persistence;

/// <summary>
/// An advisory lock of the database session, so it ends with the process as well. The connection
/// stays open while the lock is held.
/// </summary>
public sealed class PostgresAuditRetentionLock(
    IDbContextFactory<AuditObservabilityDbContext> dbContextFactory) : IAuditRetentionLock
{
    public async Task<Option<IAsyncDisposable>> TryTakeAsync(CancellationToken cancellationToken)
    {
        var context = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        try
        {
            await context.Database.OpenConnectionAsync(cancellationToken);
            var taken = await context.Database
                .SqlQuery<bool>($"SELECT pg_try_advisory_lock(hashtextextended('audit-observability retention', 0)) AS \"Value\"")
                .SingleAsync(cancellationToken);
            if (taken)
            {
                return Option<IAsyncDisposable>.Some(new Held(context));
            }
        }
        catch
        {
            await context.DisposeAsync();
            throw;
        }

        await context.DisposeAsync();
        return Option<IAsyncDisposable>.None;
    }

    private sealed class Held(AuditObservabilityDbContext context) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            await using (context)
            {
                // A connection returned to the pool keeps its session, and with it the lock.
                await context.Database.ExecuteSqlAsync(
                    $"SELECT pg_advisory_unlock(hashtextextended('audit-observability retention', 0))");
            }
        }
    }
}
