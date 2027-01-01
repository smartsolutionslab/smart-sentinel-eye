using System.Buffers;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.Shared.ArchiveStore;

/// <summary>
/// Gzipped NDJSON objects in one bucket, each with a completion record beside it that is written last.
/// Content counts only while the two belong together (ADR-0213).
/// </summary>
public sealed class ArchiveBucket(IAmazonS3 store, string bucket, ILogger logger)
{
    private const int ReadBufferBytes = 128 * 1024;

    /// <summary>How long the store may send nothing in the middle of an answer.</summary>
    public TimeSpan ReadPatience { get; init; } = TimeSpan.FromMinutes(2);

    public static string ContentKey(string path) => $"{path}.ndjson.gz";

    public static string RecordKey(string path) => $"{path}.complete.json";

    /// <summary>The record of a complete archive. None when there is none, or when its content is not the recorded one.</summary>
    public async Task<Option<CompletionRecord>> FindAsync(string path, CancellationToken cancellationToken)
    {
        Ensure.That(path).IsNotNull();

        // A missing object is an answer here, not a failed request to show in the traces.
        using var suppressed = SuppressInstrumentationScope.Begin();
        try
        {
            return await ArchiveStoreRequest.SendAsync(() => FindCompleteAsync(path, cancellationToken), cancellationToken);
        }
        catch (AmazonS3Exception exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            return Option<CompletionRecord>.None;
        }
    }

    /// <summary>To be asked before anything is compared or read for the archive that <see cref="WriteAsync"/> replaces.</summary>
    public async Task<ContentVersion> FindVersionAsync(string path, CancellationToken cancellationToken)
    {
        Ensure.That(path).IsNotNull();

        using var suppressed = SuppressInstrumentationScope.Begin();
        try
        {
            var content = await ArchiveStoreRequest.SendAsync(() => FindContentAsync(path, cancellationToken), cancellationToken);
            return new ContentVersion(Exists: true, string.IsNullOrEmpty(content.ETag) ? null : content.ETag);
        }
        catch (AmazonS3Exception exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            return default;
        }
    }

    /// <summary>
    /// Replaces the given version and fails if another process has replaced it meanwhile, which may have read more.
    /// <paramref name="writeContent"/> returns the number of rows it has written.
    /// </summary>
    public async Task<CompletionRecord> WriteAsync(
        string path,
        ContentVersion replaces,
        Func<Stream, CancellationToken, Task<long>> writeContent,
        CancellationToken cancellationToken)
    {
        Ensure.That(path).IsNotNull();
        Ensure.That(writeContent).IsNotNull();

        var key = ContentKey(path);
        long written;
        UploadedContent uploaded;
        await using (var upload = await StartUploadAsync(key, cancellationToken))
        {
            written = await writeContent(upload, cancellationToken);
            uploaded = await CompleteAsync(upload, key, replaces, cancellationToken);
        }

        var visible = await ArchiveStoreRequest.SendAsync(() => FindContentAsync(path, cancellationToken), cancellationToken);
        if (visible.ETag != uploaded.ETag)
        {
            throw ReplacedMeanwhile(key);
        }

        CompletionRecord record = new(written, Convert.ToBase64String(uploaded.Md5), uploaded.Bytes, uploaded.ETag);
        await ArchiveStoreRequest.SendAsync(
            () => store.PutObjectAsync(RequestFor(path, record), cancellationToken),
            cancellationToken);
        return record;
    }

    private static async Task<UploadedContent> CompleteAsync(
        S3UploadStream upload,
        string key,
        ContentVersion replaces,
        CancellationToken cancellationToken)
    {
        try
        {
            return await upload.CompleteAsync(replaces, cancellationToken);
        }
        catch (AmazonS3Exception exception) when (exception.StatusCode == HttpStatusCode.PreconditionFailed)
        {
            throw ReplacedMeanwhile(key, exception);
        }
    }

    private static IOException ReplacedMeanwhile(string key, Exception? cause = null) =>
        new($"Another process replaced {key} while it was written.", cause);

