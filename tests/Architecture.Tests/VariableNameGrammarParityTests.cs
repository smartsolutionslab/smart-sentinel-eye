using SmartSentinelEye.Automation.Domain.Rule;
using SmartSentinelEye.SystemVariables.Domain.Variable;

namespace SmartSentinelEye.Architecture.Tests;

public class VariableNameGrammarParityTests
{
    [Theory]
    [InlineData("line|1")]
    [InlineData("a|true|")]
    [InlineData("|")]
    [InlineData("line.state")]
    [InlineData("line-1")]
    [InlineData("1line")]
    [InlineData("_line")]
    [InlineData("line 1")]
    [InlineData("oeeLine1")]
    [InlineData("x")]
    [InlineData("line_1")]
    [InlineData("Temperatur_Ofen_ä")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public void Automation_accepts_a_variable_name_exactly_when_SystemVariables_does(string name)
    {
        var automationAccepts = Accepted(() => RuleAction.SetVariableValue.From(name, "1"));
        var systemVariablesAccepts = Accepted(() => VariableName.From(name));

        automationAccepts.ShouldBe(systemVariablesAccepts);
    }

    private static bool Accepted(Func<object> parse)
    {
        try
        {
            parse();
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}
