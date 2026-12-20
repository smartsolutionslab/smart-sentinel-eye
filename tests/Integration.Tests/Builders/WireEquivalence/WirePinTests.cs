using Shouldly;

namespace SmartSentinelEye.Integration.Tests.Builders.WireEquivalence;

[Trait("Category", "FixtureLogic")]
public sealed class WirePinTests
{
    [Fact]
    public void Two_objects_with_the_same_members_in_the_same_order_are_equivalent()
    {
        var rowA = new { name = "Cam", rtspUrl = "rtsp://host/a" };
        var rowB = new { name = "Cam", rtspUrl = "rtsp://host/a" };

        Should.NotThrow(() => WirePin.AssertEquivalent(rowA, rowB, WireRules.None));
    }

    [Fact]
    public void Two_objects_with_the_same_members_in_a_different_order_are_equivalent()
    {
        var rowA = new { name = "Cam", rtspUrl = "rtsp://host/a" };
        var rowB = new { rtspUrl = "rtsp://host/a", name = "Cam" };

        Should.NotThrow(() => WirePin.AssertEquivalent(rowA, rowB, WireRules.None));
    }

    [Fact]
    public void Two_objects_with_different_values_are_not_equivalent()
    {
        var rowA = new { name = "Cam" };
        var rowB = new { name = "Other" };

        Should.Throw<ShouldAssertException>(() => WirePin.AssertEquivalent(rowA, rowB, WireRules.None));
    }

    [Fact]
    public void An_object_missing_a_member_is_not_equivalent()
    {
        var rowA = new { name = "Cam", rtspUrl = "rtsp://host/a" };
        var rowB = new { name = "Cam" };

        Should.Throw<ShouldAssertException>(() => WirePin.AssertEquivalent(rowA, rowB, WireRules.None));
    }
}
