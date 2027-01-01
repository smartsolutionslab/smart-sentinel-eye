namespace SmartSentinelEye.Shared.Contracts.EventIngestion;

/// <summary>
/// Integration event raised by EventIngestion (spec 264, #2206) when an
/// operator revokes a registered webhook integration. Identity subscribes
/// and disables the integration's Keycloak client the same way it disables
/// a kiosk or a device, so the revoked integration can mint no further
/// token on any path that trusts one.
/// </summary>
/// <param name="Integration">
/// Which registration of the name was revoked. A revoked name can be registered again, so the name alone does not say.
/// Empty on a message published before the field existed.
/// </param>
public sealed record WebhookIntegrationRevokedV1(
    string IntegrationName,
    DateTimeOffset RevokedAt,
    EventMetadata Metadata,
    Guid? Integration = null) : IIntegrationEvent;
