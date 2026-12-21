using System.Text.Json;

namespace SmartSentinelEye.Integration.Tests.Builders.Automation;

[Trait("Category", "FixtureLogic")]
public sealed class DryRunRuleBodyPinTests
{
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
}
