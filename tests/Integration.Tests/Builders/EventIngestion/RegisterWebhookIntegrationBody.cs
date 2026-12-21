namespace SmartSentinelEye.Integration.Tests.Builders.EventIngestion;

/// <summary>The wire shape of <c>POST /webhook-integrations</c>, member names as on the wire.</summary>
internal sealed record RegisterWebhookIntegrationBody(string Name, string DefaultKind);
