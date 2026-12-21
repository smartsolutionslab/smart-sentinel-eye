using System.Text.Json;

namespace SmartSentinelEye.Integration.Tests.Builders.EventIngestion;

[Trait("Category", "FixtureLogic")]
public sealed class ChangeEventSourceModeBodyPinTests
{
    [Fact]
    public void The_change_event_source_mode_body_as_written_today_serialises_the_mode_only()
    {
        var mode = "Discovery";

        // Row A: tests/Integration.Tests/EventIngestion/EventSourceModeApi.cs:80 at the base (1a49412d).
        var rowA = new { mode };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web)
            .ShouldBe("""{"mode":"Discovery"}""");
    }
}
