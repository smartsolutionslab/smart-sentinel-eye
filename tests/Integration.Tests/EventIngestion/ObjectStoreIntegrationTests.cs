using System.Data.Common;
using System.IO;
using System.Security.Cryptography;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using SmartSentinelEye.Integration.Tests.Fixtures;

namespace SmartSentinelEye.Integration.Tests.EventIngestion;

[Collection(AspireCollection.Name)]
public sealed class ObjectStoreIntegrationTests(AspireFixture aspire)
{
    private const int PartBytes = 8 * 1024 * 1024;

    [Fact]
    public async Task An_object_sent_in_parts_is_read_back_whole_with_the_etag_of_its_confirmation()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await aspire.App.ResourceNotifications.WaitForResourceHealthyAsync("object-store", cancellationToken);
        using var store = await ClientAsync(cancellationToken);
        var bucket = $"stack-{Guid.NewGuid():N}";
        await store.PutBucketAsync(bucket, cancellationToken);
        var content = RandomNumberGenerator.GetBytes(PartBytes + 1000);

        var etag = await UploadAsync(store, bucket, "a/day", content, cancellationToken);

        using var found = await store.GetObjectAsync(bucket, "a/day", cancellationToken);
        using MemoryStream readBack = new();
        await found.ResponseStream.CopyToAsync(readBack, cancellationToken);
        readBack.ToArray().AsSpan().SequenceEqual(content).ShouldBeTrue();
        etag.ShouldNotBeNullOrEmpty();
        found.ETag.ShouldBe(etag);
    }

    private static async Task<string> UploadAsync(
        AmazonS3Client store,
        string bucket,
        string key,
        byte[] content,
        CancellationToken cancellationToken)
    {
        var upload = await store.InitiateMultipartUploadAsync(bucket, key, cancellationToken);
        List<PartETag> parts = [];
        foreach (var part in content.Chunk(PartBytes))
        {
            UploadPartRequest request = new()
            {
                BucketName = bucket,
                Key = key,
                UploadId = upload.UploadId,
                PartNumber = parts.Count + 1,
                InputStream = new MemoryStream(part),
            };
            var sent = await store.UploadPartAsync(request, cancellationToken);
            parts.Add(new PartETag(parts.Count + 1, sent.ETag));
        }

        CompleteMultipartUploadRequest completion = new()
        {
            BucketName = bucket,
            Key = key,
            UploadId = upload.UploadId,
            PartETags = parts,
        };
        return (await store.CompleteMultipartUploadAsync(completion, cancellationToken)).ETag;
    }

    private async Task<AmazonS3Client> ClientAsync(CancellationToken cancellationToken)
    {
        DbConnectionStringBuilder access = new()
        {
            ConnectionString = await aspire.App.GetConnectionStringAsync("event-archive", cancellationToken),
        };
        AmazonS3Config config = new()
        {
            ServiceURL = (string)access["Endpoint"],
            ForcePathStyle = true,
            AuthenticationRegion = "us-east-1",
        };
        return new AmazonS3Client(new BasicAWSCredentials((string)access["AccessKey"], (string)access["SecretKey"]), config);
    }
}
