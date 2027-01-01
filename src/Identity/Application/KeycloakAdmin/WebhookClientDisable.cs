using SmartSentinelEye.Identity.Domain.RegisteredClient;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.Identity.Application.KeycloakAdmin;

internal static class WebhookClientDisable
{
    public static Task DisableWebhookClientAsync(
        this IKeycloakAdminClient keycloak,
        ClientId clientId,
        Option<WebhookIntegrationIdentifier> registration,
        CancellationToken cancellationToken) =>
        registration.HasValue
            ? keycloak.DisableWebhookClientAsync(clientId.Value, registration.Value, cancellationToken)
            : keycloak.DisableClientAsync(clientId.Value, cancellationToken);
}
