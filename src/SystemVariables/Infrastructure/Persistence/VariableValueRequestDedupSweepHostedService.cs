using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace SmartSentinelEye.SystemVariables.Infrastructure.Persistence;

public sealed class VariableValueRequestDedupSweepHostedService(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    ILogger<VariableValueRequestDedupSweepHostedService> logger) : BackgroundService
{
    public const int BatchSize = 1_000;

    public Task RunOnceAsync(CancellationToken cancellationToken)
    {
        // Reads the captured parameters so the shell compiles under the analyzers; replaced by the real pass.
        _ = (scopeFactory, timeProvider, logger);
        return Task.CompletedTask;
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.CompletedTask;
}
