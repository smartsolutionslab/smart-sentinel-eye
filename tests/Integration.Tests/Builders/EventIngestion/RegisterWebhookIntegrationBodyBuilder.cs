namespace SmartSentinelEye.Integration.Tests.Builders.EventIngestion;

internal sealed class RegisterWebhookIntegrationBodyBuilder
{
    private string name = "hook-fixed";

    public RegisterWebhookIntegrationBodyBuilder WithName(string name) { this.name = name; return this; }

    public RegisterWebhookIntegrationBody Build() => new(name, "WebhookAlarm");
}
