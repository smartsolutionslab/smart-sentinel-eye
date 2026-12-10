using SmartSentinelEye.Automation.Application.Evaluation;
using SmartSentinelEye.Automation.Domain.Rule;
using SmartSentinelEye.Automation.Domain.Tests.Rule;

namespace SmartSentinelEye.Automation.Application.Tests.Evaluation;

public class CompiledRuleStoredNameTests
{
    [Theory]
    [InlineData("", "true || true")]
    [InlineData(" ", "true || true")]
    [InlineData("line.state", "1")]
    public void A_rule_compiles_whatever_variable_name_its_stored_action_carries(
        string variableName,
        string valueExpression)
    {
        RuleAction action = new RuleAction.SetVariableValue(variableName, valueExpression);
        var rule = new RuleBuilder()
            .WithFab("dresden")
            .WithName("stored-name-rule")
            .WithAction(action)
            .Build();

        var compiled = CompiledRule.From(rule);

        compiled.Action.ShouldBe(action);
    }
}
