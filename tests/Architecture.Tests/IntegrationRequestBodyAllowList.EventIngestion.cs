namespace SmartSentinelEye.Architecture.Tests;

internal static class IntegrationRequestBodyAllowListEventIngestion
{
    internal static readonly (string RelativePath, int Count, string Reason)[] Entries =
    [
        ("EventIngestion/AnonymousIngestIsRefusedTests.cs", 2, "raw: spec 006"),
        ("EventIngestion/EventSourceModeAuthorizationIntegrationTests.cs", 1, "third-party: Keycloak admin"),
        ("EventIngestion/EventTypeRegistryAuthorizationIntegrationTests.cs", 1, "third-party: Keycloak admin"),
        ("EventIngestion/HeldEventTypePromotionIntegrationTests.cs", 1, "third-party: Keycloak admin"),
        ("EventIngestion/MissingPayloadIsDeadLetteredIntegrationTests.cs", 3, "raw: spec 173"),
        ("EventIngestion/MissingPayloadIsRefusedIntegrationTests.cs", 3, "raw: spec 173"),
    ];
}
