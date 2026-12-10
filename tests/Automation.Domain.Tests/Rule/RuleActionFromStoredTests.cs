using SmartSentinelEye.Automation.Domain.Rule;

namespace SmartSentinelEye.Automation.Domain.Tests.Rule;

public class RuleActionFromStoredTests
{
    [Theory]
    [InlineData("line.state", "1")]
    [InlineData("", "|1")]
    [InlineData(" ", "x|1")]
    [InlineData("\t", "x|1")]
    public void SetVariableValue_FromStored_reconstructs_whatever_the_column_decodes_to(
        string variableName,
        string valueExpression)
    {
        var action = RuleAction.SetVariableValue.FromStored(variableName, valueExpression);

        action.VariableName.ShouldBe(variableName);
        action.ValueExpression.ShouldBe(valueExpression);
    }

    [Fact]
    public void SetVariableValue_FromStored_reads_back_an_expression_longer_than_From_allows()
    {
        var name = new string('b', 62);
        var expression = "|" + new string('1', RuleAction.SetVariableValue.ValueExpressionMaximumLength);

        var action = RuleAction.SetVariableValue.FromStored(name, expression);

        action.VariableName.ShouldBe(name);
        action.ValueExpression.ShouldBe(expression);
    }
}
