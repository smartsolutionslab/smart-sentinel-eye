using System.Text.Json;
using SmartSentinelEye.Integration.Tests.Builders.WireEquivalence;

namespace SmartSentinelEye.Integration.Tests.Builders.LayoutComposition;

[Trait("Category", "FixtureLogic")]
public sealed class CreateLayoutBodyPinTests
{
    private static readonly Guid Camera = Guid.Parse("0190a000-0000-7000-8000-000000000001");
    private static readonly Guid Overlay = Guid.Parse("0190a000-0000-7000-8000-0000000000a1");

    [Fact]
    public void The_single_tile_layout_body_as_written_today_serialises_to_name_grid_and_one_plain_tile()
    {
        var name = "Line-fixed";
        var camera = Camera;

        // Row A: tests/Integration.Tests/LayoutComposition/EditRevisionIntegrationTests.cs:104 at the base.
        var rowA = new
        {
            name,
            grid = new { rows = 1, cols = 1 },
            tiles = new[] { new { cameraIdentifier = camera, overlayIdentifier = (Guid?)null, row = 0, col = 0 } },
        };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web)
            .ShouldBe("""{"name":"Line-fixed","grid":{"rows":1,"cols":1},"tiles":[{"cameraIdentifier":"0190a000-0000-7000-8000-000000000001","overlayIdentifier":null,"row":0,"col":0}]}""");

        var rowB = new CreateLayoutBodyBuilder().Build();

