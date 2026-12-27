using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Aspire.Hosting.ApplicationModel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MQTTnet;
using MQTTnet.Formatter;
using MQTTnet.Protocol;
using SmartSentinelEye.Integration.Tests.Builders.EventIngestion;
using SmartSentinelEye.Integration.Tests.Fixtures;

namespace SmartSentinelEye.Integration.Tests.EventIngestion;

/// <summary>
/// Can ingest keep up with the rated 1000 events/s across every fab, and how fast does it clear a
/// queue? Reports figures and asserts only that no event was lost: a rate depends on the machine.
/// </summary>
[Collection(AspireCollection.Name)]
[Trait("Category", "Measurement")]
public class IngestCapacityMeasurementTests(AspireFixture aspire, ITestOutputHelper output)
{
    private const string SimulatorClientId = "scenario-simulator";
    private const string SimulatorClientSecret = "dev-only-scenario-simulator-secret";
    private const string Service = "event-ingestion";
    private const int PublishersPerFab = 4;
    private const int TicksPerSecond = 20;
    private const int InFlightWindow = 2_000;

    private static readonly string[] Fabs = ["munich", "dresden", "berlin", "hamburg"];

    [Theory]
    [InlineData(1_000, 60)]
    [InlineData(1_500, 60)]
    [InlineData(2_000, 60)]
    public async Task A_sustained_rate_across_every_fab(int eventsPerSecond, int seconds)
    {
        await PublishAsync($"Warm{Guid.CreateVersion7():N}"[..20], eventsPerSecond: 200, seconds: 10);
        var kind = $"Rate{Guid.CreateVersion7():N}"[..20];

        var publishing = Stopwatch.StartNew();
        var offered = await PublishAsync(kind, eventsPerSecond, seconds);
        publishing.Stop();
        var behind = offered - await CountAsync(kind);

        var catchingUp = Stopwatch.StartNew();
        var stored = await WaitForAsync(kind, offered);
        catchingUp.Stop();

        Report($"asked for {eventsPerSecond}/s, offered {offered} in {publishing.Elapsed.TotalSeconds:F1} s "
            + $"= {offered / publishing.Elapsed.TotalSeconds:F0}/s; {behind} not yet stored when publishing "
            + $"ended, all stored {catchingUp.Elapsed.TotalSeconds:F1} s later");
        await ReportLatencyAsync(kind);

        stored.ShouldBe(offered, "an event the broker acknowledged was not stored");
    }

    [Fact]
    public async Task A_queue_built_while_ingest_was_down()
    {
        const int queued = 60_000;
        var kind = $"Queue{Guid.CreateVersion7():N}"[..20];
        await PublishAsync($"Warm{Guid.CreateVersion7():N}"[..20], eventsPerSecond: 200, seconds: 10);

        var commands = aspire.App.Services.GetRequiredService<ResourceCommandService>();
        int offered;
        await commands.ExecuteCommandAsync(Service, KnownResourceCommands.StopCommand, CancellationToken.None);
        try
        {
            offered = await PublishAsync(kind, eventsPerSecond: 1_000, seconds: queued / 1_000);
        }
        finally
        {
            await commands.ExecuteCommandAsync(Service, KnownResourceCommands.StartCommand, CancellationToken.None);
        }

        var stored = await WaitForAsync(kind, offered);
        var stamps = await StampsAsync(kind);
        Report($"queue of {offered}: whole {Rate(stamps)}; first {InFlightWindow} {Rate(stamps[..InFlightWindow])}; "
            + $"the rest {Rate(stamps[InFlightWindow..])}");

        stored.ShouldBe(offered, "an event the broker acknowledged was not stored");
    }

    private static string Rate(List<DateTimeOffset> stamps)
    {
        var span = (stamps[^1] - stamps[0]).TotalSeconds;
        return string.Create(CultureInfo.InvariantCulture, $"{stamps.Count / span:F0}/s in {span:F1} s");
    }

    private void Report(string line) => output.WriteLine($"[capacity] {line}");

    private async Task ReportLatencyAsync(string kind)
    {
        await using var database = await aspire.CreateEventIngestionDbContextAsync();
        var milliseconds = await database.Database
            .SqlQueryRaw<double>(
                """
                SELECT EXTRACT(EPOCH FROM (ingested_at - (payload->>'publishedAt')::timestamptz))::float8 * 1000
                    AS "Value"
                FROM events WHERE kind = {0} ORDER BY 1
                """,
                kind)
            .ToListAsync();
        double At(double fraction) => milliseconds[(int)(fraction * (milliseconds.Count - 1))];

        Report($"publish to stored: p50 {At(0.5):F0} ms, p95 {At(0.95):F0} ms, p99 {At(0.99):F0} ms, max {At(1):F0} ms");
    }

