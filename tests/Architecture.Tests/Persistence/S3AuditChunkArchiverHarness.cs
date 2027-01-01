using System.Data;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SmartSentinelEye.AuditObservability.Infrastructure.Archive;
using SmartSentinelEye.AuditObservability.Infrastructure.Persistence;

namespace SmartSentinelEye.Architecture.Tests.Persistence;

/// <summary>The real archiver over a store in memory and a database that answers from a table.</summary>
internal sealed record S3AuditChunkArchiverHarness(
    S3AuditChunkArchiver Archiver,
    FakeStore Store,
    RowsInterceptor Rows,
    Calls Calls) : IDisposable
{
    private const string Folder = "fab=_unscoped/year=2026/month=03/chunk-c0c0c0c00000400080000000000000aa";

    public const string ContentKey = Folder + ".ndjson.gz";
    public const string RecordKey = Folder + ".complete.json";

    public static S3AuditChunkArchiverHarness Build(Func<DataTable>? table = null, int? failOnRow = null, FakeStore? over = null)
    {
        Calls calls = new();
        FakeStore store = new(calls);
        foreach (var (key, stored) in over?.Objects ?? [])
        {
            store.Objects[key] = stored;
        }

        RowsInterceptor rows = new(calls, table ?? AuditChunkTable.TwoRows);
        var options = new DbContextOptionsBuilder<AuditObservabilityDbContext>()
            .UseNpgsql("Host=unused;Database=unused;Username=unused;Password=unused")
            .AddInterceptors(new SuppressOpenInterceptor(), rows, new MaterializationInterceptor(calls, failOnRow))
            .EnableServiceProviderCaching(false)
            .Options;
        S3AuditChunkArchiver archiver = new(store, new Factory(options, calls), new CallsLogger(calls));
        return new S3AuditChunkArchiverHarness(archiver, store, rows, calls);
    }

    public string[] StoreCalls() =>
        [.. Calls.Entries.Where(entry =>
            entry is not ("SELECT" or "row" or "tracked") && !entry.StartsWith("part", StringComparison.Ordinal))];

    public void Dispose() => Store.Dispose();

    private sealed class CallsLogger(Calls calls) : ILogger<S3AuditChunkArchiver>
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            calls.Entries.Add($"log {logLevel}: {formatter(state, exception)}");
    }
}

internal sealed record StoredObject(byte[] Content, string ETag, string ContentType);

