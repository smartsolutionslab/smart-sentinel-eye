using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SmartSentinelEye.ServiceDefaults.Persistence;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Persistence;

public sealed class DeadLetterSweepHostedService(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    ILogger<DeadLetterSweepHostedService> logger)
    : ReceiptSweepHostedService<EventIngestionDbContext>(
        new ReceiptTable("dead_letters", "rejected_at", Retention, Refused),
        scopeFactory,
        timeProvider,
        logger)
{
    public static readonly TimeSpan Retention = TimeSpan.FromDays(90);

    // An unknown event type is held for review, and registering the type does not store it: this row stays its only copy.
    private const string Refused = "reason <> 'UnknownEventType'";
}
