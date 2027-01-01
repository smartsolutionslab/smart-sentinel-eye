using Amazon.S3;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SmartSentinelEye.AuditObservability.Application.Retention;
using SmartSentinelEye.AuditObservability.Infrastructure.Persistence;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.AuditObservability.Infrastructure.Archive;

/// <summary>One archived object per chunk of audit rows (ADR-0213).</summary>
#pragma warning disable CS9113, S1172
public sealed class S3AuditChunkArchiver(
    IAmazonS3 store,
    IDbContextFactory<AuditObservabilityDbContext> dbContextFactory,
    ILogger<S3AuditChunkArchiver> logger) : IAuditChunkArchiver
#pragma warning restore CS9113, S1172
{
    public const string BucketName = "audit-archive";

    public Task<Option<ChunkArchiveResult>> ArchiveChunkAsync(AuditChunk chunk, CancellationToken cancellationToken) =>
        Task.FromResult(Option<ChunkArchiveResult>.None);
}
