using Microsoft.EntityFrameworkCore;
using SmartSentinelEye.AuditObservability.Domain.AuditEvent;
using SmartSentinelEye.Shared.Kernel;
using AuditEventEntity = SmartSentinelEye.AuditObservability.Domain.AuditEvent.AuditEvent;

namespace SmartSentinelEye.AuditObservability.Infrastructure.Persistence;

/// <summary>
/// Production repository. <see cref="SaveAsync"/> emits an
/// <c>INSERT ... ON CONFLICT (event_identifier, occurred_at, fab_id) DO NOTHING</c>
/// per pending row so Wolverine at-least-once redeliveries are
/// absorbed silently — the unique index on
/// <c>(event_identifier, occurred_at, fab_id)</c> is the gate (occurred_at is
/// carried because TimescaleDB forbids a unique index that omits the
/// hypertable partitioning column; a given event's occurred_at is stable,
/// and producers choose their identifiers per fab, ADR-0126).
/// </summary>
public sealed class AuditEventRepository(AuditObservabilityDbContext dbContext) : IAuditEventRepository
{
    private readonly List<AuditEventEntity> pending = [];

    public void Add(AuditEventEntity audit)
    {
        Ensure.That(audit).IsNotNull();
        pending.Add(audit);
    }

    public async Task SaveAsync(CancellationToken cancellationToken)
    {
        if (pending.Count == 0)
        {
            return;
        }

        foreach (var row in pending)
        {
            await InsertUnlessDuplicateAsync(row, cancellationToken);
        }

        pending.Clear();
    }

    private Task<int> InsertUnlessDuplicateAsync(AuditEventEntity row, CancellationToken cancellationToken)
    {
        var fab = row.Fab?.Value;
        var resourceKind = row.ResourceKind?.Value;
        var resourceIdentifier = row.ResourceIdentifier?.Value;
        return dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO audit_events (
                audit_id, occurred_at, received_at, fab_id, fab_attribution,
                event_kind, resource_kind, resource_identifier,
                actor_identifier, actor_username, event_identifier,
                payload, payload_size_bytes, schema_version,
                transport_received_at, handler_entered_at, written_at)
            VALUES (
                {row.Id.Value}, {row.OccurredAt.Value}, {row.ReceivedAt.Value},
                {fab},
                {row.FabAttribution.ToString()},
                {row.EventKind.Value},
                {resourceKind},
                {resourceIdentifier},
                {row.Actor.Value}, {row.ActorUsername?.Value},
                {row.EventIdentifier.Value},
                {row.Payload.Content.Value}::jsonb, {row.Payload.Size.Value},
                {row.SchemaVersion.Value},
                {row.TransportReceivedAt?.Value},
                {row.HandlerEnteredAt?.Value},
                CASE WHEN {row.HandlerEnteredAt?.Value}::timestamptz IS NULL
                     THEN NULL ELSE clock_timestamp() END)
            ON CONFLICT (event_identifier, occurred_at, fab_id) DO NOTHING
            """,
            cancellationToken);
    }
}
