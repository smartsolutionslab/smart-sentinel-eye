using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.Integration.Tests.Builders.WireEquivalence;

internal static class CanonicalJson
{
    public static bool AreEquivalent(string expected, string actual, WireRules rules)
    {
        Ensure.That(expected).IsNotNull();
        Ensure.That(actual).IsNotNull();
        Ensure.That(rules).IsNotNull();

        return string.Equals(expected, actual, StringComparison.Ordinal);
    }
}
