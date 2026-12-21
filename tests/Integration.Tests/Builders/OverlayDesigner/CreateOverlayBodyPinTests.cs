using System.Text.Json;
using SmartSentinelEye.Integration.Tests.Builders.WireEquivalence;

namespace SmartSentinelEye.Integration.Tests.Builders.OverlayDesigner;

[Trait("Category", "FixtureLogic")]
public sealed class CreateOverlayBodyPinTests
{
    [Fact]
    public void The_label_overlay_body_as_written_today_serialises_the_decimals_exactly_as_written()
    {
        // Row A: tests/Integration.Tests/LayoutComposition/OverlayFrameFabScopingIntegrationTests.cs:154 at the base.
        var rowA = new
        {
            name = "Ovl-fixed",
            elements = new[]
            {
                new
                {
                    kind = "Text",
                    color = "#9F9F9FD9",
                    text = "Production Line 1",
                    normalizedX = 0.5m,
                    normalizedY = 0.05m,
                    normalizedWidth = 0.3m,
                    normalizedHeight = 0.08m,
                    fontSizePx = 48,
                },
            },
        };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web)
            .ShouldBe("""{"name":"Ovl-fixed","elements":[{"kind":"Text","color":"#9F9F9FD9","text":"Production Line 1","normalizedX":0.5,"normalizedY":0.05,"normalizedWidth":0.3,"normalizedHeight":0.08,"fontSizePx":48}]}""");

        var rowB = new CreateOverlayBodyBuilder().Build();

