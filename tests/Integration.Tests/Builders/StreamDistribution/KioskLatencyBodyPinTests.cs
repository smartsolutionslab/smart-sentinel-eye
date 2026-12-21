using System.Text.Json;

namespace SmartSentinelEye.Integration.Tests.Builders.StreamDistribution;

[Trait("Category", "FixtureLogic")]
public sealed class KioskLatencyBodyPinTests
{
    [Fact]
    public void The_kiosk_latency_body_as_written_today_serialises_to_an_empty_object()
    {
        // Row A: tests/Integration.Tests/StreamDistribution/WhepAuthorizeRateLimitTests.cs:427 at the base.
        var rowA = new { };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web).ShouldBe("{}");
    }
}
