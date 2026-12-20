using System.IO;
using System.Text.Json;

namespace SmartSentinelEye.Integration.Tests.Builders.WireEquivalence;

[Trait("Category", "FixtureLogic")]
public sealed class WireFileTests
{
    [Fact]
    public void Every_wire_file_under_builders_names_its_endpoint()
    {
        var buildersDirectory = Path.Combine(RepositoryRoot(), "tests", "Integration.Tests", "Builders");

        var wireFiles = Directory.GetFiles(buildersDirectory, "*.wire.json", SearchOption.AllDirectories);

        wireFiles.ShouldNotBeEmpty();
        var offending = wireFiles.Where(file => !NamesItsEndpoint(file)).Select(file => Path.GetRelativePath(buildersDirectory, file)).Order().ToList();
        offending.ShouldBeEmpty($"wire files without a string 'method' and a '/'-prefixed 'path': {string.Join(", ", offending)}");
    }

    private static bool NamesItsEndpoint(string file)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(file));
        var root = document.RootElement;

        return root.ValueKind == JsonValueKind.Object
            && root.TryGetProperty("method", out var method)
            && method.ValueKind == JsonValueKind.String
            && !string.IsNullOrWhiteSpace(method.GetString())
            && root.TryGetProperty("path", out var path)
            && path.ValueKind == JsonValueKind.String
            && path.GetString()!.StartsWith('/');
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
            ?? throw new InvalidOperationException($"could not locate the repository root above {AppContext.BaseDirectory}");
    }
}
