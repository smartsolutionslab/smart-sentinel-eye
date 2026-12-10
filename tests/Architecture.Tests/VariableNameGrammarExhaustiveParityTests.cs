using SmartSentinelEye.Automation.Domain.Rule;
using SmartSentinelEye.SystemVariables.Domain.Variable;

namespace SmartSentinelEye.Architecture.Tests;

public class VariableNameGrammarExhaustiveParityTests
{
    private const int Limit = VariableName.MaximumLength;

    [Fact]
    public void Automation_and_SystemVariables_agree_on_every_UTF16_code_unit_in_every_position()
    {
        List<string> disagreements = [];

        for (var code = 0; code <= char.MaxValue; code++)
        {
            var character = (char)code;
            foreach (var name in new[] { $"{character}", $"{character}a", $"a{character}", $"a{character}b" })
            {
                var automationAccepts = AutomationAccepts(name);
                if (automationAccepts != SystemVariablesAccepts(name))
                {
                    disagreements.Add($"U+{code:X4} in {Describe(name)} (Automation {(automationAccepts ? "accepts" : "refuses")})");
                }
            }
        }

        disagreements.Count.ShouldBe(
            0,
            $"{disagreements.Count} disagreement(s), first: {string.Join(", ", disagreements.Take(12))}");
    }

    // Names where counting code points, graphemes or runes instead of UTF-16 code
    // units, or normalising before checking, would change the verdict.
    public static TheoryData<string> NamesOutsideOneCodeUnitPerLetter =>
    [
        "\U0001D49C",
        "a\U0001D49C",
        "a\U00010400b",
        "e\u0301",
        "\u00E9",
        string.Concat(Enumerable.Repeat("\u1100\u1161", Limit / 2)),
        string.Concat(Enumerable.Repeat("\u1100\u1161", Limit / 2)) + "\u1100",
        "\u212A",
        "\uFB01x",
        "x\u0308",
    ];

    [Theory]
    [MemberData(nameof(NamesOutsideOneCodeUnitPerLetter))]
    public void Automation_and_SystemVariables_agree_on_names_beyond_one_UTF16_code_unit_per_letter(string name)
    {
        AutomationAccepts(name).ShouldBe(SystemVariablesAccepts(name), Describe(name));
    }

    // Each changes under NFC or NFKC, so a check that normalises first would store a
    // name SystemVariables does not hold.
    public static TheoryData<string> NamesNormalisationWouldRewrite =>
    [
        "\u212A",
        "\uFB01x",
        "\u1100\u1161",
        "\uFF21",
    ];

    [Theory]
    [MemberData(nameof(NamesNormalisationWouldRewrite))]
    public void An_accepted_name_is_kept_exactly_as_SystemVariables_keeps_it(string name)
    {
        var kept = RuleAction.SetVariableValue.From(name, "1").VariableName;

        kept.ShouldBe(VariableName.From(name).Value, Describe(name));
        kept.ShouldBe(name, Describe(name));
    }

    private static bool AutomationAccepts(string name) =>
        Accepted(() => RuleAction.SetVariableValue.From(name, "1"));

    private static bool SystemVariablesAccepts(string name) =>
        Accepted(() => VariableName.From(name));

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

    private static string Describe(string name) =>
        string.Join("+", name.Select(character => $"U+{(int)character:X4}"));
}
