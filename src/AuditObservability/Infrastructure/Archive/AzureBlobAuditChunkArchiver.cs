using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Blobs.Specialized;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenTelemetry;
using SmartSentinelEye.AuditObservability.Application.Retention;
using SmartSentinelEye.AuditObservability.Infrastructure.Persistence;
using SmartSentinelEye.Shared.Kernel;
using AuditEventEntity = SmartSentinelEye.AuditObservability.Domain.AuditEvent.AuditEvent;

namespace SmartSentinelEye.AuditObservability.Infrastructure.Archive;

/// <summary>
/// Streams a chunk's rows as gzipped NDJSON into a staged block blob; idempotent on the stored
/// content hash (ADR-0101, ADR-0155).
/// </summary>
public sealed class AzureBlobAuditChunkArchiver(
    BlobServiceClient blobServiceClient,
    IDbContextFactory<AuditObservabilityDbContext> dbContextFactory,
    IOptions<AuditArchiveOptions> options,
    ILogger<AzureBlobAuditChunkArchiver> logger) : IAuditChunkArchiver
{
    // GZipStream leaves out the final block and the trailer when nothing was written, and gzip -t rejects that.
    private static readonly byte[] EmptyGzipMember =
        [0x1f, 0x8b, 0x08, 0, 0, 0, 0, 0, 0, 0xff, 0x03, 0x00, 0, 0, 0, 0, 0, 0, 0, 0];

    public async Task<ChunkArchiveResult> ArchiveChunkAsync(
        AuditChunk chunk,
        CancellationToken cancellationToken)
    {
        Ensure.That(chunk).IsNotNull();

        var opts = options.Value;
        var container = blobServiceClient.GetBlobContainerClient(opts.ContainerName);
        await container.CreateIfNotExistsAsync(cancellationToken: cancellationToken);

        var objectKey = BuildObjectKey(opts.ObjectKeyTemplate, chunk);
        var blob = container.GetBlockBlobClient(objectKey);

        var storedHash = await TryGetContentHashAsync(blob, cancellationToken);
        if (storedHash is not null)
        {
            await using var hashOnly = HashingBlockSink.HashOnly();
            var (existingMd5, existingRows) = await WriteChunkAsync(chunk, hashOnly, cancellationToken);
            if (existingMd5.AsSpan().SequenceEqual(storedHash))
            {
                logger.ChunkAlreadyArchived(chunk.ChunkIdentifier, objectKey);
                return new ChunkArchiveResult(
                    objectKey,
                    Convert.ToHexStringLower(existingMd5),
                    existingRows,
                    AlreadyArchived: true);
            }
        }

        await using var sink = HashingBlockSink.StagingTo(blob);
        var (md5, rowCount) = await WriteChunkAsync(chunk, sink, cancellationToken);
        CommitBlockListOptions commitOptions = new()
        {
            HttpHeaders = new BlobHttpHeaders
            {
                ContentType = "application/x-ndjson",
                ContentHash = md5,
            },
        };
        await blob.CommitBlockListAsync(sink.BlockIdentifiers, commitOptions, cancellationToken);

        logger.ArchivedAuditChunk(chunk.ChunkIdentifier, rowCount, objectKey);

        return new ChunkArchiveResult(
            objectKey,
            Convert.ToHexStringLower(md5),
            rowCount,
            AlreadyArchived: false);
    }

    async Task<Option<ChunkArchiveResult>> IAuditChunkArchiver.ArchiveChunkAsync(
        AuditChunk chunk,
        CancellationToken cancellationToken) =>
        Option<ChunkArchiveResult>.Some(await ArchiveChunkAsync(chunk, cancellationToken));

    private async Task<(byte[] Md5, int RowCount)> WriteChunkAsync(
        AuditChunk chunk,
        HashingBlockSink sink,
        CancellationToken cancellationToken)
    {
        await using var context = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        // PostgresTelemetry disables retry for every context; a retrying strategy would make EF buffer this whole query.
        var rows = context.AuditEvents
            .AsNoTracking()
            .Where(auditEvent => auditEvent.OccurredAt >= chunk.OccurredFrom && auditEvent.OccurredAt < chunk.OccurredUntil)
            .AsAsyncEnumerable();

        var rowCount = 0;
        try
        {
            await using var enumerator = rows.GetAsyncEnumerator(cancellationToken);
            if (!await enumerator.MoveNextAsync())
            {
                await sink.WriteAsync(EmptyGzipMember, cancellationToken);
                return (await sink.CompleteAsync(cancellationToken), 0);
            }

            await using GZipStream gz = new(sink, CompressionLevel.Optimal, leaveOpen: true);
            await using StreamWriter writer = new(gz, leaveOpen: true);
            do
            {
                var json = JsonSerializer.Serialize(BlobAuditRow.From(enumerator.Current));
                await writer.WriteLineAsync(json.AsMemory(), cancellationToken);
                rowCount++;
            }
            while (await enumerator.MoveNextAsync());
        }
        catch
        {
            // Disposing the writer and gzip stream flushes into the sink with no token; stop it staging.
            sink.Abandon();
            throw;
        }

        return (await sink.CompleteAsync(cancellationToken), rowCount);
    }

    private static async Task<byte[]?> TryGetContentHashAsync(BlobBaseClient blob, CancellationToken cancellationToken)
    {
        // #1808. GetPropertiesAsync issues a HEAD, and on a first archive the
        // answer is legitimately 404 — that is what this probe is asking. The
        // HTTP instrumentation records the 404 as `error.type` before the SDK
        // turns it into a RequestFailedException, and one error span marks the
        // whole trace, so every routine archival showed up in the dashboard as
        // a failed "archive audit chunk" while the upload had in fact
        // succeeded. Re-archiving an existing chunk — the rare case — was the
        // only one that traced clean.
        //
        // Suppressed rather than enriched: the instrumentation derives span
        // status from the status code, and reliably un-setting it afterwards
        // depends on callback ordering this does not want to rely on. The cost
        // is that the probe itself no longer appears. That is the trade worth
        // making — an existence check that misses is not something anyone acts
        // on, and a span that cries failure on the happy path is worse than no
        // span at all. The upload and the surrounding journey are untouched.
        using var suppressed = SuppressInstrumentationScope.Begin();

        try
        {
            var properties = await blob.GetPropertiesAsync(cancellationToken: cancellationToken);
            return properties.Value.ContentHash;
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            return null;
        }
    }

    private static string BuildObjectKey(string template, AuditChunk chunk)
    {
        var year = chunk.OccurredFrom.UtcDateTime.Year.ToString("D4", CultureInfo.InvariantCulture);
        var month = chunk.OccurredFrom.UtcDateTime.Month.ToString("D2", CultureInfo.InvariantCulture);
        return template
            .Replace("{fab}", "_unscoped", StringComparison.Ordinal)
            .Replace("{year:0000}", year, StringComparison.Ordinal)
            .Replace("{month:00}", month, StringComparison.Ordinal)
            .Replace("{chunkId:N}", chunk.ChunkIdentifier.ToString("N"), StringComparison.Ordinal);
    }

    private sealed record BlobAuditRow(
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
        public static BlobAuditRow From(AuditEventEntity row) => new(
            row.Id.Value, row.OccurredAt, row.ReceivedAt,
            row.Fab?.Value, row.EventKind.Value,
            row.ResourceKind?.Value, row.ResourceIdentifier?.Value,
            row.Actor.Value, row.ActorUsername?.Value,
            row.EventIdentifier.Value, row.Payload.Content.Value, row.SchemaVersion.Value);
    }
}
