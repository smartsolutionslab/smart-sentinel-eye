using SmartSentinelEye.LayoutComposition.Domain.Layout;
using SmartSentinelEye.LayoutComposition.Domain.Layout.Events;
using SmartSentinelEye.Shared.Contracts;
using SmartSentinelEye.Shared.Contracts.LayoutComposition;
using SmartSentinelEye.Shared.CQRS;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.LayoutComposition.Application.EventHandlers;

/// <summary>
/// Translates the domain event into <see cref="LayoutRevisionPublishedV2"/>; the hub
/// frame is sent by <see cref="LayoutRevisionPublishedV2Handler"/>, after the commit.
/// </summary>
public sealed class LayoutRevisionPublishedDomainEventHandler(IEventBus events)
    : IDomainEventHandler<LayoutRevisionPublishedDomainEvent>
{
    public async Task Handle(LayoutRevisionPublishedDomainEvent domainEvent, CancellationToken cancellationToken)
    {
        Ensure.That(domainEvent).IsNotNull();

        var (fab, layout, revisionNumber, name, grid, domainTiles, publishedAt, publishedBy) = domainEvent;

        var tiles = ToContractTiles(domainTiles);

        await events.PublishAsync(
            new LayoutRevisionPublishedV2(
                Layout: layout.Value,
                RevisionNumber: revisionNumber.Value,
                Name: name.Value,
                Tiles: tiles,
                GridRows: grid.Rows,
                GridCols: grid.Cols,
                PublishedAt: publishedAt,
                PublishedBy: publishedBy.Value,
                Metadata: new EventMetadata(Guid.CreateVersion7(), publishedAt, fab.Value, publishedBy.Value)),
            cancellationToken);
    }

    private static List<LayoutTileV2> ToContractTiles(IReadOnlyList<Tile> domainTiles) =>
        domainTiles
            .Select(tile => new LayoutTileV2(
                Camera: tile.Camera.Value,
                Overlay: tile.Overlay.Match(overlay => (Guid?)overlay.Value, () => null),
                Row: tile.Position.Row,
                Col: tile.Position.Col,
                RowSpan: tile.Span.Rows,
                ColSpan: tile.Span.Cols))
            .ToList();
}
