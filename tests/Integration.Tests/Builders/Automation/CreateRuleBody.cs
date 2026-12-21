using System.Text.Json.Serialization;

namespace SmartSentinelEye.Integration.Tests.Builders.Automation;

/// <summary>The wire shape of <c>POST /rules</c>; the three wall members are left out when null.</summary>
internal sealed record CreateRuleBody(
    string Name,
    string TriggerSource,
    string TriggerKind,
    string Predicate,
    string ActionType,
    string? VariableName,
    string? ValueExpression,
    Guid? OverlayIdentifier,
    int? DurationMs,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? WallIdentifier,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SceneTarget,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? TargetLayoutIdentifier);
