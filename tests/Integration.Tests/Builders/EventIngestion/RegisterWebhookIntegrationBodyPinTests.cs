using System.Text.Json;

namespace SmartSentinelEye.Integration.Tests.Builders.EventIngestion;

[Trait("Category", "FixtureLogic")]
public sealed class RegisterWebhookIntegrationBodyPinTests
{
    [Fact]
    public void The_register_webhook_integration_body_as_written_today_serialises_name_and_default_kind()
    {
        var name = "hook-fixed";

        // Row A: tests/Integration.Tests/EventIngestion/CrossFabWebhookRotationEffectIntegrationTests.cs:146 at the base (1a49412d).
        // The same shape is written at FabStorageRefusalIntegrationTests.cs:97, OutboxSurvivesAKillTests.cs:57,
        // RevokedWebhookDeliveryIsLoggedIntegrationTests.cs:254 and :326, WebhookBearerValidationIntegrationTests.cs:178,
        // WebhookIntegrationConcurrencyIntegrationTests.cs:135, WebhookRegistrationAuditIntegrationTests.cs:36, :65, :70, :85, :90, :103,
        // WebhookRegistryFabScopingIntegrationTests.cs:33, :53, :66, :79, :102 and WebhookRevocationRefusesDeliveryIntegrationTests.cs:188.
        var rowA = new { name, defaultKind = "WebhookAlarm" };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web)
            .ShouldBe("""{"name":"hook-fixed","defaultKind":"WebhookAlarm"}""");
    }
}
