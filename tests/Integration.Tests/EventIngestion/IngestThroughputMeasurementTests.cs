using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MQTTnet;
using MQTTnet.Formatter;
using MQTTnet.Protocol;
using SmartSentinelEye.Integration.Tests.AuditObservability;
using SmartSentinelEye.Integration.Tests.Builders.EventIngestion;
using SmartSentinelEye.Integration.Tests.Fixtures;
using SmartSentinelEye.Shared.Contracts.EventIngestion;

namespace SmartSentinelEye.Integration.Tests.EventIngestion;

/// <summary>
/// Spec 020 T022–T024 — quickstart step 5. The requirement most likely to be
/// broken quietly, and the one the spec insists is measured rather than argued.
///
/// <para>
/// Three numbers from one run, because they are three properties of the same
/// load and measuring them separately would let each be read at a different
/// pressure: sustained throughput (FR-010, SC-005), arrival-to-visible latency
/// against the ≤ 200 ms leg of the end-to-end budget (FR-012, SC-006,
/// constitution §IV), and per-source ordering under that load (FR-011).
/// </para>
///
/// <para>
/// It <b>reports</b> and asserts almost nothing. The first version asserted that
/// every published event had landed, which meant the run died at the first
/// number and the other two — the ones that say <i>how</i> it is slow — were
/// never taken. Whether a rate is acceptable is a judgement for the verification
/// note, against the same measurement taken before the feature; what the test
/// owes is the figure. Ordering is the exception: an inversion is wrong at any
/// rate.
/// </para>
///
/// <para>
/// The drain is timed to completion rather than sampled over a fixed window.
/// A window was wrong in exactly the case that matters most: when ingest keeps
/// up, the window opens on an already-empty backlog and reports a rate of zero
/// for a system that was never behind.
/// </para>
///
/// <para>
/// Excluded from CI by its category. A saturating burst on a shared runner
/// measures the runner, and a number that measures the runner would be quoted
/// as if it measured this code.
/// </para>
/// </summary>
[Collection(AspireCollection.Name)]
[Trait("Category", "Measurement")]
public class IngestThroughputMeasurementTests(AspireFixture aspire, ITestOutputHelper output)
{
    private const string SimulatorClientId = "scenario-simulator";
    private const string SimulatorClientSecret = "dev-only-scenario-simulator-secret";

    /// <summary>Spec 006 sized this path for this rate.</summary>
    private const int TargetRatePerSecond = 5_000;
    private const int DurationSeconds = 30;

    /// <summary>
    /// How many publishing clients. Eight offered only ~270/s: each client
    /// waits for its own acknowledgement before sending the next, so the
    /// offered rate is the number of clients divided by the round trip, and
    /// eight of them measured the harness rather than ingest. They stay
    /// sequential per client — that is what makes the per-source ordering check
    /// meaningful — so the fix is more of them.
    /// </summary>
    private const int Publishers = 40;

    /// <summary>How long the drain may keep going after the burst is in.</summary>
    private static readonly TimeSpan DrainLimit = TimeSpan.FromMinutes(10);

    /// <summary>The leg of the end-to-end budget this path spends.</summary>
    private static readonly TimeSpan EventToStateBudget = TimeSpan.FromMilliseconds(200);

    [Fact]
    public async Task Measure_sustained_rate_latency_and_order()
    {
        var kind = $"Load{Guid.CreateVersion7():N}"[..20];
        var perPublisher = TargetRatePerSecond * DurationSeconds / Publishers;

        var sinceFirstPublish = Stopwatch.StartNew();
        var publishing = Stopwatch.StartNew();
        var offered = await PublishConcurrentlyAsync(kind, perPublisher);
        publishing.Stop();

        output.WriteLine(
            $"T022 offered  : {offered} events in {publishing.Elapsed.TotalSeconds:F1}s "
            + $"= {offered / publishing.Elapsed.TotalSeconds:F0}/s "
            + $"(target {TargetRatePerSecond}/s for {DurationSeconds}s)");

        var draining = Stopwatch.StartNew();
        var stored = await WaitForDrainAsync(kind, offered);
        draining.Stop();
        var endToEnd = publishing.Elapsed + draining.Elapsed;

        output.WriteLine(
            $"T022 sustained: {stored} of {offered} stored by {endToEnd.TotalSeconds:F1}s "
            + $"= {stored / endToEnd.TotalSeconds:F0}/s end to end"
            + (stored >= offered && draining.Elapsed < TimeSpan.FromSeconds(2)
                ? " — everything had landed before publishing stopped, so ingest was not the limit"
                : string.Empty));

        await ReportConsumersAsync(offered, sinceFirstPublish);
        await ReportLatencyAsync(kind);
        await ReportOrderingAsync(kind);
    }

