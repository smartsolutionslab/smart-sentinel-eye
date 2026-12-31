using System.Buffers;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using SmartSentinelEye.EventIngestion.Application.Retention;
using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Retention;

/// <summary>
/// One gzipped NDJSON object per fab and day, and a completion record beside it, written last.
/// A day counts only while the two belong together (ADR-0213).
/// </summary>
public sealed class S3EventDayArchive(IAmazonS3 store, ILogger<S3EventDayArchive> logger) : IEventDayArchive
{
    public const string BucketName = "event-archive";

    private const int ReadBufferBytes = 128 * 1024;

    /// <summary>How long the store may send nothing while content is read back.</summary>
    public TimeSpan ReadPatience { get; init; } = TimeSpan.FromMinutes(2);

    public async Task<Option<long>> RecordedCountAsync(EventDay day, CancellationToken cancellationToken)
    {
        Ensure.That(day).IsNotNull();

        // A missing object is an answer here, not a failed request to show in the traces.
        using var suppressed = SuppressInstrumentationScope.Begin();
        try
        {
            return await FindCountAsync(day, cancellationToken);
        }
        catch (AmazonS3Exception exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            return Option<long>.None;
        }
        catch (Exception exception) when (exception is IOException || IsUnreachable(exception, cancellationToken))
        {
            throw new EventArchiveUnreachableException(exception);
        }
    }

    public async Task<long> WriteAsync(
        EventDay day,
        IAsyncEnumerable<ArchivedEvent> events,
        CancellationToken cancellationToken)
    {
        Ensure.That(day).IsNotNull();
        Ensure.That(events).IsNotNull();

        await using var enumerator = events.GetAsyncEnumerator(cancellationToken);
        if (!await enumerator.MoveNextAsync())
        {
            return 0;
        }

        try
        {
            return await WriteDayAsync(day, enumerator, cancellationToken);
        }
        catch (Exception exception) when (IsUnreachable(exception, cancellationToken))
        {
            throw new EventArchiveUnreachableException(exception);
        }
    }

    public EventArchiveLocation LocationOf(EventMonth month)
    {
        Ensure.That(month).IsNotNull();

        return new EventArchiveLocation(BucketName, MonthPath(month.Fab, month.FirstDay));
    }

    private async Task<long> WriteDayAsync(
        EventDay day,
        IAsyncEnumerator<ArchivedEvent> events,
        CancellationToken cancellationToken)
    {
        var key = ContentKey(day);
        long written;
        UploadedContent uploaded;
        await using (var upload = await StartUploadAsync(key, cancellationToken))
        {
            written = await ArchivedEventWriter.WriteAsync(events, upload, cancellationToken);
            uploaded = await upload.CompleteAsync(cancellationToken);
        }

        if (await FindETagAsync(day, cancellationToken) != uploaded.ETag)
        {
            throw new IOException($"Another process replaced {key} while it was written.");
        }

        CompletionRecord record = new(written, Convert.ToBase64String(uploaded.Md5), uploaded.ETag);
        await store.PutObjectAsync(RequestFor(day, record), cancellationToken);
        return written;
    }

    private async Task<S3UploadStream> StartUploadAsync(string key, CancellationToken cancellationToken)
    {
        try
        {
            return await S3UploadStream.StartAsync(store, BucketName, key, logger, cancellationToken);
        }
        catch (AmazonS3Exception exception) when (exception.ErrorCode == "NoSuchBucket")
        {
            // Only now: limited access may not create a bucket, not even one that exists (ADR-0213).
            await CreateBucketAsync(cancellationToken);
            return await S3UploadStream.StartAsync(store, BucketName, key, logger, cancellationToken);
        }
    }

    private async Task CreateBucketAsync(CancellationToken cancellationToken)
    {
        try
        {
            await store.PutBucketAsync(new PutBucketRequest { BucketName = BucketName }, cancellationToken);
        }
        catch (BucketAlreadyOwnedByYouException)
        {
            // Another process was faster.
        }
    }

    private async Task<Option<long>> FindCountAsync(EventDay day, CancellationToken cancellationToken)
    {
        var (record, recordETag) = await ReadRecordAsync(day, cancellationToken);
        if (record.Names(await FindETagAsync(day, cancellationToken)))
        {
            return Option<long>.Some(record.Events);
        }

        // The ETag may have changed without the content, which may be the only copy left. Only the MD5 can tell.
        var (md5, etag) = await ReadBackAsync(day, cancellationToken);
        if (md5 != record.Md5)
        {
            return Option<long>.None;
        }

        if (!string.IsNullOrEmpty(etag))
        {
            await RenewAsync(day, record with { ETag = etag }, recordETag, cancellationToken);
        }

        return Option<long>.Some(record.Events);
    }

    private async Task<(CompletionRecord Record, string ETag)> ReadRecordAsync(
        EventDay day,
        CancellationToken cancellationToken)
    {
        GetObjectRequest request = new() { BucketName = BucketName, Key = RecordKey(day) };
        using var found = await store.GetObjectAsync(request, cancellationToken);
        var record = await JsonSerializer.DeserializeAsync<CompletionRecord>(
            found.ResponseStream,
            cancellationToken: cancellationToken);
        return (record ?? throw new JsonException($"{request.Key} is empty."), found.ETag);
    }

    private async Task<string?> FindETagAsync(EventDay day, CancellationToken cancellationToken)
    {
        GetObjectMetadataRequest request = new() { BucketName = BucketName, Key = ContentKey(day) };
        return (await store.GetObjectMetadataAsync(request, cancellationToken)).ETag;
    }

    private async Task<(string Md5, string? ETag)> ReadBackAsync(EventDay day, CancellationToken cancellationToken)
    {
        GetObjectRequest request = new() { BucketName = BucketName, Key = ContentKey(day) };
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
        EventDay day,
        CompletionRecord record,
        string replacedETag,
        CancellationToken cancellationToken)
    {
        var request = RequestFor(day, record);
        request.IfMatch = replacedETag;
        try
        {
            await store.PutObjectAsync(request, cancellationToken);
        }
        catch (AmazonS3Exception exception) when (exception.StatusCode == HttpStatusCode.PreconditionFailed)
        {
            // Another process has written a newer record, which must stay.
        }
    }

    private static PutObjectRequest RequestFor(EventDay day, CompletionRecord record) => new()
    {
        BucketName = BucketName,
        Key = RecordKey(day),
        ContentType = "application/json",
        ContentBody = JsonSerializer.Serialize(record),
    };

    private static string ContentKey(EventDay day) => $"{DayPath(day)}.ndjson.gz";

    private static string RecordKey(EventDay day) => $"{DayPath(day)}.complete.json";

    private static string DayPath(EventDay day) =>
        string.Create(CultureInfo.InvariantCulture, $"{MonthPath(day.Fab, day.Date)}/day={day.Date:dd}");

    private static string MonthPath(FabIdentifier fab, DateOnly date) =>
        string.Create(CultureInfo.InvariantCulture, $"fab={fab.Value}/year={date:yyyy}/month={date:MM}");

    // A cancellation nobody asked for is a timeout. The source of the events may fail with an IOException of its own.
    private static bool IsUnreachable(Exception exception, CancellationToken cancellationToken) => exception switch
    {
        HttpRequestException or TimeoutException => true,
        OperationCanceledException => !cancellationToken.IsCancellationRequested,
        _ => false,
    };
}
