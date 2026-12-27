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
                (layout, revision) => new { layout.Id, layout.Name, Revision = revision })
            .ToListAsync(cancellationToken);

        IReadOnlyList<PublishedLayoutDto> published = source
            .Select(row => row.Revision.ToPublishedLayoutDto(row.Id, row.Name))
            .OrderBy(dto => dto.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new ListLayoutsResult(Array.Empty<ListedLayoutDto>(), published);
    }

    // Default / admin shape: every chain with every revision, superseded ones without their tiles.
    private static async Task<ListLayoutsResult> ListChainsAsync(
        IQueryable<Layout> visible,
        CancellationToken cancellationToken)
    {
        var all = await visible
            .Select(LayoutMappings.ToListedLayoutRowExpression())
            .ToListAsync(cancellationToken);

        IReadOnlyList<ListedLayoutDto> chains = all
            .Select(LayoutMappings.ToListedLayoutDto)
            .OrderByDescending(dto => dto.CreatedAt)
            .ToList();

        return new ListLayoutsResult(chains, Array.Empty<PublishedLayoutDto>());
    }
}
