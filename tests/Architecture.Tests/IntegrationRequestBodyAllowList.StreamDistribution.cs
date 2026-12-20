namespace SmartSentinelEye.Architecture.Tests;

internal static class IntegrationRequestBodyAllowListStreamDistribution
{
    internal static readonly (string RelativePath, int Count, string Reason)[] Entries =
    [
        ("StreamDistribution/ListStreamsByCamerasIntegrationTests.cs", 1, "not yet migrated: S5"),
        ("StreamDistribution/ListStreamsIntegrationTests.cs", 1, "not yet migrated: S5"),
        ("StreamDistribution/MediaMtxReconcilerIntegrationTests.cs", 1, "third-party: MediaMTX"),
        ("StreamDistribution/ProvisionStreamIntegrationTests.cs", 2, "not yet migrated: S5"),
        ("StreamDistribution/ProvisionedStreamSurvivesGatewayOutageTests.cs", 1, "not yet migrated: S5"),
        ("StreamDistribution/RepointStreamIntegrationTests.cs", 3, "not yet migrated: S5"),
        ("StreamDistribution/RetireStreamIntegrationTests.cs", 1, "not yet migrated: S5"),
        ("StreamDistribution/RtspTestSourceHealthTests.cs", 1, "not yet migrated: S5"),
        ("StreamDistribution/SfuIngestMetricsTests.cs", 1, "not yet migrated: S5"),
        ("StreamDistribution/StreamFabDerivationIntegrationTests.cs", 1, "not yet migrated: S5"),
        ("StreamDistribution/StreamFabScopingIntegrationTests.cs", 1, "not yet migrated: S5"),
        ("StreamDistribution/StreamHealthTransitionTests.cs", 1, "not yet migrated: S5"),
        ("StreamDistribution/WhepAuthIntegrationTests.cs", 12, "not yet migrated: S5"),
        ("StreamDistribution/WhepAuthorizeRateLimitTests.cs", 3, "not yet migrated: S5"),
        ("StreamDistribution/WhepHandshakeLatencyTests.cs", 2, "not yet migrated: S5"),
    ];
}
