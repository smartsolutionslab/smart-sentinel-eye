using System.IO;
using System.Text.Json;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.Integration.Tests.Builders.WireEquivalence;

internal static class WireRulesReader
{
    public static WireRules Read(string wireFileRelativePath)
    {
        Ensure.That(wireFileRelativePath).IsNotNull();

        var file = Path.Combine(RepositoryRoot(), "tests", "Integration.Tests", "Builders", wireFileRelativePath);
        if (!File.Exists(file))
        {
            return WireRules.None;
        }

        using var document = JsonDocument.Parse(File.ReadAllText(file));

        return new(
            ReadPaths(document.RootElement, "absentEqualsNull"),
            ReadPaths(document.RootElement, "verbatim"));
    }

    private static List<string> ReadPaths(JsonElement root, string propertyName) =>
        root.TryGetProperty(propertyName, out var paths)
            ? [.. paths.EnumerateArray().Select(path => path.GetString()!)]
            : [];

    private static string RepositoryRoot()
    {
        DirectoryInfo? candidate = new(AppContext.BaseDirectory);
        while (candidate is not null
            && !File.Exists(Path.Combine(candidate.FullName, "SmartSentinelEye.slnx")))
        {
            candidate = candidate.Parent;
        }

        return candidate?.FullName
            ?? throw new InvalidOperationException(
                $"could not locate the repository root above {AppContext.BaseDirectory}");
    }
}
