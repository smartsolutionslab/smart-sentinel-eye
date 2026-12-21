namespace SmartSentinelEye.Integration.Tests.Builders.Identity;

internal sealed class RotateWebhookIntegrationBodyBuilder
{
    private string fabId = "munich";

    public RotateWebhookIntegrationBodyBuilder WithFabId(string fabId) { this.fabId = fabId; return this; }

    public RotateWebhookIntegrationBody Build() => new(fabId);
}
