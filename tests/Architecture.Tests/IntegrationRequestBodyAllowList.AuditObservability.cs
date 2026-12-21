namespace SmartSentinelEye.Architecture.Tests;

internal static class IntegrationRequestBodyAllowListAuditObservability
{
    internal static readonly (string RelativePath, int Count, string Reason)[] Entries =
    [
        ("AuditObservability/CrossFabReadGuardIntegrationTests.cs", 1, "not yet migrated: S10"),
        ("AuditObservability/IngestSpanMeasurement.cs", 2, "not yet migrated: S10"),
        ("AuditObservability/UnresolvedFabAuditRowIntegrationTests.cs", 1, "non-request: a stored audit row projected to json for the assertions"),
    ];
}
