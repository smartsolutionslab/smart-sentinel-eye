using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.SystemVariables.Infrastructure.Persistence;

public sealed class VariableValueRequestDedupSweepHostedService(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    ILogger<VariableValueRequestDedupSweepHostedService> logger) : BackgroundService
{
    public const int BatchSize = 1_000;

    private static readonly TimeSpan Retention = TimeSpan.FromDays(7);
    private static readonly TimeSpan TickInterval = TimeSpan.FromHours(1);

    // NOW() is the clock seen_at is stamped with. The lower bound skips the index entries earlier batches left behind.
    private const string DeleteExpiredBatchSql =
        """
        DELETE FROM variable_value_request_dedup
        WHERE ctid = ANY (ARRAY(
            SELECT ctid
            FROM variable_value_request_dedup
            WHERE seen_at < NOW() - {0} AND seen_at >= {2}
            ORDER BY seen_at
            LIMIT {1}))
        RETURNING seen_at;
        """;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using PeriodicTimer timer = new(TickInterval, timeProvider);
        try
        {
            await RunOnceSafelyAsync(stoppingToken);

            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await RunOnceSafelyAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // expected on shutdown
        }
    }

    // A failed sweep must not stop the host: this process also handles the hot path's value requests.
    private async Task RunOnceSafelyAsync(CancellationToken cancellationToken)
    {
        try
        {
            await RunOnceAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.ValueRequestDedupSweepFailed(exception);
        }
    }

    public async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        Ensure.That(scopeFactory).IsNotNull();
        Ensure.That(timeProvider).IsNotNull();
        Ensure.That(logger).IsNotNull();

        using var scope = scopeFactory.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<SystemVariablesDbContext>();

        // Batched so no single statement outlives the command timeout or holds a long transaction.
        var swept = 0;
        int deleted;
        var oldestLeft = DateTime.UnixEpoch;
        do
        {
            // Filled from the first deleted row: batches go oldest first, so nothing older than any row of one is left.
            NpgsqlParameter seenAt = new("seen_at", NpgsqlDbType.TimestampTz) { Direction = ParameterDirection.Output };
            deleted = await dbContext.Database.ExecuteSqlRawAsync(
                DeleteExpiredBatchSql,
                [Retention, BatchSize, oldestLeft, seenAt],
                cancellationToken);
            swept += deleted;
            oldestLeft = seenAt.Value as DateTime? ?? oldestLeft;
        }
        while (deleted == BatchSize);

        if (swept > 0)
        {
            logger.SweptExpiredValueRequestDedupRows(swept);
        }
    }
}
