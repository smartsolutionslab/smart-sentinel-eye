namespace SmartSentinelEye.Architecture.Tests;

internal static class IntegrationRequestBodyAllowListIdentity
{
    internal static readonly (string RelativePath, int Count, string Reason)[] Entries =
    [
        ("Identity/AbsentDeviceIdentifierIsRefusedIntegrationTests.cs", 5, "raw: spec 264"),
        ("Identity/BruteForceLockoutIntegrationTests.cs", 2, "third-party: Keycloak admin"),
        ("Identity/KioskInheritedPrivilegeIntegrationTests.cs", 1, "third-party: Keycloak admin"),
        ("Identity/LockoutSessionSurvivalIntegrationTests.cs", 4, "third-party: Keycloak admin"),
        ("Identity/LockoutThroughputMeasurementTests.cs", 2, "third-party: Keycloak admin"),
        ("Identity/MasterRealmBruteForceIntegrationTests.cs", 2, "third-party: Keycloak admin"),
        ("Identity/LateWebhookRevocationIntegrationTests.cs", 1, "third-party: RabbitMQ management"),
        ("Identity/MigrationRunnerConfinementIntegrationTests.cs", 4, "third-party: Keycloak admin"),
        ("Identity/MqttAudienceIntegrationTests.cs", 1, "third-party: Keycloak admin"),
        ("Identity/MqttPublishScopeIntegrationTests.cs", 1, "third-party: Keycloak admin"),
        ("Identity/PasswordPolicyEnforcementIntegrationTests.cs", 3, "third-party: Keycloak admin"),
        ("Identity/RealmProbe.cs", 3, "third-party: Keycloak admin"),
        ("Identity/RenewalRefusalWordingIntegrationTests.cs", 4, "third-party: Keycloak admin"),
    ];
}
