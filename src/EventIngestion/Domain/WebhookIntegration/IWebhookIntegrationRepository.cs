using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.EventIngestion.Domain.WebhookIntegration;

public interface IWebhookIntegrationRepository
{
    /// <summary>
    /// The live integration of that name, or the last revoked one if none is live:
    /// a revocation gives the name back.
    /// </summary>
    Task<Option<WebhookIntegration>> GetByNameAsync(
        WebhookIntegrationName name, CancellationToken cancellationToken);

    /// <summary>
    /// Scoped to <paramref name="fab"/> in the predicate itself, mirroring
    /// <c>IRegisteredClientRepository.GetWithinFabAsync</c> (spec 180): an
    /// integration registered in a different fab is never materialised, so a
    /// rotation announcement naming the wrong fab cannot mutate it by a
    /// caller forgetting to compare afterwards. Prefers the live integration,
    /// as <see cref="GetByNameAsync"/> does.
    /// </summary>
    Task<Option<WebhookIntegration>> GetWithinFabAsync(
        FabIdentifier fab, WebhookIntegrationName name, CancellationToken cancellationToken);

    /// <summary>
    /// Whether an integration naming this Keycloak client id is revoked and its
    /// name not live again under the same client, so a caller presenting that client's JWT elsewhere can be refused the
    /// same way <c>AuthenticateWebhookAsync</c> refuses it (#2814).
    /// Fail-closed otherwise: a revoked row sharing its client id with a live
    /// one of a different name still refuses. In production the client id is
    /// derived from the name, so only the same name can share it.
    /// </summary>
    Task<bool> IsRevokedByKeycloakClientIdAsync(
        KeycloakClientIdentifier keycloakClientId, CancellationToken cancellationToken);

    void Add(WebhookIntegration integration);

    Task SaveAsync(CancellationToken cancellationToken);
}
