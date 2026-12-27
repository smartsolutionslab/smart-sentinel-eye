using SmartSentinelEye.OverlayDesigner.Domain.Overlay;
using SmartSentinelEye.Shared.Kernel.Primitives;

namespace SmartSentinelEye.OverlayDesigner.Application.Queries;

/// <summary>What the full list reads of one chain.</summary>
internal sealed record ListedOverlayRow(
    OverlayIdentifier Overlay,
    AggregateVersion Version,
    OverlayName Name,
    Creation Creation,
    IReadOnlyList<ListedRevisionRow> Revisions);

internal sealed record ListedRevisionRow(
    OverlayRevisionIdentifier Revision,
    OverlayRevisionNumber Number,
    OverlayRevisionState State,
    Creation Creation,
    PublishedAt? PublishedAt,
    ArchivedAt? ArchivedAt,
    IReadOnlyList<OverlayElement> Elements);
