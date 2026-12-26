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
/// Spec 020 T017 — quickstart step 2. The in-memory buffer used to hold up to
/// 5 000 events the system had already said it accepted; losing it lost them,
/// and nothing was even logged.
///
/// <para>
/// <b>Nothing was implemented for this.</b> It passes because an envelope
/// sitting in the channel is no longer something anyone was promised — the
/// broker has not been acknowledged, so it still holds its copy. If this fails,
/// an acknowledgement is still happening too early somewhere.
/// </para>
///
/// <para>
/// The service is restarted through Aspire rather than killed outright, because
/// a project resource is a local process the fixture would not get back. The
/// substitution is honest here and only here: nothing is acknowledged before it
/// is stored, so a graceful stop and a crash leave the broker holding exactly
/// the same set. A real kill is walked by hand in the quickstart, and what it
/// showed is on the PR.
/// </para>
/// </summary>
/// <remarks>
/// <b>Kept off pull requests by its category</b> and run nightly by
/// <c>.github/workflows/disruptive-tests.yml</c>: it stops resources every other
/// test in the collection depends on.
/// </remarks>
[Collection(AspireCollection.Name)]
[Trait("Category", "Disruptive")]
public class RestartLosesNothingIntegrationTests(AspireFixture aspire, ITestOutputHelper output)
{
    private const string SimulatorClientId = "scenario-simulator";
    private const string SimulatorClientSecret = "dev-only-scenario-simulator-secret";
    private const int Published = 500;

    // "Terminated" has no KnownResourceStates constant.
    private static readonly string[] StoppedStates =
    [
        KnownResourceStates.Finished,
        KnownResourceStates.Exited,
        "Terminated",
    ];

    [Fact]
    public async Task A_restart_mid_drain_stores_every_event_exactly_once()
    {
        var kind = $"Restart{Guid.CreateVersion7():N}"[..20];

        await WaitForTheSubscriptionAsync();
        await PublishAsync("fab/munich/plc/station-4", kind, Published);
        output.WriteLine($"published {Published} events");

        // Deliberately not waiting for the drain: the whole question is what
        // happens to what is still in flight.
        await RestartAsync("event-ingestion");
        output.WriteLine("restarted event-ingestion mid-drain");

        (var total, var distinct) = await WaitForAsync(kind, Published, TimeSpan.FromMinutes(3));
        output.WriteLine($"after restart: count={total} distinct={distinct}");

        total.ShouldBe(Published, "an event still in the buffer at restart was lost");
        distinct.ShouldBe(total, "a redelivered event was stored twice");
    }

    [Fact]
    public async Task An_ingest_restart_longer_than_the_brokers_default_offline_queue_loses_no_event()
    {
        const int publishedWhileOffline = 3_000;
        var kind = $"Offline{Guid.CreateVersion7():N}"[..20];

        await WaitForTheSubscriptionAsync();
        try
        {
            await StopAsync("event-ingestion");

            // Only after the process has ended: a delivery handed to a subscriber
            // on its way out can be acknowledged unstored, a different loss that
            // would hide the broker's offline bound.
            await PublishAsync("fab/munich/plc/station-4", kind, publishedWhileOffline);
            output.WriteLine($"published {publishedWhileOffline} events while event-ingestion was offline");
        }
        finally
        {
            await StartAsync("event-ingestion");
            output.WriteLine("started event-ingestion again");
        }

        (var total, var distinct) = await WaitForAsync(kind, publishedWhileOffline, TimeSpan.FromMinutes(3));
        output.WriteLine($"after the restart: count={total} distinct={distinct}");

        total.ShouldBe(
            publishedWhileOffline,
            "the broker dropped events it should have queued for the offline subscriber");
        distinct.ShouldBe(total, "a redelivered event was stored twice");
    }

    // On a freshly booted stack the service is healthy before it has ever subscribed, and the
    // broker drops what it has no subscriber for.
    private async Task WaitForTheSubscriptionAsync()
    {
        var kind = $"Probe{Guid.CreateVersion7():N}"[..20];
        var deadline = DateTimeOffset.UtcNow + TimeSpan.FromMinutes(1);

        while ((await CountAsync(kind)).Total == 0)
        {
            DateTimeOffset.UtcNow.ShouldBeLessThan(deadline, "event-ingestion stored no event before the restart either");
            await PublishAsync("fab/munich/plc/station-4", kind, count: 1);
            await Task.Delay(TimeSpan.FromSeconds(2));
        }
    }

    private async Task StopAsync(string resourceName)
    {
        var commands =
            aspire.App.Services.GetRequiredService<ResourceCommandService>();

        var result = await commands.ExecuteCommandAsync(
            resourceName,
            KnownResourceCommands.StopCommand,
            CancellationToken.None);
        output.WriteLine($"stop {resourceName}: success={result.Success} message={result.Message}");

        // The broker queues for the session only once the process has ended and
        // taken its connection with it. The command's verdict is logged, not
        // asserted: it has reported failure intermittently, and this wait fails
        // anyway if the process never ends.
        var stopped = await aspire.App.ResourceNotifications
            .WaitForResourceAsync(
                resourceName,
                resourceEvent => resourceEvent.Snapshot.State?.Text is { } state
                    && StoppedStates.Contains(state, StringComparer.OrdinalIgnoreCase),
                CancellationToken.None)
            .WaitAsync(TimeSpan.FromMinutes(1));
        output.WriteLine($"stopped {resourceName}: state={stopped.Snapshot.State?.Text}");
    }

