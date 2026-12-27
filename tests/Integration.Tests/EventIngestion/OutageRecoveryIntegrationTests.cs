using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MQTTnet;
using MQTTnet.Formatter;
using MQTTnet.Protocol;
using SmartSentinelEye.Integration.Tests.Builders.EventIngestion;
using SmartSentinelEye.Integration.Tests.Fixtures;

namespace SmartSentinelEye.Integration.Tests.EventIngestion;

/// <summary>
/// Spec 020 T011 — quickstart step 1. The claim the feature is named after: an
/// interruption costs time, not events.
///
/// <para>
/// <b>Both</b> equalities are asserted. Redelivery used to be a rarity and is
/// now the ordinary way an interruption ends, so "every event arrived" and "no
/// event arrived twice" are two different claims and one of them passing tells
/// you nothing about the other.
/// </para>
///
/// <para>
/// The outage is one fab's storage rather than the whole database. Pausing the
/// shared Postgres container would take the other eight contexts and the
/// fixture's own health checks with it, and the loop cannot tell the two apart
/// anyway: a dropped partition makes the write fail against a database that is
/// otherwise perfectly healthy, which is the same code path and a stricter test
/// of it — the dead-letter escape stays reachable throughout, so the events
/// have somewhere wrong to go if the retry is not working.
/// </para>
/// </summary>
[Collection(AspireCollection.Name)]
public class OutageRecoveryIntegrationTests(AspireFixture aspire, ITestOutputHelper output)
{
    private const string SimulatorClientId = "scenario-simulator";
    private const string SimulatorClientSecret = "dev-only-scenario-simulator-secret";
    private const string Fab = "hamburg";
    private const int Published = 20;

    [Fact]
    public async Task Every_event_published_during_an_outage_is_stored_exactly_once_after_it()
    {
        var kind = $"Outage{Guid.CreateVersion7():N}"[..20];

        await TakeStorageAwayAsync();
        output.WriteLine($"detached events_{Fab} — writes for this fab now fail");

        try
        {
            await PublishAsync($"fab/{Fab}/plc/dev-1", kind, Published);
            output.WriteLine($"published {Published} events while storage was away");

            await Task.Delay(TimeSpan.FromSeconds(8));
            var duringOutage = await CountAsync(kind);
            output.WriteLine($"stored during the outage: {duringOutage}");
            duringOutage.ShouldBe(0, "the outage has to be real for the rest to mean anything");
        }
        finally
        {
            // Restored even when an assertion above fails. The partition lives
            // on the fixture's shared database, so leaving it dropped fails
            // every later hamburg test with an unrelated error - which buries
            // the one that actually found something.
            await RestoreStorageAsync();
            output.WriteLine($"restored events_{Fab} — storage is possible again");
        }

        (var total, var distinct) = await WaitForAsync(kind, Published, TimeSpan.FromSeconds(90));
        output.WriteLine($"after recovery: count={total} distinct={distinct}");

        total.ShouldBe(Published, "an event published during the outage was lost");
        distinct.ShouldBe(total, "a redelivered event was stored twice");
    }

    [Fact]
    public async Task An_outage_that_outlasts_the_brokers_default_queue_still_loses_no_event()
    {
        const int burst = 8_000;
        var kind = $"Outage{Guid.CreateVersion7():N}"[..20];

        await TakeStorageAwayAsync();
        output.WriteLine($"detached events_{Fab} — writes for this fab now fail");

        try
        {
            await PublishAsync($"fab/{Fab}/plc/dev-1", kind, burst);
            output.WriteLine($"published {burst} events while storage was away");

            await Task.Delay(TimeSpan.FromSeconds(8));
            var duringOutage = await CountAsync(kind);
            output.WriteLine($"stored during the outage: {duringOutage}");
            duringOutage.ShouldBe(0, "the outage has to be real for the rest to mean anything");
        }
        finally
        {
            await RestoreStorageAsync();
            output.WriteLine($"restored events_{Fab} — storage is possible again");
        }

        (var total, var distinct) = await WaitForAsync(kind, burst, TimeSpan.FromSeconds(180));
        output.WriteLine($"after recovery: count={total} distinct={distinct}");
        await ReportDrainAsync(kind);

        total.ShouldBe(burst, "the broker dropped events it should have queued through the outage");
        distinct.ShouldBe(total, "a redelivered event was stored twice");
    }

    [Fact]
    public async Task A_device_that_keeps_sending_through_a_short_outage_has_its_events_stored_in_order()
    {
        const int count = 60;
        var kind = $"Outage{Guid.CreateVersion7():N}"[..20];

        await TakeStorageAwayAsync();
        Task publishing;
        try
        {
            publishing = PublishAsync($"fab/{Fab}/plc/dev-1", kind, count, TimeSpan.FromMilliseconds(100));
            await Task.Delay(TimeSpan.FromSeconds(3));
        }
        finally
        {
            await RestoreStorageAsync();
        }

        await publishing;
        (var total, _) = await WaitForAsync(kind, count, TimeSpan.FromSeconds(90));
        total.ShouldBe(count);

        await using var database = await aspire.CreateEventIngestionDbContextAsync();
        var overtaken = await database.Database
            .SqlQueryRaw<long>(
                """
                SELECT count(*) AS "Value" FROM events earlier
                WHERE earlier.kind = {0} AND EXISTS (
                    SELECT 1 FROM events later
                    WHERE later.kind = {0}
                      AND later.occurred_at > earlier.occurred_at
                      AND later.ingested_at < earlier.ingested_at)
                """,
                kind)
            .SingleAsync();
        overtaken.ShouldBe(0, "a later event of the device was stored before an earlier one");
    }

