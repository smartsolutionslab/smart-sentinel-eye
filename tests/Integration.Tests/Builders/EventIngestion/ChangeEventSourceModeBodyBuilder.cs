namespace SmartSentinelEye.Integration.Tests.Builders.EventIngestion;

internal sealed class ChangeEventSourceModeBodyBuilder
{
    private string mode = "Discovery";

    public ChangeEventSourceModeBodyBuilder WithMode(string mode) { this.mode = mode; return this; }

    public ChangeEventSourceModeBody Build() => new(mode);
}
