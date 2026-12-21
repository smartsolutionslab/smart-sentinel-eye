namespace SmartSentinelEye.Integration.Tests.Builders.SystemVariables;

internal sealed class SetVariableValueBodyBuilder
{
    private string value = "82.5";

    public SetVariableValueBodyBuilder WithValue(string value) { this.value = value; return this; }

    public SetVariableValueBody Build() => new(value);
}