    /// <summary>
    /// Polls rather than sleeping a fixed time, so a slow recovery reads as a
    /// slow pass instead of a mysterious failure — and so the failure message
    /// carries the count it got stuck on.
    /// </summary>
    private async Task<(long Total, long Distinct)> WaitForAsync(
        string kind, long expected, TimeSpan timeout)
    {
        var deadline = DateTimeOffset.UtcNow + timeout;
        (long total, long distinct) = (0, 0);

        while (DateTimeOffset.UtcNow < deadline)
        {
            (total, distinct) = await CountBothAsync(kind);
            if (total >= expected)
            {
                // One more pass: a duplicate that arrives a moment later would
                // otherwise be missed by stopping the instant the count is met.
                await Task.Delay(TimeSpan.FromSeconds(5));
                return await CountBothAsync(kind);
            }

            await Task.Delay(TimeSpan.FromSeconds(2));
        }

        return (total, distinct);
    }

    // Output only: the in-flight window's deliveries are stored first, so rows past it are the queued backlog.
    private async Task ReportDrainAsync(string kind)
    {
        const int InFlightWindow = 2_000;

        await using var database = await aspire.CreateEventIngestionDbContextAsync();
        var stamps = await database.Database
            .SqlQueryRaw<DateTimeOffset>(
                "SELECT ingested_at AS \"Value\" FROM events WHERE kind = {0} ORDER BY ingested_at",
                kind)
            .ToListAsync();

        output.WriteLine($"drain: {DescribeDrain(stamps)}");
        output.WriteLine(
            $"backlog drain: {(stamps.Count > InFlightWindow ? DescribeDrain(stamps[InFlightWindow..]) : "n/a")}");
    }

    private static string DescribeDrain(List<DateTimeOffset> stamps)
    {
        if (stamps.Count < 2)
        {
            return "n/a";
        }

        var span = stamps[^1] - stamps[0];
        var rate = span > TimeSpan.Zero ? stamps.Count / span.TotalSeconds : double.PositiveInfinity;
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{stamps.Count} rows in {span.TotalSeconds:F1} s = {rate:F0} events/s");
    }

    private async Task<long> CountAsync(string kind) => (await CountBothAsync(kind)).Total;

    private async Task<(long Total, long Distinct)> CountBothAsync(string kind)
    {
        await using var database = await aspire.CreateEventIngestionDbContextAsync();
        var total = await database.Database
            .SqlQueryRaw<long>("SELECT count(*) AS \"Value\" FROM events WHERE kind = {0}", kind)
            .SingleAsync();
        var distinct = await database.Database
            .SqlQueryRaw<long>(
                "SELECT count(DISTINCT event_id) AS \"Value\" FROM events WHERE kind = {0}", kind)
            .SingleAsync();
        return (total, distinct);
    }

    // Detached, not dropped: other tests' rows and the months the rollover built ahead must come back with it.
    private Task TakeStorageAwayAsync() => ExecuteAsync($"ALTER TABLE events DETACH PARTITION events_{Fab};");

    private Task RestoreStorageAsync() =>
        ExecuteAsync($"ALTER TABLE events ATTACH PARTITION events_{Fab} FOR VALUES IN ('{Fab}');");

    private async Task ExecuteAsync(string sql)
    {
        await using var database = await aspire.CreateEventIngestionDbContextAsync();
#pragma warning disable EF1002
        await database.Database.ExecuteSqlRawAsync(sql);
#pragma warning restore EF1002
    }

    private async Task PublishAsync(string topic, string kind, int count, TimeSpan pause = default)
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
        var jwt = (await token.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("access_token").GetString()!;

        var broker = aspire.App.GetEndpoint("mosquitto", "mqtt");
        using var client = new MqttClientFactory().CreateMqttClient();
        var connected = await client.ConnectAsync(new MqttClientOptionsBuilder()
            .WithProtocolVersion(MqttProtocolVersion.V311)
            .WithClientId($"{SimulatorClientId}-{Guid.CreateVersion7():N}")
            .WithCredentials(SimulatorClientId, jwt)
            .WithTcpServer(broker.Host, broker.Port)
            .WithCleanSession(true)
            .WithTimeout(TimeSpan.FromSeconds(10))
            .Build());
        connected.ResultCode.ShouldBe(MqttClientConnectResultCode.Success);

        for (var i = 0; i < count; i++)
        {
            var published = await client.PublishAsync(
                new MqttApplicationMessageBuilder()
                    .WithTopic(topic)
                    .WithPayload(Payload(kind))
                    .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
                    .Build());

            // A publish the broker's ACL refuses is reported here and nowhere
            // else; unchecked it reads later as "the event was lost", which is
            // the very thing this test claims to detect.
            published.IsSuccess.ShouldBeTrue($"the broker refused publish {i} to {topic}");
            if (pause > TimeSpan.Zero)
            {
                await Task.Delay(pause);
            }
        }

        await client.DisconnectAsync();
    }

    private static string Payload(string kind) => JsonSerializer.Serialize(new PlantEventPayloadBuilder()
        .WithEventId(Guid.CreateVersion7())
        .WithKind(kind)
        .WithOccurredAt(DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture))
        .WithNote("spec 020 outage recovery")
        .Build());
}
