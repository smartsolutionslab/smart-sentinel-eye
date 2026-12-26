namespace SmartSentinelEye.AuditObservability.Application.Retention;

/// <summary>
/// Discovers TimescaleDB chunks past the retention boundary +
/// drops them after their cold archive lands (spec 009 FR-013 /
/// FR-016). Implemented by the Infrastructure layer against
/// TimescaleDB's <c>show_chunks</c> / <c>drop_chunks</c> stored
/// procedures.
/// </summary>
public interface IAuditChunkInventory
{
    Task<IReadOnlyList<AuditChunk>> ListChunksOlderThanAsync(DateTimeOffset boundary, CancellationToken cancellationToken);

    /// <summary>
    /// Drops the one TimescaleDB chunk whose range is exactly
    /// <c>[chunk.OccurredFrom, chunk.OccurredUntil)</c>, but only while it still
    /// holds <paramref name="archivedRowCount"/> rows. <paramref name="chunk"/>
    /// must come from <see cref="ListChunksOlderThanAsync"/>.
    /// </summary>
    /// <returns>
    /// <c>true</c> when the chunk is gone; <c>false</c> when it was kept, because
    /// rows arrived after the archive or it was in use, and the next pass must
    /// archive it again.
    /// </returns>
    Task<bool> DropChunkAsync(AuditChunk chunk, int archivedRowCount, CancellationToken cancellationToken);
}

/// <summary>
/// One TimescaleDB chunk that has crossed the retention boundary.
/// </summary>
public sealed record AuditChunk(Guid ChunkIdentifier, DateTimeOffset OccurredFrom, DateTimeOffset OccurredUntil);
