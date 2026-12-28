using Microsoft.EntityFrameworkCore;
using SmartSentinelEye.LayoutComposition.Application.DTOs;
using SmartSentinelEye.LayoutComposition.Domain.Layout;
using SmartSentinelEye.Shared.CQRS;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.LayoutComposition.Application.Queries.Handlers;

public sealed class ListLayoutsQueryHandler(ILayoutQuerySource layouts)
    : IQueryHandler<ListLayoutsQuery, Result<ListLayoutsResult, ListLayoutsError>>
{
    public async Task<Result<ListLayoutsResult, ListLayoutsError>> HandleAsync(
        ListLayoutsQuery query, CancellationToken cancellationToken)
    {
        Ensure.That(query).IsNotNull();

        (var fabs, var state) = query;

        // FR-005: only layouts in fabs the caller holds. Applied to both
        // shapes below — the kiosk picker leaks as readily as the admin list.
        var visible = layouts.Layouts.Where(layout => fabs.Contains(layout.Fab));

        if (state == LayoutRevisionState.Published)
        {
            return Success(await ListPublishedAsync(visible, cancellationToken));
        }

        if (state is { } requested)
        {
            visible = visible.Where(layout => layout.Revisions.Any(revision => revision.State == requested));
        }

        return Success(await ListChainsAsync(visible, cancellationToken));
    }

    // Kiosk picker shape: one row per chain that has a Published revision. Only that
    // revision is read: loading the aggregate would fetch the whole history to drop it.
    private static async Task<ListLayoutsResult> ListPublishedAsync(
        IQueryable<Layout> visible,
        CancellationToken cancellationToken)
    {
        var source = await visible
            .SelectMany(
                layout => layout.Revisions.Where(revision => revision.State == LayoutRevisionState.Published),
                (layout, revision) => new { layout.Id, layout.Fab, layout.Name, Revision = revision })
            .ToListAsync(cancellationToken);

        IReadOnlyList<PublishedLayoutDto> published = source
            .Select(row => row.Revision.ToPublishedLayoutDto(row.Id, row.Fab, row.Name))
            .OrderBy(dto => dto.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new ListLayoutsResult([], published);
    }

    // Default / admin shape: every chain with every revision. An archived revision that a later
    // one replaced is listed without its tiles, so a long history stays cheap to read.
    private static async Task<ListLayoutsResult> ListChainsAsync(
        IQueryable<Layout> visible,
        CancellationToken cancellationToken)
    {
        var rows = await visible
            .Select(layout => new LayoutListRow(
                layout.Id,
                layout.Version,
                layout.Fab,
                layout.Name,
                layout.Creation,
                layout.Revisions
                    .Select(revision => new LayoutRevisionListRow(
                        revision.Id,
                        revision.Number,
                        revision.State,
                        revision.Grid,
                        revision.Tiles
                            .Where(_ => revision.State != LayoutRevisionState.Archived
                                || !layout.Revisions.Any(later => later.Number > revision.Number))
                            .ToList(),
                        revision.Creation,
                        revision.PublishedAt,
                        revision.ArchivedAt))
                    .ToList()))
            .ToListAsync(cancellationToken);

        IReadOnlyList<ListedLayoutDto> chains = rows
            .Select(LayoutMappings.ToListedLayoutDto)
            .OrderByDescending(dto => dto.CreatedAt)
            .ToList();

        return new ListLayoutsResult(chains, []);
    }
}
