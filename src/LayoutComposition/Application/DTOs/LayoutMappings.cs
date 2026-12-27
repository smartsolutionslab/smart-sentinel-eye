using System.Linq.Expressions;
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
            Tiles: revision.Tiles.ToTileDtos(),
            CreatedAt: revision.Creation.At,
            CreatedBy: revision.Creation.By.Value,
            PublishedAt: revision.PublishedAt?.Value,
            ArchivedAt: revision.ArchivedAt?.Value);

    public static IReadOnlyList<TileDto> ToTileDtos(this IEnumerable<Tile> tiles) =>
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
        this Revision published, LayoutIdentifier layout, LayoutName name) =>
        new(
            LayoutIdentifier: layout.Value,
            Name: name.Value,
            RevisionNumber: published.Number.Value,
            GridRows: published.Grid.Rows,
            GridCols: published.Grid.Cols,
            Tiles: published.Tiles.ToTileDtos(),
            PublishedAt: published.PublishedAt!.Value);

    // One statement, so a chain's version and its content come from the same snapshot.
    public static Expression<Func<Layout, ListedLayoutRow>> ToListedLayoutRowExpression() =>
        layout => new ListedLayoutRow(
            layout.Id,
            layout.Version,
            layout.Fab,
            layout.Name,
            layout.Creation,
            layout.Revisions
                .Select(revision => new ListedRevisionRow(
                    revision.Id,
                    revision.Number,
                    revision.State,
                    revision.Grid,
                    revision.Creation,
                    revision.PublishedAt,
                    revision.ArchivedAt,
                    revision.Tiles
                        .Where(_ => revision.State != LayoutRevisionState.Archived
                            || revision.Number == layout.Revisions
                                .OrderByDescending(other => other.Number)
                                .First().Number)
                        .ToList()))
                .ToList());

    public static ListedLayoutDto ToListedLayoutDto(this ListedLayoutRow row)
    {
        var newest = row.Revisions.Max(revision => revision.Number);

        return new(
            LayoutIdentifier: row.Layout.Value,
            Version: row.Version,
            Fab: row.Fab.Value,
            Name: row.Name.Value,
            CreatedAt: row.Creation.At,
            CreatedBy: row.Creation.By.Value,
            Revisions: row.Revisions
                .OrderBy(revision => revision.Number)
                .Select(revision => revision.ToListedRevisionDto(newest))
                .ToList());
    }

    // Decided by the rule and not by an empty list, which would hide a revision that lost its content.
    private static ListedLayoutRevisionDto ToListedRevisionDto(this ListedRevisionRow revision, LayoutRevisionNumber newest) =>
        new(
            RevisionIdentifier: revision.Revision.Value,
            RevisionNumber: revision.Number.Value,
            State: revision.State.Value,
            GridRows: revision.Grid.Rows,
            GridCols: revision.Grid.Cols,
            Tiles: revision.State == LayoutRevisionState.Archived && revision.Number != newest
                ? null
                : revision.Tiles.ToTileDtos(),
            CreatedAt: revision.Creation.At,
            CreatedBy: revision.Creation.By.Value,
            PublishedAt: revision.PublishedAt?.Value,
            ArchivedAt: revision.ArchivedAt?.Value);
}
