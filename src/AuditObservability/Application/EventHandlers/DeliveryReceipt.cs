namespace SmartSentinelEye.AuditObservability.Application.EventHandlers;

/// <summary>
/// When the message bus handed over the message being handled, or null where nothing recorded it.
/// Ambient, so the bus can set it without the handler depending on the bus.
/// </summary>
public static class DeliveryReceipt
{
    private static readonly AsyncLocal<DateTimeOffset?> Current = new();

    public static DateTimeOffset? ReceivedAt
    {
        get => Current.Value;
        set => Current.Value = value;
    }
}
