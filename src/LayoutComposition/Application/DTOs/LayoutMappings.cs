using SmartSentinelEye.LayoutComposition.Application.Queries;
using SmartSentinelEye.LayoutComposition.Domain.Layout;

namespace SmartSentinelEye.LayoutComposition.Application.DTOs;

internal static class LayoutMappings
{
    public static LayoutDto ToLayoutDto(this Layout layout) =>
        new(
            LayoutIdentifier: layout.Id.Value,
            Version: layout.Version,
            Fab: layout.Fab.Value,
            Name: layout.Name.Value,
            CreatedAt: layout.Creation.At,
            CreatedBy: layout.Creation.By.Value,
            Revisions: layout.Revisions
                .OrderBy(revision => revision.Number.Value)
                .Select(ToRevisionDto)
                .ToList());

    public static LayoutRevisionDto ToRevisionDto(this Revision revision) =>
        new(
            RevisionIdentifier: revision.Id.Value,
            RevisionNumber: revision.Number.Value,
            State: revision.State.Value,
            GridRows: revision.Grid.Rows,
            GridCols: revision.Grid.Cols,
            Tiles: revision.ToTileDtos(),
            CreatedAt: revision.Creation.At,
            CreatedBy: revision.Creation.By.Value,
            PublishedAt: revision.PublishedAt?.Value,
            ArchivedAt: revision.ArchivedAt?.Value);

    public static ListedLayoutDto ToListedLayoutDto(this LayoutListRow row) =>
        new(
            LayoutIdentifier: row.Layout.Value,
            Version: row.Version,
            Fab: row.Fab.Value,
            Name: row.Name.Value,
            CreatedAt: row.Creation.At,
            CreatedBy: row.Creation.By.Value,
            Revisions: row.Revisions
                .OrderBy(revision => revision.Number)
                .Select(ToListedLayoutRevisionDto)
                .ToList());

    public static ListedLayoutRevisionDto ToListedLayoutRevisionDto(this LayoutRevisionListRow row) =>
        new(
            RevisionIdentifier: row.Revision.Value,
            RevisionNumber: row.Number.Value,
            State: row.State.Value,
            GridRows: row.Grid.Rows,
            GridCols: row.Grid.Cols,
            // A stored revision always has a tile, so none means they were not read.
            Tiles: row.Tiles.Count == 0 ? null : row.Tiles.ToTileDtos(),
            CreatedAt: row.Creation.At,
            CreatedBy: row.Creation.By.Value,
            PublishedAt: row.PublishedAt?.Value,
            ArchivedAt: row.ArchivedAt?.Value);

    public static IReadOnlyList<TileDto> ToTileDtos(this Revision revision) => revision.Tiles.ToTileDtos();

    private static List<TileDto> ToTileDtos(this IReadOnlyList<Tile> tiles) =>
        tiles
            .OrderBy(tile => tile.Position.Row)
            .ThenBy(tile => tile.Position.Col)
            .Select(tile => new TileDto(
                CameraIdentifier: tile.Camera.Value,
                OverlayIdentifier: tile.Overlay.Match(overlay => (Guid?)overlay.Value, () => null),
                Row: tile.Position.Row,
                Col: tile.Position.Col,
                RowSpan: tile.Span.Rows,
                ColSpan: tile.Span.Cols))
            .ToList();

    public static PublishedLayoutDto ToPublishedLayoutDto(
        this Revision published, LayoutIdentifier layout, FabIdentifier fab, LayoutName name) =>
        new(
            LayoutIdentifier: layout.Value,
            Fab: fab.Value,
            Name: name.Value,
            RevisionNumber: published.Number.Value,
            GridRows: published.Grid.Rows,
            GridCols: published.Grid.Cols,
            Tiles: published.ToTileDtos(),
            PublishedAt: published.PublishedAt!.Value);
}
