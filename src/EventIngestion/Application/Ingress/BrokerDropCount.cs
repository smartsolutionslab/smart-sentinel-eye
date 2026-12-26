using System.Diagnostics.Metrics;

namespace SmartSentinelEye.EventIngestion.Application.Ingress;

/// <summary>
/// How many messages the broker has dropped since it started, as the broker itself counts them. Such events never
/// reach this service, so no other <c>sse.ingest.*</c> instrument shows them.
/// </summary>
public sealed class BrokerDropCount : IDisposable
{
    public const string MeterName = "SmartSentinelEye.BrokerDropCount";

    public const string MetricName = "sse.ingest.broker.dropped";

    private const long NothingHeard = -1;

    private readonly Meter meter = new(MeterName);
    private long total = NothingHeard;

    public BrokerDropCount()
    {
        meter.CreateObservableCounter(
            name: MetricName,
            observeValues: Observe,
            unit: "{message}",
            description: "Messages the MQTT broker dropped because a client's queue was full, since the broker started.");
    }

    /// <summary>Takes the broker's own running total. It starts again at zero when the broker restarts.</summary>
    public void Report(long brokerTotal) => Volatile.Write(ref total, brokerTotal);

    public void Dispose() => meter.Dispose();

    // Silent until the broker has been heard: a zero would claim that nothing was dropped.
    private IEnumerable<Measurement<long>> Observe()
    {
        var current = Volatile.Read(ref total);
        return current == NothingHeard ? [] : [new Measurement<long>(current)];
    }
}
