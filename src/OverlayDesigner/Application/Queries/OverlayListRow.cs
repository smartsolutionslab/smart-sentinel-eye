using SmartSentinelEye.OverlayDesigner.Domain.Overlay;
using SmartSentinelEye.Shared.Kernel.Primitives;

namespace SmartSentinelEye.OverlayDesigner.Application.Queries;

/// <summary>What the chain listing reads from the store; <c>Elements</c> is empty where they were not read.</summary>
internal sealed record OverlayListRow(
    OverlayIdentifier Overlay,
    AggregateVersion Version,
    OverlayName Name,
    Creation Creation,
    IReadOnlyList<OverlayRevisionListRow> Revisions);

internal sealed record OverlayRevisionListRow(
    OverlayRevisionIdentifier Revision,
    OverlayRevisionNumber Number,
    OverlayRevisionState State,
    IReadOnlyList<OverlayElement> Elements,
    Creation Creation,
    PublishedAt? PublishedAt,
    ArchivedAt? ArchivedAt);
