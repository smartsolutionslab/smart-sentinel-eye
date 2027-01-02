using System.Buffers;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MQTTnet;
using SmartSentinelEye.EventIngestion.Application.Ingress;
using SmartSentinelEye.EventIngestion.Domain.DeadLetter;
using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Ingress;

/// <summary>
/// MQTT subscriber for PLC + inference events (spec 006 FR-008).
/// Subscribes to <c>fab/+/+/+</c> at QoS 1, parses each delivery
/// into an <see cref="EventEnvelope"/>, and pushes it onto the
/// shared <see cref="IIngestChannel"/>. The persistence loop drains
/// the channel and runs the dedup + persist + publish.
///
/// <para>
/// Nothing is acknowledged until it is stored or dead-lettered, so the broker's in-flight
/// window bounds what this process holds. Beyond it the broker queues for us up
/// to the limits in <c>mosquitto.conf</c>, then drops.
/// </para>
///
/// <para>
/// Malformed deliveries (bad topic shape, malformed JSON, payload
/// over 64 KB) are captured in the <c>dead_letters</c> table per
/// spec FR-015 — audit-only, no fan-out.
/// </para>
/// </summary>
public sealed class MqttSubscriberHostedService(
    MosquittoConnectionFactory connectionFactory,
    IIngestChannel channel,
    IServiceScopeFactory scopeFactory,
    IClock clock,
    IOptions<MosquittoOptions> options,
    IOptions<IngestRetryOptions> retry,
    IngestProgress progress,
    ILogger<MqttSubscriberHostedService> logger) : IHostedService, IDisposable
{
    private MqttConnection? connection;
    private CancellationTokenSource? loopCancellation;
    private CancellationTokenSource? intake;

    // Copied once: Token throws once the source is disposed.
    private CancellationToken intakeToken;

    private Task? loop;
    private readonly ParseFailureRecorder parseFailures = new(scopeFactory, retry.Value, clock, logger);

    // Deliveries this process rejected without being able to name their plant
    // (FR-012). Interlocked because MQTTnet dispatches handlers concurrently.
    private long unattributableDeadLetters;

    /// <summary>
    /// Attaches the message handler and <b>launches</b> the connect loop —
    /// deliberately without awaiting a first connection.
    ///
    /// <para>
    /// A plain <c>IMqttClient.ConnectAsync</c> throws when the broker is
    /// unreachable, and an exception escaping here does not fail a connection,
    /// it fails the whole host. Awaiting the first connect would therefore put
    /// event-ingestion into <c>FailedToStart</c> because mosquitto was slow —
    /// #2038 again, from the broker's side rather than Keycloak's. The loop
    /// retries on its own and there is nothing here worth waiting for.
    /// </para>
    /// </summary>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        connection = await connectionFactory.CreateAsync(cancellationToken);
        intake = new CancellationTokenSource();
        intakeToken = intake.Token;
        connection.Client.ApplicationMessageReceivedAsync += OnMessageReceived;
        connection.Client.ConnectingAsync += OnConnecting;

        loopCancellation = new CancellationTokenSource();
        loop = new MqttConnectionLoop(
                connection, new MqttBackoff(), TimeProvider.System, options.Value, progress.ListeningChanged, logger)
            .RunAsync(loopCancellation.Token);

        logger.MqttSubscriberStarted(options.Value.SubscribeTopic);
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (connection is null)
        {
            return;
        }

        var stopping = connection.Client;

        // The handler stays attached until the disconnect: MQTTnet acknowledges a delivery that finds none.
        if (intake is not null)
        {
            await intake.CancelAsync();
        }

        if (loopCancellation is not null)
        {
            await loopCancellation.CancelAsync();
        }

        if (loop is not null)
        {
            // The loop swallows its own cancellation; this awaits it so the
            // disconnect below cannot race a connect the loop is still making.
            await loop;
        }

        stopping.ConnectingAsync -= OnConnecting;

        await parseFailures.StopAsync();

        await stopping.TryDisconnectAsync(
            MqttClientDisconnectOptionsReason.NormalDisconnection, "shutting down");
        stopping.ApplicationMessageReceivedAsync -= OnMessageReceived;
        stopping.Dispose();
        loopCancellation?.Dispose();
        intake?.Dispose();

        connection = null;
        loop = null;
        loopCancellation = null;
        intake = null;
        logger.MqttSubscriberStopped();
    }

    /// <summary>
    /// The safety net for a host that disposes without a clean
    /// <see cref="StopAsync"/> — after one, everything here is already null.
    /// </summary>
    public void Dispose()
    {
        parseFailures.Dispose();
        loopCancellation?.Dispose();
        intake?.Dispose();
        connection?.Client.Dispose();
    }

    // MQTTnet's event args carry no token, and a boundary must not be skipped.
    private Task OnConnecting(MqttClientConnectingEventArgs args) =>
        parseFailures.BeginConnectionAsync(CancellationToken.None);

    private async Task OnMessageReceived(MqttApplicationMessageReceivedEventArgs args)
    {
        // Spec 020 FR-001. Returning from this handler used to acknowledge the
        // delivery, which told the broker we had the event before anything had
        // been written — so it discarded its copy, and a failed write or a
        // restart lost an event we had already claimed. The acknowledgement now
        // waits for the write and travels with the envelope.
        args.AutoAcknowledge = false;

        if (intakeToken.IsCancellationRequested)
        {
            return;
        }

        var captured = parseFailures.CurrentConnection;
        var topic = args.ApplicationMessage.Topic;
        var body = Body(args.ApplicationMessage);

        var result = TryParseEnvelope(topic, body);
        if (result.Envelope is null)
        {
            // Recorded, then released, and never released unrecorded. The
            // recorder retries the write itself because the broker resends an
            // unacknowledged delivery only on reconnect.
            await CaptureDeadLetterAsync(
                topic,
                body,
                result.Error ?? "unknown parse failure",
                new MqttDeliveryCompletion(args));

            return;
        }

        // May block only on a full channel, which the broker's in-flight window
        // normally prevents.
        MqttDeliveryCompletion acknowledgement = new(args);
        var delivery = new IngestDelivery(
            result.Envelope,
            new OwnConnectionCompletion(acknowledgement, parseFailures, captured, topic, logger));
        try
        {
            await channel.WriteAsync(delivery, intakeToken);
        }
        catch (OperationCanceledException) when (intakeToken.IsCancellationRequested)
        {
            // Left unacknowledged: the broker keeps the delivery for the next connection.
        }
    }

    /// <summary>
    /// Reports a delivery's outcome by acknowledging it to the broker.
    ///
    /// <para>
    /// Both outcomes acknowledge, and that is deliberate. <c>Stored</c> releases
    /// the sender's copy because we now genuinely have it; <c>Abandoned</c>
    /// releases it because the delivery has been recorded in
    /// <c>dead_letters</c> and QoS 1 would otherwise redeliver it forever,
    /// filling the in-flight window and blocking every event behind it.
    /// </para>
    /// </summary>
    private sealed class MqttDeliveryCompletion(MqttApplicationMessageReceivedEventArgs args)
        : IIngestCompletion
    {
        public Task StoredAsync(CancellationToken cancellationToken) =>
            args.AcknowledgeAsync(cancellationToken);

        public Task AbandonedAsync(CancellationToken cancellationToken) =>
            args.AcknowledgeAsync(cancellationToken);
    }

    /// <summary>
    /// Skips the acknowledgement once the delivering connection has ended. The broker resends the
    /// delivery on the next one, where the stored event is recognised and acknowledged.
    /// </summary>
    private sealed class OwnConnectionCompletion(
        MqttDeliveryCompletion acknowledgement,
        ParseFailureRecorder connections,
        long captured,
        string topic,
        ILogger logger) : IIngestCompletion
    {
        public Task StoredAsync(CancellationToken cancellationToken) =>
            ReleaseAsync(() => acknowledgement.StoredAsync(cancellationToken));

        public Task AbandonedAsync(CancellationToken cancellationToken) =>
            ReleaseAsync(() => acknowledgement.AbandonedAsync(cancellationToken));

        private async Task ReleaseAsync(Func<Task> release)
        {
            if (!await connections.TryReleaseAsync(captured, release))
            {
                logger.DeliveryConnectionEnded(topic);
            }
        }
    }

    /// <summary>
    /// The delivery's bytes as one contiguous block.
    ///
    /// <para>
    /// MQTTnet 5 made <c>PayloadSegment</c> write-only; the readable payload is
    /// a <see cref="ReadOnlySequence{T}"/>, which a broker is free to hand over
    /// in several segments. The overwhelmingly common single-segment case is
    /// passed through without copying, and the rest is flattened rather than
    /// parsed segment-wise — one allocation on a path that would otherwise need
    /// a second JSON reader for a case MQTT payloads under 64 KB do not hit.
    /// </para>
    /// </summary>
    private static ReadOnlyMemory<byte> Body(MqttApplicationMessage message) =>
        message.Payload.IsSingleSegment ? message.Payload.First : message.Payload.ToArray();

    // The only place the stored values are derived. The fab comes from the full
    // topic: a cut topic may have lost the separator that names it.
    internal static UnparseableDelivery ToUnparseableDelivery(string topic, ReadOnlyMemory<byte> body, string error) =>
        new(
            DeliveryTopic.Truncating(topic),
            TryParseFab(topic),
            RawPayload.FromBody(body.Span),
            RejectionReason.Truncating(error));

    internal static ParseResult TryParseEnvelope(string topic, ReadOnlyMemory<byte> body)
    {
        // Topic shape: fab/{fabId}/{source}/{deviceId}
        var segments = topic.Split('/');
        if (segments.Length != 4 || segments[0] != "fab")
        {
            return new ParseResult(null, $"Unexpected MQTT topic shape: '{topic}'.");
        }

        FabIdentifier fab;
        Source source;
        DeviceIdentifier device;
        MqttIngressPayload payload;
        try
        {
            fab = FabIdentifier.From(segments[1]);
            source = Source.From(segments[2]);
            device = DeviceIdentifier.From(segments[3]);

            payload = JsonSerializer.Deserialize<MqttIngressPayload>(body.Span)
                ?? throw new InvalidOperationException("payload is null");
        }
        catch (Exception ex) when (ex is ArgumentException or JsonException or InvalidOperationException)
        {
            return new ParseResult(null, $"envelope parse failed: {ex.Message}");
        }

        var address = new DeliveryAddress(
            Fab: fab,
            Source: source,
            Device: device);

        return ToEnvelope(address, payload);
    }

    private static ParseResult ToEnvelope(DeliveryAddress address, MqttIngressPayload payload)
    {
        var (fab, source, device) = address;

        Payload payloadVo;
        try
        {
            payloadVo = Payload.From(payload.Payload);
        }
        catch (ArgumentException ex)
        {
            return new ParseResult(null, $"payload rejected: {ex.Message}");
        }

        // Guarded like the payload block above and the address/JSON block in
        // TryParseEnvelope. Unguarded, a field the value objects reject threw
        // straight out of the MQTT handler: MQTTnet never ACKed, the broker
        // stalled once its in-flight window filled, and the delivery was never
        // dead-lettered (FR-015) — so one bad message wedged ingestion
        // permanently, because QoS 1 redelivers it forever.
        EventEnvelope envelope;
        try
        {
            envelope = new(
                EventIdentifier.From(payload.EventId),
                fab,
                source,
                device,
                Kind.From(payload.Kind),
                OccurredAt.From(
                    payload.OccurredAt ?? throw new ArgumentException("occurredAt is required and was absent or null.")),
                payloadVo);
        }
        catch (ArgumentException ex)
        {
            return new ParseResult(null, $"envelope rejected: {ex.Message}");
        }

        return new ParseResult(envelope, null);
    }

    private readonly record struct DeliveryAddress(FabIdentifier Fab, Source Source, DeviceIdentifier Device);

    /// <summary>
    /// The plant the delivery address establishes, or <c>null</c> when it
    /// establishes none (spec 018 FR-008, FR-010).
    ///
    /// <para>
    /// The two failure modes are not the same and must not be conflated. A
    /// malformed <em>payload</em> under a well-formed topic — the common case —
    /// has a plant, and its own operators can see it. Only a malformed
    /// <em>address</em> leaves the origin unknown. Treating every rejection as
    /// orphaned would hide the whole list while looking like correct scoping.
    /// </para>
    ///
    /// <para>
    /// Four segments do not by themselves yield a usable fab: the segment may be
    /// present and still not be a legal <see cref="FabIdentifier"/>. So this
    /// attempts the parse and falls back to null rather than assuming.
    /// </para>
    /// </summary>
    private static FabIdentifier? TryParseFab(string topic)
    {
        var segments = topic.Split('/');
        if (segments.Length != 4 || segments[0] != "fab")
        {
            return null;
        }

        try
        {
            return FabIdentifier.From(segments[1]);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private Task CaptureDeadLetterAsync(
        string topic,
        ReadOnlyMemory<byte> body,
        string error,
        IIngestCompletion completion)
    {
        logger.RejectingMqttDelivery(topic, error);

        var delivery = ToUnparseableDelivery(topic, body, error);
        if (delivery.Fab is null)
        {
            // The row is about to become visible to nobody, which is the
            // fail-closed answer but also a real diagnostic gap. The topic and
            // the running count only, never the payload.
            logger.UnattributableDeadLetter(topic, Interlocked.Increment(ref unattributableDeadLetters));
        }

        return parseFailures.RecordAsync(delivery, completion);
    }

    internal sealed record ParseResult(EventEnvelope? Envelope, string? Error);
}
