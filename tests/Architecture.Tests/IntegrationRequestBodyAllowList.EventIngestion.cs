namespace SmartSentinelEye.Architecture.Tests;

internal static class IntegrationRequestBodyAllowListEventIngestion
{
    internal static readonly (string RelativePath, int Count, string Reason)[] Entries =
    [
        ("EventIngestion/AnonymousIngestIsRefusedTests.cs", 2, "raw: spec 006"),
        ("EventIngestion/DeadLetterReasonIntegrationTests.cs", 2, "not yet migrated: S11"),
        ("EventIngestion/DiscoverySourceHoldsIntegrationTests.cs", 2, "not yet migrated: S11"),
        ("EventIngestion/EventSourceModeAuthorizationIntegrationTests.cs", 1, "third-party: Keycloak admin"),
        ("EventIngestion/EventTypeRegistryAuthorizationIntegrationTests.cs", 1, "third-party: Keycloak admin"),
        ("EventIngestion/HeldEventTypePromotionIntegrationTests.cs", 1, "third-party: Keycloak admin"),
        ("EventIngestion/HeldEventTypePromotionIntegrationTests.cs", 2, "not yet migrated: S11"),
        ("EventIngestion/IngestThroughputMeasurementTests.cs", 2, "not yet migrated: S11"),
        ("EventIngestion/MissingPayloadIsDeadLetteredIntegrationTests.cs", 3, "raw: spec 173"),
        ("EventIngestion/MissingPayloadIsRefusedIntegrationTests.cs", 3, "raw: spec 173"),
        ("EventIngestion/MqttResubscribeAfterBrokerOutageIntegrationTests.cs", 2, "not yet migrated: S11"),
        ("EventIngestion/OutageRecoveryIntegrationTests.cs", 2, "not yet migrated: S11"),
        ("EventIngestion/PoisonDeliveryEscapeIntegrationTests.cs", 2, "not yet migrated: S11"),
        ("EventIngestion/RestartLosesNothingIntegrationTests.cs", 2, "not yet migrated: S11"),
        ("EventIngestion/StrictSourceIngestIntegrationTests.cs", 2, "not yet migrated: S11"),
    ];
}
