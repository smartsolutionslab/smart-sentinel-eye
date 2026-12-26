using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SmartSentinelEye.ServiceDefaults;
using SmartSentinelEye.ServiceDefaults.Persistence;

namespace SmartSentinelEye.LayoutComposition.Infrastructure.Persistence;

public sealed class WallSwitchRequestReceiptSweepHostedService(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    ILogger<WallSwitchRequestReceiptSweepHostedService> logger)
    : ReceiptSweepHostedService<LayoutCompositionDbContext>(
        new ReceiptTable("wall_switch_request_receipts", "received_at", Retention),
        scopeFactory,
        timeProvider,
        logger)
{
    // Two replay windows: one for the event's dead letter, one for the request that its replay sends again.
    public static readonly TimeSpan Retention = WolverineDefaults.DeadLetterRetention * 2;
}
