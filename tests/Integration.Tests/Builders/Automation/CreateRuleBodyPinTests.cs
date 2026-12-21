using System.Text.Json;
using SmartSentinelEye.Integration.Tests.Builders.WireEquivalence;

namespace SmartSentinelEye.Integration.Tests.Builders.Automation;

[Trait("Category", "FixtureLogic")]
public sealed class CreateRuleBodyPinTests
{
    private const string WireFile = "Automation/CreateRuleBody.wire.json";

    private const string SetVariableRowA =
        """{"name":"r-fixed","triggerSource":"plc","triggerKind":"PlcCycleStart","predicate":"$.payload.cycleTime \u003C= 30","actionType":"Set""" +
        """VariableValue","variableName":"oeeLine1","valueExpression":"100 - $.payload.cycleTime * 2","overlayIdentifier":null,"durationMs":null}""";

    private const string HighlightForm =
        """{"name":"ph-fixed","triggerSource":"plc","triggerKind":"PlcCycleStart","predicate":"$.payload.cycleTime \u003C= 30","action""" +
        """Type":"HighlightOverlay","variableName":null,"valueExpression":null,"overlay""" +
        """Identifier":"0192f0e0-0000-7000-8000-000000000001","durationMs":1500}""";

    private const string SwitchToLayoutForm =
        """{"name":"sw-fixed","triggerSource":"manual","triggerKind":"Manual","predicate":"$.payload.line == 1","action""" +
        """Type":"SwitchWallScene","variableName":null,"valueExpression":null,"overlayIdentifier":null,"durationMs":null,"wall""" +
        """Identifier":"0192f0e0-0000-7000-8000-000000000002","sceneTarget":"Layout","targetLayout""" +
        """Identifier":"0192f0e0-0000-7000-8000-000000000003"}""";

    private const string SwitchToNextForm =
        """{"name":"sw-fixed","triggerSource":"manual","triggerKind":"Manual","predicate":"$.payload.line == 1","action""" +
        """Type":"SwitchWallScene","variableName":null,"valueExpression":null,"overlayIdentifier":null,"durationMs":null,"wall""" +
        """Identifier":"0192f0e0-0000-7000-8000-000000000002","sceneTarget":"Next","targetLayoutIdentifier":null}""";

    private const string SetVariableWithNullWallForm =
        """{"name":"sv-fixed","triggerSource":"manual","triggerKind":"Manual","predicate":"$.payload.line == 1","action""" +
        """Type":"SetVariableValue","variableName":"v-fixed","valueExpression":"1","overlayIdentifier":null,"durationMs":null,"wall""" +
        """Identifier":null,"sceneTarget":null,"targetLayoutIdentifier":null}""";

    private static readonly Guid Overlay = Guid.Parse("0192f0e0-0000-7000-8000-000000000001");
    private static readonly Guid Wall = Guid.Parse("0192f0e0-0000-7000-8000-000000000002");
    private static readonly Guid Layout = Guid.Parse("0192f0e0-0000-7000-8000-000000000003");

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

    [Fact]
    public void The_create_rule_builder_default_writes_the_row_a_bytes_with_the_wall_members_left_out()
    {
        var name = "r-fixed";

        var rowB = new CreateRuleBodyBuilder()
            .WithName(name)
            .WithTriggerSource("plc")
            .WithTriggerKind("PlcCycleStart")
            .WithPredicate("$.payload.cycleTime <= 30")
            .WithActionType("SetVariableValue")
            .WithVariableName("oeeLine1")
            .WithValueExpression("100 - $.payload.cycleTime * 2")
            .WithOverlayIdentifier((Guid?)null)
            .WithDurationMs((int?)null)
            .Build();

        JsonSerializer.Serialize(rowB, JsonSerializerOptions.Web).ShouldBe(SetVariableRowA);
        JsonSerializer.Serialize(new CreateRuleBodyBuilder().Build(), JsonSerializerOptions.Web).ShouldBe(SetVariableRowA);
        WirePin.AssertEquivalent(JsonDocument.Parse(SetVariableRowA).RootElement, rowB, WireRulesReader.Read(WireFile));
    }

