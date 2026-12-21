namespace SmartSentinelEye.Integration.Tests.Builders.EventIngestion;

internal sealed class DeclareEventSourceBodyBuilder
{
    private string source = "source-fixed";
    private string mode = "Strict";

    public DeclareEventSourceBodyBuilder WithSource(string source) { this.source = source; return this; }

    public DeclareEventSourceBodyBuilder WithMode(string mode) { this.mode = mode; return this; }

    public DeclareEventSourceBody Build() => new(source, mode);
}
