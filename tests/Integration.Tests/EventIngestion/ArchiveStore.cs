using System.Data.Common;
using System.IO;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;

namespace SmartSentinelEye.Integration.Tests.EventIngestion;

/// <summary>An S3 store as a test reaches it, with full or limited access.</summary>
internal sealed class ArchiveStore(string address, string accessKey, string secretKey) : IDisposable
{
    public AmazonS3Client Client { get; } = new(new BasicAWSCredentials(accessKey, secretKey), ConfigFor(address));

    public static ArchiveStore From(string? connectionString)
    {
        DbConnectionStringBuilder access = new() { ConnectionString = connectionString };
        return new ArchiveStore((string)access["Endpoint"], (string)access["AccessKey"], (string)access["SecretKey"]);
    }

    public async Task EnsureBucketAsync(string name)
    {
        try
        {
            await Client.PutBucketAsync(name);
        }
        catch (BucketAlreadyOwnedByYouException)
        {
            // Another test was first.
        }
    }

    /// <summary>A client that counts reads of content and lets something happen first, once.</summary>
    public WatchedClient ClientThat(
        Func<Task>? afterCompletion = null,
        Func<Task>? beforePut = null,
        bool damagesParts = false) =>
        new(new BasicAWSCredentials(accessKey, secretKey), ConfigFor(address), afterCompletion, beforePut)
        {
            DamagesParts = damagesParts,
        };

    public void Dispose() => Client.Dispose();

    private static AmazonS3Config ConfigFor(string address) => new()
    {
        ServiceURL = address,
        ForcePathStyle = true,
        AuthenticationRegion = "us-east-1",
        Timeout = TimeSpan.FromMinutes(1),
    };

    internal sealed class WatchedClient(
        AWSCredentials credentials,
        AmazonS3Config config,
        Func<Task>? afterCompletion,
        Func<Task>? beforePut) : AmazonS3Client(credentials, config)
    {
        private Func<Task>? afterCompletion = afterCompletion;
        private Func<Task>? beforePut = beforePut;

        public int ContentReads { get; private set; }

        public bool DamagesParts { get; init; }

        public override Task<UploadPartResponse> UploadPartAsync(
            UploadPartRequest request,
            CancellationToken cancellationToken = default)
        {
            if (DamagesParts)
            {
                request.InputStream = new MemoryStream(new byte[request.PartSize ?? 0]);
            }

            return base.UploadPartAsync(request, cancellationToken);
        }

        public override async Task<CompleteMultipartUploadResponse> CompleteMultipartUploadAsync(
            CompleteMultipartUploadRequest request,
            CancellationToken cancellationToken = default)
        {
            var completed = await base.CompleteMultipartUploadAsync(request, cancellationToken);
            await (Interlocked.Exchange(ref afterCompletion, null)?.Invoke() ?? Task.CompletedTask);
            return completed;
        }

        public override async Task<PutObjectResponse> PutObjectAsync(
            PutObjectRequest request,
            CancellationToken cancellationToken = default)
        {
            await (Interlocked.Exchange(ref beforePut, null)?.Invoke() ?? Task.CompletedTask);
            return await base.PutObjectAsync(request, cancellationToken);
        }

        public override Task<GetObjectResponse> GetObjectAsync(
            GetObjectRequest request,
            CancellationToken cancellationToken = default)
        {
            if (request.Key.EndsWith(".ndjson.gz", StringComparison.Ordinal))
            {
                ContentReads++;
            }

            return base.GetObjectAsync(request, cancellationToken);
        }
    }
}
