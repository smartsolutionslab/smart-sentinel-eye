namespace SmartSentinelEye.SystemVariables.Application.Resolution;

public static class PlaceholderResolutionSnapshot
{
    /// <summary>The resolved entries by name; every other outcome is absent, so its placeholder stays literal.</summary>
    public static IReadOnlyDictionary<string, VariableSnapshotEntry> ToSnapshot(this IReadOnlyList<PlaceholderResolution> resolutions)
    {
        Dictionary<string, VariableSnapshotEntry> snapshot = [with(StringComparer.Ordinal)];
        foreach (var resolution in resolutions)
        {
            if (resolution is { Outcome: PlaceholderOutcome.Resolved, Entry: { } entry })
            {
                snapshot[resolution.Name] = entry;
            }
        }

        return snapshot;
    }
}
