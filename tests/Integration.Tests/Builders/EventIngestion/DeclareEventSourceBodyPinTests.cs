using System.Text.Json;

namespace SmartSentinelEye.Integration.Tests.Builders.EventIngestion;

[Trait("Category", "FixtureLogic")]
public sealed class DeclareEventSourceBodyPinTests
{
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
}
