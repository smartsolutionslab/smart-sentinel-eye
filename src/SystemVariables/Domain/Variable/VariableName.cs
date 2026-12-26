using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.Shared.Kernel.Primitives;

namespace SmartSentinelEye.SystemVariables.Domain.Variable;

/// <summary>
/// Stable, human-readable name of a system variable.
/// Grammar: <c>^[A-Za-z][A-Za-z0-9_]{0,63}$</c> —
/// must start with an ASCII letter, ASCII alphanumeric or underscore thereafter,
/// 1-64 chars total, case-sensitive (MES/SCADA convention).
/// </summary>
public sealed record VariableName : StringValueObject
{
    public const int MaximumLength = 64;

    private VariableName(string value) : base(value) { }

    public static VariableName From(string value)
    {
        Ensure.That(value, nameof(value))
            .IsNotNullOrWhiteSpace()
            .HasMaxLength(MaximumLength)
            .Satisfies(IsValidIdentifier,
                "must start with a letter and contain only letters, digits, and underscores");
        return new VariableName(value);
    }

    // Persistence read only: a row stored while the grammar still admitted non-ASCII letters must stay loadable. Every write goes through From.
    public static VariableName FromStored(string value)
    {
        Ensure.That(value, nameof(value))
            .IsNotNullOrWhiteSpace()
            .HasMaxLength(MaximumLength);
        return new VariableName(value);
    }

    private static bool IsValidIdentifier(string s)
    {
        if (s.Length == 0 || s.Length > MaximumLength)
        {
            return false;
        }

        if (!char.IsAsciiLetter(s[0]))
        {
            return false;
        }

        for (var i = 1; i < s.Length; i++)
        {
            var c = s[i];
            if (!char.IsAsciiLetterOrDigit(c) && c != '_')
            {
                return false;
            }
        }
        return true;
    }
}
