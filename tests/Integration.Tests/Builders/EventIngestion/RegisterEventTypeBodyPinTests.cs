using System.Text.Json;

namespace SmartSentinelEye.Integration.Tests.Builders.EventIngestion;

[Trait("Category", "FixtureLogic")]
public sealed class RegisterEventTypeBodyPinTests
{
    [Fact]
    public void The_register_event_type_body_as_written_today_serialises_the_kind_only()
    {
        var kind = "EventTypeFixed";

        // Row A: tests/Integration.Tests/EventIngestion/EventTypeRegistryApi.cs:45 at the base (1a49412d).
        // The same shape is written at EventTypeRegistryApi.cs:52, EventTypeRegistryIntegrationTests.cs:80, :127, :270 and :276.
        var rowA = new { kind };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web)
            .ShouldBe("""{"kind":"EventTypeFixed"}""");
    }
}
