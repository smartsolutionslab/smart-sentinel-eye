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
}
