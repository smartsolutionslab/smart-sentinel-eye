using Microsoft.EntityFrameworkCore;
using SmartSentinelEye.EventIngestion.Application.DTOs;
using SmartSentinelEye.Shared.CQRS;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.EventIngestion.Application.Queries.Handlers;

public sealed class GetEventQueryHandler(IEventQuerySource events)
    : IQueryHandler<GetEventQuery, Result<EventDto, GetEventError>>
{
    public async Task<Result<EventDto, GetEventError>> HandleAsync(
        GetEventQuery query, CancellationToken cancellationToken)
    {
        Ensure.That(query).IsNotNull();
        (var fabs, var identifier) = query;

        // FR-004: the fabs are part of the lookup rather than a check
        // afterwards, so an event outside them and an identifier that matches
        // nothing leave here identically and produce the same response.
        var matches = await events.Events
            .Where(eventEntity => fabs.Contains(eventEntity.Fab) && eventEntity.Id == identifier)
            .ToListAsync(cancellationToken);

        if (matches.Count == 0)
        {
            return Failure(GetEventFailures.EventNotFound(identifier.Value));
        }

        IReadOnlyList<string> fabsHolding =
            [.. matches.Select(match => match.Fab.Value)
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)];

        // Not tie-broken: whichever fab's row won would be arbitrary.
        if (fabsHolding.Count > 1)
        {
            return Failure(GetEventFailures.EventFabAmbiguous(identifier.Value, fabsHolding));
        }

        return Success(matches[0].ToDto());
    }
}
