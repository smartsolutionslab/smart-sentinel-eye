using System.Diagnostics;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Wolverine.Runtime.Handlers;

namespace SmartSentinelEye.ServiceDefaults;

/// <summary>
/// Builds every handler chain while the host starts (ADR-0206). The first build in a process pays
/// the compiler's cold start, and every other build waits behind it.
/// </summary>
public sealed class HandlerChainWarmUpHostedService(
    HandlerGraph handlers,
    ILogger<HandlerChainWarmUpHostedService> logger)
    : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        var built = 0;

        // Empty until Wolverine has started, so this service is registered after it. HandlerFor is only
        // asked about a type that has a chain: it caches a miss for the life of the process.
        foreach (var chain in handlers.Chains.Where(chain => chain.Handlers.Count > 0))
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (TryBuild(chain.MessageType))
            {
                built++;
            }
        }

        logger.HandlerChainsBuiltAtStartup(built, (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds);

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private bool TryBuild(Type messageType)
    {
        try
        {
            handlers.HandlerFor(messageType);
            return true;
        }
        catch (Exception exception)
        {
            // A warm-up must not keep a service down: the chain is built again on its first message.
            logger.HandlerChainNotBuiltAtStartup(exception, messageType.Name);
            return false;
        }
    }
}
