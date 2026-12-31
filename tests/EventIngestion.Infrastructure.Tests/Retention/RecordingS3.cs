using System.Net;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Tests.Retention;

/// <summary>Keeps what an upload sends instead of sending it.</summary>
internal sealed class RecordingS3() : AmazonS3Client(
    new BasicAWSCredentials("access", "secret"),
    new AmazonS3Config { ServiceURL = "http://127.0.0.1:1" })
{
    public const string ETag = "\"the-etag\"";

    public List<byte[]> Parts { get; } = [];

    public List<string> PartDigests { get; } = [];

    public List<int> CompletedParts { get; } = [];

    public int Started { get; private set; }

    public int Completed { get; private set; }

    public int Aborted { get; private set; }

    public int? RefusedPart { get; init; }

    public bool RefusesAbort { get; init; }

    public bool ConnectionBreaksOnAbort { get; init; }

    public override Task<InitiateMultipartUploadResponse> InitiateMultipartUploadAsync(
        InitiateMultipartUploadRequest request,
        CancellationToken cancellationToken = default)
    {
        Started++;
        return Task.FromResult(new InitiateMultipartUploadResponse { UploadId = "upload" });
    }

    public override async Task<UploadPartResponse> UploadPartAsync(
        UploadPartRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request.PartNumber == RefusedPart)
        {
            throw new AmazonS3Exception("BadDigest") { StatusCode = HttpStatusCode.BadRequest };
        }

        using MemoryStream content = new();
        await request.InputStream.CopyToAsync(content, cancellationToken);
        Parts.Add(content.ToArray());
        PartDigests.Add(request.MD5Digest);
        return new UploadPartResponse { ETag = $"\"part-{request.PartNumber}\"" };
    }

    public override Task<CompleteMultipartUploadResponse> CompleteMultipartUploadAsync(
        CompleteMultipartUploadRequest request,
        CancellationToken cancellationToken = default)
    {
        Completed++;
        CompletedParts.AddRange(request.PartETags.Select(part => part.PartNumber ?? 0));
        return Task.FromResult(new CompleteMultipartUploadResponse { ETag = ETag });
    }

    public override Task<AbortMultipartUploadResponse> AbortMultipartUploadAsync(
        AbortMultipartUploadRequest request,
        CancellationToken cancellationToken = default)
    {
        Aborted++;
        if (ConnectionBreaksOnAbort)
        {
            throw new IOException("connection reset");
        }

        return RefusesAbort
            ? throw new AmazonS3Exception("SlowDown") { StatusCode = HttpStatusCode.ServiceUnavailable }
            : Task.FromResult(new AbortMultipartUploadResponse());
    }
}
