using Microsoft.EntityFrameworkCore;
using SmartSentinelEye.OverlayDesigner.Application.DTOs;
using SmartSentinelEye.OverlayDesigner.Domain.Overlay;
using SmartSentinelEye.Shared.CQRS;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.OverlayDesigner.Application.Queries.Handlers;

public sealed class ListOverlaysQueryHandler(IOverlayQuerySource overlays)
    : IQueryHandler<ListOverlaysQuery, Result<ListOverlaysResult, ListOverlaysError>>
{
    public async Task<Result<ListOverlaysResult, ListOverlaysError>> HandleAsync(ListOverlaysQuery query, CancellationToken cancellationToken)
    {
        Ensure.That(query).IsNotNull();

        if (query.State == OverlayRevisionState.Published)
        {
            // Only the published revision is read: loading the aggregate would fetch the
            // whole history to drop it.
            var source = await overlays.Overlays
                .SelectMany(
                    overlay => overlay.Revisions.Where(revision => revision.State == OverlayRevisionState.Published),
                    (overlay, revision) => new { overlay.Id, overlay.Name, Revision = revision })
                .ToListAsync(cancellationToken);

            IReadOnlyList<PublishedOverlayDto> published = source
                .Select(row => row.Revision.ToPublishedOverlayDto(row.Id, row.Name))
                .OrderBy(dto => dto.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            return Success(new ListOverlaysResult(Array.Empty<ListedOverlayDto>(), published));
        }

        var chainsQuery = overlays.Overlays;
        if (query.State is { } requested)
        {
            chainsQuery = chainsQuery.Where(overlay => overlay.Revisions.Any(revision => revision.State == requested));
        }

        var all = await chainsQuery
            .Select(OverlayMappings.ToListedOverlayRowExpression())
            .ToListAsync(cancellationToken);

        IReadOnlyList<ListedOverlayDto> chains = all
            .Select(OverlayMappings.ToListedOverlayDto)
            .OrderByDescending(dto => dto.CreatedAt)
            .ToList();

        return Success(new ListOverlaysResult(chains, Array.Empty<PublishedOverlayDto>()));
    }
}