    /// <summary>
    /// How long the contexts that consume the stored events take to catch up. It also leaves the
    /// next measurement on this stack an empty queue to start from.
    /// </summary>
    private async Task ReportConsumersAsync(int offered, Stopwatch sinceFirstPublish)
    {
        using var broker = await AuditQueueProbe.ClientAsync(aspire, CancellationToken.None);
        HashSet<string> behind = [];
        HashSet<string> caughtUp = [];

        // The broker refreshes its queue figures every five seconds.
        await Task.Delay(TimeSpan.FromSeconds(10));
        while (sinceFirstPublish.Elapsed < DrainLimit)
        {
            foreach (var queue in await broker.GetFromJsonAsync<JsonElement[]>("/api/queues") ?? [])
            {
                var name = queue.GetProperty("name").GetString()!;
                if (!name.EndsWith($".{nameof(FabEventIngestedV1)}", StringComparison.Ordinal))
                {
                    continue;
                }

                if (queue.GetProperty("messages").GetInt64() > 0)
                {
                    behind.Add(name);
                }
                else if (caughtUp.Add(name))
                {
                    behind.Remove(name);
                    output.WriteLine(
                        $"consumer      : {name.Split('.')[0]} empty after {sinceFirstPublish.Elapsed.TotalSeconds:F0}s "
                        + $"= at least {offered / sinceFirstPublish.Elapsed.TotalSeconds:F0}/s");
                }
            }

            if (caughtUp.Count > 0 && behind.Count == 0)
            {
                return;
            }

            await Task.Delay(TimeSpan.FromSeconds(1));
        }

        output.WriteLine($"consumer      : still behind after {DrainLimit.TotalMinutes:F0} min: {string.Join(", ", behind)}");
    }

    /// <summary>
    /// T023. Arrival to visible, per event, from the publish stamp the payload
    /// carries to the moment storage recorded it. Reported at percentiles: a
    /// mean would hide exactly the tail the budget is about.
    ///
    /// <para>
    /// Under a backlog this is queueing time, not per-event cost, and it is
    /// still the number the budget asks for — how long after arriving an event
    /// becomes visible. The uncontended figure is the p50 of a small run.
    /// </para>
    /// </summary>
    private async Task ReportLatencyAsync(string kind)
    {
        await using var database = await aspire.CreateEventIngestionDbContextAsync();
        var milliseconds = await database.Database
            .SqlQueryRaw<double>(
                """
                SELECT EXTRACT(EPOCH FROM (ingested_at - (payload->>'publishedAt')::timestamptz)) * 1000
                    AS "Value"
                FROM events WHERE kind = {0} ORDER BY 1
                """,
                kind)
            .ToArrayAsync();

        if (milliseconds.Length == 0)
        {
            output.WriteLine("T023 latency  : nothing stored — no measurement");
            return;
        }

        output.WriteLine(
            $"T023 latency  : p50={Percentile(milliseconds, 0.50):F0} "
            + $"p95={Percentile(milliseconds, 0.95):F0} "
            + $"p99={Percentile(milliseconds, 0.99):F0} "
            + $"max={milliseconds[^1]:F0} ms "
            + $"over {milliseconds.Length} events "
            + $"(this leg's budget: {EventToStateBudget.TotalMilliseconds:F0} ms)");
    }

    /// <summary>
    /// T024. Per-source FIFO is guaranteed by the channel being FIFO and the
    /// loop being single-reader, and batching is exactly where that quietly
    /// stops being true. Counted as inversions rather than asserted on the first
    /// mismatch, so a failure says how badly rather than merely that.
    /// </summary>
    private async Task ReportOrderingAsync(string kind)
    {
        await using var database = await aspire.CreateEventIngestionDbContextAsync();
        var total = 0L;

        for (var publisher = 0; publisher < Publishers; publisher++)
        {
            // Events of one batch can be stored in the same microsecond. Their order cannot be read
            // back from the timestamp, so only a pair with different timestamps can be an inversion.
            var inversions = await database.Database
                .SqlQueryRaw<long>(
                    """
                    SELECT count(*) AS "Value" FROM (
                        SELECT (payload->>'sequence')::bigint AS sequence,
                               max((payload->>'sequence')::bigint) OVER (
                                   ORDER BY ingested_at
                                   RANGE BETWEEN UNBOUNDED PRECEDING AND '1 microsecond' PRECEDING) AS earlier
                        FROM events WHERE kind = {0} AND device_id = {1}) AS stored
                    WHERE sequence < earlier
                    """,
                    kind,
                    $"load-{publisher}")
                .SingleAsync();

            total += inversions;
            output.WriteLine($"T024 load-{publisher}   : {inversions} out of order");
        }

        total.ShouldBe(0, "per-source order was lost under load");
    }

    private static double Percentile(double[] sorted, double fraction)
    {
        var index = (int)Math.Clamp(Math.Round(fraction * (sorted.Length - 1)), 0, sorted.Length - 1);
        return sorted[index];
    }

