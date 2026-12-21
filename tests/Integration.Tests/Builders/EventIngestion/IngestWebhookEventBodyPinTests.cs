using System.Text.Json;

namespace SmartSentinelEye.Integration.Tests.Builders.EventIngestion;

[Trait("Category", "FixtureLogic")]
public sealed class IngestWebhookEventBodyPinTests
{
    private const string Expected = """{"payload":{"severity":"high"}}""";

    [Fact]
    public void The_webhook_event_body_with_a_parsed_json_element_payload_as_written_today_carries_only_the_payload()
    {
        var payload = JsonDocument.Parse("""{"severity":"high"}""").RootElement;

        // Row A: tests/Integration.Tests/EventIngestion/CrossFabWebhookRotationEffectIntegrationTests.cs:180 at the base (1a49412d).
        // The same shape is written at RevokedWebhookDeliveryIsLoggedIntegrationTests.cs:301,
        // WebhookBearerValidationIntegrationTests.cs:211 and WebhookRevocationRefusesDeliveryIntegrationTests.cs:287.
        var rowA = new { payload };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web).ShouldBe(Expected);
    }

    [Fact]
    public void The_webhook_event_body_with_an_anonymous_object_payload_as_written_today_serialises_like_the_parsed_element_one()
    {
        // Row A: tests/Integration.Tests/EventIngestion/FabStorageRefusalIntegrationTests.cs:202 at the base (1a49412d).
        var rowA = new { payload = new { severity = "high" } };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web).ShouldBe(Expected);
    }
}
