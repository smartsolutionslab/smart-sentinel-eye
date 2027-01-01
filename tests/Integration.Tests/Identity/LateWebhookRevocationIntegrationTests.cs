using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Npgsql;
using SmartSentinelEye.Identity.Infrastructure;
using SmartSentinelEye.Integration.Tests.AuditObservability;
using SmartSentinelEye.Integration.Tests.Builders.EventIngestion;
using SmartSentinelEye.Integration.Tests.Builders.Identity;
using SmartSentinelEye.Integration.Tests.Fixtures;
using SmartSentinelEye.Shared.Contracts;
using SmartSentinelEye.Shared.Contracts.EventIngestion;

namespace SmartSentinelEye.Integration.Tests.Identity;

/// <summary>
/// RabbitMQ may deliver a revocation late or twice. When its name was registered again in the meantime, the client of
/// the new registration has to keep working.
/// </summary>
[Collection(AspireCollection.Name)]
public class LateWebhookRevocationIntegrationTests(AspireFixture aspire)
{
    private const string Fab = "munich";
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private readonly RealmProbe realm = new(aspire);

    [Fact]
    public async Task A_late_revocation_leaves_the_client_of_the_next_registration_enabled()
    {
        using var events = await aspire.CreateAdminClientAsync("event-ingestion");
        using var identity = await aspire.CreateAdminClientAsync("identity");
        var name = $"late-{Guid.NewGuid():N}";

        var first = await RegisterAsync(events, name);
        (var clientId, var firstSecret, _) = await RotateAsync(identity, name);
        await RevokeAsync(events, name);
        await EventuallyAsync(
            async () => !await IsEnabledAsync(clientId), "the revocation must disable the client of the first registration");

        await RegisterAsync(events, name);
        (_, var secondSecret, _) = await RotateAsync(identity, name);
        (await GrantSucceedsAsync(clientId, secondSecret)).ShouldBeTrue("the control: the new client works");

        await DeliverRevocationAsync(name, first);

        (await IsEnabledAsync(clientId)).ShouldBeTrue("the revocation was the first registration's");
        (await GrantSucceedsAsync(clientId, secondSecret)).ShouldBeTrue();
        (await GrantSucceedsAsync(clientId, firstSecret)).ShouldBeFalse();
    }

