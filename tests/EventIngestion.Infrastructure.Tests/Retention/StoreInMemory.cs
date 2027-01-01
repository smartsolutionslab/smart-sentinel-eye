using System.Net;
using System.Security.Cryptography;
using System.Text;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Tests.Retention;

/// <summary>Keeps objects in memory and notes what it is asked for, in order.</summary>
internal sealed class StoreInMemory() : AmazonS3Client(
    new BasicAWSCredentials("access", "secret"),
    new AmazonS3Config { ServiceURL = "http://127.0.0.1:1" })
{
    private readonly Dictionary<string, StoredObject> objects = [];
    private readonly List<byte> uploading = [];
    private int written;

    public List<string> Requests { get; } = [];

    public bool BucketMissing { get; set; }

    public byte[] ContentOf(string key) => objects[key].Content;

    public string TextOf(string key) => Encoding.UTF8.GetString(ContentOf(key));

    public void Put(string key, byte[] content, string? etag) => objects[key] = new StoredObject(content, etag);

    public void Remove(string key) => objects.Remove(key);

    public override Task<PutBucketResponse> PutBucketAsync(
        PutBucketRequest request,
        CancellationToken cancellationToken = default)
    {
        Requests.Add($"create {request.BucketName}");
        BucketMissing = false;
        return Task.FromResult(new PutBucketResponse());
    }

    public override Task<InitiateMultipartUploadResponse> InitiateMultipartUploadAsync(
        InitiateMultipartUploadRequest request,
        CancellationToken cancellationToken = default)
    {
        Requests.Add($"start {request.BucketName}/{request.Key} {request.ContentType}");
        if (BucketMissing)
        {
            throw new AmazonS3Exception("no bucket") { ErrorCode = "NoSuchBucket", StatusCode = HttpStatusCode.NotFound };
        }

        uploading.Clear();
        return Task.FromResult(new InitiateMultipartUploadResponse { UploadId = "upload" });
    }

    public override async Task<UploadPartResponse> UploadPartAsync(
        UploadPartRequest request,
        CancellationToken cancellationToken = default)
    {
        Requests.Add($"part {request.PartNumber}");
        using MemoryStream content = new();
        await request.InputStream.CopyToAsync(content, cancellationToken);
        uploading.AddRange(content.ToArray());
        return new UploadPartResponse { ETag = $"\"part-{request.PartNumber}\"" };
    }

    public override Task<CompleteMultipartUploadResponse> CompleteMultipartUploadAsync(
        CompleteMultipartUploadRequest request,
        CancellationToken cancellationToken = default)
    {
        Requests.Add("complete");
        StoredObject stored = new([.. uploading], NextETag());
        objects[request.Key] = stored;
        return Task.FromResult(new CompleteMultipartUploadResponse { ETag = stored.ETag });
    }

    public override Task<AbortMultipartUploadResponse> AbortMultipartUploadAsync(
        AbortMultipartUploadRequest request,
        CancellationToken cancellationToken = default)
    {
        Requests.Add("abort");
        return Task.FromResult(new AbortMultipartUploadResponse());
    }

    public override Task<GetObjectMetadataResponse> GetObjectMetadataAsync(
        GetObjectMetadataRequest request,
        CancellationToken cancellationToken = default)
    {
        Requests.Add($"head {request.BucketName}/{request.Key}");
        var found = Find(request.Key);
        return Task.FromResult(new GetObjectMetadataResponse { ETag = found.ETag, ContentLength = found.Content.Length });
    }

    public override Task<GetObjectResponse> GetObjectAsync(
        GetObjectRequest request,
        CancellationToken cancellationToken = default)
    {
        Requests.Add($"get {request.BucketName}/{request.Key}");
        var found = Find(request.Key);
        return Task.FromResult(new GetObjectResponse
        {
            ETag = found.ETag,
            ResponseStream = new MemoryStream(found.Content),
        });
    }

    public override Task<PutObjectResponse> PutObjectAsync(
        PutObjectRequest request,
        CancellationToken cancellationToken = default)
    {
        Requests.Add($"put {request.BucketName}/{request.Key} {request.ContentType} if {request.IfMatch ?? "any"}");
        StoredObject stored = new(Encoding.UTF8.GetBytes(request.ContentBody), NextETag());
        objects[request.Key] = stored;
        return Task.FromResult(new PutObjectResponse { ETag = stored.ETag });
    }

    public static string Md5Of(byte[] content) =>
#pragma warning disable CA5351
        Convert.ToBase64String(MD5.HashData(content));
#pragma warning restore CA5351

    private StoredObject Find(string key) => objects.TryGetValue(key, out var found)
        ? found
        : throw new AmazonS3Exception("no such key") { ErrorCode = "NoSuchKey", StatusCode = HttpStatusCode.NotFound };

    private string NextETag() => $"\"etag-{++written}\"";

    private sealed record StoredObject(byte[] Content, string? ETag);
}
