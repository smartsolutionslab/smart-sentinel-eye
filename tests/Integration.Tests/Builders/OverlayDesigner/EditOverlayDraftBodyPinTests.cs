using System.Text.Json;
using SmartSentinelEye.Integration.Tests.Builders.WireEquivalence;

namespace SmartSentinelEye.Integration.Tests.Builders.OverlayDesigner;

[Trait("Category", "FixtureLogic")]
public sealed class EditOverlayDraftBodyPinTests
{
    // The call sites send these through OverlayRequests.PatchAsync / JsonContent.Create, which serialise with JsonSerializerOptions.Web.

    [Fact]
    public void The_edit_body_of_one_text_label_as_written_today_serialises_the_decimals_exactly_as_written()
    {
        // Row A: tests/Integration.Tests/OverlayDesigner/OverlayRevisionLifecycleIntegrationTests.cs:63, with SampleLabelBody at :23 ("Updated label", 64).
        var rowA = new
        {
            elements = new[]
            {
                new
                {
                    kind = "Text",
                    color = "#9F9F9FD9",
                    text = "Updated label",
                    normalizedX = 0.5m,
                    normalizedY = 0.05m,
                    normalizedWidth = 0.3m,
                    normalizedHeight = 0.08m,
                    fontSizePx = 64,
                },
            },
        };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web)
            .ShouldBe("""{"elements":[{"kind":"Text","color":"#9F9F9FD9","text":"Updated label","normalizedX":0.5,"normalizedY":0.05,"normalizedWidth":0.3,"normalizedHeight":0.08,"fontSizePx":64}]}""");
    }

    [Fact]
    public void The_edit_body_of_three_text_labels_as_written_today_repeats_the_label_shape_per_element()
    {
        // Row A: tests/Integration.Tests/OverlayDesigner/OverlayRevisionLifecycleIntegrationTests.cs:325 (SampleLabelBody at :23), values "X", "B", "C" at the default font size.
        static object Label(string text) => new
        {
            kind = "Text",
            color = "#9F9F9FD9",
            text,
            normalizedX = 0.5m,
            normalizedY = 0.05m,
            normalizedWidth = 0.3m,
            normalizedHeight = 0.08m,
            fontSizePx = 48,
        };

        var rowA = new { elements = new[] { Label("X"), Label("B"), Label("C") } };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web)
            .ShouldBe("""{"elements":[{"kind":"Text","color":"#9F9F9FD9","text":"X","normalizedX":0.5,"normalizedY":0.05,"normalizedWidth":0.3,"normalizedHeight":0.08,"fontSizePx":48},{"kind":"Text","color":"#9F9F9FD9","text":"B","normalizedX":0.5,"normalizedY":0.05,"normalizedWidth":0.3,"normalizedHeight":0.08,"fontSizePx":48},{"kind":"Text","color":"#9F9F9FD9","text":"C","normalizedX":0.5,"normalizedY":0.05,"normalizedWidth":0.3,"normalizedHeight":0.08,"fontSizePx":48}]}""");
    }

    [Fact]
    public void The_edit_body_of_a_reordered_mixed_kind_set_omits_text_and_font_size_on_the_shapes()
    {
        // Row A: tests/Integration.Tests/OverlayDesigner/OverlayRevisionLifecycleIntegrationTests.cs:508-516, element literals verbatim.
        object[] reordered =
        [
            new { kind = "Ellipse", color = "#2E7D32FF", normalizedX = 0.3m, normalizedY = 0.3m, normalizedWidth = 0.2m, normalizedHeight = 0.2m },
            new { kind = "Text", color = "#9F9F9FD9", text = "Zone A", normalizedX = 0.5m, normalizedY = 0.05m, normalizedWidth = 0.3m, normalizedHeight = 0.08m, fontSizePx = 48 },
            new { kind = "Box", color = "#1565C0FF", normalizedX = 0.1m, normalizedY = 0.1m, normalizedWidth = 0.2m, normalizedHeight = 0.2m },
        ];

        var rowA = new { elements = reordered };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web)
            .ShouldBe("""{"elements":[{"kind":"Ellipse","color":"#2E7D32FF","normalizedX":0.3,"normalizedY":0.3,"normalizedWidth":0.2,"normalizedHeight":0.2},{"kind":"Text","color":"#9F9F9FD9","text":"Zone A","normalizedX":0.5,"normalizedY":0.05,"normalizedWidth":0.3,"normalizedHeight":0.08,"fontSizePx":48},{"kind":"Box","color":"#1565C0FF","normalizedX":0.1,"normalizedY":0.1,"normalizedWidth":0.2,"normalizedHeight":0.2}]}""");
    }

    [Fact]
    public void The_edit_body_with_no_members_as_written_today_is_an_empty_object()
    {
        // Row A: tests/Integration.Tests/OverlayDesigner/OverlayGeometryValidationIntegrationTests.cs:195 (Edit_without_a_label).
        var rowA = new { };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web).ShouldBe("{}");
    }

    [Fact]
    public void The_edit_body_with_a_null_element_as_written_today_carries_a_json_null_in_the_array()
    {
        // Row A: tests/Integration.Tests/OverlayDesigner/OverlayGeometryValidationIntegrationTests.cs:241 (Edit_with_a_null_label_element).
        var rowA = new { elements = new object?[] { null } };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web).ShouldBe("""{"elements":[null]}""");
    }

    private static readonly WireRules Rules = WireRulesReader.Read("OverlayDesigner/EditOverlayDraftBody.wire.json");

    private static void AssertBuiltBodyMatches(string rowA, EditOverlayDraftBody rowB) =>
        CanonicalJson.AreEquivalent(rowA, JsonSerializer.Serialize(rowB, JsonSerializerOptions.Web), Rules).ShouldBeTrue();

    private static OverlayElementBodyBuilder Label(string text) => new OverlayElementBodyBuilder().WithText(text);

    [Fact]
    public void The_edit_body_builder_matches_the_body_of_one_text_label_as_written_today()
    {
        var rowB = new EditOverlayDraftBodyBuilder().WithElements(Label("Updated label").WithFontSizePx(64).Build()).Build();

        AssertBuiltBodyMatches(
            """{"elements":[{"kind":"Text","color":"#9F9F9FD9","text":"Updated label","normalizedX":0.5,"normalizedY":0.05,"normalizedWidth":0.3,"normalizedHeight":0.08,"fontSizePx":64}]}""",
            rowB);
    }

    [Fact]
    public void The_edit_body_builder_matches_the_body_of_three_text_labels_as_written_today()
    {
        var rowB = new EditOverlayDraftBodyBuilder().WithElements(Label("X").Build(), Label("B").Build(), Label("C").Build()).Build();

        AssertBuiltBodyMatches(
            """{"elements":[{"kind":"Text","color":"#9F9F9FD9","text":"X","normalizedX":0.5,"normalizedY":0.05,"normalizedWidth":0.3,"normalizedHeight":0.08,"fontSizePx":48},{"kind":"Text","color":"#9F9F9FD9","text":"B","normalizedX":0.5,"normalizedY":0.05,"normalizedWidth":0.3,"normalizedHeight":0.08,"fontSizePx":48},{"kind":"Text","color":"#9F9F9FD9","text":"C","normalizedX":0.5,"normalizedY":0.05,"normalizedWidth":0.3,"normalizedHeight":0.08,"fontSizePx":48}]}""",
            rowB);
    }

    [Fact]
    public void The_edit_body_builder_matches_the_reordered_mixed_kind_body_as_written_today()
    {
        var rowB = new EditOverlayDraftBodyBuilder()
            .WithElements(
                new OverlayElementBodyBuilder()
                    .WithKind("Ellipse")
                    .WithColor("#2E7D32FF")
                    .WithoutText()
                    .At(0.3m, 0.3m)
                    .Sized(0.2m, 0.2m)
                    .WithoutFontSizePx()
                    .Build(),
                Label("Zone A").Build(),
                new OverlayElementBodyBuilder()
                    .WithKind("Box")
                    .WithColor("#1565C0FF")
                    .WithoutText()
                    .At(0.1m, 0.1m)
                    .Sized(0.2m, 0.2m)
                    .WithoutFontSizePx()
                    .Build())
            .Build();

        AssertBuiltBodyMatches(
            """{"elements":[{"kind":"Ellipse","color":"#2E7D32FF","normalizedX":0.3,"normalizedY":0.3,"normalizedWidth":0.2,"normalizedHeight":0.2},{"kind":"Text","color":"#9F9F9FD9","text":"Zone A","normalizedX":0.5,"normalizedY":0.05,"normalizedWidth":0.3,"normalizedHeight":0.08,"fontSizePx":48},{"kind":"Box","color":"#1565C0FF","normalizedX":0.1,"normalizedY":0.1,"normalizedWidth":0.2,"normalizedHeight":0.2}]}""",
            rowB);
        JsonSerializer.Serialize(rowB, JsonSerializerOptions.Web).ShouldNotContain("null");
    }

    [Fact]
    public void The_edit_body_builder_without_elements_serialises_to_an_empty_object()
    {
        var rowB = new EditOverlayDraftBodyBuilder().WithoutElements().Build();

        JsonSerializer.Serialize(rowB, JsonSerializerOptions.Web).ShouldBe("{}");
    }

    [Fact]
    public void The_edit_body_builder_with_a_null_element_carries_a_json_null_in_the_array()
    {
        var rowB = new EditOverlayDraftBodyBuilder().WithNullElement().Build();

        JsonSerializer.Serialize(rowB, JsonSerializerOptions.Web).ShouldBe("""{"elements":[null]}""");
    }
}
