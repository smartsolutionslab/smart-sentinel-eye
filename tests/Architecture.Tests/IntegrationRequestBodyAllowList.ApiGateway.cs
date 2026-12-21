namespace SmartSentinelEye.Architecture.Tests;

internal static class IntegrationRequestBodyAllowListApiGateway
{
    internal static readonly (string RelativePath, int Count, string Reason)[] Entries =
    [
        ("ApiGateway/StubDestination.cs", 1, "non-request: the stub destination's echoed response"),
    ];
}
