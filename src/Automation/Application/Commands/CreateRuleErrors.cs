using System.Net;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.Automation.Application.Commands;

public abstract record CreateRuleError(string Code, string Message, HttpStatusCode Status)
    : ApiError(Code, Message, Status)
{
    /// <summary>
    /// The name is taken **within this fab** (spec 013 FR-004). The same name
    /// in another fab is a different rule, not a clash, so the message names
    /// the fab — otherwise an operator who can see only their own fab is told
    /// a name is unavailable with no way to find out why.
    /// </summary>
    public sealed record RuleNameTaken(string Fab, string Name)
        : CreateRuleError(
            "RULE_NAME_TAKEN",
            $"A non-archived rule named '{Name}' already exists in fab '{Fab}'.",
            HttpStatusCode.Conflict);

    public sealed record TriggerSourceUnknown(string Source)
        : CreateRuleError(
            "RULE_TRIGGER_SOURCE_UNKNOWN",
            $"No event has the source '{Source}', so the rule would never fire. Expected: plc, inference, manual or webhook.",
            HttpStatusCode.BadRequest);

    public sealed record TriggerKindInvalid(string Kind)
        : CreateRuleError(
            "RULE_TRIGGER_KIND_INVALID",
            $"No event has the kind '{Kind}', so the rule would never fire. "
            + "A kind starts with a capital A-Z and contains only letters and digits.",
            HttpStatusCode.BadRequest);

    public sealed record PredicateParseFailed(string Reason, int Position)
        : CreateRuleError(
            "RULE_PREDICATE_PARSE_FAILED",
            $"Predicate parse failed at position {Position}: {Reason}",
            HttpStatusCode.BadRequest);

    public sealed record ActionExpressionParseFailed(string Reason, int Position)
        : CreateRuleError(
            "RULE_ACTION_EXPRESSION_PARSE_FAILED",
            $"Action value expression parse failed at position {Position}: {Reason}",
            HttpStatusCode.BadRequest);
}

/// <summary>
/// Builds a <see cref="CreateRuleError"/> as the base rather than the variant.
/// Generics are invariant, so an outcome inferred from a variant does not
/// convert to the Result a handler returns — failure call sites go through
/// here (ADR-0047).
/// </summary>
public static class CreateRuleFailures
{
    public static CreateRuleError RuleNameTaken(string fab, string name) =>
        new CreateRuleError.RuleNameTaken(fab, name);

    public static CreateRuleError TriggerSourceUnknown(string source) =>
        new CreateRuleError.TriggerSourceUnknown(source);

    public static CreateRuleError TriggerKindInvalid(string kind) =>
        new CreateRuleError.TriggerKindInvalid(kind);

    public static CreateRuleError PredicateParseFailed(string reason, int position) =>
        new CreateRuleError.PredicateParseFailed(reason, position);

    public static CreateRuleError ActionExpressionParseFailed(string reason, int position) =>
        new CreateRuleError.ActionExpressionParseFailed(reason, position);
}
