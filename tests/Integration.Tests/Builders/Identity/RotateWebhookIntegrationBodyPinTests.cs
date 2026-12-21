using System.Text.Json;

namespace SmartSentinelEye.Integration.Tests.Builders.Identity;

[Trait("Category", "FixtureLogic")]
public sealed class RotateWebhookIntegrationBodyPinTests
{
    [Fact]
    public void The_rotate_webhook_integration_body_as_written_today_serialises_the_fab_identifier_only()
    {
        var fab = "munich";

        // Row A: tests/Integration.Tests/EventIngestion/CrossFabWebhookRotationEffectIntegrationTests.cs:157 at the base (1a49412d).
        var rowA = new { fabId = fab };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web)
            .ShouldBe("""{"fabId":"munich"}""");
    }
}
