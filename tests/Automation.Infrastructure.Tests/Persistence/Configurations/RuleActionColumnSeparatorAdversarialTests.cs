using System.Diagnostics.CodeAnalysis;
using SmartSentinelEye.Automation.Domain.Rule;
using SmartSentinelEye.Automation.Infrastructure.Persistence.Configurations;

namespace SmartSentinelEye.Automation.Infrastructure.Tests.Persistence.Configurations;

public class RuleActionColumnSeparatorAdversarialTests
{
    private const int ExpressionLimit = RuleAction.SetVariableValue.ValueExpressionMaximumLength;

    // Each pair passes the length-only checks From applied before the grammar, and its
    // expression parses, so POST /rules stored it. The positional constructor stands in
    // for that old From, which returned exactly this record.
    public static TheoryData<string, string> RowsTheOldWritePathStored => new()
    {
        { "|", "1" },
        { "|x", "1" },
        { " |x", "1" },
        { "\t|x", "1" },
        { "a|" + new string('b', 62), "1" + new string(' ', ExpressionLimit - 1) },
    };

    [Theory]
    [MemberData(nameof(RowsTheOldWritePathStored))]
    public void A_row_the_old_write_path_stored_loads_and_packs_back_to_the_same_text(
        string variableName,
        string valueExpression)
    {
        var packed = RuleActionColumnConverter.ToColumn(new RuleAction.SetVariableValue(variableName, valueExpression));

        var loaded = Should.NotThrow(() => RuleActionColumnConverter.FromColumn(packed));

        RuleActionColumnConverter.ToColumn(loaded).ShouldBe(packed);
    }

    [Fact]
    public void Every_variable_name_From_accepts_reads_back_from_the_column_unchanged()
    {
        List<string> corrupted = [];

        for (var code = 0; code <= char.MaxValue; code++)
        {
            var character = (char)code;
            foreach (var name in new[] { $"{character}", $"a{character}", $"a{character}b" })
            {
                if (!TryWrite(name, out var written))
                {
                    continue;
                }
                if (!ReadsBackUnchanged(written))
                {
                    corrupted.Add($"U+{code:X4} in {Describe(name)}");
                }
            }
        }

        corrupted.Count.ShouldBe(
            0,
            $"{corrupted.Count} accepted name(s) read back as a different action: {string.Join(", ", corrupted.Take(12))}");
    }

    private static bool TryWrite(string name, [NotNullWhen(true)] out RuleAction.SetVariableValue? written)
    {
        try
        {
            written = RuleAction.SetVariableValue.From(name, "1");
            return true;
        }
        catch (ArgumentException)
        {
            written = null;
            return false;
        }
    }

    private static bool ReadsBackUnchanged(RuleAction.SetVariableValue written)
    {
        try
        {
            return RuleActionColumnConverter.FromColumn(RuleActionColumnConverter.ToColumn(written)) == written;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static string Describe(string name) =>
        string.Join("+", name.Select(character => $"U+{(int)character:X4}"));
}