    private async Task<List<DateTimeOffset>> StampsAsync(string kind)
    {
        await using var database = await aspire.CreateEventIngestionDbContextAsync();
        return await database.Database
            .SqlQueryRaw<DateTimeOffset>(
                "SELECT ingested_at AS \"Value\" FROM events WHERE kind = {0} ORDER BY ingested_at", kind)
            .ToListAsync();
    }

    private async Task<int> WaitForAsync(string kind, int expected)
    {
        var deadline = DateTimeOffset.UtcNow + TimeSpan.FromMinutes(5);
        var stored = await CountAsync(kind);
        while (stored < expected && DateTimeOffset.UtcNow < deadline)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(500));
            stored = await CountAsync(kind);
        }

        return stored;
    }

    private async Task<int> CountAsync(string kind)
    {
        await using var database = await aspire.CreateEventIngestionDbContextAsync();
        return await database.Database
            .SqlQueryRaw<int>("SELECT count(*)::int AS \"Value\" FROM events WHERE kind = {0}", kind)
            .SingleAsync();
    }

    private async Task<int> PublishAsync(string kind, int eventsPerSecond, int seconds)
    {
        var jwt = await TokenAsync();
        ConcurrentBag<int> counts = [];
        var publishers = Fabs.SelectMany(fab => Enumerable.Range(0, PublishersPerFab).Select(index => (fab, index)));
        await Task.WhenAll(publishers.Select(async publisher =>
            counts.Add(await PublishOneSourceAsync(
                jwt, kind, publisher.fab, publisher.index, eventsPerSecond, seconds))));

        return counts.Sum();
    }

    // A tick does not wait for its acknowledgements, so the offered rate is not bounded by the round trip.
    private async Task<int> PublishOneSourceAsync(
        string jwt, string kind, string fab, int index, int eventsPerSecond, int seconds)
    {
        using var client = await ConnectAsync(jwt);
        var topic = $"fab/{fab}/plc/capacity-{index}";
        var total = eventsPerSecond * seconds / (Fabs.Length * PublishersPerFab);
        var ticks = seconds * TicksPerSecond;
        List<Task<MqttClientPublishResult>> acknowledgements = [];

        var elapsed = Stopwatch.StartNew();
        for (var tick = 1; tick <= ticks; tick++)
        {
            while (acknowledgements.Count < (long)total * tick / ticks)
            {
                acknowledgements.Add(client.PublishAsync(Message(topic, kind, acknowledgements.Count)));
            }

            var ahead = TimeSpan.FromSeconds((double)tick / TicksPerSecond) - elapsed.Elapsed;
            if (ahead > TimeSpan.Zero)
            {
                await Task.Delay(ahead);
            }
        }

        var results = await Task.WhenAll(acknowledgements);
        results.ShouldAllBe(result => result.IsSuccess);
        await client.DisconnectAsync();
        return total;
    }

    private static MqttApplicationMessage Message(string topic, string kind, int sequence)
    {
        var now = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        return new MqttApplicationMessageBuilder()
            .WithTopic(topic)
            .WithPayload(JsonSerializer.Serialize(new PlantEventPayloadBuilder()
                .WithEventId(Guid.CreateVersion7())
                .WithKind(kind)
                .WithOccurredAt(now)
                .WithThroughput(now, sequence)
                .Build()))
            .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
            .Build();
    }

    private async Task<IMqttClient> ConnectAsync(string jwt)
    {
        var broker = aspire.App.GetEndpoint("mosquitto", "mqtt");
        var client = new MqttClientFactory().CreateMqttClient();
        await client.ConnectAsync(new MqttClientOptionsBuilder()
            .WithProtocolVersion(MqttProtocolVersion.V311)
            .WithClientId($"{SimulatorClientId}-{Guid.CreateVersion7():N}")
            .WithCredentials(SimulatorClientId, jwt)
            .WithTcpServer(broker.Host, broker.Port)
            .WithCleanSession(true)
            .WithTimeout(TimeSpan.FromSeconds(30))
            .Build());
        return client;
    }

    private async Task<string> TokenAsync()
    {
        using var keycloak = aspire.CreateKeycloakClient();
        using FormUrlEncodedContent form = new(new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials",
            ["client_id"] = SimulatorClientId,
            ["client_secret"] = SimulatorClientSecret,
        });
        var token = await keycloak.PostAsync("/realms/smart-sentinel-eye/protocol/openid-connect/token", form);
        token.EnsureSuccessStatusCode();
        return (await token.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("access_token").GetString()!;
    }
}