        WirePin.AssertEquivalent(rowA, rowB, WireRulesReader.Read("OverlayDesigner/CreateOverlayBody.wire.json"));
    }

    private const string BoxBodyJson = """{"name":"Ovl-fixed","elements":[{"kind":"Box","color":"#1565C0FF","normalizedX":0.1,"normalizedY":0.1,"normalizedWidth":0.2,"normalizedHeight":0.2}]}""";

    [Fact]
    public void A_box_element_body_as_the_lifecycle_test_sends_it_has_no_text_and_no_font_size()
    {
        // Row A: tests/Integration.Tests/OverlayDesigner/OverlayLifecycleIntegrationTests.cs:127 at the base (fa58d477), element verbatim.
        var rowA = new
        {
            name = "Ovl-fixed",
            elements = new object[]
            {
                new { kind = "Box", color = "#1565C0FF", normalizedX = 0.1m, normalizedY = 0.1m, normalizedWidth = 0.2m, normalizedHeight = 0.2m },
            },
        };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web).ShouldBe(BoxBodyJson);
    }

    [Fact]
    public void A_box_element_built_without_text_and_font_size_serialises_without_either_member()
    {
        var rowB = new CreateOverlayBodyBuilder()
            .WithElements(
                new OverlayElementBodyBuilder()
                    .WithKind("Box")
                    .WithColor("#1565C0FF")
                    .WithoutText()
                    .At(0.1m, 0.1m)
                    .Sized(0.2m, 0.2m)
                    .WithoutFontSizePx()
                    .Build())
            .Build();

        JsonSerializer.Serialize(rowB, JsonSerializerOptions.Web).ShouldBe(BoxBodyJson);
    }

    [Fact]
    public void The_overlay_element_text_and_font_size_setters_are_wire_equivalent_to_the_body_as_written_today()
    {
        var rowA = new
        {
            name = "Ovl-fixed",
            elements = new[]
            {
                new
                {
                    kind = "Text",
                    color = "#9F9F9FD9",
                    text = "Other text",
                    normalizedX = 0.5m,
                    normalizedY = 0.05m,
                    normalizedWidth = 0.3m,
                    normalizedHeight = 0.08m,
                    fontSizePx = 24,
                },
            },
        };

        var rowB = new CreateOverlayBodyBuilder()
            .WithElements(new OverlayElementBodyBuilder().WithText("Other text").WithFontSizePx(24).Build())
            .Build();

        WirePin.AssertEquivalent(rowA, rowB, WireRulesReader.Read("OverlayDesigner/CreateOverlayBody.wire.json"));
    }

    [Fact]
    public void The_validation_element_body_as_written_today_orders_font_size_before_the_geometry()
    {
        // Row A: tests/Integration.Tests/OverlayDesigner/OverlayElementValidationIntegrationTests.cs:25 (ElementBody defaults) sent at :50.
        var rowA = new
        {
            name = "Val-fixed",
            elements = new[]
            {
                new
                {
                    kind = "Text",
                    color = "#9F9F9FD9",
                    text = "Zone A",
                    fontSizePx = 24,
                    normalizedX = 0.1m,
                    normalizedY = 0.1m,
                    normalizedWidth = 0.2m,
                    normalizedHeight = 0.2m,
                },
            },
        };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web)
            .ShouldBe("""{"name":"Val-fixed","elements":[{"kind":"Text","color":"#9F9F9FD9","text":"Zone A","fontSizePx":24,"normalizedX":0.1,"normalizedY":0.1,"normalizedWidth":0.2,"normalizedHeight":0.2}]}""");
    }

    [Fact]
    public void The_validation_box_element_body_as_written_today_sends_text_and_font_size_as_json_null()
    {
        // Row A: tests/Integration.Tests/OverlayDesigner/OverlayElementValidationIntegrationTests.cs:25 with kind "Box", text and fontSizePx null (:124).
        string? text = null;
        int? fontSizePx = null;
        var rowA = new
        {
            name = "Ceil-fixed",
            elements = new[]
            {
                new
                {
                    kind = "Box",
                    color = "#9F9F9FD9",
                    text,
                    fontSizePx,
                    normalizedX = 0.1m,
                    normalizedY = 0.1m,
                    normalizedWidth = 0.2m,
                    normalizedHeight = 0.2m,
                },
            },
        };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web)
            .ShouldBe("""{"name":"Ceil-fixed","elements":[{"kind":"Box","color":"#9F9F9FD9","text":null,"fontSizePx":null,"normalizedX":0.1,"normalizedY":0.1,"normalizedWidth":0.2,"normalizedHeight":0.2}]}""");
    }

    [Fact]
    public void The_validation_element_body_without_a_colour_as_written_today_sends_colour_as_json_null()
    {
        // Row A: tests/Integration.Tests/OverlayDesigner/OverlayElementValidationIntegrationTests.cs:25 with color null (:92).
        string? color = null;
        var rowA = new
        {
            name = "Val-fixed",
            elements = new[]
            {
                new
                {
                    kind = "Text",
                    color,
                    text = "Zone A",
                    fontSizePx = 24,
                    normalizedX = 0.1m,
                    normalizedY = 0.1m,
                    normalizedWidth = 0.2m,
                    normalizedHeight = 0.2m,
                },
            },
        };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web)
            .ShouldBe("""{"name":"Val-fixed","elements":[{"kind":"Text","color":null,"text":"Zone A","fontSizePx":24,"normalizedX":0.1,"normalizedY":0.1,"normalizedWidth":0.2,"normalizedHeight":0.2}]}""");
    }

    [Fact]
    public void A_mixed_kind_body_as_the_branching_test_sends_it_omits_text_and_font_size_on_the_shapes()
    {
        // Row A: tests/Integration.Tests/OverlayDesigner/OverlayRevisionLifecycleIntegrationTests.cs:218 (also :485 and OverlayLifecycleIntegrationTests.cs:121, a two-element subset), element literals verbatim.
        var rowA = new
        {
            name = "Branch3-fixed",
            elements = new object[]
            {
                new { kind = "Box", color = "#1565C0FF", normalizedX = 0.1m, normalizedY = 0.1m, normalizedWidth = 0.2m, normalizedHeight = 0.2m },
                new { kind = "Text", color = "#9F9F9FD9", text = "Second", normalizedX = 0.2m, normalizedY = 0.2m, normalizedWidth = 0.2m, normalizedHeight = 0.2m, fontSizePx = 20 },
                new { kind = "Ellipse", color = "#2E7D32FF", normalizedX = 0.3m, normalizedY = 0.3m, normalizedWidth = 0.2m, normalizedHeight = 0.2m },
            },
        };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web)
            .ShouldBe("""{"name":"Branch3-fixed","elements":[{"kind":"Box","color":"#1565C0FF","normalizedX":0.1,"normalizedY":0.1,"normalizedWidth":0.2,"normalizedHeight":0.2},{"kind":"Text","color":"#9F9F9FD9","text":"Second","normalizedX":0.2,"normalizedY":0.2,"normalizedWidth":0.2,"normalizedHeight":0.2,"fontSizePx":20},{"kind":"Ellipse","color":"#2E7D32FF","normalizedX":0.3,"normalizedY":0.3,"normalizedWidth":0.2,"normalizedHeight":0.2}]}""");
    }

    [Fact]
    public void A_body_with_a_null_element_as_written_today_carries_a_json_null_in_the_array()
    {
        // Row A: tests/Integration.Tests/OverlayDesigner/OverlayGeometryValidationIntegrationTests.cs:216-222 (Create_with_a_null_label_element).
        var rowA = new
        {
            name = "Geo-fixed",
            elements = new object?[] { null },
        };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web).ShouldBe("""{"name":"Geo-fixed","elements":[null]}""");
    }

    private static readonly WireRules Rules = WireRulesReader.Read("OverlayDesigner/CreateOverlayBody.wire.json");

    private static void AssertBuiltBodyMatches(string rowA, CreateOverlayBody rowB) =>
        CanonicalJson.AreEquivalent(rowA, JsonSerializer.Serialize(rowB, JsonSerializerOptions.Web), Rules).ShouldBeTrue();

    private static OverlayElementBodyBuilder Zone() =>
        new OverlayElementBodyBuilder().WithText("Zone A").WithFontSizePx(24).At(0.1m, 0.1m).Sized(0.2m, 0.2m);

    [Fact]
    public void The_create_body_builder_matches_the_validation_element_body_as_written_today()
    {
        var rowB = new CreateOverlayBodyBuilder().WithName("Val-fixed").WithElements(Zone().Build()).Build();

        AssertBuiltBodyMatches(
            """{"name":"Val-fixed","elements":[{"kind":"Text","color":"#9F9F9FD9","text":"Zone A","fontSizePx":24,"normalizedX":0.1,"normalizedY":0.1,"normalizedWidth":0.2,"normalizedHeight":0.2}]}""",
            rowB);
    }

    [Fact]
    public void The_create_body_builder_matches_the_validation_box_body_that_sends_text_and_font_size_as_json_null()
    {
        var rowB = new CreateOverlayBodyBuilder()
            .WithName("Ceil-fixed")
            .WithElements(Zone().WithKind("Box").WithoutText().WithoutFontSizePx().Build())
            .Build();

        AssertBuiltBodyMatches(
            """{"name":"Ceil-fixed","elements":[{"kind":"Box","color":"#9F9F9FD9","text":null,"fontSizePx":null,"normalizedX":0.1,"normalizedY":0.1,"normalizedWidth":0.2,"normalizedHeight":0.2}]}""",
            rowB);
    }

    [Fact]
    public void The_create_body_builder_matches_the_mixed_kind_body_as_written_today()
    {
        var rowB = new CreateOverlayBodyBuilder()
            .WithName("Branch3-fixed")
            .WithElements(
                new OverlayElementBodyBuilder()
                    .WithKind("Box")
                    .WithColor("#1565C0FF")
                    .WithoutText()
                    .At(0.1m, 0.1m)
                    .Sized(0.2m, 0.2m)
                    .WithoutFontSizePx()
                    .Build(),
                new OverlayElementBodyBuilder().WithText("Second").At(0.2m, 0.2m).Sized(0.2m, 0.2m).WithFontSizePx(20).Build(),
                new OverlayElementBodyBuilder()
                    .WithKind("Ellipse")
                    .WithColor("#2E7D32FF")
                    .WithoutText()
                    .At(0.3m, 0.3m)
                    .Sized(0.2m, 0.2m)
                    .WithoutFontSizePx()
                    .Build())
            .Build();

        AssertBuiltBodyMatches(
            """{"name":"Branch3-fixed","elements":[{"kind":"Box","color":"#1565C0FF","normalizedX":0.1,"normalizedY":0.1,"normalizedWidth":0.2,"normalizedHeight":0.2},{"kind":"Text","color":"#9F9F9FD9","text":"Second","normalizedX":0.2,"normalizedY":0.2,"normalizedWidth":0.2,"normalizedHeight":0.2,"fontSizePx":20},{"kind":"Ellipse","color":"#2E7D32FF","normalizedX":0.3,"normalizedY":0.3,"normalizedWidth":0.2,"normalizedHeight":0.2}]}""",
            rowB);
    }

    [Fact]
    public void The_create_body_builder_with_a_null_element_carries_a_json_null_in_the_array()
    {
        var rowB = new CreateOverlayBodyBuilder().WithName("Geo-fixed").WithNullElement().Build();

        JsonSerializer.Serialize(rowB, JsonSerializerOptions.Web).ShouldBe("""{"name":"Geo-fixed","elements":[null]}""");
    }

    [Fact]
    public void The_create_body_builder_matches_the_validation_element_body_that_sends_colour_as_json_null()
    {
        var rowB = new CreateOverlayBodyBuilder().WithName("Val-fixed").WithElements(Zone().WithNullColor().Build()).Build();

        JsonSerializer.Serialize(rowB, JsonSerializerOptions.Web)
            .ShouldBe("""{"name":"Val-fixed","elements":[{"kind":"Text","color":null,"text":"Zone A","normalizedX":0.1,"normalizedY":0.1,"normalizedWidth":0.2,"normalizedHeight":0.2,"fontSizePx":24}]}""");
        AssertBuiltBodyMatches(
            """{"name":"Val-fixed","elements":[{"kind":"Text","color":null,"text":"Zone A","fontSizePx":24,"normalizedX":0.1,"normalizedY":0.1,"normalizedWidth":0.2,"normalizedHeight":0.2}]}""",
            rowB);
    }
}