    [Fact]
    public async Task The_version_of_an_ended_client_does_not_rotate_the_next_one()
    {
        using var events = await aspire.CreateAdminClientAsync("event-ingestion");
        using var identity = await aspire.CreateAdminClientAsync("identity");
        var name = $"version-{Guid.NewGuid():N}";
        await RegisterAsync(events, name);
        (var clientId, _, var held) = await RotateAsync(identity, name);
        await RevokeAsync(events, name);
        await EventuallyAsync(async () => !await IsEnabledAsync(clientId), "the revocation must disable the client");
        await RegisterAsync(events, name);
        await RotateAsync(identity, name);

        using HttpRequestMessage request = new(HttpMethod.Post, $"/webhook-integrations/{name}/rotate")
        {
            Content = JsonContent.Create(new RotateWebhookIntegrationBodyBuilder().WithFabId(Fab).Build()),
        };
        request.Headers.TryAddWithoutValidation("If-Match", $"\"{held}\"");
        var rotated = await identity.SendAsync(request);

        rotated.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await rotated.Content.ReadAsStringAsync()).ShouldContain("WEBHOOK_CLIENT_STALE");
    }

    // Under a message id of its own, or the inbox would drop it as a duplicate.
    private async Task DeliverRevocationAsync(string name, Guid integration)
    {
        var messageId = Guid.CreateVersion7();
        var moment = DateTimeOffset.UtcNow;
        WebhookIntegrationRevokedV1 revocation = new(
            name, moment, new EventMetadata(Guid.CreateVersion7(), moment, Fab, Actor: null), integration);
        JsonObject publish = new()
        {
            ["properties"] = new JsonObject
            {
                ["message_id"] = messageId.ToString(),
                ["type"] = typeof(WebhookIntegrationRevokedV1).FullName,
                ["content_type"] = "application/json",
            },
            ["routing_key"] = $"{IdentityInfrastructureModule.ContextName}.{typeof(WebhookIntegrationRevokedV1).FullName}",
            ["payload"] = JsonSerializer.Serialize(revocation, JsonSerializerOptions.Web),
            ["payload_encoding"] = "string",
        };

        using var broker = await AuditQueueProbe.ClientAsync(aspire, CancellationToken.None);
        using StringContent content = new(publish.ToJsonString(), Encoding.UTF8, "application/json");
        var published = await broker.PostAsync("/api/exchanges/%2F/amq.default/publish", content);
        published.EnsureSuccessStatusCode();
        (await published.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("routed").GetBoolean().ShouldBeTrue();

        await EventuallyAsync(() => WasHandledAsync(messageId), "Identity must have handled the late revocation");
    }

    private async Task<bool> WasHandledAsync(Guid messageId)
    {
        await using NpgsqlConnection connection = new(
            await aspire.App.GetConnectionStringAsync(IdentityPersistenceModule.DatabaseConnectionName));
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText =
            $"SELECT count(*) FROM {IdentityInfrastructureModule.OutboxSchema}.wolverine_incoming_envelopes "
            + "WHERE id = @id AND status = 'Handled'";
        command.Parameters.AddWithValue("id", messageId);
        return (long)(await command.ExecuteScalarAsync())! > 0;
    }

    private static async Task<Guid> RegisterAsync(HttpClient events, string name)
    {
        var registered = await events.PostAsJsonAsync(
            "/webhook-integrations",
            new RegisterWebhookIntegrationBodyBuilder().WithName(name).WithDefaultKind("WebhookAlarm").Build());
        registered.StatusCode.ShouldBe(HttpStatusCode.Created, await registered.Content.ReadAsStringAsync());
        return (await FindAsync(events, name)).GetProperty("identifier").GetGuid();
    }

    private static async Task<(string ClientId, string ClientSecret, int Version)> RotateAsync(
        HttpClient identity, string name)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, $"/webhook-integrations/{name}/rotate")
        {
            Content = JsonContent.Create(new RotateWebhookIntegrationBodyBuilder().WithFabId(Fab).Build()),
        };
        request.Headers.TryAddWithoutValidation("If-None-Match", "*");
        var rotated = await identity.SendAsync(request);
        rotated.StatusCode.ShouldBe(HttpStatusCode.OK, await rotated.Content.ReadAsStringAsync());

        var body = await rotated.Content.ReadFromJsonAsync<JsonElement>();
        return (
            body.GetProperty("clientId").GetString()!,
            body.GetProperty("clientSecret").GetString()!,
            body.GetProperty("version").GetInt32());
    }

    // EventIngestion takes the rotation over in the background, which moves the version this has to name.
    private static Task RevokeAsync(HttpClient events, string name) =>
        EventuallyAsync(
            async () =>
            {
                var version = (await FindAsync(events, name)).GetProperty("version").GetInt32();
                using HttpRequestMessage request = new(HttpMethod.Delete, $"/webhook-integrations/{name}");
                request.Headers.TryAddWithoutValidation("If-Match", $"\"{version}\"");
                return (await events.SendAsync(request)).StatusCode == HttpStatusCode.OK;
            },
            "the integration must be revoked");

    private static async Task<JsonElement> FindAsync(HttpClient events, string name)
    {
        var rows = await events.GetFromJsonAsync<JsonElement>("/webhook-integrations?includeRevoked=false");
        return rows.EnumerateArray().Single(row => row.GetProperty("name").GetString() == name);
    }

    private async Task<bool> IsEnabledAsync(string clientId)
    {
        using var admin = await realm.AuthorisedAdminClientAsync(CancellationToken.None);
        var clients = await RealmProbe.ReadJsonAsync(
            admin, $"admin/realms/{RealmProbe.Realm}/clients?clientId={clientId}", CancellationToken.None);
        return clients.EnumerateArray().Single().GetProperty("enabled").GetBoolean();
    }

    private async Task<bool> GrantSucceedsAsync(string clientId, string clientSecret)
    {
        using var keycloak = aspire.CreateKeycloakClient();
        using FormUrlEncodedContent form = new(new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials",
            ["client_id"] = clientId,
            ["client_secret"] = clientSecret,
        });
        var response = await keycloak.PostAsync($"/realms/{RealmProbe.Realm}/protocol/openid-connect/token", form);
        return response.IsSuccessStatusCode;
    }

    private static async Task EventuallyAsync(Func<Task<bool>> condition, string because)
    {
        var deadline = DateTime.UtcNow + Patience;
        var met = await condition();
        while (!met && DateTime.UtcNow < deadline)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(250));
            met = await condition();
        }

        met.ShouldBeTrue(because);
    }
}
