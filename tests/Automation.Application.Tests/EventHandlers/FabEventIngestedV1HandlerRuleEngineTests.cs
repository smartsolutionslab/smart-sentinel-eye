using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;
using SmartSentinelEye.Automation.Application.Ael;
using SmartSentinelEye.Automation.Application.DTOs;
using SmartSentinelEye.Automation.Application.Evaluation;
using SmartSentinelEye.Automation.Application.EventHandlers;
using SmartSentinelEye.Automation.Application.Tests.Fakes;
using SmartSentinelEye.Automation.Domain.Rule;
using SmartSentinelEye.Shared.Contracts.EventIngestion;
using SmartSentinelEye.Shared.Contracts.SystemVariables;

namespace SmartSentinelEye.Automation.Application.Tests.EventHandlers;

public class FabEventIngestedV1HandlerRuleEngineTests
{
    [Fact]
    public async Task A_substitute_rule_engine_decides_what_the_handler_publishes()
    {
        FixedRuleEngine engine = new(
            new RuleActionEffect.SetVariableValue("decidedElsewhere", "42", Guid.CreateVersion7()));

        FakeEventBus bus = new();
        DateTimeOffset moment = new(2026, 5, 29, 8, 0, 0, TimeSpan.Zero);
        FabEventIngestedV1Handler handler = new(
            engine, bus, new FakeClock(moment), NullLogger<FabEventIngestedV1Handler>.Instance);

        await handler.Handle(
            new FabEventIngestedV1(
                Guid.CreateVersion7(),
                "munich",
                "plc",
                "Line1-PLC",
                "CycleStarted",
                moment,
                moment,
                "{}",
                new(Guid.CreateVersion7(), moment, "munich", null)),
            CancellationToken.None);

        var published = bus.Published.OfType<SystemVariableValueRequestedV1>().ShouldHaveSingleItem();
        published.Name.ShouldBe("decidedElsewhere");
        published.Value.ShouldBe("42");
    }

    private sealed class FixedRuleEngine(RuleActionEffect effect) : IRuleEngine
    {
        public IReadOnlyList<RuleActionEffect> Evaluate(
            FabIdentifier fab, string triggerSource, string triggerKind, EvaluationContext context) => [effect];

        public DryRunResultDto EvaluateSingle(Rule rule, EvaluationContext context) =>
            throw new NotSupportedException();
    }
}
