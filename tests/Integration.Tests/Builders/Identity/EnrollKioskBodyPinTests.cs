using System.Text.Json;
using SmartSentinelEye.Integration.Tests.Builders.WireEquivalence;

namespace SmartSentinelEye.Integration.Tests.Builders.Identity;

[Trait("Category", "FixtureLogic")]
public sealed class EnrollKioskBodyPinTests
{
    [Fact]
    public void The_enroll_kiosk_body_as_written_today_serialises_to_name_only()
    {
        var name = "t258-wall-fixed";

        // Row A: tests/Integration.Tests/LayoutComposition/WallEndpointsTests.cs:493 at the base.
        var rowA = new { name };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web)
            .ShouldBe("""{"name":"t258-wall-fixed"}""");

        var rowB = new EnrollKioskBodyBuilder().Build();

        WirePin.AssertEquivalent(rowA, rowB, WireRulesReader.Read("Identity/EnrollKioskBody.wire.json"));
    }

    [Fact]
    public void The_enroll_kiosk_builder_setter_is_wire_equivalent_to_the_body_as_written_today()
    {
        var rowA = new { name = "other-kiosk" };

        var rowB = new EnrollKioskBodyBuilder().WithName("other-kiosk").Build();

        WirePin.AssertEquivalent(rowA, rowB, WireRulesReader.Read("Identity/EnrollKioskBody.wire.json"));
    }
}
