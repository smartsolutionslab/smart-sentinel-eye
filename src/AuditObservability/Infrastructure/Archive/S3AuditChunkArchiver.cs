using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Amazon.S3;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SmartSentinelEye.AuditObservability.Application.Retention;
using SmartSentinelEye.AuditObservability.Infrastructure.Persistence;
using SmartSentinelEye.Shared.ArchiveStore;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.AuditObservability.Infrastructure.Archive;

/// <summary>One archived object per chunk of audit rows, as gzipped NDJSON (ADR-0213).</summary>
public sealed class S3AuditChunkArchiver(
    IAmazonS3 store,
    IDbContextFactory<AuditObservabilityDbContext> dbContextFactory,
    ILogger<S3AuditChunkArchiver> logger) : IAuditChunkArchiver
{
    public const string BucketName = "audit-archive";

    // GZipStream leaves out the final block and the trailer when nothing was written, and gzip -t rejects that.
    private static readonly byte[] EmptyGzipMember =
        [0x1f, 0x8b, 0x08, 0, 0, 0, 0, 0, 0, 0xff, 0x03, 0x00, 0, 0, 0, 0, 0, 0, 0, 0];

    private readonly ArchiveBucket bucket = new(store, BucketName, logger);

    public async Task<Option<ChunkArchiveResult>> ArchiveChunkAsync(
        AuditChunk chunk,
        CancellationToken cancellationToken)
    {
        Ensure.That(chunk).IsNotNull();

        try
        {
            var version = await bucket.FindVersionAsync(PathOf(chunk), cancellationToken);
            var archived = await bucket.FindAsync(PathOf(chunk), cancellationToken);
            return archived.HasValue
                ? await CompareAsync(chunk, archived.Value, version, cancellationToken)
                : await WriteAsync(chunk, version, cancellationToken);
        }
        catch (ArchiveStoreUnreachableException exception)
        {
            throw new AuditArchiveUnreachableException(exception);
        }
    }

    private static string PathOf(AuditChunk chunk) => string.Create(
        CultureInfo.InvariantCulture,
        $"fab=_unscoped/year={chunk.OccurredFrom.UtcDateTime:yyyy}/month={chunk.OccurredFrom.UtcDateTime:MM}/chunk-{chunk.ChunkIdentifier:N}");

    private static ChunkArchiveResult ResultFor(AuditChunk chunk, CompletionRecord record, bool alreadyArchived) => new(
        ArchiveBucket.ContentKey(PathOf(chunk)),
        Convert.ToHexStringLower(Convert.FromBase64String(record.Md5)),
        checked((int)record.Rows),
        alreadyArchived);

    private async Task<Option<ChunkArchiveResult>> CompareAsync(
        AuditChunk chunk,
        CompletionRecord archived,
        ContentVersion version,
        CancellationToken cancellationToken)
    {
        var (md5, rows) = await HashAsync(chunk, cancellationToken);
        if (md5 == archived.Md5)
        {
            logger.ChunkAlreadyArchived(chunk.ChunkIdentifier, ArchiveBucket.ContentKey(PathOf(chunk)));
            return Option<ChunkArchiveResult>.Some(ResultFor(chunk, archived, alreadyArchived: true));
        }

        // Redacted rows and late ones belong in the archive. Missing ones may exist nowhere else.
        if (rows < archived.Rows)
        {
            logger.ArchiveHoldsMore(
                chunk.ChunkIdentifier,
                ArchiveBucket.ContentKey(PathOf(chunk)),
                archived.Rows,
                rows);
            return Option<ChunkArchiveResult>.None;
        }

        return await WriteAsync(chunk, version, cancellationToken);
    }

    private async Task<Option<ChunkArchiveResult>> WriteAsync(
        AuditChunk chunk,
        ContentVersion replaces,
        CancellationToken cancellationToken)
    {
        var record = await bucket.WriteAsync(
            PathOf(chunk),
            replaces,
            (content, token) => WriteRowsAsync(chunk, content, token),
            cancellationToken);
        var result = ResultFor(chunk, record, alreadyArchived: false);
        logger.ArchivedAuditChunk(chunk.ChunkIdentifier, result.RowCount, result.ArchiveObjectKey);
        return Option<ChunkArchiveResult>.Some(result);
    }

    private async Task<(string Md5, long Rows)> HashAsync(AuditChunk chunk, CancellationToken cancellationToken)
    {
#pragma warning disable CA5351, S4790 // An integrity check, not a security primitive.
        using var md5 = MD5.Create();
#pragma warning restore CA5351, S4790
        await using CryptoStream content = new(Stream.Null, md5, CryptoStreamMode.Write);
        var rows = await WriteRowsAsync(chunk, content, cancellationToken);
        await content.FlushFinalBlockAsync(cancellationToken);
        return (Convert.ToBase64String(md5.Hash!), rows);
    }

    private async Task<long> WriteRowsAsync(AuditChunk chunk, Stream content, CancellationToken cancellationToken)
    {
        await using var context = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        // PostgresTelemetry disables retry for every context; a retrying strategy would make EF buffer this whole query.
        var rows = context.AuditEvents
            .AsNoTracking()
            .Where(auditEvent => auditEvent.OccurredAt >= chunk.OccurredFrom && auditEvent.OccurredAt < chunk.OccurredUntil)
            .AsAsyncEnumerable();
        await using var enumerator = rows.GetAsyncEnumerator(cancellationToken);
        if (!await enumerator.MoveNextAsync())
        {
            await content.WriteAsync(EmptyGzipMember, cancellationToken);
            return 0;
        }

        await using GZipStream gzip = new(content, CompressionLevel.Optimal, leaveOpen: true);
        await using StreamWriter writer = new(gzip, leaveOpen: true);
        var written = 0L;
        do
        {
            var json = JsonSerializer.Serialize(ArchivedAuditRow.From(enumerator.Current));
            await writer.WriteLineAsync(json.AsMemory(), cancellationToken);
            written++;
        }
        while (await enumerator.MoveNextAsync());

        return written;
    }
}