    private async Task<S3UploadStream> StartUploadAsync(string key, CancellationToken cancellationToken)
    {
        try
        {
            return await S3UploadStream.StartAsync(store, bucket, key, logger, cancellationToken);
        }
        catch (AmazonS3Exception exception) when (exception.ErrorCode == "NoSuchBucket")
        {
            // Only now: limited access may not create a bucket, not even one that exists (ADR-0213).
            await CreateBucketAsync(cancellationToken);
            return await S3UploadStream.StartAsync(store, bucket, key, logger, cancellationToken);
        }
    }

    private async Task CreateBucketAsync(CancellationToken cancellationToken)
    {
        try
        {
            await ArchiveStoreRequest.SendAsync(
                () => store.PutBucketAsync(new PutBucketRequest { BucketName = bucket }, cancellationToken),
                cancellationToken);
        }
        catch (BucketAlreadyOwnedByYouException)
        {
            // Another process was faster.
        }
    }

    private async Task<Option<CompletionRecord>> FindCompleteAsync(string path, CancellationToken cancellationToken)
    {
        var (record, recordETag) = await ReadRecordAsync(path, cancellationToken);
        var content = await FindContentAsync(path, cancellationToken);

        // Content cut off on the store's disk keeps its ETag.
        if (content.Bytes != record.Bytes)
        {
            return Option<CompletionRecord>.None;
        }

        if (record.Names(content.ETag))
        {
            return Option<CompletionRecord>.Some(record);
        }

        // The ETag may have changed without the content, which may be the only copy left. Only the MD5 can tell.
        var (md5, etag) = await ReadBackAsync(path, cancellationToken);
        if (md5 != record.Md5)
        {
            return Option<CompletionRecord>.None;
        }

        if (string.IsNullOrEmpty(etag))
        {
            return Option<CompletionRecord>.Some(record);
        }

        var renewed = record with { ETag = etag };
        await RenewAsync(path, renewed, recordETag, cancellationToken);
        return Option<CompletionRecord>.Some(renewed);
    }

    private async Task<(CompletionRecord Record, string ETag)> ReadRecordAsync(
        string path,
        CancellationToken cancellationToken)
    {
        GetObjectRequest request = new() { BucketName = bucket, Key = RecordKey(path) };
        using var found = await store.GetObjectAsync(request, cancellationToken);

        // The client's own timeout ends with the headers of an answer.
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        patience.CancelAfter(ReadPatience);
        var record = await JsonSerializer.DeserializeAsync<CompletionRecord>(
            found.ResponseStream,
            cancellationToken: patience.Token);
        return (record ?? throw new JsonException($"{request.Key} is empty."), found.ETag);
    }

    private async Task<StoredContent> FindContentAsync(string path, CancellationToken cancellationToken)
    {
        GetObjectMetadataRequest request = new() { BucketName = bucket, Key = ContentKey(path) };
        var found = await store.GetObjectMetadataAsync(request, cancellationToken);
        return new StoredContent(found.ETag, found.ContentLength);
    }

    private async Task<(string Md5, string? ETag)> ReadBackAsync(string path, CancellationToken cancellationToken)
    {
        GetObjectRequest request = new() { BucketName = bucket, Key = ContentKey(path) };
        using var found = await store.GetObjectAsync(request, cancellationToken);
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
#pragma warning disable CA5351, S4790 // An integrity check, not a security primitive.
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
#pragma warning restore CA5351, S4790
        var buffer = ArrayPool<byte>.Shared.Rent(ReadBufferBytes);
        try
        {
            int count;
            do
            {
                patience.CancelAfter(ReadPatience);
                count = await found.ResponseStream.ReadAsync(buffer, patience.Token);
                hash.AppendData(buffer, 0, count);
            }
            while (count > 0);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        return (Convert.ToBase64String(hash.GetHashAndReset()), found.ETag);
    }

    private async Task RenewAsync(
        string path,
        CompletionRecord record,
        string replacedETag,
        CancellationToken cancellationToken)
    {
        var request = RequestFor(path, record);
        request.IfMatch = replacedETag;
        try
        {
            await store.PutObjectAsync(request, cancellationToken);
        }
        catch (AmazonS3Exception exception) when (exception.StatusCode == HttpStatusCode.PreconditionFailed)
        {
            // Another process has written a newer record, which stays.
        }
    }

    private PutObjectRequest RequestFor(string path, CompletionRecord record) => new()
    {
        BucketName = bucket,
        Key = RecordKey(path),
        ContentType = "application/json",
        ContentBody = JsonSerializer.Serialize(record),
    };
}