        WirePin.AssertEquivalent(rowA, rowB, WireRulesReader.Read("LayoutComposition/CreateLayoutBody.wire.json"));
    }

    [Fact]
    public void The_layout_body_with_an_overlay_on_the_first_tile_as_written_today_serialises_the_overlay_identifier()
    {
        var camera = Camera;
        var overlay = Overlay;

        // Row A: tests/Integration.Tests/LayoutComposition/OverlayFrameFabScopingIntegrationTests.cs:208 at the base.
        var rowA = new
        {
            name = "Ref-fixed",
            grid = new { rows = 1, cols = 1 },
            tiles = new[]
            {
                new
                {
                    cameraIdentifier = camera,
                    overlayIdentifier = (Guid?)overlay,
                    row = 0,
                    col = 0,
                },
            },
        };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web)
            .ShouldBe("""{"name":"Ref-fixed","grid":{"rows":1,"cols":1},"tiles":[{"cameraIdentifier":"0190a000-0000-7000-8000-000000000001","overlayIdentifier":"0190a000-0000-7000-8000-0000000000a1","row":0,"col":0}]}""");

        var rowB = new CreateLayoutBodyBuilder()
            .WithName("Ref-fixed")
            .WithTiles(new LayoutTileBodyBuilder().WithCamera(camera).WithOverlay(overlay).Build())
            .Build();

        WirePin.AssertEquivalent(rowA, rowB, WireRulesReader.Read("LayoutComposition/CreateLayoutBody.wire.json"));
    }

    [Fact]
    public void The_two_by_two_layout_body_as_written_today_serialises_four_tiles_with_only_the_first_overlaid()
    {
        var cameras = new[]
        {
            Guid.Parse("0190a000-0000-7000-8000-000000000001"),
            Guid.Parse("0190a000-0000-7000-8000-000000000002"),
            Guid.Parse("0190a000-0000-7000-8000-000000000003"),
            Guid.Parse("0190a000-0000-7000-8000-000000000004"),
        };
        var overlay = Overlay;

        // Row A: tests/Integration.Tests/LayoutComposition/LayoutLifecycleIntegrationTests.cs:165 at the base.
        object rowA = new
        {
            name = "Wall-fixed",
            grid = new { rows = 2, cols = 2 },
            tiles = new[]
            {
                new { cameraIdentifier = cameras[0], overlayIdentifier = (Guid?)overlay, row = 0, col = 0 },
                new { cameraIdentifier = cameras[1], overlayIdentifier = (Guid?)null, row = 0, col = 1 },
                new { cameraIdentifier = cameras[2], overlayIdentifier = (Guid?)null, row = 1, col = 0 },
                new { cameraIdentifier = cameras[3], overlayIdentifier = (Guid?)null, row = 1, col = 1 },
            },
        };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web)
            .ShouldBe("""{"name":"Wall-fixed","grid":{"rows":2,"cols":2},"tiles":[{"cameraIdentifier":"0190a000-0000-7000-8000-000000000001","overlayIdentifier":"0190a000-0000-7000-8000-0000000000a1","row":0,"col":0},{"cameraIdentifier":"0190a000-0000-7000-8000-000000000002","overlayIdentifier":null,"row":0,"col":1},{"cameraIdentifier":"0190a000-0000-7000-8000-000000000003","overlayIdentifier":null,"row":1,"col":0},{"cameraIdentifier":"0190a000-0000-7000-8000-000000000004","overlayIdentifier":null,"row":1,"col":1}]}""");

        var rowB = new CreateLayoutBodyBuilder()
            .WithName("Wall-fixed")
            .WithGrid(2, 2)
            .WithTiles(
                new LayoutTileBodyBuilder().WithCamera(cameras[0]).WithOverlay(overlay).At(0, 0).Build(),
                new LayoutTileBodyBuilder().WithCamera(cameras[1]).At(0, 1).Build(),
                new LayoutTileBodyBuilder().WithCamera(cameras[2]).At(1, 0).Build(),
                new LayoutTileBodyBuilder().WithCamera(cameras[3]).At(1, 1).Build())
            .Build();

        WirePin.AssertEquivalent(rowA, rowB, WireRulesReader.Read("LayoutComposition/CreateLayoutBody.wire.json"));
    }

    [Fact]
    public void The_spanned_tile_layout_body_as_written_today_serialises_row_span_and_col_span_on_every_tile()
    {
        var camera = Camera;

        // Row A: tests/Integration.Tests/LayoutComposition/TileSpanIntegrationTests.cs:467 (HeroWallBody) and :497 (Tile) at the base.
        object rowA = new
        {
            name = "Span-fixed",
            grid = new { rows = 3, cols = 3 },
            tiles = new[]
            {
                SpannedTile(camera, 0, 0, rowSpan: 2, colSpan: 2),
                SpannedTile(camera, 0, 2),
            },
        };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web)
            .ShouldBe("""{"name":"Span-fixed","grid":{"rows":3,"cols":3},"tiles":[{"cameraIdentifier":"0190a000-0000-7000-8000-000000000001","overlayIdentifier":null,"row":0,"col":0,"rowSpan":2,"colSpan":2},{"cameraIdentifier":"0190a000-0000-7000-8000-000000000001","overlayIdentifier":null,"row":0,"col":2,"rowSpan":1,"colSpan":1}]}""");

        var rowB = new CreateLayoutBodyBuilder()
            .WithName("Span-fixed")
            .WithGrid(3, 3)
            .WithTiles(
                new LayoutTileBodyBuilder().WithCamera(camera).At(0, 0).Spanning(2, 2).Build(),
                new LayoutTileBodyBuilder().WithCamera(camera).At(0, 2).Spanning(1, 1).Build())
            .Build();

        WirePin.AssertEquivalent(rowA, rowB, WireRulesReader.Read("LayoutComposition/CreateLayoutBody.wire.json"));
    }

    [Fact]
    public void The_edit_revision_body_without_spans_as_written_today_serialises_to_grid_and_tiles_only()
    {
        var camera = Camera;

        // Row A: tests/Integration.Tests/LayoutComposition/EditRevisionIntegrationTests.cs:38 at the base.
        object rowA = new
        {
            grid = new { rows = 1, cols = 1 },
            tiles = new[] { new { cameraIdentifier = camera, overlayIdentifier = (Guid?)null, row = 0, col = 0 } },
        };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web)
            .ShouldBe("""{"grid":{"rows":1,"cols":1},"tiles":[{"cameraIdentifier":"0190a000-0000-7000-8000-000000000001","overlayIdentifier":null,"row":0,"col":0}]}""");

        var rowB = new EditLayoutRevisionBodyBuilder().Build();

        WirePin.AssertEquivalent(rowA, rowB, WireRulesReader.Read("LayoutComposition/EditLayoutRevisionBody.wire.json"));
    }

    [Fact]
    public void The_edit_revision_body_with_a_spanned_tile_as_written_today_serialises_the_spans()
    {
        var camera = Camera;

        // Row A: tests/Integration.Tests/LayoutComposition/TileSpanIntegrationTests.cs:381 at the base.
        object rowA = new
        {
            grid = new { rows = 3, cols = 3 },
            tiles = new[] { SpannedTile(camera, 0, 0, rowSpan: 2, colSpan: 2) },
        };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web)
            .ShouldBe("""{"grid":{"rows":3,"cols":3},"tiles":[{"cameraIdentifier":"0190a000-0000-7000-8000-000000000001","overlayIdentifier":null,"row":0,"col":0,"rowSpan":2,"colSpan":2}]}""");

        var rowB = new EditLayoutRevisionBodyBuilder()
            .WithGrid(3, 3)
            .WithTiles(new LayoutTileBodyBuilder().WithCamera(camera).At(0, 0).Spanning(2, 2).Build())
            .Build();

        WirePin.AssertEquivalent(rowA, rowB, WireRulesReader.Read("LayoutComposition/EditLayoutRevisionBody.wire.json"));
    }

    // Verbatim from TileSpanIntegrationTests.cs:497 at the base.
    private static object SpannedTile(Guid camera, int row, int col, int rowSpan = 1, int colSpan = 1) => new
    {
        cameraIdentifier = camera,
        overlayIdentifier = (Guid?)null,
        row,
        col,
        rowSpan,
        colSpan,
    };

    [Fact]
    public void The_create_layout_builder_setters_are_wire_equivalent_to_a_single_tile_body_with_other_inputs()
    {
        var other = Guid.Parse("0190a000-0000-7000-8000-000000000002");

        var rowA = new
        {
            name = "Other-fixed",
            grid = new { rows = 1, cols = 2 },
            tiles = new[] { new { cameraIdentifier = other, overlayIdentifier = (Guid?)null, row = 0, col = 1 } },
        };

        var rowB = new CreateLayoutBodyBuilder()
            .WithName("Other-fixed")
            .WithGrid(1, 2)
            .WithTiles(new LayoutTileBodyBuilder().WithCamera(other).At(0, 1).Build())
            .Build();

        WirePin.AssertEquivalent(rowA, rowB, WireRulesReader.Read("LayoutComposition/CreateLayoutBody.wire.json"));
    }

    [Fact]
    public void The_edit_revision_builder_setters_are_wire_equivalent_to_a_single_tile_body_with_other_inputs()
    {
        var other = Guid.Parse("0190a000-0000-7000-8000-000000000002");

        var rowA = new
        {
            grid = new { rows = 1, cols = 2 },
            tiles = new[] { new { cameraIdentifier = other, overlayIdentifier = (Guid?)Overlay, row = 0, col = 1 } },
        };

        var rowB = new EditLayoutRevisionBodyBuilder()
            .WithGrid(1, 2)
            .WithTiles(new LayoutTileBodyBuilder().WithCamera(other).WithOverlay(Overlay).At(0, 1).Build())
            .Build();

        WirePin.AssertEquivalent(rowA, rowB, WireRulesReader.Read("LayoutComposition/EditLayoutRevisionBody.wire.json"));
    }
}
