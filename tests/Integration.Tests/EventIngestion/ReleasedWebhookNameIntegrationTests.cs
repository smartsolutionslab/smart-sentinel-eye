using System.Net.Http.Headers;
using System.Text.Json;
using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.EventIngestion.Domain.WebhookIntegration;
using SmartSentinelEye.EventIngestion.Infrastructure.Persistence;
using SmartSentinelEye.Integration.Tests.Builders.EventIngestion;
using SmartSentinelEye.Integration.Tests.Builders.Identity;
using SmartSentinelEye.Integration.Tests.Fixtures;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.Integration.Tests.EventIngestion;

/// <summary>A revoked webhook integration gives its name, and so its delivery address, back.</summary>
[Collection(AspireCollection.Name)]
public class ReleasedWebhookNameIntegrationTests(AspireFixture aspire)
{
    private const string Fab = "munich";

    [Fact]
    public async Task A_revoked_integrations_name_can_be_registered_again_and_only_the_new_token_works()
    {
        using var admin = await aspire.CreateAdminClientAsync("event-ingestion");
        var name = UniqueName();
        var firstToken = await RegisterAsync(admin, name);
        (await SendRegistrationAsync(admin, name)).StatusCode.ShouldBe(HttpStatusCode.Conflict);

        await RevokeAsync(admin, name);
        var secondToken = await RegisterAsync(admin, name);

        (await DeliverAsync(name, firstToken)).ShouldBe(HttpStatusCode.Unauthorized);
        (await DeliverAsync(name, secondToken)).ShouldBe(HttpStatusCode.Created);
        (await SendRegistrationAsync(admin, name)).StatusCode.ShouldBe(HttpStatusCode.Conflict);

        await RevokeAsync(admin, name);
        (await DeliverAsync(name, secondToken)).ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task An_integration_registered_under_a_released_name_can_be_rotated()
    {
        using var admin = await aspire.CreateAdminClientAsync("event-ingestion");
        using var identity = await aspire.CreateAdminClientAsync("identity");
        var name = UniqueName();
        await RegisterAsync(admin, name);
        await RevokeAsync(admin, name);
        await RegisterAsync(admin, name);

        using HttpRequestMessage request = new(HttpMethod.Post, $"/webhook-integrations/{name}/rotate")
        {
            Content = JsonContent.Create(new RotateWebhookIntegrationBodyBuilder().WithFabId(Fab).Build()),
        };
        request.Headers.TryAddWithoutValidation("If-None-Match", "*");
        var rotated = await identity.SendAsync(request);

        rotated.StatusCode.ShouldBe(HttpStatusCode.OK, await rotated.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_client_is_refused_for_its_revoked_integration_only_until_the_name_is_live_again()
    {
        var name = WebhookIntegrationName.From(UniqueName());
        var client = KeycloakClientIdentifier.From($"webhook-{name.Value}");
        await using var context = await aspire.CreateEventIngestionDbContextAsync();
        // Only its reads are under test; the other two serve a save.
        WebhookIntegrationRepository repository = new(context, commit: null!, domainEventDispatcher: null!);

        var revoked = Rotated(name, client);
        revoked.Revoke(new SystemClock(), new OperatorIdentifier(Guid.CreateVersion7()));
        context.WebhookIntegrations.Add(revoked);
        await context.SaveChangesAsync();
        (await repository.IsRevokedByKeycloakClientIdAsync(client, CancellationToken.None)).ShouldBeTrue();

        var live = Rotated(name, client);
        context.WebhookIntegrations.Add(live);
        await context.SaveChangesAsync();
        (await repository.IsRevokedByKeycloakClientIdAsync(client, CancellationToken.None)).ShouldBeFalse();
        (await repository.GetByNameAsync(name, CancellationToken.None)).Value.Id.ShouldBe(live.Id);
        (await repository.GetWithinFabAsync(FabIdentifier.From(Fab), name, CancellationToken.None))
            .Value.Id.ShouldBe(live.Id);
    }

    private static WebhookIntegration Rotated(WebhookIntegrationName name, KeycloakClientIdentifier client)
    {
        SystemClock clock = new();
        (var integration, _) = WebhookIntegration.Register(
            name,
            FabIdentifier.From(Fab),
            Kind.From("WebhookAlarm"),
            new OperatorIdentifier(Guid.CreateVersion7()),
            clock);
        integration.MarkAsRotated(client, clock);
        return integration;
    }

    private static Task<HttpResponseMessage> SendRegistrationAsync(HttpClient admin, string name) =>
        admin.PostAsJsonAsync(
            "/webhook-integrations",
            new RegisterWebhookIntegrationBodyBuilder().WithName(name).WithDefaultKind("WebhookAlarm").Build());

    private static async Task<string> RegisterAsync(HttpClient admin, string name)
    {
        var created = await SendRegistrationAsync(admin, name);
        created.StatusCode.ShouldBe(HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
        return (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!;
    }

    private static async Task RevokeAsync(HttpClient admin, string name)
    {
        var rows = await admin.GetFromJsonAsync<JsonElement>("/webhook-integrations?includeRevoked=false");
        var version = rows.EnumerateArray()
            .Single(row => row.GetProperty("name").GetString() == name)
            .GetProperty("version")
            .GetInt32();
        using HttpRequestMessage request = new(HttpMethod.Delete, $"/webhook-integrations/{name}");
        request.Headers.TryAddWithoutValidation("If-Match", $"\"{version}\"");
        var revoked = await admin.SendAsync(request);
        revoked.StatusCode.ShouldBe(HttpStatusCode.OK, await revoked.Content.ReadAsStringAsync());
    }

    private async Task<HttpStatusCode> DeliverAsync(string name, string bearer)
    {
        var payload = JsonElement.Parse("""{"severity":"high"}""");
        using HttpRequestMessage request = new(HttpMethod.Post, $"/events/webhook/{name}?fabId={Fab}")
        {
            Content = JsonContent.Create(new IngestWebhookEventBodyBuilder().WithPayload(payload).Build()),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        return (await aspire.EventIngestion.SendAsync(request)).StatusCode;
    }

    private static string UniqueName() => $"released-{Guid.NewGuid():N}";
}
