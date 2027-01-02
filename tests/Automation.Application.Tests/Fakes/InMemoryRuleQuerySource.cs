using SmartSentinelEye.Automation.Application.Queries;
using SmartSentinelEye.Tests.Common.EntityFramework;
using RuleAggregate = SmartSentinelEye.Automation.Domain.Rule.Rule;

namespace SmartSentinelEye.Automation.Application.Tests.Fakes;

/// <summary>
/// In-memory <see cref="IRuleQuerySource"/> for query-handler tests. Wraps the
/// repository's list in an AsyncQuery so EF Core's ToListAsync /
/// SingleOrDefaultAsync extensions resolve against an IAsyncQueryProvider
/// (same shim as the OverlayDesigner + LayoutComposition suites).
/// </summary>
public sealed class InMemoryRuleQuerySource(InMemoryRuleRepository repository) : IRuleQuerySource
{
    public IQueryable<RuleAggregate> Rules =>
        AsyncQuery.Over(repository.Rules);
}
