namespace SmartSentinelEye.Architecture.Tests;

internal static class IntegrationRequestBodyAllowListStreamDistribution
{
    internal static readonly (string RelativePath, int Count, string Reason)[] Entries =
    [
        ("StreamDistribution/MediaMtxReconcilerIntegrationTests.cs", 1, "third-party: MediaMTX"),
        ("StreamDistribution/WhepAuthIntegrationTests.cs", 1, "raw: spec 208"),
    ];
}
