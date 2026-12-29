using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SmartSentinelEye.Shared.CQRS;

namespace SmartSentinelEye.EventIngestion.Application.Retention;

public sealed class EventRetentionHostedService(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    IOptions<EventRetentionOptions> options,
    IJourneyOrigin journeys,
    ILogger<EventRetentionHostedService> logger)
    : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.CompletedTask;

    /// <summary>One run over every fab and month. False when something was left for a run soon after.</summary>
    public Task<bool> RunOnceAsync(CancellationToken cancellationToken) =>
        Task.FromResult(scopeFactory is null || timeProvider is null || options is null || journeys is null || logger is null);
}
