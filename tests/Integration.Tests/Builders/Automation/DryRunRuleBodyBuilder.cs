namespace SmartSentinelEye.Integration.Tests.Builders.Automation;

internal sealed class DryRunRuleBodyBuilder
{
    private string sampleEvent = """{"source":"plc","kind":"PlcCycleStart","device":"press-1","payload":{"cycleTime":20}}""";

    public DryRunRuleBodyBuilder WithSampleEvent(string sampleEvent) { this.sampleEvent = sampleEvent; return this; }

    public DryRunRuleBody Build() => new(sampleEvent);
}
