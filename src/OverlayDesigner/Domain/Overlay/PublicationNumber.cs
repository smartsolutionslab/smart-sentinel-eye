using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.Shared.Kernel.Primitives;

namespace SmartSentinelEye.OverlayDesigner.Domain.Overlay;

/// <summary>
/// Counts the publications of an Overlay chain. Unlike the revision number it is
/// never used twice: a revision that is reverted and published again gets a new one.
/// </summary>
public readonly record struct PublicationNumber(int Value) : IValueObject<int>
{
    public static readonly PublicationNumber One = new(1);

    public static PublicationNumber From(int value)
    {
        Ensure.That(value).AtLeast(1);
        return new(value);
    }

    public PublicationNumber Next() => new(Value + 1);

    public override string ToString() => Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
