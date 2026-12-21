namespace SmartSentinelEye.Architecture.Tests;

internal static class IntegrationRequestBodyAllowListEventIngestion
{
    internal static readonly (string RelativePath, int Count, string Reason)[] Entries =
    [
        ("EventIngestion/AnonymousIngestIsRefusedTests.cs", 2, "raw: spec 006"),
        ("EventIngestion/CrossFabWebhookRotationEffectIntegrationTests.cs", 3, "not yet migrated: S6"),
        ("EventIngestion/DeadLetterReasonIntegrationTests.cs", 2, "not yet migrated: S11"),
        ("EventIngestion/DirectWriteHonestyIntegrationTests.cs", 4, "not yet migrated: S6"),
        ("EventIngestion/DiscoverySourceHoldsIntegrationTests.cs", 2, "not yet migrated: S11"),
        ("EventIngestion/EventFabScopingIntegrationTests.cs", 2, "not yet migrated: S6"),
        ("EventIngestion/EventSourceModeApi.cs", 3, "not yet migrated: S6"),
        ("EventIngestion/EventSourceModeAuthorizationIntegrationTests.cs", 1, "not yet migrated: S6"),
        ("EventIngestion/EventTypeRegistryApi.cs", 2, "not yet migrated: S6"),
        ("EventIngestion/EventTypeRegistryAuthorizationIntegrationTests.cs", 1, "not yet migrated: S6"),
        ("EventIngestion/EventTypeRegistryIntegrationTests.cs", 6, "not yet migrated: S6"),
        ("EventIngestion/FabPartitionProvisioningIntegrationTests.cs", 2, "not yet migrated: S6"),
        ("EventIngestion/FabStorageRefusalIntegrationTests.cs", 5, "not yet migrated: S6"),
        ("EventIngestion/HeldEventTypePromotionIntegrationTests.cs", 1, "third-party: Keycloak admin"),
        ("EventIngestion/HeldEventTypePromotionIntegrationTests.cs", 2, "not yet migrated: S11"),
        ("EventIngestion/IdempotencyKeyReuseEventIngestionIntegrationTests.cs", 2, "not yet migrated: S6"),
        ("EventIngestion/IngestBackpressureIntegrationTests.cs", 2, "not yet migrated: S6"),
        ("EventIngestion/IngestThroughputMeasurementTests.cs", 2, "not yet migrated: S11"),
        ("EventIngestion/ListEventsFilteringTests.cs", 2, "not yet migrated: S6"),
        ("EventIngestion/ManualIngestFabScopingIntegrationTests.cs", 2, "not yet migrated: S6"),
        ("EventIngestion/ManualIngestRefusesRevokedWebhookCallerIntegrationTests.cs", 1, "not yet migrated: S6"),
        ("EventIngestion/MissingPayloadIsDeadLetteredIntegrationTests.cs", 3, "raw: spec 173"),
        ("EventIngestion/MissingPayloadIsRefusedIntegrationTests.cs", 3, "raw: spec 173"),
        ("EventIngestion/MqttResubscribeAfterBrokerOutageIntegrationTests.cs", 2, "not yet migrated: S11"),
        ("EventIngestion/OutageRecoveryIntegrationTests.cs", 2, "not yet migrated: S11"),
        ("EventIngestion/OutboxSharesTheWritesFateTests.cs", 4, "not yet migrated: S6"),
        ("EventIngestion/OutboxSurvivesAKillTests.cs", 1, "not yet migrated: S6"),
        ("EventIngestion/PoisonDeliveryEscapeIntegrationTests.cs", 2, "not yet migrated: S11"),
        ("EventIngestion/RestartLosesNothingIntegrationTests.cs", 2, "not yet migrated: S11"),
        ("EventIngestion/RevokedWebhookDeliveryIsLoggedIntegrationTests.cs", 3, "not yet migrated: S6"),
        ("EventIngestion/StrictSourceIngestIntegrationTests.cs", 2, "not yet migrated: S11"),
        ("EventIngestion/WebhookBearerValidationIntegrationTests.cs", 2, "not yet migrated: S6"),
        ("EventIngestion/WebhookIntegrationConcurrencyIntegrationTests.cs", 1, "not yet migrated: S6"),
        ("EventIngestion/WebhookRegistrationAuditIntegrationTests.cs", 6, "not yet migrated: S6"),
        ("EventIngestion/WebhookRegistryFabScopingIntegrationTests.cs", 5, "not yet migrated: S6"),
        ("EventIngestion/WebhookRevocationRefusesDeliveryIntegrationTests.cs", 2, "not yet migrated: S6"),
    ];
}
