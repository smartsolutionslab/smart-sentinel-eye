namespace SmartSentinelEye.Shared.Contracts.Identity;

/// <summary>
/// Integration event raised by Identity (spec 008) when an
/// existing spec 006 webhook integration's bearer is rotated to
/// a Keycloak service-account JWT. EventIngestion subscribes and
/// flips the integration's bearer-validation path from the legacy
/// hash-compare to JWT-validate (spec 008 FR-016 hard-cut model).
/// </summary>
/// <param name="Integration">
/// Which registration of the name was rotated. Empty when Identity did not know it, and on a message published before
/// the field existed.
/// </param>
public sealed record WebhookIntegrationRotatedV1(
    string IntegrationName,
    string ClientId,
    DateTimeOffset RotatedAt,
    EventMetadata Metadata,
    Guid? Integration = null) : IIntegrationEvent;
