namespace SmartSentinelEye.Architecture.Tests;

internal static class IntegrationRequestBodyAllowListMessaging
{
    internal static readonly (string RelativePath, int Count, string Reason)[] Entries =
    [
        ("Messaging/DeadLetterAgeOutPolicyTests.cs", 1, "third-party: RabbitMQ management"),
        ("Messaging/DeadLetterDepthReadinessTests.cs", 1, "third-party: RabbitMQ management"),
        ("Messaging/DeadLetterQueueProbe.cs", 1, "third-party: RabbitMQ management"),
        ("Messaging/RuleEventRedeliveryProbe.cs", 1, "third-party: RabbitMQ management"),
    ];
}
