namespace SmartSentinelEye.Integration.Tests.Builders.SystemVariables;

internal sealed class DefineVariableBodyBuilder
{
    private string name = "v-fixed";
    private string type = "Number";
    private string? initialValue = "42";
    private string? truthyLabel;
    private string? falsyLabel;

    public DefineVariableBodyBuilder WithName(string name) { this.name = name; return this; }

    public DefineVariableBodyBuilder WithType(string type) { this.type = type; return this; }

    public DefineVariableBodyBuilder WithInitialValue(string? initialValue) { this.initialValue = initialValue; return this; }

    public DefineVariableBodyBuilder WithTruthyLabel(string? truthyLabel) { this.truthyLabel = truthyLabel; return this; }

    public DefineVariableBodyBuilder WithFalsyLabel(string? falsyLabel) { this.falsyLabel = falsyLabel; return this; }

    public DefineVariableBody Build() => new(name, type, initialValue, truthyLabel, falsyLabel);
}