internal sealed class FakeStore(Calls calls) : AmazonS3Client(
    new BasicAWSCredentials("access", "secret"),
    new AmazonS3Config { ServiceURL = "http://127.0.0.1:1" })
{
    private readonly List<byte> uploading = [];
    private string uploadingType = string.Empty;
    private int written;

    public Dictionary<string, StoredObject> Objects { get; } = [];

    public List<(int Bytes, bool Md5Matches)> Parts { get; } = [];

    public List<CancellationToken> PartTokens { get; } = [];

    public Exception? ProbeFailsWith { get; set; }

    public Exception? PartFailsWith { get; set; }

    public Exception? CompleteFailsWith { get; set; }

    public Exception? PutFailsWith { get; set; }

    public Action? AfterPart { get; set; }

    public Action? AfterComplete { get; set; }

    public byte[] Content => Objects[S3AuditChunkArchiverHarness.ContentKey].Content;

    public string Record => Encoding.UTF8.GetString(Objects[S3AuditChunkArchiverHarness.RecordKey].Content);

    public void ReplaceRecord(string from, string to) =>
        Objects[S3AuditChunkArchiverHarness.RecordKey] = Objects[S3AuditChunkArchiverHarness.RecordKey] with
        {
            Content = Encoding.UTF8.GetBytes(Record.Replace(from, to, StringComparison.Ordinal)),
        };

    public override Task<InitiateMultipartUploadResponse> InitiateMultipartUploadAsync(
        InitiateMultipartUploadRequest request,
        CancellationToken cancellationToken = default)
    {
        calls.Entries.Add($"start {request.BucketName}/{request.Key}");
        uploading.Clear();
        uploadingType = request.ContentType;
        return Task.FromResult(new InitiateMultipartUploadResponse { UploadId = "upload" });
    }

    public override async Task<UploadPartResponse> UploadPartAsync(
        UploadPartRequest request,
        CancellationToken cancellationToken = default)
    {
        calls.Entries.Add($"part {request.PartNumber}");
        PartTokens.Add(cancellationToken);
        using MemoryStream copy = new();
        await request.InputStream.CopyToAsync(copy, CancellationToken.None);
        var content = copy.ToArray();
        Parts.Add((content.Length, Md5Of(content) == request.MD5Digest));
        uploading.AddRange(content);
        AfterPart?.Invoke();
        return PartFailsWith is null
            ? new UploadPartResponse { ETag = $"\"part-{request.PartNumber}\"" }
            : throw PartFailsWith;
    }

    public override Task<CompleteMultipartUploadResponse> CompleteMultipartUploadAsync(
        CompleteMultipartUploadRequest request,
        CancellationToken cancellationToken = default)
    {
        calls.Entries.Add("complete");
        if (CompleteFailsWith is not null)
        {
            throw CompleteFailsWith;
        }

        StoredObject stored = new([.. uploading], $"\"etag-{++written}\"", uploadingType);
        Objects[request.Key] = stored;
        AfterComplete?.Invoke();
        return Task.FromResult(new CompleteMultipartUploadResponse { ETag = stored.ETag });
    }

    public override Task<AbortMultipartUploadResponse> AbortMultipartUploadAsync(
        AbortMultipartUploadRequest request,
        CancellationToken cancellationToken = default)
    {
        calls.Entries.Add("abort");
        return Task.FromResult(new AbortMultipartUploadResponse());
    }

    public override Task<GetObjectMetadataResponse> GetObjectMetadataAsync(
        GetObjectMetadataRequest request,
        CancellationToken cancellationToken = default)
    {
        calls.Entries.Add($"head {request.BucketName}/{request.Key}");
        if (ProbeFailsWith is not null)
        {
            throw ProbeFailsWith;
        }

        var found = Find(request.Key);
        return Task.FromResult(new GetObjectMetadataResponse { ETag = found.ETag, ContentLength = found.Content.Length });
    }

    public override Task<GetObjectResponse> GetObjectAsync(
        GetObjectRequest request,
        CancellationToken cancellationToken = default)
    {
        calls.Entries.Add($"get {request.BucketName}/{request.Key}");
        if (ProbeFailsWith is not null)
        {
            throw ProbeFailsWith;
        }

        var found = Find(request.Key);
        return Task.FromResult(new GetObjectResponse { ETag = found.ETag, ResponseStream = new MemoryStream(found.Content) });
    }

    public override Task<PutObjectResponse> PutObjectAsync(
        PutObjectRequest request,
        CancellationToken cancellationToken = default)
    {
        calls.Entries.Add($"put {request.BucketName}/{request.Key}");
        if (PutFailsWith is not null)
        {
            throw PutFailsWith;
        }

        StoredObject stored = new(Encoding.UTF8.GetBytes(request.ContentBody), $"\"etag-{++written}\"", request.ContentType);
        Objects[request.Key] = stored;
        return Task.FromResult(new PutObjectResponse { ETag = stored.ETag });
    }

    private static string Md5Of(byte[] content) =>
#pragma warning disable CA5351
        Convert.ToBase64String(MD5.HashData(content));
#pragma warning restore CA5351

    private StoredObject Find(string key) => Objects.TryGetValue(key, out var found)
        ? found
        : throw new AmazonS3Exception("no such key") { ErrorCode = "NoSuchKey", StatusCode = HttpStatusCode.NotFound };
}
