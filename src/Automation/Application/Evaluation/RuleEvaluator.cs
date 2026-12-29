using Microsoft.Extensions.Logging;
using SmartSentinelEye.Automation.Application.Ael;
using SmartSentinelEye.Automation.Application.DTOs;
using SmartSentinelEye.Automation.Domain.Rule;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.Automation.Application.Evaluation;

/// <summary>
/// Runs a single <see cref="EvaluationContext"/> through every
/// Active rule matching the trigger <c>(source, kind)</c> and
/// collects the resulting <see cref="RuleActionEffect"/>s in
/// declaration order (spec FR-012 — last write wins per
/// SystemVariable).
///
/// <para>
/// On the live path, runtime errors during predicate / action evaluation
/// are logged and skipped per rule — one bad rule does not stop the loop
/// (spec NFR-005 replay-safety + Karpathy guideline §6 trust-
/// boundary).
/// </para>
/// </summary>
public sealed class RuleEvaluator(
    IRuleCache cache,
    ILogger<RuleEvaluator> logger) : IRuleEngine
{
    public IReadOnlyList<RuleActionEffect> Evaluate(
        FabIdentifier fab, string triggerSource, string triggerKind, EvaluationContext context)
    {
        Ensure.That(fab).IsNotNull();

        // Scoped to the originating fab (spec 013 FR-002). Before this, an
        // event from one fab was matched against every fab's rules and the
        // resulting change was attributed to the ingesting fab (#1252).
        var candidates = cache.LookupActive(fab, triggerSource, triggerKind);
        if (candidates.Count == 0)
        {
            return Array.Empty<RuleActionEffect>();
        }

        List<RuleActionEffect> effects = [with(candidates.Count)];
        foreach (var rule in candidates)
        {
            if (!TryEvaluatePredicate(rule, context))
            {
                continue;
            }

            var effect = EffectOf(rule, context);
            if (effect.HasValue)
            {
                effects.Add(effect.Value);
            }
        }
        return effects;
    }

    public DryRunResultDto EvaluateSingle(Rule rule, EvaluationContext context)
    {
        var compiled = CompiledRule.From(rule);
        if (!Matches(compiled, context))
        {
            return DryRunResultMappings.NoMatch();
        }

        // Only SetVariableValue produces a value; HighlightOverlay and
        // SwitchWallScene match but have nothing to evaluate.
        var evaluated = compiled.CompiledValueExpression is null
            ? null
            : AelInterpreter.Evaluate(compiled.CompiledValueExpression, context).ToWireString();

        return DryRunResultMappings.Matched(evaluated);
    }

    // A non-boolean result does not match. Shared so that a dry run cannot
    // disagree with the live path.
    private static bool Matches(CompiledRule rule, EvaluationContext context) =>
        AelInterpreter.Evaluate(rule.CompiledPredicate, context) is AelValue.BoolValue { Value: true };

    private Option<RuleActionEffect> EffectOf(CompiledRule rule, EvaluationContext context) =>
        rule.Action switch
        {
            RuleAction.SetVariableValue setValue => VariableEffect(rule, setValue, context),
            RuleAction.HighlightOverlay highlight => Option<RuleActionEffect>.Some(
                new RuleActionEffect.HighlightOverlay(highlight.Overlay.Value, highlight.Duration.Value)),
            RuleAction.SwitchWallScene switchWallScene => Option<RuleActionEffect>.Some(
                new RuleActionEffect.SwitchWallScene(
                    switchWallScene.Wall.Value,
                    SceneTargetWireMapping.Literal(switchWallScene.Target),
                    SceneTargetWireMapping.TargetLayout(switchWallScene.Target),
                    rule.Identifier.Value)),
        };

    private Option<RuleActionEffect> VariableEffect(
        CompiledRule rule,
        RuleAction.SetVariableValue setValue,
        EvaluationContext context) =>
        TryEvaluateValueExpression(rule, context, out var wireValue)
            ? Option<RuleActionEffect>.Some(
                new RuleActionEffect.SetVariableValue(setValue.VariableName, wireValue, rule.Identifier.Value))
            : Option<RuleActionEffect>.None;

    private bool TryEvaluatePredicate(CompiledRule rule, EvaluationContext context)
    {
        try
        {
            return Matches(rule, context);
        }
        // Not an enumerated list of exception types — that list missed
        // FormatException (#2427) and OverflowException. This guards one pure
        // synchronous function over in-memory data with no I/O to fail, and
        // nothing is swallowed: every exception here is logged with its rule
        // identifier. OperationCanceledException is excluded on principle,
        // not because it can reach here today (the guarded call threads no
        // CancellationToken) — carved out now so the next person who makes
        // something on this path async inherits the boundary already drawn,
        // rather than a cancelled request silently logged as "this rule failed".
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.PredicateEvaluationFailed(exception, rule.Identifier);
            return false;
        }
    }

    private bool TryEvaluateValueExpression(
        CompiledRule rule, EvaluationContext context, out string wireValue)
    {
        wireValue = string.Empty;
        if (rule.CompiledValueExpression is null)
        {
            return false;
        }

        try
        {
            var result = AelInterpreter.Evaluate(rule.CompiledValueExpression, context);
            wireValue = result.ToWireString();
            return true;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.ValueExpressionEvaluationFailed(exception, rule.Identifier);
            return false;
        }
    }
}
