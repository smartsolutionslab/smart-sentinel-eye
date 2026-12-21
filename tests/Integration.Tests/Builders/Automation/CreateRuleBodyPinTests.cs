using System.Text.Json;

namespace SmartSentinelEye.Integration.Tests.Builders.Automation;

[Trait("Category", "FixtureLogic")]
public sealed class CreateRuleBodyPinTests
{
    [Fact]
    public void The_create_rule_body_as_written_today_carries_nine_members_with_null_overlay_and_duration()
    {
        var name = "r-fixed";

        // Row A: tests/Integration.Tests/Identity/FabGroupClaimIntegrationTests.cs:104 at the base (e901f682).
        // overlayIdentifier and durationMs are written as JSON null; the wall and scene members are omitted.
        var rowA = new
        {
            name,
            triggerSource = "plc",
            triggerKind = "PlcCycleStart",
            predicate = "$.payload.cycleTime <= 30",
            actionType = "SetVariableValue",
            variableName = "oeeLine1",
            valueExpression = "100 - $.payload.cycleTime * 2",
            overlayIdentifier = (Guid?)null,
            durationMs = (int?)null,
        };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web)
            .ShouldBe(
                """{"name":"r-fixed","triggerSource":"plc","triggerKind":"PlcCycleStart","predicate":"$.payload.cycleTime \u003C= 30","actionType":"Set""" +
                """VariableValue","variableName":"oeeLine1","valueExpression":"100 - $.payload.cycleTime * 2","overlayIdentifier":null,"durationMs":null}""");
    }
}
