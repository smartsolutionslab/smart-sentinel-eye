using System.Collections.Concurrent;
using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.SystemVariables.Application.Resolution;

namespace SmartSentinelEye.SystemVariables.Application.Tests.Fakes;

/// <summary>
/// In-memory <see cref="IReverseIndex"/> for handler tests. Same shape
/// as the real Infrastructure impl will use but kept here so tests
/// don't depend on the Infrastructure project. It ignores the publication
/// because the rule is tested against the shipped index.
/// </summary>
public sealed class InMemoryReverseIndex : IReverseIndex
{
    private readonly ConcurrentDictionary<string, HashSet<Guid>> byName = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<Guid, IReadOnlyList<string>> labelsByOverlay = new();

    public bool TryUpsertOverlayReferences(Guid overlayIdentifier, int? publication, IReadOnlyList<string> labelTexts)
    {
        Ensure.That(labelTexts).IsNotNull();
        // Drop the overlay's old entries, then re-insert from the new labels.
        RemoveOverlayInternal(overlayIdentifier);
        labelsByOverlay[overlayIdentifier] = labelTexts;
        foreach (var name in labelTexts.SelectMany(PlaceholderParser.ExtractNames).Distinct(StringComparer.Ordinal))
        {
            var set = byName.GetOrAdd(name, _ => []);
            lock (set)
            { set.Add(overlayIdentifier); }
        }

        return true;
    }

    public bool TryRemoveOverlay(Guid overlayIdentifier, int? publication)
    {
        RemoveOverlayInternal(overlayIdentifier);
        labelsByOverlay.TryRemove(overlayIdentifier, out _);
        return true;
    }

    public bool TrySeedOverlayReferences(
        Guid overlayIdentifier, IReadOnlyList<string> labelTexts, int? publication = null) => false;

    private void RemoveOverlayInternal(Guid overlayIdentifier)
    {
        foreach (var kv in byName)
        {
            lock (kv.Value)
            { kv.Value.Remove(overlayIdentifier); }
        }
    }

    public IReadOnlyCollection<Guid> LookupOverlays(string variableName)
    {
        if (!byName.TryGetValue(variableName, out var set))
        {
            return Array.Empty<Guid>();
        }

        lock (set)
        { return set.ToArray(); }
    }

    public IReadOnlyList<string>? LookupLabelTexts(Guid overlayIdentifier) =>
        labelsByOverlay.TryGetValue(overlayIdentifier, out var labels) ? labels : null;

    public IReadOnlyCollection<Guid> AllOverlays() => labelsByOverlay.Keys.ToArray();

    public void NoteChange(UnpushedChange change)
    {
    }

    public IReadOnlyCollection<UnpushedChange> CompleteSeed() => [];
}
