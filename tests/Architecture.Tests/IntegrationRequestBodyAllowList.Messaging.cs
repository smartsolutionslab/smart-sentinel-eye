namespace SmartSentinelEye.Architecture.Tests;

internal static class IntegrationRequestBodyAllowListMessaging
{
    internal static readonly (string RelativePath, int Count, string Reason)[] Entries =
    [
        ("Messaging/DeadLetterDepthReadinessTests.cs", 1, "non-request: a RabbitMQ management API publish body"),
    ];
}
