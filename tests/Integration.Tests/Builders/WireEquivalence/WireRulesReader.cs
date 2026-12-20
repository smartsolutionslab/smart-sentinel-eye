using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.Integration.Tests.Builders.WireEquivalence;

internal static class WireRulesReader
{
    public static WireRules Read(string wireFileRelativePath)
    {
        Ensure.That(wireFileRelativePath).IsNotNull();

        return WireRules.None;
    }
}
