using System.Text.Json;
using SmartSentinelEye.Integration.Tests.Builders.WireEquivalence;

namespace SmartSentinelEye.Integration.Tests.Builders.EventIngestion;

[Trait("Category", "FixtureLogic")]
public sealed class ChangeEventSourceModeBodyPinTests
{
    private const string RowA = """{"mode":"Discovery"}""";

    [Fact]
    public void The_change_event_source_mode_body_as_written_today_serialises_the_mode_only()
    {
        var mode = "Discovery";

        // Row A: tests/Integration.Tests/EventIngestion/EventSourceModeApi.cs:80 at the base (1a49412d).
        var rowA = new { mode };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web)
            .ShouldBe("""{"mode":"Discovery"}""");
    }

    [Fact]
    public void The_change_event_source_mode_builder_writes_the_row_a_bytes()
    {
        var rowB = new ChangeEventSourceModeBodyBuilder().WithMode("Discovery").Build();

        JsonSerializer.Serialize(rowB, JsonSerializerOptions.Web).ShouldBe(RowA);
        WirePin.AssertEquivalent(
            JsonDocument.Parse(RowA).RootElement,
            rowB,
            WireRulesReader.Read("EventIngestion/ChangeEventSourceModeBody.wire.json"));
    }

    [Fact]
    public void The_change_event_source_mode_builder_default_writes_the_row_a_bytes()
    {
        JsonSerializer.Serialize(new ChangeEventSourceModeBodyBuilder().Build(), JsonSerializerOptions.Web).ShouldBe(RowA);
    }
}
