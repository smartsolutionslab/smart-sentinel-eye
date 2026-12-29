namespace SmartSentinelEye.EventIngestion.Application.Retention;

/// <summary>
/// An event as it is stored, unchecked: a row that an older version accepted must
/// still reach the archive. <see cref="Payload"/> is the stored JSON text.
/// </summary>
public sealed record ArchivedEvent(
    Guid EventIdentifier,
    string Fab,
    string Source,
    string Device,
    string Kind,
    DateTimeOffset OccurredAt,
    DateTimeOffset IngestedAt,
    string Payload,
    long Version);
