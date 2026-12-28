using System.Text;
using System.Text.Json;
using MQTTnet;
using MQTTnet.Formatter;
using MQTTnet.Protocol;
using SmartSentinelEye.Integration.Tests.Fixtures;

namespace SmartSentinelEye.Integration.Tests.EventIngestion;

/// <summary>
/// The broker keeps its drop counter to itself unless acl.txt grants it, and says nothing when it refuses: the
/// subscription succeeds and no message ever comes. Only the running broker can show that the grant works.
/// </summary>
[Collection(AspireCollection.Name)]
public class BrokerDropCountIntegrationTests(AspireFixture aspire)
{
    private const string ServiceAccount = "event-ingestion";
    private const string ServiceAccountSecret = "dev-only-event-ingestion-secret";
    private const string DroppedTopic = "$SYS/broker/publish/messages/dropped";

    // The broker refreshes its counters every ten seconds and keeps the last value for new subscribers.
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(30);

    [Fact]
    public async Task The_service_account_of_event_ingestion_may_read_the_brokers_drop_counter()
    {
        var token = await MintTokenAsync();
        var broker = aspire.App.GetEndpoint("mosquitto", "mqtt");
        TaskCompletionSource<string> heard = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using var client = new MqttClientFactory().CreateMqttClient();
        client.ApplicationMessageReceivedAsync += args =>
        {
            heard.TrySetResult(Encoding.UTF8.GetString(args.ApplicationMessage.Payload));
            return Task.CompletedTask;
        };
        var options = new MqttClientOptionsBuilder()
            .WithProtocolVersion(MqttProtocolVersion.V311)
            .WithClientId($"{ServiceAccount}-{Guid.CreateVersion7():N}")
            .WithTcpServer(broker.Host, broker.Port)
            .WithCredentials(ServiceAccount, token)
            .Build();

        (await client.ConnectAsync(options)).ResultCode.ShouldBe(MqttClientConnectResultCode.Success);
        await client.SubscribeAsync(DroppedTopic, MqttQualityOfServiceLevel.AtLeastOnce);
        var first = await Task.WhenAny(heard.Task, Task.Delay(Deadline, TestContext.Current.CancellationToken));
        await client.DisconnectAsync();

        first.ShouldBe(heard.Task, "the broker never sent its counter, so acl.txt does not grant it");
        long.TryParse(await heard.Task, out _).ShouldBeTrue();
    }

    private async Task<string> MintTokenAsync()
    {
        using var keycloak = aspire.CreateKeycloakClient();
        using FormUrlEncodedContent form = new(new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials",
            ["client_id"] = ServiceAccount,
            ["client_secret"] = ServiceAccountSecret,
        });
        using var response = await keycloak.PostAsync("/realms/smart-sentinel-eye/protocol/openid-connect/token", form);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("access_token").GetString()!;
    }
}
