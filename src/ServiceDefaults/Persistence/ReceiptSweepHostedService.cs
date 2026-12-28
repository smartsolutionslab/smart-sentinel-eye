using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.ServiceDefaults.Persistence;

/// <summary>A table whose rows expire, the column that says when each was written, how long one is kept, and which rows may expire.</summary>
public sealed record ReceiptTable(
    string Table,
    string WrittenAtColumn,
    TimeSpan Retention,
    string MayExpireSql = "TRUE");

/// <summary>Deletes the rows of a context's table that are older than their retention, once at start and then hourly.</summary>
public abstract class ReceiptSweepHostedService<TDbContext>(
    ReceiptTable receipts,
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    ILogger logger) : BackgroundService
    where TDbContext : DbContext
{
    public const int BatchSize = 1_000;

    // NOW() is the clock the receipts are stamped with. The lower bound skips the index entries earlier batches left behind.
    private readonly string deleteExpiredBatchSql =
        $$"""
        DELETE FROM {{receipts.Table}}
        WHERE ctid = ANY (ARRAY(
            SELECT ctid
            FROM {{receipts.Table}}
            WHERE {{receipts.WrittenAtColumn}} < NOW() - {0} AND {{receipts.WrittenAtColumn}} >= {2}
                AND ({{receipts.MayExpireSql}})
            ORDER BY {{receipts.WrittenAtColumn}}
            LIMIT {1}))
        RETURNING {{receipts.WrittenAtColumn}};
        """;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using PeriodicTimer timer = new(TimeSpan.FromHours(1), timeProvider);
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

    // A failed sweep must not stop the host: the process also handles the messages the receipts are for.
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
            logger.ReceiptSweepFailed(exception, receipts.Table);
        }
    }

    public async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        Ensure.That(scopeFactory).IsNotNull();
        Ensure.That(timeProvider).IsNotNull();
        Ensure.That(logger).IsNotNull();

        using var scope = scopeFactory.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<TDbContext>();

        // Batched so no single statement outlives the command timeout or holds a long transaction.
        var swept = 0;
        int deleted;
        var oldestLeft = DateTime.UnixEpoch;
        do
        {
            // Filled from the first deleted row: batches go oldest first, so nothing older than any row of one is left.
            NpgsqlParameter writtenAt = new(receipts.WrittenAtColumn, NpgsqlDbType.TimestampTz) { Direction = ParameterDirection.Output };
            deleted = await dbContext.Database.ExecuteSqlRawAsync(
                deleteExpiredBatchSql,
                [receipts.Retention, BatchSize, oldestLeft, writtenAt],
                cancellationToken);
            swept += deleted;
            oldestLeft = writtenAt.Value as DateTime? ?? oldestLeft;
        }
        while (deleted == BatchSize);

        if (swept > 0)
        {
            logger.SweptExpiredReceipts(swept, receipts.Table, receipts.Retention);
        }
    }
}
