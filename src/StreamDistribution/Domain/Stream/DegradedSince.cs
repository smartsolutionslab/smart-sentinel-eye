using SmartSentinelEye.Shared.Kernel.Primitives;

namespace SmartSentinelEye.StreamDistribution.Domain.Stream;

/// <summary>
/// The instant the stream entered Degraded, kept while it stays Degraded.
/// Normalized to UTC on construction, as <see cref="LastSuccessAt"/>.
/// </summary>
public sealed record DegradedSince(DateTimeOffset Value) : IValueObject<DateTimeOffset>
{
    public static DegradedSince From(DateTimeOffset value) =>
        new(value.ToUniversalTime());

    public sealed override string ToString() =>
        Value.ToString("O", System.Globalization.CultureInfo.InvariantCulture);
}
