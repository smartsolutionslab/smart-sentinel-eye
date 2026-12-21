using System.Text.Json;
using SmartSentinelEye.Integration.Tests.Builders.WireEquivalence;

namespace SmartSentinelEye.Integration.Tests.Builders.EventIngestion;

[Trait("Category", "FixtureLogic")]
public sealed class DeclareEventSourceBodyPinTests
{
    private const string RowA = """{"source":"source-fixed","mode":"Strict"}""";

    [Fact]
    public void The_declare_event_source_body_as_written_today_serialises_source_then_mode()
    {
        var source = "source-fixed";
        var mode = "Strict";

        // Row A: tests/Integration.Tests/EventIngestion/EventSourceModeApi.cs:56 at the base (1a49412d).
        // The same shape is written at EventSourceModeApi.cs:63.
        var rowA = new { source, mode };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web)
            .ShouldBe("""{"source":"source-fixed","mode":"Strict"}""");
    }

    [Fact]
    public void The_declare_event_source_builder_writes_the_row_a_bytes()
    {
        var rowB = new DeclareEventSourceBodyBuilder().WithSource("source-fixed").WithMode("Strict").Build();

        JsonSerializer.Serialize(rowB, JsonSerializerOptions.Web).ShouldBe(RowA);
        WirePin.AssertEquivalent(
            JsonDocument.Parse(RowA).RootElement,
            rowB,
            WireRulesReader.Read("EventIngestion/DeclareEventSourceBody.wire.json"));
    }

    [Fact]
    public void The_declare_event_source_builder_default_writes_the_row_a_bytes()
    {
        JsonSerializer.Serialize(new DeclareEventSourceBodyBuilder().Build(), JsonSerializerOptions.Web).ShouldBe(RowA);
    }
}
