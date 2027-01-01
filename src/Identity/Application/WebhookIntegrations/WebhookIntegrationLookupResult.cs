namespace SmartSentinelEye.Identity.Application.WebhookIntegrations;

/// <summary>What one answer of EventIngestion says about the name of a webhook integration.</summary>
public sealed record WebhookIntegrationLookupResult(WebhookIntegrationStatus Status);
