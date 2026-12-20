namespace SmartSentinelEye.Architecture.Tests;

internal static class IntegrationRequestBodyAllowListFixtures
{
    internal static readonly (string RelativePath, int Count, string Reason)[] Entries =
    [
        ("Fixtures/AspireFixture.Db.cs", 1, "third-party: MediaMTX"),
        ("Fixtures/LogTailDeliversIntegrationTests.cs", 3, "not yet migrated: S10"),
        ("Fixtures/OverlayRequests.cs", 2, "not yet migrated: S4"),
        ("Fixtures/OverlaySnapshotReadinessTests.cs", 3, "non-request: a fake handler's response content"),
        ("Fixtures/PlantFloor.cs", 2, "not yet migrated: S11"),
        ("Fixtures/RequestLog/RequestLogAsSentTests.cs", 2, "non-request: bodies sent to the request-log rig's fake host"),
        ("Fixtures/RequestLog/RequestLogRig.cs", 1, "non-request: the rig forwards caller-supplied JSON to its fake host"),
        ("Fixtures/RequestLog/RequestRecordingTests.cs", 1, "non-request: a body sent to the request-log rig's fake host"),
        ("Fixtures/VariableRequests.cs", 1, "not yet migrated: S8"),
    ];
}
