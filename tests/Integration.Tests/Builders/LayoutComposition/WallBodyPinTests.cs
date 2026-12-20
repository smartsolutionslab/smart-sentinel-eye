using System.Text.Json;

namespace SmartSentinelEye.Integration.Tests.Builders.LayoutComposition;

[Trait("Category", "FixtureLogic")]
public sealed class WallBodyPinTests
{
    private static readonly Guid SceneA = Guid.Parse("0190a000-0000-7000-8000-0000000000b1");
    private static readonly Guid SceneB = Guid.Parse("0190a000-0000-7000-8000-0000000000b2");

    [Fact]
    public void The_create_wall_body_as_written_today_serialises_to_name_and_scenes()
    {
        var name = "Wall-fixed";
        IReadOnlyList<Guid> scenes = [SceneA, SceneB];

        // Row A: tests/Integration.Tests/LayoutComposition/WallEndpointsTests.cs:530 at the base.
        var rowA = new { name, scenes };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web)
            .ShouldBe("""{"name":"Wall-fixed","scenes":["0190a000-0000-7000-8000-0000000000b1","0190a000-0000-7000-8000-0000000000b2"]}""");
    }

    [Fact]
    public void The_edit_scenes_body_as_written_today_serialises_to_scenes_only()
    {
        var a = SceneA;
        var c = SceneB;

        // Row A: tests/Integration.Tests/LayoutComposition/WallEndpointsTests.cs:422 at the base.
        var rowA = new { scenes = new[] { a, c } };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web)
            .ShouldBe("""{"scenes":["0190a000-0000-7000-8000-0000000000b1","0190a000-0000-7000-8000-0000000000b2"]}""");
    }

    [Fact]
    public void The_switch_next_body_as_written_today_serialises_to_target_only()
    {
        // Row A: tests/Integration.Tests/LayoutComposition/WallEndpointsTests.cs:99 at the base.
        var rowA = new { target = "next" };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web)
            .ShouldBe("""{"target":"next"}""");
    }

    [Fact]
    public void The_switch_to_layout_body_as_written_today_serialises_to_target_and_layout()
    {
        var c = SceneA;

        // Row A: tests/Integration.Tests/LayoutComposition/WallEndpointsTests.cs:129 at the base.
        var rowA = new { target = "layout", layout = c };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web)
            .ShouldBe("""{"target":"layout","layout":"0190a000-0000-7000-8000-0000000000b1"}""");
    }
}
