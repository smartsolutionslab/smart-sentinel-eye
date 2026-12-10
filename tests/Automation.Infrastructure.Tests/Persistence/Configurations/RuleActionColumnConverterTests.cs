using SmartSentinelEye.Automation.Domain.Rule;
using SmartSentinelEye.Automation.Infrastructure.Persistence.Configurations;

namespace SmartSentinelEye.Automation.Infrastructure.Tests.Persistence.Configurations;

/// <summary>
/// Spec 296 FR-002: <c>RuleActionColumnConverter</c> packs/unpacks
/// <c>RuleAction.SwitchWallScene</c> as <c>SwitchWallScene|&lt;wall:D&gt;|Next</c>
/// or <c>SwitchWallScene|&lt;wall:D&gt;|Layout|&lt;layout:D&gt;</c> — the same
/// leading-discriminator scheme <c>SetVariableValue</c> and
/// <c>HighlightOverlay</c> already use. No prior unit test exercised this
/// internal converter directly (its round-trip was previously provable only
/// through a real database); this is a new file, not an extension of one.
/// </summary>
public class RuleActionColumnConverterTests
{
    [Fact]
    public void Next_target_round_trips_through_the_packed_column()
    {
        var wall = Guid.CreateVersion7();
        RuleAction original = RuleAction.SwitchWallScene.From(wall, "Next", null);

        var packed = RuleActionColumnConverter.ToColumn(original);
        var roundTripped = RuleActionColumnConverter.FromColumn(packed);

        roundTripped.ShouldBe(original);
    }

    [Fact]
    public void Layout_target_round_trips_through_the_packed_column()
    {
        var wall = Guid.CreateVersion7();
        var layout = Guid.CreateVersion7();
        RuleAction original = RuleAction.SwitchWallScene.From(wall, "Layout", layout);

        var packed = RuleActionColumnConverter.ToColumn(original);
        var roundTripped = RuleActionColumnConverter.FromColumn(packed);

        roundTripped.ShouldBe(original);
    }

    [Fact]
    public void FromColumn_rejects_a_malformed_wall_guid()
    {
        Action act = () => RuleActionColumnConverter.FromColumn("SwitchWallScene|not-a-guid|Next");
        act.ShouldThrow<ArgumentException>();
    }

    [Fact]
    public void FromColumn_rejects_a_malformed_layout_guid()
    {
        var wall = Guid.CreateVersion7();
        Action act = () => RuleActionColumnConverter.FromColumn(
            $"SwitchWallScene|{wall:D}|Layout|not-a-guid");
        act.ShouldThrow<ArgumentException>();
    }

    [Fact]
    public void FromColumn_rejects_an_unknown_target()
    {
        var wall = Guid.CreateVersion7();
        Action act = () => RuleActionColumnConverter.FromColumn(
            $"SwitchWallScene|{wall:D}|Sideways");
        act.ShouldThrow<ArgumentException>();
    }

    [Fact]
    public void FromColumn_rejects_Layout_with_no_layout_segment()
    {
        var wall = Guid.CreateVersion7();
        Action act = () => RuleActionColumnConverter.FromColumn($"SwitchWallScene|{wall:D}|Layout");
        act.ShouldThrow<ArgumentException>();
    }

    [Fact]
    public void A_stored_action_whose_variable_name_predates_the_grammar_still_loads()
    {
        var action = RuleActionColumnConverter.FromColumn("SetVariableValue|line.state|1");

        var loaded = action.ShouldBeOfType<RuleAction.SetVariableValue>();
        loaded.VariableName.ShouldBe("line.state");
        loaded.ValueExpression.ShouldBe("1");
    }

    [Fact]
    public void A_value_expression_containing_the_separator_round_trips()
    {
        RuleAction original = RuleAction.SetVariableValue.From("lineAlarm", "$.payload.a > 1 || $.payload.b > 1");

        var roundTripped = RuleActionColumnConverter.FromColumn(RuleActionColumnConverter.ToColumn(original));

        roundTripped.ShouldBe(original);
    }

    [Fact]
    public void A_row_written_from_a_name_containing_the_separator_decodes_as_it_always_has()
    {
        var action = RuleActionColumnConverter.FromColumn("SetVariableValue|line|1|1");

        var loaded = action.ShouldBeOfType<RuleAction.SetVariableValue>();
        loaded.VariableName.ShouldBe("line");
        loaded.ValueExpression.ShouldBe("1|1");
    }
}
