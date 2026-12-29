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

    // Publishes and archives travel on separate queues (ADR-0088), so an event can arrive
    // after a later one. The chain numbers its publications and never repeats a number, so
    // the highest seen decides. Never cleared; bounded by the overlays seen. The gate makes
    // "checked, then written" atomic.
    private readonly Dictionary<Guid, PublicationsSeen> publicationsSeen = [];
    private readonly Dictionary<(FabIdentifier Fab, VariableName Variable), UnpushedChange> unpushed = [];
    private bool seedCompleted;
    private readonly Lock gate = new();

    public bool TryUpsertOverlayReferences(Guid overlayIdentifier, int? publication, IReadOnlyList<string> labelTexts)
    {
        Ensure.That(labelTexts).IsNotNull();
        lock (gate)
        {
            var seen = publicationsSeen.GetValueOrDefault(overlayIdentifier);
            var published = publication ?? Unnumbered;
            if (seen.IsPast(published))
            {
                return false;
            }

            Write(overlayIdentifier, labelTexts);
            publicationsSeen[overlayIdentifier] = seen with { Held = published };
            return true;
        }
    }

    public bool TryRemoveOverlay(Guid overlayIdentifier, int? publication)
    {
        lock (gate)
        {
            var seen = publicationsSeen.GetValueOrDefault(overlayIdentifier);
            var ended = publication ?? Unnumbered;
            if (seen.Held > ended)
            {
                return false;
            }

            RemoveOverlayInternal(overlayIdentifier, except: []);
            labelsByOverlay.TryRemove(overlayIdentifier, out _);
            publicationsSeen[overlayIdentifier] = new(Held: Unnumbered, EndedUpTo: Math.Max(seen.EndedUpTo, ended));
            return true;
        }
    }

    public bool TrySeedOverlayReferences(
        Guid overlayIdentifier, IReadOnlyList<string> labelTexts, int? publication = null)
    {
        lock (gate)
        {
            // A listing that names no publication cannot be ordered against the events, so it yields to them.
            return (publication is not null || !publicationsSeen.ContainsKey(overlayIdentifier))
                && TryUpsertOverlayReferences(overlayIdentifier, publication, labelTexts);
        }
    }

    // Stands for a message sent before publications were numbered: older than every number.
    private const int Unnumbered = 0;

    private readonly record struct PublicationsSeen(int Held, int EndedUpTo)
    {
        public bool IsPast(int publication) =>
            publication < Held || (EndedUpTo != Unnumbered && publication <= EndedUpTo);
    }

    private void Write(Guid overlayIdentifier, IReadOnlyList<string> labelTexts)
    {
        labelsByOverlay[overlayIdentifier] = labelTexts;
        var names = labelTexts.SelectMany(PlaceholderParser.ExtractNames).ToHashSet(StringComparer.Ordinal);
        foreach (var name in names)
        {
            var set = byName.GetOrAdd(name, _ => []);
            lock (set)
            { set.Add(overlayIdentifier); }
        }

        // Only names it no longer uses: lookups do not take the gate and would miss it in between.
        RemoveOverlayInternal(overlayIdentifier, except: names);
    }

    private void RemoveOverlayInternal(Guid overlayIdentifier, HashSet<string> except)
    {
        // S3267 prefers `Select(kv => kv.Value)` but the per-value
        // lock makes that impossible — we need each HashSet pinned
        // before mutating it.
#pragma warning disable S3267
        foreach (var kv in byName)
        {
            if (except.Contains(kv.Key))
            {
                continue;
            }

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
