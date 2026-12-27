using System.Collections.Concurrent;
using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.SystemVariables.Application.Resolution;
using SmartSentinelEye.SystemVariables.Domain.Variable;

namespace SmartSentinelEye.SystemVariables.Infrastructure.Resolution;

/// <summary>
/// Singleton in-memory implementation of <see cref="IReverseIndex"/>
/// (spec 005 plan.md). Backed by a <see cref="ConcurrentDictionary{TKey,TValue}"/>
/// per axis; concurrent reads + writes are safe.
///
/// <para>
/// Rebuilt on cold start by <c>ReverseIndexSeederHostedService</c>
/// which calls overlay-designer's HTTP API. Held in memory only —
/// SystemVariables.Domain remains the authoritative store for
/// variables and OverlayDesigner.Domain remains authoritative for
/// overlay labels.
/// </para>
/// </summary>
public sealed class InMemoryReverseIndex : IReverseIndex
{
    private readonly ConcurrentDictionary<string, HashSet<Guid>> byName = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<Guid, IReadOnlyList<string>> labelsByOverlay = new();

    // What events have done to an overlay since the process started. The seed's listing
    // yields to a publish, and to an archive of the revision it lists: absence from
    // labelsByOverlay cannot tell "archived" from "never seen". Never cleared; bounded by
    // the revisions published and archived. The gate makes "checked, then written" atomic
    // against the event writes.
    private readonly HashSet<Guid> publishedByEvent = [];
    private readonly Dictionary<Guid, HashSet<int>> revisionsArchivedByEvent = [];
    private readonly Dictionary<(FabIdentifier Fab, VariableName Variable), UnpushedChange> unpushed = [];
    private bool seedCompleted;
    private readonly Lock gate = new();

    // An archive naming a revision other than the recorded one is ignored: a superseded
    // revision's archive can overtake its successor's publish, which travels on a
    // separate queue (ADR-0088). An entry seeded without a revision has none. Read and
    // written only under gate, so check-then-remove stays atomic.
    private readonly ConcurrentDictionary<Guid, int> publishedRevisionByOverlay = new();

    public void UpsertOverlayReferences(Guid overlayIdentifier, int revisionNumber, IReadOnlyList<string> labelTexts)
    {
        Ensure.That(labelTexts).IsNotNull();
        lock (gate)
        {
            publishedByEvent.Add(overlayIdentifier);
            Write(overlayIdentifier, labelTexts);
            publishedRevisionByOverlay[overlayIdentifier] = revisionNumber;
        }
    }

    public bool TryRemoveOverlay(Guid overlayIdentifier, int revisionNumber)
    {
        lock (gate)
        {
            if (publishedRevisionByOverlay.TryGetValue(overlayIdentifier, out var held) && held != revisionNumber)
            {
                return false;
            }

            NoteArchived(overlayIdentifier, revisionNumber);
            RemoveOverlayInternal(overlayIdentifier);
            labelsByOverlay.TryRemove(overlayIdentifier, out _);
            publishedRevisionByOverlay.TryRemove(overlayIdentifier, out _);
            return true;
        }
    }

    public bool TrySeedOverlayReferences(
        Guid overlayIdentifier, IReadOnlyList<string> labelTexts, int? revisionNumber = null)
    {
        Ensure.That(labelTexts).IsNotNull();
        lock (gate)
        {
            if (publishedByEvent.Contains(overlayIdentifier) || WasArchived(overlayIdentifier, revisionNumber))
            {
                return false;
            }

            Write(overlayIdentifier, labelTexts);
            if (revisionNumber is { } listed)
            {
                publishedRevisionByOverlay[overlayIdentifier] = listed;
            }

            return true;
        }
    }

    private void NoteArchived(Guid overlayIdentifier, int revisionNumber)
    {
        if (!revisionsArchivedByEvent.TryGetValue(overlayIdentifier, out var archived))
        {
            archived = [];
            revisionsArchivedByEvent[overlayIdentifier] = archived;
        }

        archived.Add(revisionNumber);
    }

    // A listing that names no revision cannot be told apart from the archived one, so it yields.
    private bool WasArchived(Guid overlayIdentifier, int? revisionNumber) =>
        revisionsArchivedByEvent.TryGetValue(overlayIdentifier, out var archived)
        && (revisionNumber is not { } listed || archived.Contains(listed));

    private void Write(Guid overlayIdentifier, IReadOnlyList<string> labelTexts)
    {
        RemoveOverlayInternal(overlayIdentifier);
        labelsByOverlay[overlayIdentifier] = labelTexts;
        foreach (var name in labelTexts.SelectMany(PlaceholderParser.ExtractNames).Distinct(StringComparer.Ordinal))
        {
            var set = byName.GetOrAdd(name, _ => []);
            lock (set)
            { set.Add(overlayIdentifier); }
        }
    }
    private void RemoveOverlayInternal(Guid overlayIdentifier)
    {
        // S3267 prefers `Select(kv => kv.Value)` but the per-value
        // lock makes that impossible — we need each HashSet pinned
        // before mutating it.
#pragma warning disable S3267
        foreach (var kv in byName)
        {
            lock (kv.Value)
            { kv.Value.Remove(overlayIdentifier); }
        }
#pragma warning restore S3267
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
        Ensure.That(change).IsNotNull();
        lock (gate)
        {
            if (!seedCompleted)
            {
                unpushed[(change.Fab, change.Variable)] = change;
            }
        }
    }

    public IReadOnlyCollection<UnpushedChange> CompleteSeed()
    {
        lock (gate)
        {
            seedCompleted = true;
            UnpushedChange[] noted = [.. unpushed.Values];
            unpushed.Clear();
            return noted;
        }
    }
}
