using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.Architecture.Tests;

internal static class IntegrationRequestBodyScanner
{
    internal static IReadOnlyDictionary<string, int> Scan(IReadOnlyDictionary<string, string> sources)
    {
        Ensure.That(sources).IsNotNull();

        return new Dictionary<string, int>();
    }

    internal static IReadOnlyList<string> Compare(
        IReadOnlyDictionary<string, int> counts,
        IEnumerable<(string RelativePath, int Count, string Reason)> entries)
    {
        Ensure.That(counts).IsNotNull();
        Ensure.That(entries).IsNotNull();

        return [];
    }

    internal static IReadOnlyDictionary<string, string> ReadSources() => new Dictionary<string, string>();
}
