using System.Text.Json;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.Integration.Tests.Builders.WireEquivalence;

internal static class WirePin
{
    public static void AssertEquivalent(object rowA, object rowB, WireRules rules)
    {
        Ensure.That(rowA).IsNotNull();
        Ensure.That(rowB).IsNotNull();
        Ensure.That(rules).IsNotNull();

        var expected = JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web);
        var actual = JsonSerializer.Serialize(rowB, JsonSerializerOptions.Web);

        CanonicalJson.AreEquivalent(expected, actual, rules).ShouldBeTrue($"{expected} != {actual}");
    }
}
