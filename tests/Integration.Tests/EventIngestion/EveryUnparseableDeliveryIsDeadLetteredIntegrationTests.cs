using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MQTTnet;
using MQTTnet.Formatter;
using MQTTnet.Protocol;
using SmartSentinelEye.Integration.Tests.Fixtures;
using Xunit.Abstractions;

namespace SmartSentinelEye.Integration.Tests.EventIngestion;

/// <summary>
/// A delivery the subscriber cannot parse must always end up as a dead-letter
/// row, whatever its bytes, topic or parser message look like. Publish, connect
/// and poll helpers are copied from
/// <see cref="MissingPayloadIsDeadLetteredIntegrationTests"/>, which stays untouched.
/// </summary>
[Collection(AspireCollection.Name)]
public class EveryUnparseableDeliveryIsDeadLetteredIntegrationTests(AspireFixture aspire, ITestOutputHelper output)
{
    private const string SimulatorClientId = "scenario-simulator";
    private const string SimulatorClientSecret = "dev-only-scenario-simulator-secret";
    private const string FabSlug = "hamburg";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(45);

    [Fact]
    public async Task A_binary_body_containing_nul_bytes_is_dead_lettered_as_base64()
    {
        var topic = $"fab/{FabSlug}/plc/{NewDevice()}";
        byte[] body = [0x08, 0x00, 0x12, 0x05, .. Guid.CreateVersion7().ToByteArray()];

        await PublishRawAsync(topic, body);

        var row = await WaitForRowAsync(topic);
        row.ShouldNotBeNull("no dead_letters row ever appeared for the binary delivery");
        row.RawPayload.ShouldBe("base64:" + Convert.ToBase64String(body));
        row.Fab.ShouldBe(FabSlug);
        row.Reason.ShouldBe("ParseFailure");
        row.Error.ShouldStartWith("envelope parse failed:");
    }

    [Fact]
    public async Task A_delivery_on_a_topic_longer_than_the_column_is_dead_lettered_under_the_cut_topic()
    {
        var topic = $"fab/{FabSlug}/plc/{NewDevice()}-{new string('d', 300)}";
        var storedTopic = topic[..255] + "…";
        var text = $"{{not json {Guid.CreateVersion7():N}";

        await PublishRawAsync(topic, System.Text.Encoding.UTF8.GetBytes(text));

        var row = await WaitForRowAsync(storedTopic);
        row.ShouldNotBeNull("no dead_letters row ever appeared under the cut topic");
        row.Fab.ShouldBe(FabSlug);
        row.RawPayload.ShouldBe(text);
    }

    [Fact]
    public async Task A_parse_error_that_quotes_a_nul_is_dead_lettered_with_the_nul_escaped()
    {
        var topic = $"fab/{FabSlug}/plc/{NewDevice()}";
        const string text = "{\"a\\u0000b\": nope}";

        await PublishRawAsync(topic, System.Text.Encoding.UTF8.GetBytes(text));

        var row = await WaitForRowAsync(topic);
        row.ShouldNotBeNull("no dead_letters row ever appeared for the delivery whose error quotes a NUL");
        row.Error.ShouldContain("$.a\\u0000b");
        row.RawPayload.ShouldBe(text);
    }

    [Fact]
    public async Task A_dead_letter_write_that_fails_is_retried_without_a_reconnect()
    {
        var topic = $"fab/{FabSlug}/plc/{NewDevice()}";
        var text = $"{{not json {Guid.CreateVersion7():N}";
        const string constraint = "dead_letters_refuse_probe";

        await ExecuteAsync($"ALTER TABLE dead_letters ADD CONSTRAINT {constraint} CHECK (false) NOT VALID");
        try
        {
            await PublishRawAsync(topic, System.Text.Encoding.UTF8.GetBytes(text));

            var failureLogged = await WaitForLogAsync($"Failed to capture dead letter for topic '{topic}'");
            output.WriteLine($"capture failure logged: {failureLogged}");
            failureLogged.ShouldBeTrue("the write was never attempted against the refusing table");
        }
        finally
        {
            await ExecuteAsync($"ALTER TABLE dead_letters DROP CONSTRAINT IF EXISTS {constraint}");
        }

        var row = await WaitForRowAsync(topic);
        row.ShouldNotBeNull("the dead letter was never written after the table accepted writes again");
        row.RawPayload.ShouldBe(text);
    }

    private static string NewDevice() => $"dev-{Guid.CreateVersion7():N}"[..20];

    private async Task ExecuteAsync(string sql)
    {
        await using var database = await aspire.CreateEventIngestionDbContextAsync();
        await database.Database.ExecuteSqlRawAsync(sql);
    }

    private async Task<bool> WaitForLogAsync(string fragment)
    {
        var deadline = DateTimeOffset.UtcNow + Timeout;

        while (DateTimeOffset.UtcNow < deadline)
        {
            if (aspire.RecentLogs("event-ingestion", 500).Contains(fragment, StringComparison.Ordinal))
            {
                return true;
            }

            await Task.Delay(TimeSpan.FromSeconds(1));
        }

        return false;
    }

    private async Task<DeadLetterRow?> WaitForRowAsync(string topic)
    {
        var deadline = DateTimeOffset.UtcNow + Timeout;

        while (DateTimeOffset.UtcNow < deadline)
        {
            await using var database = await aspire.CreateEventIngestionDbContextAsync();
            var found = await database.Database
                .SqlQueryRaw<DeadLetterRow>(
                    "SELECT topic AS \"Topic\", fab AS \"Fab\", raw_payload AS \"RawPayload\", " +
                    "reason AS \"Reason\", error AS \"Error\" FROM dead_letters WHERE topic = {0}",
                    topic)
                .ToArrayAsync();

            if (found.Length > 0)
            {
                output.WriteLine($"dead letter: reason={found[0].Reason} error='{found[0].Error}'");
                return found[0];
            }

            await Task.Delay(TimeSpan.FromSeconds(1));
        }

        return null;
    }

    private async Task PublishRawAsync(string topic, byte[] body)
    {
        using var client = await ConnectAsync();

        var published = await client.PublishAsync(
            new MqttApplicationMessageBuilder()
                .WithTopic(topic)
                .WithPayload(body)
                .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
                .Build());
        published.IsSuccess.ShouldBeTrue($"the broker refused publish to {topic}");

        await client.DisconnectAsync();
    }

    private async Task<IMqttClient> ConnectAsync()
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
        var client = new MqttClientFactory().CreateMqttClient();
        var connected = await client.ConnectAsync(new MqttClientOptionsBuilder()
            .WithProtocolVersion(MqttProtocolVersion.V311)
            .WithClientId($"{SimulatorClientId}-{Guid.CreateVersion7():N}")
            .WithCredentials(SimulatorClientId, jwt)
            .WithTcpServer(broker.Host, broker.Port)
            .WithCleanSession(true)
            .WithTimeout(TimeSpan.FromSeconds(10))
            .Build());
        connected.ResultCode.ShouldBe(MqttClientConnectResultCode.Success);

        return client;
    }

    private sealed class DeadLetterRow
    {
        public string Topic { get; set; } = string.Empty;

        public string Fab { get; set; } = string.Empty;

        public string RawPayload { get; set; } = string.Empty;

        public string Reason { get; set; } = string.Empty;

        public string Error { get; set; } = string.Empty;
    }
}
