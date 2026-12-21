namespace SmartSentinelEye.Integration.Tests.Builders.Automation;

internal sealed class CreateRuleBodyBuilder
{
    private string name = "r-fixed";
    private string triggerSource = "plc";
    private string triggerKind = "PlcCycleStart";
    private string predicate = "$.payload.cycleTime <= 30";
    private string actionType = "SetVariableValue";
    private CreateRuleMember<string?> variableName = CreateRuleMember<string?>.Written("oeeLine1");
    private CreateRuleMember<string?> valueExpression = CreateRuleMember<string?>.Written("100 - $.payload.cycleTime * 2");
    private CreateRuleMember<Guid?> overlayIdentifier = CreateRuleMember<Guid?>.Written(null);
    private CreateRuleMember<int?> durationMs = CreateRuleMember<int?>.Written(null);
    private CreateRuleMember<Guid?> wallIdentifier;
    private CreateRuleMember<string?> sceneTarget;
    private CreateRuleMember<Guid?> targetLayoutIdentifier;

    public CreateRuleBodyBuilder WithName(string name) { this.name = name; return this; }

    public CreateRuleBodyBuilder WithTriggerSource(string triggerSource) { this.triggerSource = triggerSource; return this; }

    public CreateRuleBodyBuilder WithTriggerKind(string triggerKind) { this.triggerKind = triggerKind; return this; }

    public CreateRuleBodyBuilder WithPredicate(string predicate) { this.predicate = predicate; return this; }

    public CreateRuleBodyBuilder WithActionType(string actionType) { this.actionType = actionType; return this; }

    public CreateRuleBodyBuilder WithVariableName(string? variableName)
    {
        this.variableName = CreateRuleMember<string?>.Written(variableName);
        return this;
    }

    public CreateRuleBodyBuilder WithValueExpression(string? valueExpression)
    {
        this.valueExpression = CreateRuleMember<string?>.Written(valueExpression);
        return this;
    }

    public CreateRuleBodyBuilder WithOverlayIdentifier(Guid? overlayIdentifier)
    {
        this.overlayIdentifier = CreateRuleMember<Guid?>.Written(overlayIdentifier);
        return this;
    }

    public CreateRuleBodyBuilder WithDurationMs(int? durationMs)
    {
        this.durationMs = CreateRuleMember<int?>.Written(durationMs);
        return this;
    }

    public CreateRuleBodyBuilder WithWallIdentifier(Guid? wallIdentifier)
    {
        this.wallIdentifier = CreateRuleMember<Guid?>.Written(wallIdentifier);
        return this;
    }

    public CreateRuleBodyBuilder WithSceneTarget(string? sceneTarget)
    {
        this.sceneTarget = CreateRuleMember<string?>.Written(sceneTarget);
        return this;
    }

    public CreateRuleBodyBuilder WithTargetLayoutIdentifier(Guid? targetLayoutIdentifier)
    {
        this.targetLayoutIdentifier = CreateRuleMember<Guid?>.Written(targetLayoutIdentifier);
        return this;
    }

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
