using System.Diagnostics;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SmartSentinelEye.Shared.Contracts.LayoutComposition;
using Wolverine.Runtime.Handlers;

namespace SmartSentinelEye.LayoutComposition.Infrastructure;

/// <summary>
/// Builds the two layout relay chains before the server starts. Wolverine otherwise builds a chain
/// on first use, and the first build in a process pays the compiler's cold start inside a request.
/// </summary>
public sealed class LayoutRelayWarmUpHostedService(
    HandlerGraph handlers,
    ILogger<LayoutRelayWarmUpHostedService> logger)
    : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        Build(typeof(LayoutRevisionPublishedV2));
        Build(typeof(LayoutRevisionArchivedV1));

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private void Build(Type messageType)
    {
        // HandlerFor caches a miss, so asking it before Wolverine has compiled would disable the relay for the process.
        if (handlers.ChainFor(messageType) is null)
        {
            throw new InvalidOperationException(
                $"No handler chain exists for {messageType.Name}; the relay warm-up must start after Wolverine.");
        }

        var started = Stopwatch.GetTimestamp();

        handlers.HandlerFor(messageType);

        logger.RelayHandlerBuiltAtStartup(messageType.Name, (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
    }
}
