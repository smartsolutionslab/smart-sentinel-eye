using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.AuditObservability.Application.Retention;

public interface IAuditChunkArchiver
{
    /// <summary>
    /// Makes sure the archive holds the rows of <paramref name="chunk"/>. None when it holds more than
    /// the database does: both stay, and a person decides (ADR-0213).
    /// </summary>
    Task<Option<ChunkArchiveResult>> ArchiveChunkAsync(AuditChunk chunk, CancellationToken cancellationToken);
}

public sealed record ChunkArchiveResult(
    string ArchiveObjectKey,
    string ContentMd5,
    int RowCount,
    bool AlreadyArchived);
