using System.Text.Json;
using SmartSentinelEye.Integration.Tests.Builders.WireEquivalence;

namespace SmartSentinelEye.Integration.Tests.Builders.Identity;

[Trait("Category", "FixtureLogic")]
public sealed class RotateWebhookIntegrationBodyBuilderTests
{
    [Fact]
    public void The_rotate_webhook_integration_builder_serialises_the_fab_identifier_only()
    {
        var rowA = new { fabId = "munich" };

        var rowB = new RotateWebhookIntegrationBodyBuilder().Build();

        JsonSerializer.Serialize(rowB, JsonSerializerOptions.Web).ShouldBe("""{"fabId":"munich"}""");
        WirePin.AssertEquivalent(rowA, rowB, WireRulesReader.Read("Identity/RotateWebhookIntegrationBody.wire.json"));
    }

    [Fact]
    public void The_rotate_webhook_integration_builder_setter_replaces_the_fab_identifier()
    {
        JsonSerializer.Serialize(new RotateWebhookIntegrationBodyBuilder().WithFabId("dresden").Build(), JsonSerializerOptions.Web)
            .ShouldBe("""{"fabId":"dresden"}""");
    }
}
