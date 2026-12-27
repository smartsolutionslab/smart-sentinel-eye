using SmartSentinelEye.Automation.Domain.Rule;

namespace SmartSentinelEye.Automation.Domain.Tests.Rule;

public class RuleActionTests
{
    [Fact]
    public void SetVariableValue_round_trips_a_target_name_and_value_expression()
    {
        var action = RuleAction.SetVariableValue.From(
            "oeeLine1", "100 - $.payload.cycleTime * 2");

        action.VariableName.ShouldBe("oeeLine1");
        action.ValueExpression.ShouldBe("100 - $.payload.cycleTime * 2");
    }

    [Theory]
    [InlineData("", "100")]
    [InlineData("oeeLine1", "")]
    public void SetVariableValue_rejects_empty_fields(string varName, string expr)
    {
        Action act = () => RuleAction.SetVariableValue.From(varName, expr);
        act.ShouldThrow<ArgumentException>();
    }

    [Theory]
    [InlineData("line|1")]
    [InlineData("a|true|")]
    [InlineData("|")]
    [InlineData("line.state")]
    [InlineData("line-1")]
    [InlineData("1line")]
    [InlineData("_line")]
    [InlineData("line 1")]
    [InlineData("ärger")]
    public void SetVariableValue_refuses_a_variable_name_SystemVariables_would_refuse(string variableName)
    {
        Action act = () => RuleAction.SetVariableValue.From(variableName, "1");

        var refusal = act.ShouldThrow<ArgumentException>();
        refusal.Message.ShouldBe(
            "variableName: must start with a letter and contain only letters, digits, and underscores (Parameter 'variableName')");
    }

    [Theory]
    [InlineData("oeeLine1")]
    [InlineData("x")]
    [InlineData("line_1")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public void SetVariableValue_accepts_a_letter_led_name_of_letters_digits_and_underscores(string variableName)
    {
        var action = RuleAction.SetVariableValue.From(variableName, "1");

        action.VariableName.ShouldBe(variableName);
    }

    [Fact]
    public void HighlightOverlay_round_trips_overlay_and_duration()
    {
        var overlay = Guid.CreateVersion7();
        var action = RuleAction.HighlightOverlay.From(overlay, 10_000);

        action.Overlay.Value.ShouldBe(overlay);
        action.Duration.Value.ShouldBe(10_000);
    }

    [Fact]
    public void HighlightOverlay_rejects_empty_overlay()
    {
        Action act = () => RuleAction.HighlightOverlay.From(Guid.Empty, 5_000);
        act.ShouldThrow<ArgumentException>();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100)]                 // below 500ms minimum
    [InlineData(60_001)]               // above 60s maximum
    [InlineData(int.MinValue)]
    public void HighlightOverlay_rejects_durations_outside_500_to_60000_ms(int duration)
    {
        Action act = () => RuleAction.HighlightOverlay.From(Guid.CreateVersion7(), duration);
        act.ShouldThrow<ArgumentException>();
    }

    [Theory]
    [InlineData(500)]
    [InlineData(10_000)]
    [InlineData(60_000)]
    public void HighlightOverlay_accepts_boundary_durations(int duration)
    {
        var action = RuleAction.HighlightOverlay.From(
            Guid.CreateVersion7(), duration);
        action.Duration.Value.ShouldBe(duration);
    }

    [Fact]
    public void Actions_with_the_same_payload_are_equal()
    {
        var overlay = Guid.CreateVersion7();
        RuleAction a = RuleAction.HighlightOverlay.From(overlay, 5_000);
        RuleAction b = RuleAction.HighlightOverlay.From(overlay, 5_000);
        a.ShouldBe(b);
    }

    [Fact]
    public void A_text_carrying_the_null_character_is_refused()
    {
        Should.Throw<ArgumentException>(() => RuleAction.SetVariableValue.From("line", "a\0b"));
    }
}
