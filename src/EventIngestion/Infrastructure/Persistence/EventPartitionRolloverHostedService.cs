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

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _ = (roll, timeProvider, logger, stoppingToken);
        throw new NotImplementedException();
    }
}
