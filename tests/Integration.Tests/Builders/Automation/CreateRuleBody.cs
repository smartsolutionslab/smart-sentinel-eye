using System.Text.Json.Serialization;

namespace SmartSentinelEye.Integration.Tests.Builders.Automation;

/// <summary>The wire shape of <c>POST /rules</c>; each optional member is left out until the builder writes it, as a value or as null.</summary>
internal sealed record CreateRuleBody(
    string Name,
    string TriggerSource,
    string TriggerKind,
    string Predicate,
    string ActionType,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] CreateRuleMember<string?> VariableName,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] CreateRuleMember<string?> ValueExpression,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] CreateRuleMember<Guid?> OverlayIdentifier,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] CreateRuleMember<int?> DurationMs,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] CreateRuleMember<Guid?> WallIdentifier,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] CreateRuleMember<string?> SceneTarget,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] CreateRuleMember<Guid?> TargetLayoutIdentifier);
