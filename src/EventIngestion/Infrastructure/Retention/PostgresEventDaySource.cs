using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using SmartSentinelEye.EventIngestion.Application.Retention;
using SmartSentinelEye.EventIngestion.Infrastructure.Persistence;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Retention;

public sealed class PostgresEventDaySource(EventIngestionDbContext context) : IEventDaySource
{
    private const int PageSize = 5_000;

    // A full day at 1,000 events a second is 86 million rows, more than the default 30 seconds count.
    private static readonly TimeSpan QueryTimeout = TimeSpan.FromMinutes(10);

    public async Task<long> CountAsync(EventDay day, CancellationToken cancellationToken)
    {
        Ensure.That(day).IsNotNull();

        context.Database.SetCommandTimeout(QueryTimeout);
        return await context.Database
            .SqlQuery<long>($"""
                SELECT count(*) AS "Value"
                FROM events
                WHERE fab_id = {day.Fab.Value} AND ingested_at >= {day.Start} AND ingested_at < {day.End}
                """)
            .SingleAsync(cancellationToken);
    }

    // Page by page: one query over a whole day would hold back vacuum on the table ingest writes to.
    public async IAsyncEnumerable<ArchivedEvent> ReadAsync(
        EventDay day,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        Ensure.That(day).IsNotNull();

        context.Database.SetCommandTimeout(QueryTimeout);
        var afterInstant = day.Start;
        var afterIdentifier = Guid.Empty;
        List<ArchivedEvent> page;
        do
        {
            page = await ReadPageAsync(day, afterInstant, afterIdentifier, cancellationToken);
            foreach (var archivedEvent in page)
            {
                yield return archivedEvent;
            }

            if (page.Count > 0)
            {
                afterInstant = page[^1].IngestedAt;
                afterIdentifier = page[^1].EventIdentifier;
            }
        }
        while (page.Count == PageSize);
    }

    private async Task<List<ArchivedEvent>> ReadPageAsync(
        EventDay day,
        DateTimeOffset afterInstant,
        Guid afterIdentifier,
        CancellationToken cancellationToken) =>
        await context.Database
            .SqlQuery<ArchivedEvent>($"""
                SELECT event_id AS "EventIdentifier", fab_id AS "Fab", source AS "Source", device_id AS "Device",
                       kind AS "Kind", occurred_at AS "OccurredAt", ingested_at AS "IngestedAt",
                       payload::text AS "Payload", version::bigint AS "Version"
                FROM events
                WHERE fab_id = {day.Fab.Value} AND ingested_at >= {day.Start} AND ingested_at < {day.End}
                  AND (ingested_at, event_id) > ({afterInstant}, {afterIdentifier})
                ORDER BY ingested_at, event_id
                LIMIT {PageSize}
                """)
            .ToListAsync(cancellationToken);
}
