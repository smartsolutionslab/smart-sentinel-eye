using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;
using SmartSentinelEye.Automation.Application.Ael;
using SmartSentinelEye.Automation.Application.DTOs;
using SmartSentinelEye.Automation.Application.Evaluation;
using SmartSentinelEye.Automation.Application.Queries;
using SmartSentinelEye.Automation.Application.Queries.Handlers;
using SmartSentinelEye.Automation.Application.Tests.Fakes;
using SmartSentinelEye.Automation.Domain.Rule;
using SmartSentinelEye.Automation.Domain.Tests.Rule;

namespace SmartSentinelEye.Automation.Application.Tests.Queries;

public class DryRunRuleEngineTests
{
    [Fact]
    public async Task A_substitute_rule_engine_decides_the_dry_run_result()
    {
        var rule = new RuleBuilder().WithName("cycle").WithPredicate("false").Build();
        var fab = rule.Fab;
        InMemoryRuleRepository repository = new();
        repository.Add(rule);
        InMemoryRuleQuerySource source = new(repository);
        DryRunRuleQueryHandler handler = new(
            source, new FixedRuleEngine(), NullLogger<DryRunRuleQueryHandler>.Instance);

        var result = await handler.HandleAsync(new DryRunRuleQuery([fab], "cycle", "{}"), CancellationToken.None);

        result.Value.ShouldBe(new DryRunResultDto(Matched: true, EvaluatedValue: "decidedElsewhere"));
    }

    private sealed class FixedRuleEngine : IRuleEngine
    {
        public IReadOnlyList<RuleActionEffect> Evaluate(
            FabIdentifier fab, string triggerSource, string triggerKind, EvaluationContext context) => [];

        public DryRunResultDto EvaluateSingle(Rule rule, EvaluationContext context) =>
            new(Matched: true, EvaluatedValue: "decidedElsewhere");
    }
}
