using System.Diagnostics;
using System.Threading.Channels;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.EventIngestion.Application.Ingress;

/// <summary>
/// Bounded channel buffering deliveries between the broker ingress and the
/// persistence loop (spec 006 FR-021). 5 000 slots per instance.
/// <c>FullMode = Wait</c> (ADR-0175) — <see cref="WriteAsync"/> blocks the
/// caller rather than dropping. It is a backstop, not the brake: the MQTT
/// handler is the only writer and the channel holds only unacknowledged
/// deliveries, so the broker's 2 000-delivery in-flight window normally stops
/// deliveries before 5 000 slots fill; reconnects that stack redeliveries can
/// still fill it. A blocked write's wait is reported through
/// <see cref="IngestChannelSaturation"/>.
///
/// <para>
/// Single reader, so per-source order is preserved end to end: the broker
/// delivers in order, the channel is FIFO, and one loop drains it. Spec 020
/// batches that drain but does not add a second reader — the batch is committed
/// in order, so the guarantee survives.
/// </para>
/// </summary>
public sealed class BoundedIngestChannel : IIngestChannel
{
    public const int DefaultCapacity = 5_000;

    private readonly Channel<IngestDelivery> channel;
    private long lastWriteTimestamp;

    public BoundedIngestChannel() : this(DefaultCapacity) { }

    public BoundedIngestChannel(int capacity)
    {
        channel = Channel.CreateBounded<IngestDelivery>(new BoundedChannelOptions(capacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false,
        });
        lastWriteTimestamp = Stopwatch.GetTimestamp();
    }

    public int CurrentDepth => channel.Reader.Count;

    /// <summary>
    /// Seconds since this instance's last completed write, read fresh on
    /// every call. Backs <see cref="IngestChannelSaturation"/>'s
    /// time-since-last-write gauge (#2863) — internal because nothing outside
    /// that gauge callback needs it.
    /// </summary>
    internal double SecondsSinceLastWrite =>
        Stopwatch.GetElapsedTime(Interlocked.Read(ref lastWriteTimestamp)).TotalSeconds;

    public async ValueTask WriteAsync(IngestDelivery delivery, CancellationToken cancellationToken)
    {
        Ensure.That(delivery).IsNotNull();

        // TryWrite ignores the token, unlike the WriteAsync this replaces on
        // the non-blocking path — so an already-cancelled token is checked
        // explicitly here to keep that case throwing exactly as it did
        // before.
        cancellationToken.ThrowIfCancellationRequested();

        // TryWrite is the non-blocking attempt: if a slot is free, this is
        // the entire method, and nothing times a write that never blocked.
        // Only a full channel falls through to WriteAsync below, which is
        // the one case ADR-0175's instrument exists to measure.
        if (channel.Writer.TryWrite(delivery))
        {
            Interlocked.Exchange(ref lastWriteTimestamp, Stopwatch.GetTimestamp());
            return;
        }

        var start = Stopwatch.GetTimestamp();
        await channel.Writer.WriteAsync(delivery, cancellationToken);
        IngestChannelSaturation.RecordBlocked(Stopwatch.GetElapsedTime(start));
        Interlocked.Exchange(ref lastWriteTimestamp, Stopwatch.GetTimestamp());
    }

    public async Task<IReadOnlyList<IngestDelivery>> ReadBatchAsync(
        int maximum, CancellationToken cancellationToken)
    {
        Ensure.That(maximum).AtLeast(1);

        // Waits for the first, then takes whatever else is already queued up to
        // the limit. Never waits *for* a batch to fill: a lone event at 3 a.m.
        // must not sit here until a second one arrives, which would spend the
        // latency budget on an optimisation for a load that is not happening.
        if (!await channel.Reader.WaitToReadAsync(cancellationToken))
        {
            return [];
        }

        List<IngestDelivery> batch = [];
        while (batch.Count < maximum && channel.Reader.TryRead(out var delivery))
        {
            batch.Add(delivery);
        }

        return batch;
    }

    public async Task<bool> WaitForArrivalAsync(CancellationToken cancellationToken) =>
        await channel.Reader.WaitToReadAsync(cancellationToken);

    public IReadOnlyList<IngestDelivery> TakeAvailable(int maximum)
    {
        Ensure.That(maximum).AtLeast(0);

        List<IngestDelivery> available = [];
        while (available.Count < maximum && channel.Reader.TryRead(out var delivery))
        {
            available.Add(delivery);
        }

        return available;
    }
}
