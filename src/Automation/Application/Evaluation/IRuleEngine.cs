using SmartSentinelEye.Automation.Application.Ael;
using SmartSentinelEye.Automation.Application.DTOs;
using SmartSentinelEye.Automation.Domain.Rule;

namespace SmartSentinelEye.Automation.Application.Evaluation;

/// <summary>
/// Decides what a rule does with an event, live and in a dry run. A v2 rule engine
/// substitutes here (ADR-0178, constitution §IX).
/// </summary>
public interface IRuleEngine
{
    IReadOnlyList<RuleActionEffect> Evaluate(
        FabIdentifier fab, string triggerSource, string triggerKind, EvaluationContext context);

    /// <summary>
    /// Tries one rule in any state. Unlike <see cref="Evaluate"/>, a failure
    /// propagates, so that the operator is told about it.
    /// </summary>
    DryRunResultDto EvaluateSingle(Rule rule, EvaluationContext context);
}
