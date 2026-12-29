using SmartSentinelEye.LayoutComposition.Application.DTOs;
using SmartSentinelEye.LayoutComposition.Domain.Wall;
using SmartSentinelEye.Shared.CQRS;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.LayoutComposition.Application.Queries.Handlers;

public sealed class ListWallsQueryHandler(IWallRepository walls)
    : IQueryHandler<ListWallsQuery, IReadOnlyList<WallDto>>
{
    public async Task<IReadOnlyList<WallDto>> HandleAsync(
        ListWallsQuery query, CancellationToken cancellationToken)
    {
        Ensure.That(query).IsNotNull();

        // FR-005's read-side pattern, reused for walls: only walls in fabs
        // the caller holds.
        var found = await walls.ListAsync(query.Fabs, cancellationToken);

        // Unsorted, Postgres moves a wall in the list each time its scene switches.
        return
        [
            .. found
                .Select(WallMappings.ToDto)
                .OrderBy(wall => wall.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(wall => wall.Fab, StringComparer.Ordinal),
        ];
    }
}
