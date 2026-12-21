using System.Text.Json;
using SmartSentinelEye.Integration.Tests.Builders.WireEquivalence;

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

    [Fact]
    public void The_kiosk_latency_builder_is_wire_equivalent_to_the_body_as_written_today()
    {
        var rowA = new { };

        var rowB = new KioskLatencyBodyBuilder().Build();

        WirePin.AssertEquivalent(rowA, rowB, WireRulesReader.Read("StreamDistribution/KioskLatencyBody.wire.json"));
        JsonSerializer.Serialize(rowB, JsonSerializerOptions.Web).ShouldBe(JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web));
    }
}
