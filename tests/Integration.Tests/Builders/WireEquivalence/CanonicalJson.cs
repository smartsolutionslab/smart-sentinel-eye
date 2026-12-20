using System.Text.Json;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.Integration.Tests.Builders.WireEquivalence;

internal static class CanonicalJson
{
    public static bool AreEquivalent(string expected, string actual, WireRules rules)
    {
        Ensure.That(expected).IsNotNull();
        Ensure.That(actual).IsNotNull();
        Ensure.That(rules).IsNotNull();

        using var expectedDocument = JsonDocument.Parse(expected);
        using var actualDocument = JsonDocument.Parse(actual);

        return AreEqual(expectedDocument.RootElement, actualDocument.RootElement, string.Empty, rules);
    }

    private static bool AreEqual(JsonElement expected, JsonElement actual, string path, WireRules rules)
    {
        if (rules.Verbatim.Contains(path))
        {
            return expected.GetRawText() == actual.GetRawText();
        }

        if (expected.ValueKind != actual.ValueKind)
        {
            return false;
        }

        return expected.ValueKind switch
        {
            JsonValueKind.Object => AreObjectsEqual(expected, actual, path, rules),
            JsonValueKind.Array => AreArraysEqual(expected, actual, path, rules),
            JsonValueKind.String => expected.GetString() == actual.GetString(),
            JsonValueKind.Number => expected.GetRawText() == actual.GetRawText(),
            _ => true,
        };
    }

    private static bool AreArraysEqual(JsonElement expected, JsonElement actual, string path, WireRules rules)
    {
        var expectedItems = expected.EnumerateArray().ToList();
        var actualItems = actual.EnumerateArray().ToList();

        return expectedItems.Count == actualItems.Count
            && expectedItems
                .Zip(actualItems)
                .All(pair => AreEqual(pair.First, pair.Second, $"{path}[]", rules));
    }

    private static bool AreObjectsEqual(JsonElement expected, JsonElement actual, string path, WireRules rules)
    {
        var expectedMembers = expected.EnumerateObject().ToDictionary(member => member.Name, member => member.Value);
        var actualMembers = actual.EnumerateObject().ToDictionary(member => member.Name, member => member.Value);

        return expectedMembers.Keys
            .Union(actualMembers.Keys)
            .All(name => IsMemberEqual(name, expectedMembers, actualMembers, path, rules));
    }

    private static bool IsMemberEqual(
        string name,
        Dictionary<string, JsonElement> expected,
        Dictionary<string, JsonElement> actual,
        string path,
        WireRules rules)
    {
        var memberPath = path.Length == 0 ? name : $"{path}.{name}";
        var hasExpected = expected.TryGetValue(name, out var expectedValue);
        var hasActual = actual.TryGetValue(name, out var actualValue);

        if (hasExpected && hasActual)
        {
            return AreEqual(expectedValue, actualValue, memberPath, rules);
        }

        var present = hasExpected ? expectedValue : actualValue;

        return rules.AbsentEqualsNull.Contains(memberPath) && present.ValueKind == JsonValueKind.Null;
    }
}
