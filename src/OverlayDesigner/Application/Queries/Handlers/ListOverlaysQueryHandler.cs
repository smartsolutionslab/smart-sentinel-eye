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

            return Success(new ListOverlaysResult([], published));
        }

        var chainsQuery = overlays.Overlays;
        if (query.State is { } requested)
        {
            chainsQuery = chainsQuery.Where(overlay => overlay.Revisions.Any(revision => revision.State == requested));
        }

        // An archived revision that a later one replaced is listed without its elements, so a
        // long history stays cheap to read.
        var rows = await chainsQuery
            .Select(overlay => new OverlayListRow(
                overlay.Id,
                overlay.Version,
                overlay.Name,
                overlay.Creation,
                overlay.Revisions
                    .Select(revision => new OverlayRevisionListRow(
                        revision.Id,
                        revision.Number,
                        revision.State,
                        revision.Elements
                            .Where(_ => revision.State != OverlayRevisionState.Archived
                                || !overlay.Revisions.Any(later => later.Number > revision.Number))
                            .ToList(),
                        revision.Creation,
                        revision.PublishedAt,
                        revision.ArchivedAt))
                    .ToList()))
            .ToListAsync(cancellationToken);

        IReadOnlyList<ListedOverlayDto> chains = rows.Select(OverlayMappings.ToListedOverlayDto).OrderByDescending(dto => dto.CreatedAt).ToList();

        return Success(new ListOverlaysResult(chains, []));
    }
}