    private async Task StartAsync(string resourceName)
    {
        var commands =
            aspire.App.Services.GetRequiredService<ResourceCommandService>();

        await commands.ExecuteCommandAsync(
            resourceName,
            KnownResourceCommands.StartCommand,
            CancellationToken.None);

        await WaitForHealthyAsync(resourceName);
    }

    /// <summary>
    /// Restarts the service, and — whatever happens — leaves it running.
    ///
    /// <para>
    /// This is the most destructive thing any test in the suite does, and the
    /// first version did it without a net: when the restart failed on CI, the
    /// service stayed down and <b>every EventIngestion test after it</b> failed
    /// with a socket error. One test's environment problem read as eleven
    /// unrelated failures, which is exactly how the real one gets buried.
    /// </para>
    /// </summary>
    private async Task RestartAsync(string resourceName)
    {
        var commands =
            aspire.App.Services.GetRequiredService<ResourceCommandService>();

        try
        {
            var result = await commands.ExecuteCommandAsync(
                resourceName, KnownResourceCommands.RestartCommand, CancellationToken.None);
            result.Success.ShouldBeTrue($"could not restart {resourceName}: {result.Message}");
        }
        finally
        {
            // Start is idempotent on a running resource, so this is safe after
            // a restart that worked and is the repair after one that did not.
            await commands.ExecuteCommandAsync(
                resourceName, KnownResourceCommands.StartCommand, CancellationToken.None);

            await WaitForHealthyAsync(resourceName);
        }
    }

    /// <summary>
    /// Waits for the resource, and on failure prints <b>its own account</b> of
    /// why it did not come back.
    ///
    /// <para>
    /// Without this the failure is "event-ingestion failed to start" and nothing
    /// more, which is where #2038 sat: two plausible causes and no way to choose
    /// between them. The fixture is already tailing this resource; the tail was
    /// simply never read on this path.
    /// </para>
    ///
    /// <para>
    /// A separate method rather than a <c>try</c> in the caller's <c>finally</c>,
    /// because CA2219 forbids raising from a finally block — and the rethrow is
    /// the point: swallowing here would turn a service that never came back into
    /// a passing test.
    /// </para>
    ///
    /// <para>
    /// <b><c>WaitOnResourceUnavailable</c>, and that is the whole of #2038.</b> A
    /// restart passes <i>through</i> an unavailable state on its way back up, and
    /// the default behaviour treats reaching one as a reason to stop waiting —
    /// so the wait abandoned the resource for the transition it exists to watch.
    /// Under load the window is wider and the wait lands inside it, which is why
    /// this failed on a busy machine and passed on an idle one for the same code.
    /// </para>
    ///
    /// <para>
    /// The evidence was the snapshot rather than the logs: <c>state=Running</c>,
    /// no exit code, no stop timestamp, and nothing on stdout. The service never
    /// crashed and never failed to start — the assertion about it did.
    /// </para>
    /// </summary>
    private async Task WaitForHealthyAsync(string resourceName)
    {
        try
        {
            await aspire.App.ResourceNotifications
                .WaitForResourceHealthyAsync(
                    resourceName, WaitBehavior.WaitOnResourceUnavailable, CancellationToken.None)
                .WaitAsync(TimeSpan.FromMinutes(2));
        }
        catch (Exception exception)
        {
            output.WriteLine($"{resourceName} did not become healthy: {exception.Message}");
            output.WriteLine($"---- {resourceName} snapshot ----");
            output.WriteLine(await aspire.ResourceDiagnosticsAsync(resourceName));
            output.WriteLine($"---- {resourceName} log tail ----");
            output.WriteLine(aspire.RecentLogs(resourceName));

            throw;
        }
    }

    private async Task<(long Total, long Distinct)> WaitForAsync(
        string kind, long expected, TimeSpan timeout)
    {
        var deadline = DateTimeOffset.UtcNow + timeout;
        (long total, long distinct) = (0, 0);

        while (DateTimeOffset.UtcNow < deadline)
        {
            (total, distinct) = await CountAsync(kind);
            if (total >= expected)
            {
                // One more pass, a moment later: a duplicate arriving just
                // behind the last event would be missed by stopping the instant
                // the count is met, and duplicates are half the claim.
                await Task.Delay(TimeSpan.FromSeconds(5));
                return await CountAsync(kind);
            }

            await Task.Delay(TimeSpan.FromSeconds(3));
        }

        return (total, distinct);
    }

    private async Task<(long Total, long Distinct)> CountAsync(string kind)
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

    private async Task PublishAsync(string topic, string kind, int count)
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
            .WithTimeout(TimeSpan.FromSeconds(30))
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
            published.IsSuccess.ShouldBeTrue($"the broker refused publish {i} to {topic}");
        }

        await client.DisconnectAsync();
    }

    private static string Payload(string kind) => JsonSerializer.Serialize(new PlantEventPayloadBuilder()
        .WithEventId(Guid.CreateVersion7())
        .WithKind(kind)
        .WithOccurredAt(DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture))
        .WithNote("spec 020 restart")
        .Build());
}
