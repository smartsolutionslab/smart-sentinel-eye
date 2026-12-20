using System.Text.RegularExpressions;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.Architecture.Tests;

internal static class IntegrationRequestBodyScanner
{
    private static readonly string[] SkippedFolders = ["Builders", "bin", "obj"];

    // Comments first, so a quote inside one never opens a string; raw and verbatim before the plain form.
    private static readonly Regex CommentOrLiteral = new(
        @"(?<comment>//[^\n]*|/\*[\s\S]*?\*/)"
        + @"|(?<literal>\$*(?<quotes>""{3,})[\s\S]*?\k<quotes>"
        + @"|\$?@\$?""(?:[^""]|"""")*"""
        + @"|\$?""(?:[^""\\\r\n]|\\.)*"""
        + @"|'(?:[^'\\\r\n]|\\.)')",
        RegexOptions.Compiled,
        TimeSpan.FromSeconds(5));

    private static readonly Regex AnonymousObject = new(
        @"\bnew\s*\{",
        RegexOptions.Compiled,
        TimeSpan.FromSeconds(5));

    private static readonly Regex JsonStringContent = new(
        @"\bnew\s+StringContent\s*\([^;]*?""application/json""",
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

        var recorded = entries.ToDictionary(entry => entry.RelativePath, entry => entry.Count);
        List<string> failures = [];

        failures.AddRange(recorded.Keys
            .Where(path => !counts.ContainsKey(path))
            .Select(path => $"{path}: an entry for a file that does not exist"));

        foreach (var (path, count) in counts)
        {
            if (recorded.TryGetValue(path, out var expected))
            {
                if (count != expected)
                {
                    failures.Add($"{path}: counts {count} request bodies, its entry records {expected}");
                }
            }
            else if (count > 0)
            {
                failures.Add($"{path}: a count but no entry ({count} request bodies)");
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
        var withoutComments = CommentOrLiteral.Replace(source, match => match.Groups["comment"].Success ? " " : match.Value);
        var withoutLiterals = CommentOrLiteral.Replace(source, match => match.Groups["comment"].Success ? " " : "\"\"");

        return AnonymousObject.Count(withoutLiterals) + JsonStringContent.Count(withoutComments);
    }
}
