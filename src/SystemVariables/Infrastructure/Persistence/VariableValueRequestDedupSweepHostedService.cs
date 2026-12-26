using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SmartSentinelEye.ServiceDefaults.Persistence;

namespace SmartSentinelEye.SystemVariables.Infrastructure.Persistence;

public sealed class VariableValueRequestDedupSweepHostedService(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    ILogger<VariableValueRequestDedupSweepHostedService> logger)
    : ReceiptSweepHostedService<SystemVariablesDbContext>(
        new ReceiptTable("variable_value_request_dedup", "seen_at", TimeSpan.FromDays(7)),
        scopeFactory,
        timeProvider,
        logger);
