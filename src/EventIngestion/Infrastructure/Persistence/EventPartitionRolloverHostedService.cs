using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Persistence;

public sealed class EventPartitionRolloverHostedService : BackgroundService
{
    internal static readonly TimeSpan TickInterval = TimeSpan.FromDays(1);

    private readonly Func<DateTimeOffset, CancellationToken, Task> roll;
    private readonly TimeProvider timeProvider;
    private readonly ILogger logger;

    public EventPartitionRolloverHostedService(
        EventPartitionRollover rollover,
        TimeProvider timeProvider,
        ILogger<EventPartitionRolloverHostedService> logger)
        : this(rollover.RollAsync, timeProvider, logger)
    {
    }

    internal EventPartitionRolloverHostedService(
        Func<DateTimeOffset, CancellationToken, Task> roll,
        TimeProvider timeProvider,
        ILogger logger)
    {
        this.roll = roll;
        this.timeProvider = timeProvider;
        this.logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // StartAsync must not wait on the database: the yield lets it return
        // before the first pass runs.
        await Task.Yield();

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

    // A failed pass must not stop the host; the next day tries again.
    private async Task RunOnceSafelyAsync(CancellationToken cancellationToken)
    {
        try
        {
            await roll(timeProvider.GetUtcNow(), cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (EventPartitionRolloverIncompleteException exception)
        {
            logger.EventPartitionRolloverIncomplete(exception.InnerExceptions.Count);
        }
        catch (Exception exception)
        {
            logger.EventPartitionRolloverFailed(exception);
        }
    }
}
