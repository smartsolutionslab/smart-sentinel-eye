using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using Amazon.S3;
using Microsoft.Extensions.Logging.Abstractions;
using SmartSentinelEye.EventIngestion.Application.Retention;
using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.EventIngestion.Infrastructure.Retention;
using SmartSentinelEye.Integration.Tests.Fixtures;

namespace SmartSentinelEye.Integration.Tests.EventIngestion;

/// <summary>What the archive relies on a store for: a confirmed day stays, and access can be limited.</summary>
[Collection(AspireCollection.Name)]
public sealed class EventArchiveStoreIntegrationTests : IAsyncLifetime
{
    private const string Bucket = "event-archive";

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
    public async Task A_confirmed_day_survives_that_the_store_is_killed_right_after()
    {
        S3EventDayArchive archive = new(store.Client, NullLogger<S3EventDayArchive>.Instance);
        for (var number = 1; number <= 5; number++)
        {
            var day = Day(number);
            (await archive.WriteAsync(day, Events(day, 8000), CancellationToken.None)).ShouldBe(8000);

            await container.KillAndStartAgainAsync();

            (await RecordedCountAsync(archive, day)).ShouldBe(8000, $"attempt {number}");
            (await CountLinesAsync(day)).ShouldBe(8000, $"attempt {number}");
        }
    }

    [Fact]
    public async Task A_day_restored_without_extended_attributes_still_counts()
    {
        S3EventDayArchive archive = new(store.Client, NullLogger<S3EventDayArchive>.Instance);
        (await archive.WriteAsync(Day(1), Events(Day(1), 10), CancellationToken.None)).ShouldBe(10);

        await container.DropExtendedAttributesAsync(Bucket, KeyOf(Day(1)));

        (await store.Client.GetObjectMetadataAsync(Bucket, KeyOf(Day(1)))).ETag.ShouldBeNullOrEmpty();
        (await RecordedCountAsync(archive, Day(1))).ShouldBe(10);
    }

    [Fact]
    public async Task A_day_whose_file_was_cut_off_in_the_store_does_not_count()
    {
        S3EventDayArchive archive = new(store.Client, NullLogger<S3EventDayArchive>.Instance);
        await archive.WriteAsync(Day(1), Events(Day(1), 10), CancellationToken.None);
        var before = await store.Client.GetObjectMetadataAsync(Bucket, KeyOf(Day(1)));

        await container.CutOffAsync(Bucket, KeyOf(Day(1)), bytes: 20);

        var after = await store.Client.GetObjectMetadataAsync(Bucket, KeyOf(Day(1)));
        after.ETag.ShouldBe(before.ETag);
        after.ContentLength.ShouldBe(20);
        (await RecordedCountAsync(archive, Day(1))).ShouldBeNull();
    }

    [Fact]
    public async Task Access_limited_to_the_archives_bucket_is_enough_and_reaches_nothing_else()
    {
        await store.Client.PutBucketAsync(Bucket);
        await store.Client.PutBucketAsync("audit-archive");
        await container.AddAccountAsync("events", "events-only-secret");
        await store.Client.PutBucketPolicyAsync(Bucket, """
            {"Version":"2012-10-17","Statement":[{"Effect":"Allow","Principal":{"AWS":["events"]},
             "Action":["s3:GetObject","s3:PutObject","s3:AbortMultipartUpload"],
             "Resource":["arn:aws:s3:::event-archive/fab=*"]}]}
            """);
        using ArchiveStore limited = new(container.Address, "events", "events-only-secret");
        S3EventDayArchive archive = new(limited.Client, NullLogger<S3EventDayArchive>.Instance);

        (await RecordedCountAsync(archive, Day(1))).ShouldBeNull();
        (await archive.WriteAsync(Day(1), Events(Day(1), 10), CancellationToken.None)).ShouldBe(10);
        (await RecordedCountAsync(archive, Day(1))).ShouldBe(10);

        await Should.ThrowAsync<IOException>(
            () => archive.WriteAsync(Day(2), BreaksOffAsync(Day(2)), CancellationToken.None));
        var leftOver = await store.Client.ListMultipartUploadsAsync(Bucket);
        (leftOver.MultipartUploads ?? []).ShouldBeEmpty();
        (await RecordedCountAsync(archive, Day(2))).ShouldBeNull();

        await ShouldBeRefusedAsync(() => limited.Client.DeleteObjectAsync(Bucket, KeyOf(Day(1))));
        await ShouldBeRefusedAsync(() => limited.Client.GetObjectAsync("audit-archive", "any"));
        await ShouldBeRefusedAsync(() => limited.Client.PutObjectAsync(new() { BucketName = "audit-archive", Key = "any", ContentBody = "x" }));
    }

    [Fact]
    public async Task The_archives_bucket_is_created_when_it_is_missing()
    {
        S3EventDayArchive archive = new(store.Client, NullLogger<S3EventDayArchive>.Instance);

        (await RecordedCountAsync(archive, Day(1))).ShouldBeNull();
        (await archive.WriteAsync(Day(1), Events(Day(1), 10), CancellationToken.None)).ShouldBe(10);

        (await RecordedCountAsync(archive, Day(1))).ShouldBe(10);
    }

    [Fact]
    public async Task A_part_damaged_on_its_way_is_refused_by_the_store()
    {
        await store.Client.PutBucketAsync(Bucket);
        using var damaging = store.ClientThat(damagesParts: true);
        S3EventDayArchive archive = new(damaging, NullLogger<S3EventDayArchive>.Instance);

        var failure = await Should.ThrowAsync<AmazonS3Exception>(
            () => archive.WriteAsync(Day(1), Events(Day(1), 10), CancellationToken.None));

        failure.ErrorCode.ShouldBe("BadDigest");
        (await RecordedCountAsync(archive, Day(1))).ShouldBeNull();
    }

    private static EventDay Day(int number) => new(FabIdentifier.From("munich"), new DateOnly(2024, 5, number));

    private static string KeyOf(EventDay day) =>
        string.Create(CultureInfo.InvariantCulture, $"fab=munich/year=2024/month=05/day={day.Date:dd}.ndjson.gz");

    private static IAsyncEnumerable<ArchivedEvent> Events(EventDay day, int count) =>
        Enumerable.Range(0, count)
            .Select(number => new ArchivedEvent(
                Guid.CreateVersion7(), "munich", "plc", "station-4", "Alarm", day.Start, day.Start, $$"""{"n": {{number}}}""", 0))
            .ToAsyncEnumerable();

    private static async IAsyncEnumerable<ArchivedEvent> BreaksOffAsync(EventDay day)
    {
        await foreach (var archived in Events(day, 10))
        {
            yield return archived;
        }

        throw new IOException("the source broke off");
    }

    private static async Task<long?> RecordedCountAsync(S3EventDayArchive archive, EventDay day)
    {
        var recorded = await archive.RecordedCountAsync(day, CancellationToken.None);
        return recorded.HasValue ? recorded.Value : null;
    }

    private static async Task ShouldBeRefusedAsync(Func<Task> request) =>
        (await Should.ThrowAsync<AmazonS3Exception>(request)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

    private async Task<int> CountLinesAsync(EventDay day)
    {
        using var found = await store.Client.GetObjectAsync(Bucket, KeyOf(day));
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
