using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SmartSentinelEye.Integration.Tests.Builders.EventIngestion;
using SmartSentinelEye.Integration.Tests.Fixtures;

namespace SmartSentinelEye.Integration.Tests.EventIngestion;

[Collection(AspireCollection.Name)]
public sealed class WebhookIdempotencyIntegrationTests(AspireFixture aspire)
{
    [Fact]
    public async Task A_delivery_sent_twice_under_one_key_is_stored_once_and_answered_alike()
    {
        var webhook = await RegisterAsync();
        var key = Key();

        using var first = await DeliverAsync(webhook, Body("high"), key);
        using var second = await DeliverAsync(webhook, Body("high"), key);

        first.StatusCode.ShouldBe(HttpStatusCode.Created, await BodyAsync(first));
        second.StatusCode.ShouldBe(HttpStatusCode.Created, await BodyAsync(second));
        (await second.Content.ReadAsStringAsync()).ShouldBe(await first.Content.ReadAsStringAsync());
        second.Headers.Location.ShouldBe(first.Headers.Location);
        (await StoredAsync(webhook)).ShouldBe(1);
    }

    [Fact]
    public async Task A_key_reused_for_a_different_delivery_is_refused_and_stores_nothing()
    {
        var webhook = await RegisterAsync();
        var key = Key();
        using var first = await DeliverAsync(webhook, Body("high"), key);
        first.StatusCode.ShouldBe(HttpStatusCode.Created, await BodyAsync(first));

        using var second = await DeliverAsync(webhook, Body("low"), key);

        second.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity, await BodyAsync(second));
        (await TitleAsync(second)).ShouldBe("IDEMPOTENCY_KEY_REUSED");
        (await StoredAsync(webhook)).ShouldBe(1);
    }

    [Fact]
    public async Task Two_integrations_may_use_the_same_key()
    {
        var one = await RegisterAsync();
        var other = await RegisterAsync();
        var key = Key();

        using var first = await DeliverAsync(one, Body("high"), key);
        using var second = await DeliverAsync(other, Body("high"), key);

        first.StatusCode.ShouldBe(HttpStatusCode.Created, await BodyAsync(first));
        second.StatusCode.ShouldBe(HttpStatusCode.Created, await BodyAsync(second));
        (await StoredAsync(one)).ShouldBe(1);
        (await StoredAsync(other)).ShouldBe(1);
    }

    [Fact]
    public async Task Without_a_key_every_delivery_is_its_own_event()
    {
        var webhook = await RegisterAsync();

        using var first = await DeliverAsync(webhook, Body("high"), key: null);
        using var second = await DeliverAsync(webhook, Body("high"), key: null);

        first.StatusCode.ShouldBe(HttpStatusCode.Created, await BodyAsync(first));
        second.StatusCode.ShouldBe(HttpStatusCode.Created, await BodyAsync(second));
        (await StoredAsync(webhook)).ShouldBe(2);
    }

    [Fact]
    public async Task A_malformed_key_is_refused_only_once_the_bearer_is_accepted()
    {
        var webhook = await RegisterAsync();

        using var stranger = await DeliverAsync(webhook with { Token = "not-the-token" }, Body("high"), key: " ");
        using var owner = await DeliverAsync(webhook, Body("high"), key: " ");

        stranger.StatusCode.ShouldBe(HttpStatusCode.Unauthorized, await BodyAsync(stranger));
        owner.StatusCode.ShouldBe(HttpStatusCode.BadRequest, await BodyAsync(owner));
        (await TitleAsync(owner)).ShouldBe("IDEMPOTENCY_KEY_MALFORMED");
        (await StoredAsync(webhook)).ShouldBe(0);
    }

    private async Task<Webhook> RegisterAsync()
    {
        var name = $"idem-{Guid.NewGuid():N}"[..24];
        using var admin = await aspire.CreateAdminClientAsync("event-ingestion");
        var created = await admin.PostAsJsonAsync(
            "/webhook-integrations?fabId=munich",
            new RegisterWebhookIntegrationBodyBuilder().WithName(name).WithDefaultKind("WebhookAlarm").Build());
        created.StatusCode.ShouldBe(HttpStatusCode.Created, await BodyAsync(created));

        return new Webhook(name, (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!);
    }

    // No occurredAt: a sender that leaves it out must still be able to repeat its delivery.
    private static IngestWebhookEventBody Body(string severity) =>
        new IngestWebhookEventBodyBuilder().WithSeverity(severity).Build();

    private async Task<HttpResponseMessage> DeliverAsync(Webhook webhook, IngestWebhookEventBody body, string? key)
    {
        using var client = aspire.CreateServiceClient("event-ingestion");
        using HttpRequestMessage request = new(HttpMethod.Post, $"/events/webhook/{webhook.Name}?fabId=munich")
        {
            Content = JsonContent.Create(body),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", webhook.Token);
        if (key is not null)
        {
            request.Headers.TryAddWithoutValidation("Idempotency-Key", key);
        }

        return await client.SendAsync(request);
    }

    private async Task<long> StoredAsync(Webhook webhook)
    {
        await using var database = await aspire.CreateEventIngestionDbContextAsync();
        return await database.Database
            .SqlQueryRaw<long>("SELECT count(*) AS \"Value\" FROM events WHERE device_id = {0}", webhook.Name)
            .SingleAsync();
    }

    private static string Key() => $"key-{Guid.CreateVersion7():N}";

    private static async Task<string?> TitleAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("title").GetString();

    private async Task<string> BodyAsync(HttpResponseMessage response) =>
        $"body: {await response.Content.ReadAsStringAsync()}{Environment.NewLine}"
        + $"event-ingestion log:{Environment.NewLine}{aspire.RecentLogs("event-ingestion")}";

    private sealed record Webhook(string Name, string Token);
}
