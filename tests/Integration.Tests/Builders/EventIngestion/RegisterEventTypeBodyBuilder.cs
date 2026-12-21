namespace SmartSentinelEye.Integration.Tests.Builders.EventIngestion;

internal sealed class RegisterEventTypeBodyBuilder
{
    private string kind = "EventTypeFixed";

    public RegisterEventTypeBodyBuilder WithKind(string kind) { this.kind = kind; return this; }

    public RegisterEventTypeBody Build() => new(kind);
}
