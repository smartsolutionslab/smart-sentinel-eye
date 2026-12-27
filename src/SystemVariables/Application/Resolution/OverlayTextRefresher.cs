using SmartSentinelEye.Shared.Contracts;
using SmartSentinelEye.Shared.Contracts.SystemVariables;
using SmartSentinelEye.Shared.CQRS;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.SystemVariables.Application.Resolution;

/// <summary>Pushes one overlay's texts from the values stored now, for a change whose own push had no overlay to name.</summary>
public sealed class OverlayTextRefresher(
    IEventBus events,
    IReverseIndex reverseIndex,
    IOverlayTextVersions overlayTextVersions,
    IVariableSnapshotBuilder snapshots,
    IResolver resolver)
{
    public async Task RefreshAsync(Guid overlay, UnpushedChange change, CancellationToken cancellationToken)
    {
        Ensure.That(change).IsNotNull();

        var (fab, _, changedAt, changedBy) = change;

        var labelTexts = reverseIndex.LookupLabelTexts(overlay);
        if (labelTexts is null)
        {
            return;
        }

        // Before the values are read: the row it locks makes a concurrent change wait, so its newer text gets the higher version.
        var versions = await overlayTextVersions.AdvanceAsync([overlay], cancellationToken);

        var resolutions = await snapshots.BuildAsync([fab], string.Join(' ', labelTexts), cancellationToken);
        Dictionary<string, VariableSnapshotEntry> snapshot = new(StringComparer.Ordinal);
        foreach (var resolution in resolutions)
        {
            if (resolution is { Outcome: PlaceholderOutcome.Resolved, Entry: { } entry })
            {
                snapshot[resolution.Name] = entry;
            }
        }

        IReadOnlyList<ResolvedOverlayTextV3> texts =
            [.. ResolvedTextPairs.Build(labelTexts, resolver, snapshot)
                .Select(pair => new ResolvedOverlayTextV3(pair.Template, pair.Resolved))];

        // Without the ingest moment: the wait for the index is an outage, not a sample of the latency leg.
        EventMetadata metadata = new(Guid.CreateVersion7(), changedAt, fab.Value, changedBy.Value);
        await events.PublishAsync(
            new ResolvedOverlayTextChangedV3(overlay, texts, versions[overlay], metadata), cancellationToken);
    }
}
