using SmartSentinelEye.Automation.Domain.Rule;
using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.Shared.Kernel.Primitives;
using RuleAggregate = SmartSentinelEye.Automation.Domain.Rule.Rule;

namespace SmartSentinelEye.Automation.Application.Tests.Fakes;

public sealed class InMemoryRuleRepository : IRuleRepository
{
    private readonly List<RuleAggregate> rules = [];

    public IReadOnlyList<RuleAggregate> Rules => rules;

    public Task<Option<RuleAggregate>> GetByIdentifierAsync(
        RuleIdentifier rule, CancellationToken cancellationToken)
    {
        var found = rules.SingleOrDefault(r => r.Id == rule);
        return Task.FromResult(found is null
            ? Option<RuleAggregate>.None
            : Option<RuleAggregate>.Some(found));
    }

    public Task<Option<RuleAggregate>> GetByNameAsync(
        FabIdentifier fab, RuleName name, CancellationToken cancellationToken)
    {
        Ensure.That(fab).IsNotNull();
        Ensure.That(name).IsNotNull();
        // Archived names released for re-use (FR-002), scoped to the fab: the
        // same name in another fab is a different rule, not a clash
        // (spec 013). Matching production here matters — a fake that ignored
        // the fab would let every handler test pass while the real lookup
        // returned another fab's rule.
        var found = rules.SingleOrDefault(r =>
            r.Fab == fab && r.Name == name && r.State != RuleState.Archived);
        return Task.FromResult(found is null
            ? Option<RuleAggregate>.None
            : Option<RuleAggregate>.Some(found));
    }

    public Task<Option<AggregateVersion>> FindReleasedVersionAsync(
        FabIdentifier fab, RuleName name, CancellationToken cancellationToken)
    {
        var last = rules
            .Where(rule => rule.Fab == fab && rule.Name == name && rule.State == RuleState.Archived)
            .MaxBy(rule => rule.Version.Value);
        return Task.FromResult(last is null
            ? Option<AggregateVersion>.None
            : Option<AggregateVersion>.Some(last.Version));
    }

    public void Add(RuleAggregate rule)
    {
        Ensure.That(rule).IsNotNull();
        rules.Add(rule);
    }

    public int SaveCallCount { get; private set; }

    /// <summary>The request to abort once a save has been stored, as a caller who disconnects then does.</summary>
    public CancellationTokenSource? DisconnectsDuringSave { get; set; }

    public Task SaveAsync(CancellationToken cancellationToken)
    {
        SaveCallCount++;
        foreach (var rule in rules)
        {
            rule.ClearPendingEvents();
        }
        DisconnectsDuringSave?.Cancel();
        cancellationToken.ThrowIfCancellationRequested();

        return Task.CompletedTask;
    }
}
