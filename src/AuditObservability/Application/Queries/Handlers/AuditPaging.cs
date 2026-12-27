using System.Diagnostics.CodeAnalysis;
using AuditEventEntity = SmartSentinelEye.AuditObservability.Domain.AuditEvent.AuditEvent;

namespace SmartSentinelEye.AuditObservability.Application.Queries.Handlers;

internal static class AuditPaging
{
    // The query reads one row more than the page, so its presence says that another page follows.
    public static (List<AuditEventEntity> Rows, string? NextCursor) TakePage(List<AuditEventEntity> rows, int pageSize)
    {
        if (rows.Count <= pageSize)
        {
            return (rows, null);
        }

        var last = rows[pageSize - 1];
        return (rows.Take(pageSize).ToList(), AuditCursor.Encode(last.OccurredAt, last.Id.Value));
    }

    public static bool IsUndecodableCursor(
        [NotNullWhen(true)] string? rawCursor,
        out (DateTimeOffset OccurredAt, Guid AuditIdentifier)? cursor)
    {
        cursor = AuditCursor.TryDecode(rawCursor);
        return rawCursor is not null && cursor is null;
    }
}
