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
/// crash the host. Rules not seeded stay out of the cache until they
/// are published again or the process restarts; live
/// <see cref="IRuleCache.Upsert"/> calls from the Publish handler
/// still work once the DB recovers.
/// </para>
/// </summary>
public sealed class RuleCacheSeederHostedService(
    IDbContextFactory<AutomationDbContext> dbContextFactory,
    IRuleCache cache,
    ILogger<RuleCacheSeederHostedService> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var context = await dbContextFactory
                .CreateDbContextAsync(cancellationToken);

            var active = await context.Rules
                .Where(rule => rule.State == RuleState.Active)
                .AsNoTracking()
                .ToListAsync(cancellationToken);

            var seeded = SeedCache(active);

            logger.SeededRuleCache(seeded, active.Count - seeded);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.RuleCacheSeedingFailed(ex);
        }
    }

    private int SeedCache(List<Rule> active)
    {
        var seeded = 0;
        foreach (var rule in active)
        {
            try
            {
                cache.Upsert(rule);
                seeded++;
            }
            catch (AelParseException exception)
            {
                logger.LeftUncompilableRuleOutOfCache(exception, rule.Id, rule.Name, rule.Fab);
            }
        }
        return seeded;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
