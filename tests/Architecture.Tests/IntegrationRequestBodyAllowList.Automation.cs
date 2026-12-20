namespace SmartSentinelEye.Architecture.Tests;

internal static class IntegrationRequestBodyAllowListAutomation
{
    internal static readonly (string RelativePath, int Count, string Reason)[] Entries =
    [
        ("Automation/AcceptToDecideLatencyTests.cs", 2, "not yet migrated: S9"),
        ("Automation/CrossFabEvaluationIntegrationTests.cs", 3, "not yet migrated: S9"),
        ("Automation/EventReachesItsEffectsTests.cs", 3, "not yet migrated: S9"),
        ("Automation/FirstEventSplitTests.cs", 2, "not yet migrated: S9"),
        ("Automation/FirstEventSplitTests.cs", 2, "not yet migrated: S11"),
        ("Automation/FirstPublishPerTypeTests.cs", 3, "not yet migrated: S9"),
        ("Automation/RuleFabResolutionIntegrationTests.cs", 1, "not yet migrated: S9"),
        ("Automation/RuleLifecycleIntegrationTests.cs", 1, "not yet migrated: S9"),
        ("Automation/RuleReadIntegrationTests.cs", 2, "not yet migrated: S9"),
        ("Automation/RuleSwitchesAWallIntegrationTests.cs", 21, "not yet migrated: S9"),
    ];
}
