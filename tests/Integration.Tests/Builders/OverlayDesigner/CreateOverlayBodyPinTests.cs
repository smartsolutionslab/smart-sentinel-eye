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

    [Fact]
    public void The_overlay_builder_setters_are_wire_equivalent_to_the_body_as_written_today()
    {
        var rowA = new
        {
            name = "Other-ovl",
            elements = new[]
            {
                new
                {
                    kind = "Rectangle",
                    color = "#112233FF",
                    text = (string?)null,
                    normalizedX = 0.1m,
                    normalizedY = 0.25m,
                    normalizedWidth = 0.4m,
                    normalizedHeight = 0.125m,
                    fontSizePx = (int?)null,
                },
            },
        };

        var rowB = new CreateOverlayBodyBuilder()
            .WithName("Other-ovl")
            .WithElements(
                new OverlayElementBodyBuilder()
                    .WithKind("Rectangle")
                    .WithColor("#112233FF")
                    .WithoutText()
                    .At(0.1m, 0.25m)
                    .Sized(0.4m, 0.125m)
                    .WithoutFontSizePx()
                    .Build())
            .Build();

        WirePin.AssertEquivalent(rowA, rowB, WireRulesReader.Read("OverlayDesigner/CreateOverlayBody.wire.json"));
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
