using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SmartSentinelEye.EventIngestion.Application.Retention;
using SmartSentinelEye.EventIngestion.Infrastructure.Persistence;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Retention;

/// <summary>
/// An advisory lock of the database session, so it ends with the process as well. The connection
/// stays open while the lock is held.
/// </summary>
public sealed class PostgresEventRetentionLock(
    EventIngestionDbContext context,
    ILogger<PostgresEventRetentionLock> logger) : IEventRetentionLock
{
    public async Task<Option<IAsyncDisposable>> TryTakeAsync(CancellationToken cancellationToken)
    {
        await context.Database.OpenConnectionAsync(cancellationToken);
        var taken = await context.Database
            .SqlQuery<bool>($"SELECT pg_try_advisory_lock(hashtextextended('event-ingestion retention', 0)) AS \"Value\"")
            .SingleAsync(cancellationToken);
        if (taken)
        {
            return Option<IAsyncDisposable>.Some(new Held(context, logger));
        }

        await context.Database.CloseConnectionAsync();
        return Option<IAsyncDisposable>.None;
    }

    private sealed class Held(EventIngestionDbContext context, ILogger logger) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            try
            {
                // A connection returned to the pool keeps its session, and with it the lock.
                await context.Database.ExecuteSqlAsync(
                    $"SELECT pg_advisory_unlock(hashtextextended('event-ingestion retention', 0))");
            }
            catch (DbException exception)
            {
                // A lost session has given the lock up already. Thrown, this would hide how the run ended.
                logger.RetentionLockSessionLost(exception);
            }

            await context.Database.CloseConnectionAsync();
        }
    }
}
