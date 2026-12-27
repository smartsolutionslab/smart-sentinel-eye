using SmartSentinelEye.Shared.Kernel.Primitives;

namespace SmartSentinelEye.AuditObservability.Domain.AuditEvent;

/// <summary>When the message bus handed the event to this service, where the measurement recorded it.</summary>
public sealed record TransportReceivedAt(DateTimeOffset Value) : IValueObject<DateTimeOffset>, IComparable<TransportReceivedAt>
{
    public int CompareTo(TransportReceivedAt? other) =>
        other is null ? 1 : Value.CompareTo(other.Value);

    public static bool operator <(TransportReceivedAt left, TransportReceivedAt right) =>
        Comparer<TransportReceivedAt>.Default.Compare(left, right) < 0;

    public static bool operator >(TransportReceivedAt left, TransportReceivedAt right) =>
        Comparer<TransportReceivedAt>.Default.Compare(left, right) > 0;

    public static bool operator <=(TransportReceivedAt left, TransportReceivedAt right) =>
        Comparer<TransportReceivedAt>.Default.Compare(left, right) <= 0;

    public static bool operator >=(TransportReceivedAt left, TransportReceivedAt right) =>
        Comparer<TransportReceivedAt>.Default.Compare(left, right) >= 0;

    public static TransportReceivedAt From(DateTimeOffset value) =>
        new(value.ToUniversalTime());

    // EF translates this conversion in a comparison, but not member access.
    public static implicit operator DateTimeOffset(TransportReceivedAt value) => value.Value;

    public sealed override string ToString() =>
        Value.ToString("O", System.Globalization.CultureInfo.InvariantCulture);
}
