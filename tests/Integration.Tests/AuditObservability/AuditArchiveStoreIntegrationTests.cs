using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using Amazon.S3;
using Microsoft.Extensions.Logging.Abstractions;
using SmartSentinelEye.AuditObservability.Application.Retention;
using SmartSentinelEye.AuditObservability.Infrastructure.Archive;
using SmartSentinelEye.Integration.Tests.EventIngestion;
using SmartSentinelEye.Integration.Tests.Fixtures;

namespace SmartSentinelEye.Integration.Tests.AuditObservability;

/// <summary>What the audit archive relies on a store for. The chunk leaves the database right after.</summary>
[Collection(AspireCollection.Name)]
public sealed class AuditArchiveStoreIntegrationTests : IAsyncLifetime
{
    private const string Bucket = "audit-archive";

    private StoreContainer container = null!;
    private ArchiveStore store = null!;

    public async ValueTask InitializeAsync()
    {
        container = await StoreContainer.StartAsync();
        store = new ArchiveStore(container.Address, StoreContainer.AccessKey, StoreContainer.SecretKey);
    }

    public async ValueTask DisposeAsync()
    {
        store.Dispose();
        await container.DisposeAsync();
    }

    [Fact]
    public async Task A_confirmed_chunk_survives_that_the_store_is_killed_right_after()
    {
        for (var month = 1; month <= 5; month++)
        {
            var chunk = Chunk(month);
            AuditRowsInMemory rows = new(8000, chunk.OccurredFrom);
            (await ArchiveAsync(store.Client, rows, chunk)).ShouldNotBeNull().AlreadyArchived.ShouldBeFalse();

            await container.KillAndStartAgainAsync();

            (await ArchiveAsync(store.Client, rows, chunk)).ShouldNotBeNull().AlreadyArchived.ShouldBeTrue($"attempt {month}");
            (await CountLinesAsync(chunk)).ShouldBe(8000, $"attempt {month}");
        }
    }

    [Fact]
    public async Task A_chunk_without_rows_can_be_read_back()
    {
        var chunk = Chunk(1);

        (await ArchiveAsync(store.Client, new AuditRowsInMemory(0, chunk.OccurredFrom), chunk)).ShouldNotBeNull();

        (await CountLinesAsync(chunk)).ShouldBe(0);
    }

    [Fact]
    public async Task A_chunk_whose_file_was_cut_off_in_the_store_is_written_again()
    {
        var chunk = Chunk(1);
        AuditRowsInMemory rows = new(10, chunk.OccurredFrom);
        (await ArchiveAsync(store.Client, rows, chunk)).ShouldNotBeNull();
        await container.CutOffAsync(Bucket, KeyOf(chunk), bytes: 20);

        (await ArchiveAsync(store.Client, rows, chunk)).ShouldNotBeNull().AlreadyArchived.ShouldBeFalse();

        (await CountLinesAsync(chunk)).ShouldBe(10);
    }

    [Fact]
    public async Task A_chunk_without_its_completion_record_is_written_again()
    {
        var chunk = Chunk(1);
        AuditRowsInMemory rows = new(10, chunk.OccurredFrom);
        (await ArchiveAsync(store.Client, rows, chunk)).ShouldNotBeNull();
        await store.Client.DeleteObjectAsync(Bucket, RecordKeyOf(chunk));

        (await ArchiveAsync(store.Client, rows, chunk)).ShouldNotBeNull().AlreadyArchived.ShouldBeFalse();

        (await store.Client.GetObjectMetadataAsync(Bucket, RecordKeyOf(chunk))).ContentLength.ShouldBeGreaterThan(0);
    }

