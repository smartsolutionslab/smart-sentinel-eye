namespace SmartSentinelEye.Integration.Tests.Builders.EventIngestion;

internal sealed class RegisterWebhookIntegrationBodyBuilder
{
    private string name = "hook-fixed";
    private string defaultKind = "WebhookAlarm";

    public RegisterWebhookIntegrationBodyBuilder WithName(string name) { this.name = name; return this; }

    public RegisterWebhookIntegrationBodyBuilder WithDefaultKind(string defaultKind) { this.defaultKind = defaultKind; return this; }

    public RegisterWebhookIntegrationBody Build() => new(name, defaultKind);
}
