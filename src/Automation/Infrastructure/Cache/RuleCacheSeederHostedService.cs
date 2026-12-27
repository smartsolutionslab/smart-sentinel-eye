using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SmartSentinelEye.Automation.Application.Ael;
using SmartSentinelEye.Automation.Application.Evaluation;
using SmartSentinelEye.Automation.Domain.Rule;
using SmartSentinelEye.Automation.Infrastructure.Persistence;

namespace SmartSentinelEye.Automation.Infrastructure.Cache;

/// <summary>
/// Cold-start seeder for <see cref="IRuleCache"/> (spec 007
/// NFR-003). Queries the <c>rules</c> table for Active rows and
/// pushes them into the singleton cache before the
/// <c>FabEventIngestedV1</c> Wolverine subscriber starts pulling
/// events.
///
/// <para>
/// Best-effort: a DB outage at startup is logged but does NOT
/// crash the host. The read is then repeated in the background until
/// it succeeds.
/// </para>
/// </summary>
public sealed class RuleCacheSeederHostedService(
    IDbContextFactory<AutomationDbContext> dbContextFactory,
    IRuleCache cache,
    ILogger<RuleCacheSeederHostedService> logger) : BackgroundService
{
    private static readonly TimeSpan InitialDelay = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan MaximumDelay = TimeSpan.FromSeconds(30);

    private bool seeded;

    // The first read is awaited so that events normally meet a filled cache.
    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        seeded = await TrySeedAsync(cancellationToken);
        await base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var delay = InitialDelay;
        while (!seeded)
        {
            await Task.Delay(delay, stoppingToken);
            try
            {
                seeded = await TrySeedAsync(stoppingToken);
            }
            catch (OperationCanceledException exception) when (!stoppingToken.IsCancellationRequested)
            {
                // Not ours, for example a driver timeout: escaping here would stop the host.
                logger.RuleCacheSeedingFailed(exception);
            }

            delay = TimeSpan.FromTicks(Math.Min(delay.Ticks * 2, MaximumDelay.Ticks));
        }
    }

    private async Task<bool> TrySeedAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var context = await dbContextFactory
                .CreateDbContextAsync(cancellationToken);

            var active = await context.Rules
                .Where(rule => rule.State == RuleState.Active)
                .AsNoTracking()
                .ToListAsync(cancellationToken);

            var cached = SeedCache(active);

            logger.SeededRuleCache(cached, active.Count - cached);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.RuleCacheSeedingFailed(ex);
            return false;
        }
    }

    private int SeedCache(List<Rule> active)
    {
        var cached = 0;
        foreach (var rule in active)
        {
            try
            {
                cache.Upsert(rule);
                cached++;
            }
            catch (AelParseException exception)
            {
                logger.LeftUncompilableRuleOutOfCache(exception, rule.Id, rule.Name, rule.Fab);
            }
        }
        return cached;
    }
}