    [Fact]
    public async Task An_archive_with_more_rows_than_the_database_is_not_touched()
    {
        var chunk = Chunk(1);
        (await ArchiveAsync(store.Client, new AuditRowsInMemory(10, chunk.OccurredFrom), chunk)).ShouldNotBeNull();
        var before = await store.Client.GetObjectMetadataAsync(Bucket, KeyOf(chunk));

        (await ArchiveAsync(store.Client, new AuditRowsInMemory(4, chunk.OccurredFrom), chunk)).ShouldBeNull();

        var after = await store.Client.GetObjectMetadataAsync(Bucket, KeyOf(chunk));
        (after.ETag, after.LastModified).ShouldBe((before.ETag, before.LastModified));
        (await CountLinesAsync(chunk)).ShouldBe(10);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(5)]
    public async Task A_slow_upload_does_not_replace_what_another_process_has_archived_meanwhile(int? before)
    {
        var chunk = Chunk(1);
        if (before is { } count)
        {
            (await ArchiveAsync(store.Client, new AuditRowsInMemory(count, chunk.OccurredFrom), chunk)).ShouldNotBeNull();
        }

        AuditRowsInMemory meanwhile = new(11, chunk.OccurredFrom);
        AuditRowsInMemory slow = new(10, chunk.OccurredFrom)
        {
            BeforeRows = async () => (await ArchiveAsync(store.Client, meanwhile, chunk)).ShouldNotBeNull(),
        };

        await Should.ThrowAsync<IOException>(() => ArchiveAsync(store.Client, slow, chunk));

        (await CountLinesAsync(chunk)).ShouldBe(11);
        (await ArchiveAsync(store.Client, meanwhile, chunk)).ShouldNotBeNull().AlreadyArchived.ShouldBeTrue();
    }

    [Fact]
    public async Task Access_limited_to_the_archives_bucket_is_enough_and_reaches_nothing_else()
    {
        await store.Client.PutBucketAsync(Bucket);
        await store.Client.PutBucketAsync("event-archive");
        await container.AddAccountAsync("audit", "audit-only-secret");
        await store.Client.PutBucketPolicyAsync(Bucket, """
            {"Version":"2012-10-17","Statement":[{"Effect":"Allow","Principal":{"AWS":["audit"]},
             "Action":["s3:GetObject","s3:PutObject","s3:AbortMultipartUpload"],
             "Resource":["arn:aws:s3:::audit-archive/fab=*"]}]}
            """);
        using ArchiveStore limited = new(container.Address, "audit", "audit-only-secret");
        var chunk = Chunk(1);
        AuditRowsInMemory rows = new(10, chunk.OccurredFrom);

        (await ArchiveAsync(limited.Client, rows, chunk)).ShouldNotBeNull().AlreadyArchived.ShouldBeFalse();
        (await ArchiveAsync(limited.Client, rows, chunk)).ShouldNotBeNull().AlreadyArchived.ShouldBeTrue();

        await ShouldBeRefusedAsync(() => limited.Client.DeleteObjectAsync(Bucket, KeyOf(chunk)));
        await ShouldBeRefusedAsync(
            () => limited.Client.PutObjectAsync(new() { BucketName = Bucket, Key = "kept/any", ContentBody = "x" }));
        await ShouldBeRefusedAsync(() => limited.Client.GetObjectAsync("event-archive", "any"));
        await ShouldBeRefusedAsync(
            () => limited.Client.PutObjectAsync(new() { BucketName = "event-archive", Key = "any", ContentBody = "x" }));
    }

    private static AuditChunk Chunk(int month)
    {
        DateTimeOffset from = new(2024, month, 1, 0, 0, 0, TimeSpan.Zero);
        return new AuditChunk(Guid.CreateVersion7(), from, from.AddMonths(1));
    }

    private static string KeyOf(AuditChunk chunk) => $"{PathOf(chunk)}.ndjson.gz";

    private static string RecordKeyOf(AuditChunk chunk) => $"{PathOf(chunk)}.complete.json";

    private static string PathOf(AuditChunk chunk) => string.Create(
        CultureInfo.InvariantCulture,
        $"fab=_unscoped/year=2024/month={chunk.OccurredFrom:MM}/chunk-{chunk.ChunkIdentifier:N}");

    private static async Task<ChunkArchiveResult?> ArchiveAsync(IAmazonS3 client, AuditRowsInMemory rows, AuditChunk chunk)
    {
        S3AuditChunkArchiver archiver = new(client, rows, NullLogger<S3AuditChunkArchiver>.Instance);
        var result = await archiver.ArchiveChunkAsync(chunk, TestContext.Current.CancellationToken);
        return result.HasValue ? result.Value : null;
    }

    private static async Task ShouldBeRefusedAsync(Func<Task> request) =>
        (await Should.ThrowAsync<AmazonS3Exception>(request)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

    private async Task<int> CountLinesAsync(AuditChunk chunk)
    {
        using var found = await store.Client.GetObjectAsync(Bucket, KeyOf(chunk));
        await using GZipStream gzip = new(found.ResponseStream, CompressionMode.Decompress);
        using StreamReader reader = new(gzip);
        var lines = 0;
        while (await reader.ReadLineAsync() is not null)
        {
            lines++;
        }

        return lines;
    }
}
