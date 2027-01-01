using SmartSentinelEye.Identity.Domain.RegisteredClient;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.Identity.Application.KeycloakAdmin;

/// <summary>
/// The one place a client created at runtime is described to Keycloak, so a scope every such client needs cannot be
/// added to one persona and forgotten on another.
/// </summary>
public static class RuntimeKeycloakClient
{
    /// <summary>Which registration of its integration's name a webhook client was created for.</summary>
    public const string IntegrationIdentifierAttribute = "sse.integrationIdentifier";

    public static KeycloakClientRepresentation ForKiosk(ClientId clientId, FabIdentifier fab) =>
        ServiceAccount(clientId, $"Kiosk {clientId.Value}", KeycloakScopeBundles.Kiosk, fab, ("sse.kind", "kiosk"));

    public static KeycloakClientRepresentation ForDevice(
        ClientId clientId,
        string deviceType,
        string deviceIdentifier,
        FabIdentifier fab) =>
        ServiceAccount(
            clientId,
            $"{deviceType} {deviceIdentifier}",
            KeycloakScopeBundles.Device,
            fab,
            ("sse.kind", "device"),
            ("sse.deviceType", deviceType),
            ("sse.deviceIdentifier", deviceIdentifier));

    public static KeycloakClientRepresentation ForWebhook(
        ClientId clientId,
        string integrationName,
        FabIdentifier fab,
        Option<WebhookIntegrationIdentifier> registration = default)
    {
        List<(string Key, string Value)> attributes =
            [("sse.kind", "webhook"), ("sse.integrationName", integrationName)];
        if (registration.HasValue)
        {
            attributes.Add((IntegrationIdentifierAttribute, registration.Value.ToString()));
        }

        return ServiceAccount(
            clientId,
            $"Webhook {integrationName}",
            KeycloakScopeBundles.WebhookIntegration,
            fab,
            [.. attributes]);
    }

    private static KeycloakClientRepresentation ServiceAccount(
        ClientId clientId,
        string name,
        IReadOnlyList<string> permissions,
        FabIdentifier fab,
        params (string Key, string Value)[] attributes)
    {
        var described = attributes.ToDictionary(attribute => attribute.Key, attribute => attribute.Value);
        described["sse.fab"] = fab.Value;

        return new KeycloakClientRepresentation(
            ClientId: clientId.Value,
            Name: name,
            ServiceAccountsEnabled: true,
            StandardFlowEnabled: false,
            DirectAccessGrantsEnabled: false,
            PublicClient: false,
            DefaultClientScopes: [.. permissions, KeycloakScopeBundles.AudienceScope, KeycloakScopeBundles.GroupsScope],
            OptionalClientScopes: [],
            Attributes: described);
    }
}
