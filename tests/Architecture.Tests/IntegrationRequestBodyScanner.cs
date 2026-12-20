using System.Text.RegularExpressions;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.Architecture.Tests;

internal static class IntegrationRequestBodyScanner
{
    private static readonly string[] SkippedFolders = ["Builders", "bin", "obj"];

    private static readonly Regex AnonymousObject = new(
        @"\bnew\s*\{",
        RegexOptions.Compiled,
        TimeSpan.FromSeconds(5));

    // A target-typed new( counts only where the declared or returned type is StringContent.
    private static readonly Regex JsonStringContent = new(
        @"(?:\bnew\s+StringContent\s*\(|\bStringContent\b[^;{}]*?=>?\s*new\s*\()"
        + @"[^;]*?(?:""application/json""|MediaTypeNames\.Application\.Json)",
        RegexOptions.Compiled,
        TimeSpan.FromSeconds(5));

    private static readonly Regex ClosedVocabulary = new(
        @"^(?:raw: spec \d+|third-party: (?:Keycloak admin|MediaMTX|RabbitMQ management)|non-request: \S.*|not yet migrated: S\d+)$",
        RegexOptions.Compiled,
        TimeSpan.FromSeconds(5));

    internal static IReadOnlyDictionary<string, int> Scan(IReadOnlyDictionary<string, string> sources)
    {
        Ensure.That(sources).IsNotNull();

        return sources.ToDictionary(source => source.Key, source => CountBodies(source.Value));
    }

    internal static IReadOnlyList<string> Compare(
        IReadOnlyDictionary<string, int> counts,
        IEnumerable<(string RelativePath, int Count, string Reason)> entries)
    {
        Ensure.That(counts).IsNotNull();
        Ensure.That(entries).IsNotNull();

        var entryList = entries.ToList();
        var recorded = entryList
            .GroupBy(entry => entry.RelativePath)
            .ToDictionary(group => group.Key, group => group.Sum(entry => entry.Count));
        List<string> failures = [];

        failures.AddRange(entryList
            .Where(entry => !ClosedVocabulary.IsMatch(entry.Reason))
            .Select(entry => $"{entry.RelativePath}: the reason \"{entry.Reason}\" is outside the closed vocabulary"));
        failures.AddRange(recorded.Keys
            .Where(path => !counts.ContainsKey(path))
            .Select(path => $"{path}: an entry for a file that does not exist"));

        foreach (var (path, count) in counts)
        {
            recorded.TryGetValue(path, out var expected);

            if (count < expected)
            {
                failures.Add($"{path}: counts {count} request bodies, its entries record {expected}; lower the entry to {count}");
            }
            else if (count > expected)
            {
                failures.Add($"{path}: counts {count} request bodies, its entries record {expected}; build it with a builder");
            }
        }

        return failures;
    }

    internal static IReadOnlyDictionary<string, string> ReadSources()
    {
        var integrationTests = new DirectoryInfo(Path.Combine(RepositorySource.Root().FullName, "tests", "Integration.Tests"));

        return integrationTests
            .EnumerateFiles("*.cs", SearchOption.AllDirectories)
            .Select(file => (Path: RepositorySource.RelativePath(integrationTests, file.FullName), file.FullName))
            .Where(file => !file.Path.Split('/')[..^1].Intersect(SkippedFolders).Any())
            .ToDictionary(file => file.Path, file => File.ReadAllText(file.FullName));
    }

    private static int CountBodies(string source)
    {
        var masked = IntegrationRequestBodyMasker.Mask(source);

        return AnonymousObject.Count(masked) + JsonStringContent.Count(masked);
    }
}
