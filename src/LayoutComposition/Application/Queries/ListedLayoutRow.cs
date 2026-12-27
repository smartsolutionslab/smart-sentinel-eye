using SmartSentinelEye.LayoutComposition.Domain.Layout;
using SmartSentinelEye.Shared.Kernel.Primitives;

namespace SmartSentinelEye.LayoutComposition.Application.Queries;

/// <summary>What the full list reads of one chain.</summary>
internal sealed record ListedLayoutRow(
    LayoutIdentifier Layout,
    AggregateVersion Version,
    FabIdentifier Fab,
    LayoutName Name,
    Creation Creation,
    IReadOnlyList<ListedRevisionRow> Revisions);

internal sealed record ListedRevisionRow(
    LayoutRevisionIdentifier Revision,
    LayoutRevisionNumber Number,
    LayoutRevisionState State,
    GridDimensions Grid,
    Creation Creation,
    PublishedAt? PublishedAt,
    ArchivedAt? ArchivedAt,
    IReadOnlyList<Tile> Tiles);
