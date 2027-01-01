using Microsoft.Extensions.Logging;
using SmartSentinelEye.Shared.Contracts;
using SmartSentinelEye.Shared.Contracts.SystemVariables;
using SmartSentinelEye.Shared.CQRS;
using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.SystemVariables.Application.Resolution;
using SmartSentinelEye.SystemVariables.Domain.Variable;
using SmartSentinelEye.SystemVariables.Domain.Variable.Events;

namespace SmartSentinelEye.SystemVariables.Application.EventHandlers;

/// <summary>
/// Reacts to a variable-value change: publishes the V1 integration
/// event (Wolverine outbox), then for every overlay referencing the
/// variable, resolves every label's text using one shared variable
/// snapshot (spec 150, #2345 — a revision carries a set, not a scalar)
/// and publishes a single <see cref="ResolvedOverlayTextChangedV3"/>
/// per overlay carrying every resolved text under one version bump.
/// LayoutComposition subscribes to that and pushes the SignalR frame on
/// the hub it owns — the resolution stays here, the broadcast stays
/// with the hub (no cross-context dependency).
/// </summary>
public sealed class VariableValueChangedDomainEventHandler(
    IEventBus events,
    IReverseIndex reverseIndex,
    IOverlayTextVersions overlayTextVersions,
    IVariableRepository variables,
    IResolver resolver,
    ILogger<VariableValueChangedDomainEventHandler> logger)
    : IDomainEventHandler<VariableValueChangedDomainEvent>
{
    public async Task Handle(VariableValueChangedDomainEvent domainEvent, CancellationToken cancellationToken)
    {
        Ensure.That(domainEvent).IsNotNull();

        var (_, fab, name, _, value, changedAt, changedBy, booleanLabels, rootIngestedAt) = domainEvent;

        var valueChangedMetadata = new EventMetadata(Guid.CreateVersion7(), changedAt, fab.Value, changedBy.Value);
        await events.PublishAsync(ToValueChangedV1(domainEvent, valueChangedMetadata), cancellationToken);

        // The near end of the `event → overlay state` leg, handed on rather than
        // re-stamped. LayoutComposition closes the leg when it pushes the frame
        // and cannot otherwise know when the journey began (ADR-0102, #2173).
        var accepted = rootIngestedAt.Match<DateTimeOffset?>(moment => moment, () => null);

        // Before the look-up: once the note is refused, the index is complete.
        reverseIndex.NoteChange(new UnpushedChange(fab, name, changedAt, changedBy));
        var affectedOverlays = reverseIndex.LookupOverlays(name.Value);
        if (affectedOverlays.Count == 0)
        {
            logger.NoOverlaysReferenceVariable(name);
            return;
        }

        // Issue #2426, plan.md §2 -- one round trip for the whole fan-out,
        // not one advance per overlay: the added cost on the
        // `event → overlay state` leg must stay constant in fan-out width.
        var versionsByOverlay =
            await overlayTextVersions.AdvanceAsync(affectedOverlays, cancellationToken);

        FanOutSnapshots snapshots = new(variables, fab, name, FanOutSnapshots.EntryOf(value, booleanLabels));
        var pushed = 0;

        foreach (var overlayId in affectedOverlays)
        {
            var labelTexts = reverseIndex.LookupLabelTexts(overlayId);
            if (labelTexts is null)
            {
                continue;
            }

            // One snapshot over the union of every label's placeholders, not
            // one per label (spec 150 plan.md "SystemVariables") — the added
            // cost on the `event → overlay state` leg must stay constant in
            // label-set width, the same constraint #2426 already applies to
            // the version advance above.
            var snapshot = await snapshots.ForLabelsAsync(labelTexts, cancellationToken);

            var texts = ResolvedTextPairs.BuildContract(labelTexts, resolver, snapshot);
            var metadata = new EventMetadata(Guid.CreateVersion7(), changedAt, fab.Value, changedBy.Value, accepted);

            ResolvedOverlayTextChangedV3 @event = new(Overlay: overlayId, Texts: texts, Version: versionsByOverlay[overlayId], Metadata: metadata);
            await events.PublishAsync(@event, cancellationToken);
            pushed++;
        }

        logger.PushedResolvedTextAfterChange(pushed, name);
    }

    private static SystemVariableValueChangedV1 ToValueChangedV1(
        VariableValueChangedDomainEvent changed,
        EventMetadata metadata)
    {
        return new SystemVariableValueChangedV1(
            Variable: changed.Variable.Value,
            Name: changed.Name.Value,
            Type: changed.Type.Value,
            Value: changed.Value.ToWireString(),
            ChangedAt: changed.ChangedAt,
            ChangedBy: changed.ChangedBy.Value,
            Metadata: metadata);
    }
}
