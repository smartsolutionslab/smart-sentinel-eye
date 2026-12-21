namespace SmartSentinelEye.Integration.Tests.Builders.Automation;

internal sealed class CreateRuleBodyBuilder
{
    private string name = "r-fixed";
    private string triggerSource = "plc";
    private string triggerKind = "PlcCycleStart";
    private string predicate = "$.payload.cycleTime <= 30";
    private string actionType = "SetVariableValue";
    private string? variableName = "oeeLine1";
    private string? valueExpression = "100 - $.payload.cycleTime * 2";
    private Guid? overlayIdentifier;
    private int? durationMs;
    private Guid? wallIdentifier;
    private string? sceneTarget;
    private Guid? targetLayoutIdentifier;

    public CreateRuleBodyBuilder WithName(string name) { this.name = name; return this; }

    public CreateRuleBodyBuilder WithTriggerSource(string triggerSource) { this.triggerSource = triggerSource; return this; }

    public CreateRuleBodyBuilder WithTriggerKind(string triggerKind) { this.triggerKind = triggerKind; return this; }

    public CreateRuleBodyBuilder WithPredicate(string predicate) { this.predicate = predicate; return this; }

    public CreateRuleBodyBuilder WithActionType(string actionType) { this.actionType = actionType; return this; }

    public CreateRuleBodyBuilder WithVariableName(string? variableName) { this.variableName = variableName; return this; }

    public CreateRuleBodyBuilder WithValueExpression(string? valueExpression) { this.valueExpression = valueExpression; return this; }

    public CreateRuleBodyBuilder WithOverlayIdentifier(Guid? overlayIdentifier) { this.overlayIdentifier = overlayIdentifier; return this; }

    public CreateRuleBodyBuilder WithDurationMs(int? durationMs) { this.durationMs = durationMs; return this; }

    public CreateRuleBodyBuilder WithWallIdentifier(Guid? wallIdentifier) { this.wallIdentifier = wallIdentifier; return this; }

    public CreateRuleBodyBuilder WithSceneTarget(string? sceneTarget) { this.sceneTarget = sceneTarget; return this; }

    public CreateRuleBodyBuilder WithTargetLayoutIdentifier(Guid? targetLayoutIdentifier) { this.targetLayoutIdentifier = targetLayoutIdentifier; return this; }

    public CreateRuleBody Build() => new(
        name,
        triggerSource,
        triggerKind,
        predicate,
        actionType,
        variableName,
        valueExpression,
        overlayIdentifier,
        durationMs,
        wallIdentifier,
        sceneTarget,
        targetLayoutIdentifier);
}
