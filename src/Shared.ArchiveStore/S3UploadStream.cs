using System.Globalization;
using System.Security.Cryptography;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Logging;

namespace SmartSentinelEye.Shared.ArchiveStore;

/// <summary>Sends what is written to it in parts. The object appears only through <see cref="CompleteAsync"/>.</summary>
internal sealed class S3UploadStream : Stream
{
    public const int PartBytes = 8 * 1024 * 1024;

    public const int MaximumParts = 10_000;

    private static readonly TimeSpan AbortTimeout = TimeSpan.FromSeconds(10);

    private readonly IAmazonS3 store;
    private readonly string bucket;
    private readonly string key;
    private readonly string uploadId;
    private readonly ILogger logger;
    private readonly byte[] part;
#pragma warning disable CA5351, S4790 // The store checks parts by MD5; it protects against damage, not against people.
    private readonly IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
#pragma warning restore CA5351, S4790
    private readonly List<PartETag> sent = [];
    private int buffered;
    private long written;
    private bool failed;
    private bool completed;
    private bool disposed;

    private S3UploadStream(
        IAmazonS3 store,
        string bucket,
        string key,
        string uploadId,
        ILogger logger,
        int partBytes)
    {
        this.store = store;
        this.bucket = bucket;
        this.key = key;
        this.uploadId = uploadId;
        this.logger = logger;
        part = new byte[partBytes];
    }

    public override bool CanRead => false;

    public override bool CanSeek => false;

    public override bool CanWrite => !disposed && !completed;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public static async Task<S3UploadStream> StartAsync(
        IAmazonS3 store,
        string bucket,
        string key,
        ILogger logger,
        CancellationToken cancellationToken,
        int partBytes = PartBytes)
    {
        InitiateMultipartUploadRequest request = new()
        {
            BucketName = bucket,
            Key = key,
            ContentType = "application/x-ndjson",
        };
        var started = await ArchiveStoreRequest.SendAsync(
            () => store.InitiateMultipartUploadAsync(request, cancellationToken),
            cancellationToken);
        return new S3UploadStream(store, bucket, key, started.UploadId, logger, partBytes);
    }

    /// <summary>Makes the content visible, if the store still holds what <paramref name="replaces"/> names.</summary>
    public async Task<UploadedContent> CompleteAsync(ContentVersion replaces, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (failed || completed)
        {
            throw new InvalidOperationException($"The upload of {key} has failed or is already complete.");
        }

        if (buffered > 0)
        {
            await SendPartAsync(cancellationToken);
        }

        CompleteMultipartUploadRequest request = new()
        {
            BucketName = bucket,
            Key = key,
            UploadId = uploadId,
            PartETags = sent,
            IfMatch = replaces.ETag,
            IfNoneMatch = replaces.Exists ? null : "*",
        };
        var confirmed = await ArchiveStoreRequest.SendAsync(
            () => store.CompleteMultipartUploadAsync(request, cancellationToken),
            cancellationToken);
        completed = true;
        return new UploadedContent(confirmed.ETag, hash.GetHashAndReset(), written);
    }

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (completed)
        {
            throw new InvalidOperationException($"The upload of {key} is already complete.");
        }

        // A compressing stream still flushes into this one while the failure is on its way out.
        if (failed)
        {
            return;
        }

        hash.AppendData(buffer.Span);
        written += buffer.Length;
        while (!buffer.IsEmpty)
        {
            var count = Math.Min(buffer.Length, part.Length - buffered);
            buffer[..count].CopyTo(part.AsMemory(buffered));
            buffered += count;
            buffer = buffer[count..];
            if (buffered == part.Length)
            {
                await SendPartAsync(cancellationToken);
            }
        }
    }

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override void Flush()
    {
    }

    public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override async ValueTask DisposeAsync()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        hash.Dispose();
        if (!completed)
        {
            await AbortAsync();
        }

        await base.DisposeAsync();
    }

    private async Task SendPartAsync(CancellationToken cancellationToken)
    {
        // Set until the store has the part, so that no way out of here leaves a completable upload.
        failed = true;
        if (sent.Count == MaximumParts)
        {
            throw new InvalidOperationException(string.Create(
                CultureInfo.InvariantCulture,
                $"{key} needs more than the {MaximumParts} parts of {part.Length} bytes a store takes."));
        }

        var number = sent.Count + 1;
        using MemoryStream content = new(part, 0, buffered, writable: false);
        UploadPartRequest request = new()
        {
            BucketName = bucket,
            Key = key,
            UploadId = uploadId,
            PartNumber = number,
            PartSize = buffered,
            InputStream = content,
#pragma warning disable CA5351, S4790
            MD5Digest = Convert.ToBase64String(MD5.HashData(part.AsSpan(0, buffered))),
#pragma warning restore CA5351, S4790
        };
        var answer = await ArchiveStoreRequest.SendAsync(
            () => store.UploadPartAsync(request, cancellationToken),
            cancellationToken);
        sent.Add(new PartETag(number, answer.ETag));
        buffered = 0;
        failed = false;
    }

    private async Task AbortAsync()
    {
        AbortMultipartUploadRequest request = new() { BucketName = bucket, Key = key, UploadId = uploadId };
        using CancellationTokenSource timeout = new(AbortTimeout);
        try
        {
            await store.AbortMultipartUploadAsync(request, timeout.Token);
        }
        catch (Exception exception)
        {
            // Never thrown: it would hide the failure that led here.
            logger.ArchiveUploadNotAborted(exception, key);
        }
    }
}

internal sealed record UploadedContent(string ETag, byte[] Md5, long Bytes);
