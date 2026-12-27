using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.Shared.Kernel.Primitives;

namespace SmartSentinelEye.LayoutComposition.Domain.Layout;

/// <summary>
/// 1-indexed monotonic revision number within a Layout chain. Each
/// successful "branch new draft" call mints the next integer; the chain
/// invariants (uniqueness, monotonicity) are enforced by the
/// <see cref="Layout"/> aggregate, not this value object.
/// </summary>
public readonly record struct LayoutRevisionNumber(int Value) : IValueObject<int>, IComparable<LayoutRevisionNumber>
{
    public static readonly LayoutRevisionNumber One = new(1);

    public static LayoutRevisionNumber From(int value)
    {
        Ensure.That(value).AtLeast(1);
        return new(value);
    }

    public LayoutRevisionNumber Next() => new(Value + 1);

    public int CompareTo(LayoutRevisionNumber other) => Value.CompareTo(other.Value);

    public static bool operator <(LayoutRevisionNumber left, LayoutRevisionNumber right) => left.CompareTo(right) < 0;

    public static bool operator >(LayoutRevisionNumber left, LayoutRevisionNumber right) => left.CompareTo(right) > 0;

    public static bool operator <=(LayoutRevisionNumber left, LayoutRevisionNumber right) => left.CompareTo(right) <= 0;

    public static bool operator >=(LayoutRevisionNumber left, LayoutRevisionNumber right) => left.CompareTo(right) >= 0;

    public override string ToString() => Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
