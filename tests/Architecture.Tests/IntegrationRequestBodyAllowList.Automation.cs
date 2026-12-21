namespace SmartSentinelEye.Architecture.Tests;

internal static class IntegrationRequestBodyAllowListAutomation
{
    internal static readonly (string RelativePath, int Count, string Reason)[] Entries =
    [
        ("Automation/FirstEventSplitTests.cs", 2, "not yet migrated: S11"),
        ("Automation/FirstPublishPerTypeTests.cs", 2, "not yet migrated: S9"),
    ];
}
