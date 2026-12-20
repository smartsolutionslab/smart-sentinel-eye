namespace SmartSentinelEye.Architecture.Tests;

internal static class IntegrationRequestBodyAllowListApiGateway
{
    internal static readonly (string RelativePath, int Count, string Reason)[] Entries =
    [
        ("ApiGateway/GatewayRoutingIntegrationTests.cs", 1, "not yet migrated: S5"),
        ("ApiGateway/StubDestination.cs", 1, "non-request: the stub destination's echoed response"),
    ];
}
