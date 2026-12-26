using SmartSentinelEye.Automation.Application.Ael;
using SmartSentinelEye.Automation.Domain.Rule;

namespace SmartSentinelEye.Automation.Application.Evaluation;

/// <summary>
/// Decides which effects an ingested event has. A v2 rule engine
/// substitutes here (ADR-0178, constitution §IX).
/// </summary>
public interface IRuleEngine
{
    IReadOnlyList<RuleActionEffect> Evaluate(
        FabIdentifier fab, string triggerSource, string triggerKind, EvaluationContext context);
}
