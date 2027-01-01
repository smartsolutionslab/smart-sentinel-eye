using SmartSentinelEye.Identity.Domain.RegisteredClient;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.Identity.Application.WebhookIntegrations;

/// <summary>What one answer of EventIngestion says about the name of a webhook integration.</summary>
public sealed record WebhookIntegrationLookupResult(WebhookIntegrationStatus Status)
{
    /// <summary>The registration that holds the name now. Empty when none does or the answer does not name it.</summary>
    public Option<WebhookIntegrationIdentifier> Live { get; init; }

    /// <summary>Whether an earlier registration of the name was revoked, so that a client may still be that one's.</summary>
    public bool NameWasReleased { get; init; }
}