    [Fact]
    public void The_create_rule_builder_writes_the_highlight_form_with_null_variable_members_and_an_overlay_and_a_duration()
    {
        // Builder capability, not a row-A pin: the highlight form the sites at Automation/FirstPublishPerTypeTests.cs:242
        // and EventReachesItsEffectsTests.cs:351 write.
        var rowA = new
        {
            name = "ph-fixed",
            triggerSource = "plc",
            triggerKind = "PlcCycleStart",
            predicate = "$.payload.cycleTime <= 30",
            actionType = "HighlightOverlay",
            variableName = (string?)null,
            valueExpression = (string?)null,
            overlayIdentifier = (Guid?)Overlay,
            durationMs = (int?)1500,
        };

        var rowB = new CreateRuleBodyBuilder()
            .WithName("ph-fixed")
            .WithTriggerSource("plc")
            .WithTriggerKind("PlcCycleStart")
            .WithPredicate("$.payload.cycleTime <= 30")
            .WithActionType("HighlightOverlay")
            .WithVariableName((string?)null)
            .WithValueExpression((string?)null)
            .WithOverlayIdentifier((Guid?)Overlay)
            .WithDurationMs((int?)1500)
            .Build();

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web).ShouldBe(HighlightForm);
        JsonSerializer.Serialize(rowB, JsonSerializerOptions.Web).ShouldBe(HighlightForm);
        WirePin.AssertEquivalent(rowA, rowB, WireRulesReader.Read(WireFile));
    }

    [Fact]
    public void The_create_rule_builder_writes_the_switch_wall_scene_form_with_a_target_layout()
    {
        // Builder capability, not a row-A pin: the form Automation/RuleSwitchesAWallIntegrationTests.cs:495-510 writes with values.
        var rowA = new
        {
            name = "sw-fixed",
            triggerSource = "manual",
            triggerKind = "Manual",
            predicate = "$.payload.line == 1",
            actionType = "SwitchWallScene",
            variableName = (string?)null,
            valueExpression = (string?)null,
            overlayIdentifier = (Guid?)null,
            durationMs = (int?)null,
            wallIdentifier = (Guid?)Wall,
            sceneTarget = "Layout",
            targetLayoutIdentifier = (Guid?)Layout,
        };

        var rowB = new CreateRuleBodyBuilder()
            .WithName("sw-fixed")
            .WithTriggerSource("manual")
            .WithTriggerKind("Manual")
            .WithPredicate("$.payload.line == 1")
            .WithActionType("SwitchWallScene")
            .WithVariableName((string?)null)
            .WithValueExpression((string?)null)
            .WithOverlayIdentifier((Guid?)null)
            .WithDurationMs((int?)null)
            .WithWallIdentifier((Guid?)Wall)
            .WithSceneTarget("Layout")
            .WithTargetLayoutIdentifier((Guid?)Layout)
            .Build();

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web).ShouldBe(SwitchToLayoutForm);
        JsonSerializer.Serialize(rowB, JsonSerializerOptions.Web).ShouldBe(SwitchToLayoutForm);
        WirePin.AssertEquivalent(rowA, rowB, WireRulesReader.Read(WireFile));
    }

    [Fact]
    public void The_create_rule_builder_leaves_out_the_null_target_layout_that_the_next_target_form_writes()
    {
        // Builder capability, not a row-A pin: the form Automation/RuleSwitchesAWallIntegrationTests.cs:495-510 writes with a null
        // targetLayoutIdentifier. The builder leaves that member out, which the wire file allows.
        var rowA = new
        {
            name = "sw-fixed",
            triggerSource = "manual",
            triggerKind = "Manual",
            predicate = "$.payload.line == 1",
            actionType = "SwitchWallScene",
            variableName = (string?)null,
            valueExpression = (string?)null,
            overlayIdentifier = (Guid?)null,
            durationMs = (int?)null,
            wallIdentifier = (Guid?)Wall,
            sceneTarget = "Next",
            targetLayoutIdentifier = (Guid?)null,
        };

        var rowB = new CreateRuleBodyBuilder()
            .WithName("sw-fixed")
            .WithTriggerSource("manual")
            .WithTriggerKind("Manual")
            .WithPredicate("$.payload.line == 1")
            .WithActionType("SwitchWallScene")
            .WithVariableName((string?)null)
            .WithValueExpression((string?)null)
            .WithOverlayIdentifier((Guid?)null)
            .WithDurationMs((int?)null)
            .WithWallIdentifier((Guid?)Wall)
            .WithSceneTarget("Next")
            .WithTargetLayoutIdentifier((Guid?)null)
            .Build();

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web).ShouldBe(SwitchToNextForm);
        WirePin.AssertEquivalent(rowA, rowB, WireRulesReader.Read(WireFile));
    }

    [Fact]
    public void The_create_rule_builder_leaves_out_the_three_null_wall_members_that_the_set_variable_form_writes()
    {
        // Builder capability, not a row-A pin: the form Automation/RuleSwitchesAWallIntegrationTests.cs:512-526 writes.
        // The builder leaves the three null wall members out, which the wire file allows.
        var rowA = new
        {
            name = "sv-fixed",
            triggerSource = "manual",
            triggerKind = "Manual",
            predicate = "$.payload.line == 1",
            actionType = "SetVariableValue",
            variableName = "v-fixed",
            valueExpression = "1",
            overlayIdentifier = (Guid?)null,
            durationMs = (int?)null,
            wallIdentifier = (Guid?)null,
            sceneTarget = (string?)null,
            targetLayoutIdentifier = (Guid?)null,
        };

        var rowB = new CreateRuleBodyBuilder()
            .WithName("sv-fixed")
            .WithTriggerSource("manual")
            .WithTriggerKind("Manual")
            .WithPredicate("$.payload.line == 1")
            .WithActionType("SetVariableValue")
            .WithVariableName("v-fixed")
            .WithValueExpression("1")
            .WithOverlayIdentifier((Guid?)null)
            .WithDurationMs((int?)null)
            .WithWallIdentifier((Guid?)null)
            .WithSceneTarget((string?)null)
            .WithTargetLayoutIdentifier((Guid?)null)
            .Build();

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web).ShouldBe(SetVariableWithNullWallForm);
        WirePin.AssertEquivalent(rowA, rowB, WireRulesReader.Read(WireFile));
    }

    [Fact]
    public void The_highlight_rule_body_as_written_today_carries_null_variable_members_and_an_overlay_and_a_duration()
    {
        // Row A: tests/Integration.Tests/Automation/FirstPublishPerTypeTests.cs:242 at the base (92554bc9).
        // The same shape: EventReachesItsEffectsTests.cs:351. Written through PostAsJsonAsync, so Web options.
        var rowA = new
        {
            name = "ph-fixed",
            triggerSource = "plc",
            triggerKind = "PlcCycleStart",
            predicate = "$.payload.cycleTime <= 30",
            actionType = "HighlightOverlay",
            variableName = (string?)null,
            valueExpression = (string?)null,
            overlayIdentifier = (Guid?)Overlay,
            durationMs = (int?)1500,
        };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web).ShouldBe(
            """{"name":"ph-fixed","triggerSource":"plc","triggerKind":"PlcCycleStart","predicate":"$.payload.cycleTime \u003C= 30","action""" +
            """Type":"HighlightOverlay","variableName":null,"valueExpression":null,"overlay""" +
            """Identifier":"0192f0e0-0000-7000-8000-000000000001","durationMs":1500}""");
    }

    [Fact]
    public void The_switch_wall_scene_rule_body_as_written_today_carries_twelve_members_with_a_layout_target()
    {
        // Row A: tests/Integration.Tests/Automation/RuleSwitchesAWallIntegrationTests.cs:495-510 at the base (92554bc9),
        // called with a wall, "Layout" and a target layout (:57, :544 through ActivateSwitchWallSceneRuleAsync, also :244-:280 with
        // other values). The four null members are written as JSON null, none left out.
        var rowA = new
        {
            name = "sw-fixed",
            triggerSource = "manual",
            triggerKind = "Manual",
            predicate = "$.payload.line == 1",
            actionType = "SwitchWallScene",
            variableName = (string?)null,
            valueExpression = (string?)null,
            overlayIdentifier = (Guid?)null,
            durationMs = (int?)null,
            wallIdentifier = (Guid?)Wall,
            sceneTarget = "Layout",
            targetLayoutIdentifier = (Guid?)Layout,
        };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web).ShouldBe(
            """{"name":"sw-fixed","triggerSource":"manual","triggerKind":"Manual","predicate":"$.payload.line == 1","action""" +
            """Type":"SwitchWallScene","variableName":null,"valueExpression":null,"overlayIdentifier":null,"durationMs":null,"wall""" +
            """Identifier":"0192f0e0-0000-7000-8000-000000000002","sceneTarget":"Layout","targetLayout""" +
            """Identifier":"0192f0e0-0000-7000-8000-000000000003"}""");
    }

    [Fact]
    public void The_switch_wall_scene_rule_body_as_written_today_writes_a_null_target_layout_for_the_next_target()
    {
        // Row A: tests/Integration.Tests/Automation/RuleSwitchesAWallIntegrationTests.cs:495-510 at the base (92554bc9),
        // called with a wall, "Next" and a null target layout (:78, :353). targetLayoutIdentifier is written as JSON null.
        var rowA = new
        {
            name = "sw-fixed",
            triggerSource = "manual",
            triggerKind = "Manual",
            predicate = "$.payload.line == 1",
            actionType = "SwitchWallScene",
            variableName = (string?)null,
            valueExpression = (string?)null,
            overlayIdentifier = (Guid?)null,
            durationMs = (int?)null,
            wallIdentifier = (Guid?)Wall,
            sceneTarget = "Next",
            targetLayoutIdentifier = (Guid?)null,
        };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web).ShouldBe(
            """{"name":"sw-fixed","triggerSource":"manual","triggerKind":"Manual","predicate":"$.payload.line == 1","action""" +
            """Type":"SwitchWallScene","variableName":null,"valueExpression":null,"overlayIdentifier":null,"durationMs":null,"wall""" +
            """Identifier":"0192f0e0-0000-7000-8000-000000000002","sceneTarget":"Next","targetLayoutIdentifier":null}""");
    }

    [Fact]
    public void The_switch_wall_scene_rule_body_as_written_today_writes_a_null_wall_when_no_wall_is_given()
    {
        // Row A: tests/Integration.Tests/Automation/RuleSwitchesAWallIntegrationTests.cs:495-510 at the base (92554bc9),
        // called with a null wall (:244). wallIdentifier is written as JSON null, not left out.
        var rowA = new
        {
            name = "sw-fixed",
            triggerSource = "manual",
            triggerKind = "Manual",
            predicate = "$.payload.line == 1",
            actionType = "SwitchWallScene",
            variableName = (string?)null,
            valueExpression = (string?)null,
            overlayIdentifier = (Guid?)null,
            durationMs = (int?)null,
            wallIdentifier = (Guid?)null,
            sceneTarget = "Layout",
            targetLayoutIdentifier = (Guid?)Layout,
        };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web).ShouldBe(
            """{"name":"sw-fixed","triggerSource":"manual","triggerKind":"Manual","predicate":"$.payload.line == 1","action""" +
            """Type":"SwitchWallScene","variableName":null,"valueExpression":null,"overlayIdentifier":null,"durationMs":null,"wall""" +
            """Identifier":null,"sceneTarget":"Layout","targetLayoutIdentifier":"0192f0e0-0000-7000-8000-000000000003"}""");
    }

    [Fact]
    public void The_set_variable_rule_body_with_wall_members_as_written_today_writes_the_three_wall_members_as_null()
    {
        // Row A: tests/Integration.Tests/Automation/RuleSwitchesAWallIntegrationTests.cs:512-526 at the base (92554bc9).
        // Twelve members, unlike the nine-member form pinned first: the wall members are written as JSON null.
        var rowA = new
        {
            name = "sv-fixed",
            triggerSource = "manual",
            triggerKind = "Manual",
            predicate = "$.payload.line == 1",
            actionType = "SetVariableValue",
            variableName = "v-fixed",
            valueExpression = "1",
            overlayIdentifier = (Guid?)null,
            durationMs = (int?)null,
            wallIdentifier = (Guid?)null,
            sceneTarget = (string?)null,
            targetLayoutIdentifier = (Guid?)null,
        };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web).ShouldBe(
            """{"name":"sv-fixed","triggerSource":"manual","triggerKind":"Manual","predicate":"$.payload.line == 1","action""" +
            """Type":"SetVariableValue","variableName":"v-fixed","valueExpression":"1","overlayIdentifier":null,"durationMs":null,"wall""" +
            """Identifier":null,"sceneTarget":null,"targetLayoutIdentifier":null}""");
    }

    [Fact]
    public void The_create_rule_builder_leaves_out_the_null_wall_that_the_layout_form_writes_without_a_wall()
    {
        // Builder capability for the null-wall row A above: the builder leaves a null wallIdentifier out, which the wire file allows.
        var rowA = new
        {
            name = "sw-fixed",
            triggerSource = "manual",
            triggerKind = "Manual",
            predicate = "$.payload.line == 1",
            actionType = "SwitchWallScene",
            variableName = (string?)null,
            valueExpression = (string?)null,
            overlayIdentifier = (Guid?)null,
            durationMs = (int?)null,
            wallIdentifier = (Guid?)null,
            sceneTarget = "Layout",
            targetLayoutIdentifier = (Guid?)Layout,
        };

        var rowB = new CreateRuleBodyBuilder()
            .WithName("sw-fixed")
            .WithTriggerSource("manual")
            .WithTriggerKind("Manual")
            .WithPredicate("$.payload.line == 1")
            .WithActionType("SwitchWallScene")
            .WithVariableName((string?)null)
            .WithValueExpression((string?)null)
            .WithOverlayIdentifier((Guid?)null)
            .WithDurationMs((int?)null)
            .WithWallIdentifier((Guid?)null)
            .WithSceneTarget("Layout")
            .WithTargetLayoutIdentifier((Guid?)Layout)
            .Build();

        WirePin.AssertEquivalent(rowA, rowB, WireRulesReader.Read(WireFile));
    }
}
