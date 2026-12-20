using System.IO;
using System.Text.Json;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.Integration.Tests.Builders.WireEquivalence;

internal static class WireRulesReader
{
    private const string AbsentEqualsNullKey = "absentEqualsNull";
    private const string VerbatimKey = "verbatim";

    private static readonly string[] EndpointKeys = ["method", "path"];

    private static readonly HashSet<string> KnownKeys = [AbsentEqualsNullKey, VerbatimKey, .. EndpointKeys];

    public static WireRules Read(string wireFileRelativePath)
    {
        Ensure.That(wireFileRelativePath).IsNotNull();

        var file = Path.Combine(RepositoryRoot(), "tests", "Integration.Tests", "Builders", wireFileRelativePath);
        if (!File.Exists(file))
        {
            throw new FileNotFoundException($"wire file not found: {file}", file);
        }

        using var document = JsonDocument.Parse(File.ReadAllText(file));
        var root = document.RootElement;

        var unknown = root.EnumerateObject().Select(property => property.Name).FirstOrDefault(name => !KnownKeys.Contains(name));
        if (unknown is not null)
        {
            throw new InvalidDataException($"unknown top-level key '{unknown}' in {file}");
        }

        foreach (var key in EndpointKeys)
        {
            if (root.TryGetProperty(key, out var value) && value.ValueKind != JsonValueKind.String)
            {
                throw new InvalidDataException($"'{key}' in {file} is not a string: {value}");
            }
        }

        return new(
            ReadPaths(root, AbsentEqualsNullKey, file),
            ReadPaths(root, VerbatimKey, file));
    }

    private static List<string> ReadPaths(JsonElement root, string propertyName, string file)
    {
        if (!root.TryGetProperty(propertyName, out var paths))
        {
            return [];
        }

        return [.. paths.EnumerateArray().Select(path => path.ValueKind == JsonValueKind.String
            ? path.GetString()!
            : throw new InvalidDataException($"'{propertyName}' in {file} holds a non-string entry: {path}"))];
    }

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