    /// <summary>
    /// Waits until everything published has landed, or until the count stops
    /// moving. Measuring a fixed window instead was wrong in the case that
    /// matters most: when ingest keeps up, the window opens on an already-empty
    /// backlog and reports a rate of zero for a system that was never behind.
    /// </summary>
    private async Task<long> WaitForDrainAsync(string kind, long expected)
    {
        var deadline = DateTimeOffset.UtcNow + DrainLimit;
        var stored = await CountAsync(kind);
        var stalled = 0;

        while (stored < expected && DateTimeOffset.UtcNow < deadline && stalled < 10)
        {
            await Task.Delay(TimeSpan.FromSeconds(1));
            var now = await CountAsync(kind);
            stalled = now == stored ? stalled + 1 : 0;
            stored = now;
        }

        return stored;
    }

    private async Task<long> CountAsync(string kind)
    {
        await using var database = await aspire.CreateEventIngestionDbContextAsync();
        return await database.Database
            .SqlQueryRaw<long>("SELECT count(*) AS \"Value\" FROM events WHERE kind = {0}", kind)
            .SingleAsync();
    }

    private async Task<int> PublishConcurrentlyAsync(string kind, int perPublisher)
    {
        var jwt = await TokenAsync();
        var broker = aspire.App.GetEndpoint("mosquitto", "mqtt");
        ConcurrentBag<int> counts = [];

        // One client per source, so each source's stream is genuinely ordered by
        // its own publisher. Sharing a client across sources would make the
        // ordering check a test of the test.
        await Parallel.ForAsync(0, Publishers, async (publisher, cancellationToken) =>
            counts.Add(await PublishOneSourceAsync(
                broker, jwt, kind, publisher, perPublisher, cancellationToken)));

        return counts.Sum();
    }

    private static async Task<int> PublishOneSourceAsync(
        Uri broker,
        string jwt,
        string kind,
        int publisher,
        int count,
        CancellationToken cancellationToken)
    {
        using var client = new MqttClientFactory().CreateMqttClient();
        await client.ConnectAsync(
            new MqttClientOptionsBuilder()
                .WithProtocolVersion(MqttProtocolVersion.V311)
                .WithClientId($"{SimulatorClientId}-load-{publisher}-{Guid.CreateVersion7():N}")
                .WithCredentials(SimulatorClientId, jwt)
                .WithTcpServer(broker.Host, broker.Port)
                .WithCleanSession(true)
                .WithTimeout(TimeSpan.FromSeconds(30))
                .Build(),
            cancellationToken);

        var topic = $"fab/munich/plc/load-{publisher}";
        var elapsed = Stopwatch.StartNew();
        var sent = 0;

        for (var sequence = 0; sequence < count; sequence++)
        {
            await client.PublishAsync(
                new MqttApplicationMessageBuilder()
                    .WithTopic(topic)
                    .WithPayload(Payload(kind, sequence))
                    .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
                    .Build(),
                cancellationToken);
            sent++;

            // The burst is meant to last the stated duration. Without this it
            // runs until the publisher's own ceiling, and the figure would be a
            // measurement of the test harness rather than of ingest.
            if (elapsed.Elapsed > TimeSpan.FromSeconds(DurationSeconds))
            {
                break;
            }
        }

        await client.DisconnectAsync(new MqttClientDisconnectOptions(), cancellationToken);
        return sent;
    }

    /// <summary>
    /// The first call this test makes, and it has timed out twice on a Keycloak
    /// that is healthy but still warming. Retried rather than left to chance,
    /// because the cost of losing that coin toss is a ten-minute run that
    /// produces no number at all.
    /// </summary>
    private async Task<string> TokenAsync()
    {
        var attempt = 0;
        while (true)
        {
            attempt++;
            try
            {
                using var keycloak = aspire.CreateKeycloakClient();
                using FormUrlEncodedContent form = new(new Dictionary<string, string>
                {
                    ["grant_type"] = "client_credentials",
                    ["client_id"] = SimulatorClientId,
                    ["client_secret"] = SimulatorClientSecret,
                });
                var token = await keycloak.PostAsync(
                    "/realms/smart-sentinel-eye/protocol/openid-connect/token", form);
                token.EnsureSuccessStatusCode();
                return (await token.Content.ReadFromJsonAsync<JsonElement>())
                    .GetProperty("access_token").GetString()!;
            }
            catch (Exception ex) when (attempt < 5)
            {
                output.WriteLine($"token attempt {attempt} failed ({ex.GetType().Name}); retrying");
                await Task.Delay(TimeSpan.FromSeconds(5));
            }
        }
    }

    private static string Payload(string kind, int sequence) => JsonSerializer.Serialize(new PlantEventPayloadBuilder()
        .WithEventId(Guid.CreateVersion7())
        .WithKind(kind)
        .WithOccurredAt(DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture))
        // Both carried in the payload because the stored row is all the
        // measurement has afterwards: publishedAt gives the latency, sequence
        // gives the order.
        .WithThroughput(DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture), sequence)
        .Build());
}
