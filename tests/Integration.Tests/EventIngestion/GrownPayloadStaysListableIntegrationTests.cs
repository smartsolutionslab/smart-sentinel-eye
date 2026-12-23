using System.Text.Json;
using SmartSentinelEye.Integration.Tests.Builders.EventIngestion;
using SmartSentinelEye.Integration.Tests.Fixtures;

namespace SmartSentinelEye.Integration.Tests.EventIngestion;

[Collection(AspireCollection.Name)]
public class GrownPayloadStaysListableIntegrationTests(AspireFixture aspire)
{
    private const string Operator = "op-dresden@dresden.test";

    [Theory]
    [InlineData("1", 32_000)]
    [InlineData("1e308", 220)]
    public async Task An_accepted_payload_that_grows_in_the_store_does_not_break_the_listing(string number, int count)
    {
        using var events = await aspire.CreateAuthenticatedClientAsync(
            "event-ingestion", Operator, SeededCredentials.OpDresden);
        var kind = $"Grown{Guid.NewGuid():N}"[..20];

        var ingested = await events.PostAsJsonAsync("/events/manual", Body(kind, number, count));
        ingested.StatusCode.ShouldBe(HttpStatusCode.Created, await ingested.Content.ReadAsStringAsync());

        var listed = await events.GetAsync($"/events?kind={kind}");
        listed.StatusCode.ShouldBe(HttpStatusCode.OK, aspire.RecentLogs("event-ingestion"));

        var page = await listed.Content.ReadFromJsonAsync<JsonElement>();
        var item = page.GetProperty("items").EnumerateArray().ShouldHaveSingleItem();
        using var payload = JsonDocument.Parse(item.GetProperty("payload").GetString()!);
        payload.RootElement.GetArrayLength().ShouldBe(count);
    }

    [Fact]
    public async Task A_payload_that_would_grow_without_measure_is_refused()
    {
        using var events = await aspire.CreateAuthenticatedClientAsync(
            "event-ingestion", Operator, SeededCredentials.OpDresden);

        var refused = await events.PostAsJsonAsync("/events/manual", Body("GrownTooFar", "1e308", 10_000));

        refused.StatusCode.ShouldBe(HttpStatusCode.BadRequest, await refused.Content.ReadAsStringAsync());
        var problem = await refused.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("title").GetString().ShouldBe("EVENT_INVALID_INPUT");
    }

    private static IngestManualEventBody Body(string kind, string number, int count) =>
        new IngestManualEventBodyBuilder()
            .WithKind(kind)
            .WithOccurredAt(DateTimeOffset.UtcNow)
            .WithPayload(ArrayOf(number, count))
            .Build();

    private static JsonElement ArrayOf(string number, int count) =>
        JsonElement.Parse($"[{string.Join(',', Enumerable.Repeat(number, count))}]");
}
