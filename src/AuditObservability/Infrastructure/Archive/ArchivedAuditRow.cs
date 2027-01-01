using SmartSentinelEye.AuditObservability.Domain.AuditEvent;

namespace SmartSentinelEye.AuditObservability.Infrastructure.Archive;

/// <summary>One line of an archive. Its names and their order are what stored archives already have.</summary>
internal sealed record ArchivedAuditRow(
    Guid AuditIdentifier,
    DateTimeOffset OccurredAt,
    DateTimeOffset ReceivedAt,
    string? Fab,
    string EventKind,
    string? ResourceKind,
    string? ResourceIdentifier,
    Guid ActorIdentifier,
    string? ActorUsername,
    Guid EventIdentifier,
    string Payload,
    short SchemaVersion)
{
    public static ArchivedAuditRow From(AuditEvent row) => new(
        row.Id.Value,
        row.OccurredAt,
        row.ReceivedAt,
        row.Fab?.Value,
        row.EventKind.Value,
        row.ResourceKind?.Value,
        row.ResourceIdentifier?.Value,
        row.Actor.Value,
        row.ActorUsername?.Value,
        row.EventIdentifier.Value,
        row.Payload.Content.Value,
        row.SchemaVersion.Value);
}
