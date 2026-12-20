using System.Text.Json;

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
    }
}
