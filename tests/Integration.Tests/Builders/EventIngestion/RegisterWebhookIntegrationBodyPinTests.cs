using System.Text.Json;
using SmartSentinelEye.Integration.Tests.Builders.WireEquivalence;

namespace SmartSentinelEye.Integration.Tests.Builders.EventIngestion;

[Trait("Category", "FixtureLogic")]
public sealed class RegisterWebhookIntegrationBodyPinTests
{
    private const string RowA = """{"name":"hook-fixed","defaultKind":"WebhookAlarm"}""";

    private const string WireFile = "EventIngestion/RegisterWebhookIntegrationBody.wire.json";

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

    [Fact]
    public void The_register_webhook_integration_builder_writes_the_row_a_bytes()
    {
        var rowB = new RegisterWebhookIntegrationBodyBuilder()
            .WithName("hook-fixed")
            .WithDefaultKind("WebhookAlarm")
            .Build();

        JsonSerializer.Serialize(rowB, JsonSerializerOptions.Web).ShouldBe(RowA);
        WirePin.AssertEquivalent(JsonDocument.Parse(RowA).RootElement, rowB, WireRulesReader.Read(WireFile));
    }

    [Fact]
    public void The_register_webhook_integration_builder_defaults_write_the_row_a_bytes()
    {
        JsonSerializer.Serialize(new RegisterWebhookIntegrationBodyBuilder().Build(), JsonSerializerOptions.Web).ShouldBe(RowA);
    }

    [Fact]
    public void The_register_webhook_integration_builder_setters_replace_the_name_and_the_default_kind()
    {
        JsonSerializer.Serialize(
            new RegisterWebhookIntegrationBodyBuilder().WithName("other-hook").WithDefaultKind("Other").Build(),
            JsonSerializerOptions.Web)
            .ShouldBe("""{"name":"other-hook","defaultKind":"Other"}""");
    }
}
