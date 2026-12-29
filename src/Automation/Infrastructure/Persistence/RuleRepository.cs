using Microsoft.EntityFrameworkCore;
using SmartSentinelEye.Automation.Domain.Rule;
using SmartSentinelEye.Shared.CQRS;
using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.Shared.Kernel.Primitives;
using RuleAggregate = SmartSentinelEye.Automation.Domain.Rule.Rule;

namespace SmartSentinelEye.Automation.Infrastructure.Persistence;

public sealed class RuleRepository(
    AutomationDbContext dbContext,
    ITransactionalCommit commit,
    IDomainEventDispatcher domainEventDispatcher) : IRuleRepository
{
    public async Task<Option<RuleAggregate>> GetByIdentifierAsync(
        RuleIdentifier rule, CancellationToken cancellationToken)
    {
        var found = await dbContext.Rules
            .FirstOrDefaultAsync(candidate => candidate.Id == rule, cancellationToken);
        return found is null ? Option<RuleAggregate>.None : Option<RuleAggregate>.Some(found);
    }

    public async Task<Option<RuleAggregate>> GetByNameAsync(
        FabIdentifier fab, RuleName name, CancellationToken cancellationToken)
    {
        Ensure.That(fab).IsNotNull();
        Ensure.That(name).IsNotNull();
        // FR-002: archived names are released for re-use; ignore Archived rows. See
        // IRuleRepository.GetByNameAsync — a command resolving by name therefore
        // treats an archived rule as not-found, not a conflict.
        // Fab first: a name is unique only within one (spec 013), so without
        // it this could return another fab's rule.
        var found = await dbContext.Rules
            .Where(rule => rule.Fab == fab)
            .Where(rule => rule.Name == name)
            .Where(rule => rule.State != RuleState.Archived)
            .FirstOrDefaultAsync(cancellationToken);
        return found is null ? Option<RuleAggregate>.None : Option<RuleAggregate>.Some(found);
    }

    public async Task<Option<AggregateVersion>> FindReleasedVersionAsync(
        FabIdentifier fab, RuleName name, CancellationToken cancellationToken)
    {
        Ensure.That(fab).IsNotNull();
        Ensure.That(name).IsNotNull();
        var versions = await dbContext.Rules
            .Where(rule => rule.Fab == fab)
            .Where(rule => rule.Name == name)
            .Where(rule => rule.State == RuleState.Archived)
            .Select(rule => rule.Version)
            .ToListAsync(cancellationToken);
        return versions.Count == 0
            ? Option<AggregateVersion>.None
            : Option<AggregateVersion>.Some(versions.MaxBy(version => version.Value)!);
    }

    public void Add(RuleAggregate rule)
    {
        Ensure.That(rule).IsNotNull();
        dbContext.Rules.Add(rule);
    }

    public async Task SaveAsync(CancellationToken cancellationToken)
    {
        var tracked = dbContext.ChangeTracker
            .Entries<RuleAggregate>()
            .Where(entry => entry.Entity.PendingEvents.Count > 0)
            .Select(entry => entry.Entity)
            .ToArray();

        // Dispatch first: the announcement is captured into the outbox, and the
        // commit below writes the rows and the messages in one transaction
        // (spec 021 FR-001). It used to be the other way round, and the gap
        // between the two was where an integration event went missing.
        //
        // Which means a handler now runs before the write is durable, and one
        // that throws fails the write rather than leaving the row behind. Every
        // handler on this path publishes and does nothing else - checked across
        // all twelve (research.md R2), not assumed.
        foreach (var rule in tracked)
        {
            var events = rule.PendingEvents.ToArray();
            rule.ClearPendingEvents();
            await domainEventDispatcher.DispatchAsync(events, cancellationToken);
        }

        await commit.CommitAsync(cancellationToken);
    }
}
