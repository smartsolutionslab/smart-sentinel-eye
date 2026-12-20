namespace SmartSentinelEye.Architecture.Tests;

internal static class IntegrationRequestBodyAllowListIdentity
{
    internal static readonly (string RelativePath, int Count, string Reason)[] Entries =
    [
        ("Identity/AbsentDeviceIdentifierIsRefusedIntegrationTests.cs", 5, "raw: spec 264"),
        ("Identity/BruteForceLockoutIntegrationTests.cs", 2, "third-party: Keycloak admin"),
        ("Identity/CrossFabDisableIntegrationTests.cs", 2, "not yet migrated: S7"),
        ("Identity/CrossFabListIntegrationTests.cs", 3, "not yet migrated: S7"),
        ("Identity/CrossFabRegistrationConflictIntegrationTests.cs", 1, "not yet migrated: S7"),
        ("Identity/CrossFabWebhookRotationIntegrationTests.cs", 2, "not yet migrated: S7"),
        ("Identity/FabGroupClaimIntegrationTests.cs", 1, "not yet migrated: S7"),
        ("Identity/IdempotencyKeyReuseIdentityIntegrationTests.cs", 4, "not yet migrated: S7"),
        ("Identity/IdempotentRegistrationIntegrationTests.cs", 1, "not yet migrated: S7"),
        ("Identity/KioskInheritedPrivilegeIntegrationTests.cs", 1, "third-party: Keycloak admin"),
        ("Identity/LockoutSessionSurvivalIntegrationTests.cs", 4, "third-party: Keycloak admin"),
        ("Identity/LockoutThroughputMeasurementTests.cs", 2, "third-party: Keycloak admin"),
        ("Identity/MasterRealmBruteForceIntegrationTests.cs", 2, "third-party: Keycloak admin"),
        ("Identity/MigrationRunnerConfinementIntegrationTests.cs", 4, "third-party: Keycloak admin"),
        ("Identity/MqttAudienceIntegrationTests.cs", 2, "not yet migrated: S7"),
        ("Identity/MqttPublishScopeIntegrationTests.cs", 2, "not yet migrated: S7"),
        ("Identity/NFR002_MqttConnectAuthTests.cs", 1, "not yet migrated: S7"),
        ("Identity/OrphanedClientSweepIntegrationTests.cs", 3, "not yet migrated: S7"),
        ("Identity/PasswordPolicyEnforcementIntegrationTests.cs", 3, "third-party: Keycloak admin"),
        ("Identity/RealmProbe.cs", 3, "third-party: Keycloak admin"),
        ("Identity/RegisteredClientConcurrencyIntegrationTests.cs", 2, "not yet migrated: S7"),
        ("Identity/RevokedTokenRefusedIntegrationTests.cs", 2, "not yet migrated: S7"),
        ("Identity/RotateRevokeRaceIntegrationTests.cs", 3, "not yet migrated: S7"),
        ("Identity/RotateRevokedWebhookIntegrationIntegrationTests.cs", 2, "not yet migrated: S7"),
        ("Identity/RuntimeClientSubjectIntegrationTests.cs", 7, "not yet migrated: S7"),
        ("Identity/TokenAttributionIntegrationTests.cs", 2, "not yet migrated: S7"),
        ("Identity/TokenAudienceIntegrationTests.cs", 1, "not yet migrated: S7"),
        ("Identity/WebhookRevocationDisablesClientIntegrationTests.cs", 2, "not yet migrated: S7"),
        ("Identity/WebhookRotationReplaySupersededIntegrationTests.cs", 2, "not yet migrated: S7"),
    ];
}
