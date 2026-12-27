using SmartSentinelEye.AuditObservability.Application.EventHandlers;
using Wolverine;

namespace SmartSentinelEye.AuditObservability.Infrastructure;

/// <summary>Runs before every handler and passes on when Wolverine received the message.</summary>
public static class DeliveryReceiptMiddleware
{
    // Synchronous on purpose: a value set inside an async method does not flow back to its caller.
    public static void Before(Envelope envelope) => DeliveryReceipt.ReceivedAt = envelope.ReceivedAt;
}
