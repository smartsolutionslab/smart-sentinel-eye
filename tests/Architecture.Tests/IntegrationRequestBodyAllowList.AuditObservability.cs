namespace SmartSentinelEye.Architecture.Tests;

internal static class IntegrationRequestBodyAllowListAuditObservability
{
    internal static readonly (string RelativePath, int Count, string Reason)[] Entries =
    [
        ("AuditObservability/UnresolvedFabAuditRowIntegrationTests.cs", 1, "non-request: a stored audit row projected to json for the assertions"),
    ];
}
