using System.Text.Json;
using SmartSentinelEye.Integration.Tests.Builders.WireEquivalence;

namespace SmartSentinelEye.Integration.Tests.Builders.Automation;

[Trait("Category", "FixtureLogic")]
public sealed class DryRunRuleBodyPinTests
{
    private const string WireFile = "Automation/DryRunRuleBody.wire.json";

    [Fact]
    public void The_dry_run_body_as_written_today_serialises_to_the_sample_event_string_only()
    {
        // Row A: tests/Integration.Tests/Automation/RuleReadIntegrationTests.cs:73 at the base (92554bc9). One member, a string
        // holding the whole event, written through PostAsJsonAsync (Web options).
        var rowA = new
        {
            sampleEvent = """{"source":"plc","kind":"PlcCycleStart","device":"press-1","payload":{"cycleTime":20}}""",
        };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web).ShouldBe(
            "{\"sampleEvent\":\"{\\u0022source\\u0022:\\u0022plc\\u0022,\\u0022kind\\u0022:\\u0022PlcCycleStart\\u0022," +
            "\\u0022device\\u0022:\\u0022press-1\\u0022,\\u0022payload\\u0022:{\\u0022cycleTime\\u0022:20}}\"}");
    }

    [Fact]
    public void The_dry_run_body_with_a_payload_only_sample_event_as_written_today_serialises_the_same_single_member()
    {
        // Row A: tests/Integration.Tests/Automation/CrossFabEvaluationIntegrationTests.cs:285 at the base (92554bc9). The same shape
        // as the pin above with a different string: the member is still sampleEvent, still a string, nothing nested.
        var rowA = new { sampleEvent = "{\"payload\":{\"cycleTime\":27}}" };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web)
            .ShouldBe("{\"sampleEvent\":\"{\\u0022payload\\u0022:{\\u0022cycleTime\\u0022:27}}\"}");
    }

    [Fact]
    public void The_dry_run_builder_writes_the_full_sample_event_string_of_the_row_a_bytes()
    {
        var sampleEvent = """{"source":"plc","kind":"PlcCycleStart","device":"press-1","payload":{"cycleTime":20}}""";
        var rowA = new { sampleEvent };

        var rowB = new DryRunRuleBodyBuilder().WithSampleEvent(sampleEvent).Build();

        JsonSerializer.Serialize(rowB, JsonSerializerOptions.Web).ShouldBe(JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web));
        WirePin.AssertEquivalent(rowA, rowB, WireRulesReader.Read(WireFile));
    }

    [Fact]
    public void The_dry_run_builder_writes_the_payload_only_sample_event_of_the_row_a_bytes()
    {
        var sampleEvent = "{\"payload\":{\"cycleTime\":27}}";
        var rowA = new { sampleEvent };

        var rowB = new DryRunRuleBodyBuilder().WithSampleEvent(sampleEvent).Build();

        JsonSerializer.Serialize(rowB, JsonSerializerOptions.Web)
            .ShouldBe("{\"sampleEvent\":\"{\\u0022payload\\u0022:{\\u0022cycleTime\\u0022:27}}\"}");
        WirePin.AssertEquivalent(rowA, rowB, WireRulesReader.Read(WireFile));
    }
}
