using System.Text.Json;
using SmartSentinelEye.Integration.Tests.Builders.WireEquivalence;

namespace SmartSentinelEye.Integration.Tests.Builders.Identity;

[Trait("Category", "FixtureLogic")]
public sealed class RotateWebhookIntegrationBodyPinTests
{
    private const string RowA = """{"fabId":"munich"}""";

    [Fact]
    public void The_rotate_webhook_integration_body_as_written_today_serialises_the_fab_identifier_only()
    {
        var fab = "munich";

        // Row A: tests/Integration.Tests/EventIngestion/CrossFabWebhookRotationEffectIntegrationTests.cs:157 at the base (1a49412d).
        var rowA = new { fabId = fab };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web)
            .ShouldBe("""{"fabId":"munich"}""");
    }

    [Fact]
    public void The_rotate_webhook_integration_builder_writes_the_row_a_bytes()
    {
        var rowB = new RotateWebhookIntegrationBodyBuilder().WithFabId("munich").Build();

        JsonSerializer.Serialize(rowB, JsonSerializerOptions.Web).ShouldBe(RowA);
        WirePin.AssertEquivalent(
            JsonDocument.Parse(RowA).RootElement,
            rowB,
            WireRulesReader.Read("Identity/RotateWebhookIntegrationBody.wire.json"));
    }

    [Fact]
    public void The_rotate_webhook_integration_builder_default_writes_the_row_a_bytes()
    {
        JsonSerializer.Serialize(new RotateWebhookIntegrationBodyBuilder().Build(), JsonSerializerOptions.Web).ShouldBe(RowA);
    }
}
