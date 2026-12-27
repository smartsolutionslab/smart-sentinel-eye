using SmartSentinelEye.LayoutComposition.Domain.Layout;
using SmartSentinelEye.Shared.Kernel.Primitives;

namespace SmartSentinelEye.LayoutComposition.Application.Queries;

/// <summary>What the chain listing reads from the store; <c>Tiles</c> is empty where they were not read.</summary>
internal sealed record LayoutListRow(
    LayoutIdentifier Layout,
    AggregateVersion Version,
    FabIdentifier Fab,
    LayoutName Name,
    Creation Creation,
    IReadOnlyList<LayoutRevisionListRow> Revisions);

internal sealed record LayoutRevisionListRow(
    LayoutRevisionIdentifier Revision,
    LayoutRevisionNumber Number,
    LayoutRevisionState State,
    GridDimensions Grid,
    IReadOnlyList<Tile> Tiles,
    Creation Creation,
    PublishedAt? PublishedAt,
    ArchivedAt? ArchivedAt);
