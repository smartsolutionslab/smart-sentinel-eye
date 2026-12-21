using System.Text.Json;
using SmartSentinelEye.Integration.Tests.Builders.WireEquivalence;

namespace SmartSentinelEye.Integration.Tests.Builders.EventIngestion;

[Trait("Category", "FixtureLogic")]
public sealed class RegisterEventTypeBodyPinTests
{
    private const string RowA = """{"kind":"EventTypeFixed"}""";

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

    [Fact]
    public void The_register_event_type_builder_writes_the_row_a_bytes()
    {
        var rowB = new RegisterEventTypeBodyBuilder().WithKind("EventTypeFixed").Build();

        JsonSerializer.Serialize(rowB, JsonSerializerOptions.Web).ShouldBe(RowA);
        WirePin.AssertEquivalent(
            JsonDocument.Parse(RowA).RootElement,
            rowB,
            WireRulesReader.Read("EventIngestion/RegisterEventTypeBody.wire.json"));
    }

    [Fact]
    public void The_register_event_type_builder_default_writes_the_row_a_bytes()
    {
        JsonSerializer.Serialize(new RegisterEventTypeBodyBuilder().Build(), JsonSerializerOptions.Web).ShouldBe(RowA);
    }
}
