using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SmartSentinelEye.AuditObservability.Application.Retention;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.AuditObservability.Infrastructure.Persistence;

/// <summary>
/// An advisory lock of the database session, so it ends with the process as well. The connection
/// stays open while the lock is held.
/// </summary>
public sealed class PostgresAuditRetentionLock(
    IDbContextFactory<AuditObservabilityDbContext> dbContextFactory,
    ILogger<PostgresAuditRetentionLock> logger) : IAuditRetentionLock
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
                return Option<IAsyncDisposable>.Some(new Held(context, logger));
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

    private sealed class Held(AuditObservabilityDbContext context, ILogger logger) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            await using (context)
            {
                try
                {
                    // A connection returned to the pool keeps its session, and with it the lock.
                    await context.Database.ExecuteSqlAsync(
                        $"SELECT pg_advisory_unlock(hashtextextended('audit-observability retention', 0))");
                }
                catch (DbException exception)
                {
                    // A lost session has given the lock up already. Thrown, this would hide how the run ended.
                    logger.RetentionLockSessionLost(exception);
                }
            }
        }
    }
}
