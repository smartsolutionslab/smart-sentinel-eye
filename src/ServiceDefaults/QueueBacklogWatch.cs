using System.Diagnostics.Metrics;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using Wolverine.Configuration;
using Wolverine.RabbitMQ.Internal;
using Wolverine.Runtime;

namespace SmartSentinelEye.ServiceDefaults;

/// <summary>
/// Measures how many messages wait in the queues this service listens to, and warns while a queue
/// does not keep up. Not a health check: nothing polls those, and ADR-0154 keeps the broker off them.
/// </summary>
public sealed class QueueBacklogWatch : BackgroundService
{
    /// <summary>Registered in <c>Extensions.ConfigureOpenTelemetry</c>; an unregistered meter records nothing.</summary>
    public const string MeterName = "SmartSentinelEye.QueueBacklog";

    public const string MetricName = "sse.queue.depth";

    /// <summary>
    /// About five seconds of work for the slowest listener, and less than one for the others.
    /// </summary>
    public const long ConcerningDepth = 1_000;

    /// <summary>One long reading is a burst; a queue that is still long at the next one is a backlog.</summary>
    public const int ConcerningReadings = 2;

    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(15);

    public static readonly TimeSpan RepeatWarningAfter = TimeSpan.FromMinutes(5);

    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(5);

    private static readonly IReadOnlyDictionary<string, long> NoDepths = new Dictionary<string, long>(StringComparer.Ordinal);

    private readonly Func<CancellationToken, Task<IReadOnlyDictionary<string, long>>> readDepths;
    private readonly TimeProvider clock;
    private readonly ILogger<QueueBacklogWatch> logger;
    private readonly Meter meter = new(MeterName);
    private readonly Dictionary<string, Backlog> backlogs = [with(StringComparer.Ordinal)];
    private volatile IReadOnlyDictionary<string, long> latest = NoDepths;
    private bool unreadable;

    public QueueBacklogWatch(IWolverineRuntime runtime, TimeProvider clock, ILogger<QueueBacklogWatch> logger)
        : this(cancellationToken => ReadDepthsAsync(runtime, cancellationToken), clock, logger)
    {
    }

    internal QueueBacklogWatch(
        Func<CancellationToken, Task<IReadOnlyDictionary<string, long>>> readDepths,
        TimeProvider clock,
        ILogger<QueueBacklogWatch> logger)
    {
        this.readDepths = readDepths;
        this.clock = clock;
        this.logger = logger;

        meter.CreateObservableGauge(
            name: MetricName,
            observeValues: () => latest.Select(
                reading => new Measurement<long>(reading.Value, new KeyValuePair<string, object?>("queue", reading.Key))),
            unit: "{message}",
            description: "How many messages wait in a queue this service listens to.");
    }

    public override void Dispose()
    {
        meter.Dispose();
        base.Dispose();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using PeriodicTimer timer = new(Interval, clock);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await MeasureAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // expected on shutdown
        }
    }

    internal async Task MeasureAsync(CancellationToken cancellationToken)
    {
        IReadOnlyDictionary<string, long> depths;
        try
        {
            depths = await readDepths(cancellationToken).WaitAsync(ReadTimeout, clock, cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            // Whatever went wrong, a failed measurement must not stop the service it watches.
            latest = NoDepths;
            ReportUnreadable(exception);
            return;
        }

        unreadable = false;
        latest = depths;
        foreach ((var queue, var depth) in depths)
        {
            Judge(queue, depth);
        }
    }

    private void ReportUnreadable(Exception exception)
    {
        if (!unreadable)
        {
            logger.QueueDepthsUnreadable(exception);
        }

        unreadable = true;
    }

    private void Judge(string queue, long depth)
    {
        if (depth < ConcerningDepth)
        {
            if (backlogs.Remove(queue, out var drained) && drained.WarnedAt is not null)
            {
                logger.QueueCaughtUp(queue, depth);
            }

            return;
        }

        var (readings, warnedAt) = backlogs.GetValueOrDefault(queue, new Backlog(0, null));
        readings++;

        var now = clock.GetUtcNow();
        if (readings >= ConcerningReadings && (warnedAt is not { } last || now - last >= RepeatWarningAfter))
        {
            logger.QueueNotKeepingUp(queue, depth);
            warnedAt = now;
        }

        backlogs[queue] = new Backlog(readings, warnedAt);
    }

    private static async Task<IReadOnlyDictionary<string, long>> ReadDepthsAsync(
        IWolverineRuntime runtime,
        CancellationToken cancellationToken)
    {
        Dictionary<string, long> depths = [with(StringComparer.Ordinal)];

        // OfType, not GetOrCreate: a measurement must not create a transport the host never configured.
        var transport = runtime.Options.Transports.OfType<RabbitMqTransport>().FirstOrDefault();
        if (transport is null)
        {
            return depths;
        }

        // System queues carry Wolverine's own replies under a new name per process.
        var listened = transport.Queues
            .Where(queue => queue.IsListener && queue.Role == EndpointRole.Application)
            .Select(queue => queue.QueueName)
            .ToList();

        await transport.WithAdminChannelAsync(
            async channel =>
            {
                foreach (var queue in listened)
                {
                    depths[queue] = await channel.MessageCountAsync(queue, cancellationToken);
                }
            });

        return depths;
    }

    private sealed record Backlog(int Readings, DateTimeOffset? WarnedAt);
}
