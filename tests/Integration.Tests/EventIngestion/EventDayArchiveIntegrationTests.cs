using System.IO;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SmartSentinelEye.EventIngestion.Application.Retention;
using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.EventIngestion.Infrastructure.Persistence;
using SmartSentinelEye.EventIngestion.Infrastructure.Retention;
using SmartSentinelEye.Integration.Tests.Fixtures;

namespace SmartSentinelEye.Integration.Tests.EventIngestion;

/// <summary>
/// One day of events on its way from the real Postgres to the real archive store.
/// Every test has a fab of its own and removes its partitions again.
/// </summary>
[Collection(AspireCollection.Name)]
public sealed class EventDayArchiveIntegrationTests(AspireFixture aspire) : IAsyncLifetime
{
    private const string Bucket = "event-archive";

    private static readonly DateOnly Date = new(2024, 5, 17);

    private readonly string fab = $"t3732{Guid.NewGuid():N}"[..14];
    private EventMonthRetentionPause pause = null!;
    private ArchiveStore store = null!;

    private EventDay Day => new(FabIdentifier.From(fab), Date);

    private string ContentKey => $"fab={fab}/year=2024/month=05/day=17.ndjson.gz";

    private string RecordKey => $"fab={fab}/year=2024/month=05/day=17.complete.json";

    public async ValueTask InitializeAsync()
    {
        pause = await EventMonthRetentionPause.StartAsync(aspire);
        await aspire.App.ResourceNotifications.WaitForResourceHealthyAsync("object-store");
        store = ArchiveStore.From(await aspire.App.GetConnectionStringAsync("event-archive"));
        await store.EnsureBucketAsync(Bucket);
        await ExecuteAsync(
            $"CREATE TABLE \"events_{fab}\" PARTITION OF events FOR VALUES IN ('{fab}') PARTITION BY RANGE (ingested_at)");
        await ExecuteAsync(
            $"CREATE TABLE \"events_{fab}_202405\" PARTITION OF \"events_{fab}\" "
            + "FOR VALUES FROM ('2024-05-01 00:00:00+00') TO ('2024-06-01 00:00:00+00')");
    }

    public async ValueTask DisposeAsync()
    {
        await ExecuteAsync($"DROP TABLE IF EXISTS \"events_{fab}\" CASCADE");
        await pause.DisposeAsync();
        store.Dispose();
    }

    [Fact]
    public async Task An_archived_event_equals_the_stored_one_in_every_field()
    {
        var identifier = Guid.CreateVersion7();
        const string payload = """{"note": "Müller – 温度 \"hoch\"\n🚨", "value": 1.10, "large": 123456789012345678901234567890, "nested": {"a": [1, null, true]}}""";
        await InsertAsync(identifier, "plc", "station-4", "Alarm", Day.Start.AddHours(9), Day.Start.AddTicks(12_345_670), payload, 3);

        (await ArchiveAsync()).ShouldBe(1);

        var archived = (await ReadArchiveAsync()).ShouldHaveSingleItem();
        archived["EventIdentifier"]!.GetValue<Guid>().ShouldBe(identifier);
        archived["Fab"]!.GetValue<string>().ShouldBe(fab);
        archived["Source"]!.GetValue<string>().ShouldBe("plc");
        archived["Device"]!.GetValue<string>().ShouldBe("station-4");
        archived["Kind"]!.GetValue<string>().ShouldBe("Alarm");
        archived["OccurredAt"]!.GetValue<DateTimeOffset>().ShouldBe(Day.Start.AddHours(9));
        archived["IngestedAt"]!.GetValue<DateTimeOffset>().ShouldBe(Day.Start.AddTicks(12_345_670));
        archived["Version"]!.GetValue<long>().ShouldBe(3);
        JsonNode.DeepEquals(archived["Payload"], JsonNode.Parse(payload)).ShouldBeTrue(archived["Payload"]!.ToJsonString());
        archived["Payload"]!["large"]!.ToJsonString().ShouldBe("123456789012345678901234567890");
        archived["Payload"]!["value"]!.ToJsonString().ShouldBe("1.10");
    }

    [Fact]
    public async Task A_busy_day_is_archived_with_each_event_once_even_where_many_arrived_at_the_same_instant()
    {
        const int events = 12_000;
        await using (var context = await aspire.CreateEventIngestionDbContextAsync())
        {
            await context.Database.ExecuteSqlAsync($$"""
                INSERT INTO events (event_id, fab_id, source, device_id, kind, occurred_at, ingested_at, payload, version)
                SELECT gen_random_uuid(), {{fab}}, 'plc', 'station-4', 'Busy', {{Day.Start}},
                       {{Day.Start}} + (n / 7000) * interval '1 hour', '{}'::jsonb, 0
                FROM generate_series(1, {{events}}) AS n
                """);
        }

        (await ArchiveAsync()).ShouldBe(events);

        var archived = await ReadArchiveAsync();
        archived.Select(row => row["EventIdentifier"]!.GetValue<Guid>()).Distinct().Count().ShouldBe(events);
        archived.Count.ShouldBe(events);
        (await RecordedCountAsync()).ShouldBe(events);
        (await CountAsync()).ShouldBe(events);
    }

    [Fact]
    public async Task A_day_ends_where_the_next_one_begins()
    {
        await InsertMinimalAsync(Day.Start.AddTicks(-10));
        await InsertMinimalAsync(Day.Start);
        await InsertMinimalAsync(Day.End.AddTicks(-10));
        await InsertMinimalAsync(Day.End);

        (await ArchiveAsync()).ShouldBe(2);

        (await ReadArchiveAsync()).Select(row => row["IngestedAt"]!.GetValue<DateTimeOffset>())
            .ShouldBe([Day.Start, Day.End.AddTicks(-10)]);
        (await CountAsync()).ShouldBe(2);
    }

    [Fact]
    public async Task A_day_without_events_leaves_nothing_in_the_archive()
    {
        (await ArchiveAsync()).ShouldBe(0);

        (await RecordedCountAsync()).ShouldBeNull();
        (await store.Client.ListObjectsV2Async(new ListObjectsV2Request { BucketName = Bucket, Prefix = $"fab={fab}/" }))
            .KeyCount.ShouldBe(0);
    }

    [Fact]
    public async Task An_archive_without_its_number_of_events_counts_as_missing_and_is_replaced()
    {
        await InsertMinimalAsync(Day.Start.AddHours(1));
        await ArchiveAsync();
        await PutContentAsync("half a day"u8.ToArray());

        (await RecordedCountAsync()).ShouldBeNull();
        await ArchiveAsync();

        (await RecordedCountAsync()).ShouldBe(1);
        (await ReadArchiveAsync()).Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_write_that_breaks_off_leaves_no_complete_day()
    {
        S3EventDayArchive archive = new(store.Client, NullLogger<S3EventDayArchive>.Instance);
        await Should.ThrowAsync<IOException>(
            () => archive.WriteAsync(Day, BreakingOffAsync(TestContext.Current.CancellationToken), TestContext.Current.CancellationToken));

        (await RecordedCountAsync()).ShouldBeNull();
    }

    [Fact]
    public async Task A_rewrite_that_breaks_off_leaves_the_day_archived_before()
    {
        await InsertMinimalAsync(Day.Start.AddHours(1));
        await ArchiveAsync();

        S3EventDayArchive archive = new(store.Client, NullLogger<S3EventDayArchive>.Instance);
        await Should.ThrowAsync<IOException>(
            () => archive.WriteAsync(Day, BreakingOffAsync(TestContext.Current.CancellationToken), TestContext.Current.CancellationToken));

        (await RecordedCountAsync()).ShouldBe(1);
        (await ReadArchiveAsync()).Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_day_another_process_starts_to_rewrite_is_not_recorded_as_complete()
    {
        await InsertMinimalAsync(Day.Start.AddHours(1));
        using var interrupted = store.ClientThat(afterCompletion: () => PutContentAsync("another process"u8.ToArray()));
        await using var context = await aspire.CreateEventIngestionDbContextAsync();
        S3EventDayArchive archive = new(interrupted, NullLogger<S3EventDayArchive>.Instance);

        var thrown = await Record.ExceptionAsync(
            () => archive.WriteAsync(Day, Read(context, CancellationToken.None), CancellationToken.None));

        (await RecordedCountAsync()).ShouldBeNull();
        thrown.ShouldBeOfType<IOException>();
    }

    [Fact]
    public async Task Content_without_its_completion_record_does_not_count()
    {
        await InsertMinimalAsync(Day.Start.AddHours(1));
        await ArchiveAsync();
        (await RecordedCountAsync()).ShouldBe(1);

        await store.Client.DeleteObjectAsync(Bucket, RecordKey);

        (await RecordedCountAsync()).ShouldBeNull();
    }

    [Fact]
    public async Task A_completion_record_without_its_content_does_not_count()
    {
        await InsertMinimalAsync(Day.Start.AddHours(1));
        await ArchiveAsync();
        (await RecordedCountAsync()).ShouldBe(1);

        await store.Client.DeleteObjectAsync(Bucket, ContentKey);

        (await RecordedCountAsync()).ShouldBeNull();
    }

    [Fact]
    public async Task Unchanged_content_with_another_etag_counts_and_is_read_back_only_once()
    {
        await InsertMinimalAsync(Day.Start.AddHours(1));
        await ArchiveAsync();
        var before = await ETagAsync();
        await PutContentAsync(await ReadBytesAsync());
        (await ETagAsync()).ShouldNotBe(before);
        using var counting = store.ClientThat();
        S3EventDayArchive archive = new(counting, NullLogger<S3EventDayArchive>.Instance);

        (await archive.RecordedCountAsync(Day, CancellationToken.None)).GetOrDefault(0).ShouldBe(1);
        counting.ContentReads.ShouldBe(1);

        (await archive.RecordedCountAsync(Day, CancellationToken.None)).GetOrDefault(0).ShouldBe(1);
        counting.ContentReads.ShouldBe(1);
    }

    [Fact]
    public async Task Renewing_a_record_does_not_replace_a_newer_one()
    {
        await InsertMinimalAsync(Day.Start.AddHours(1));
        await ArchiveAsync();
        await PutContentAsync(await ReadBytesAsync());
        await InsertMinimalAsync(Day.Start.AddHours(2));
        using var overtaken = store.ClientThat(beforePut: () => ArchiveAsync());

        await new S3EventDayArchive(overtaken, NullLogger<S3EventDayArchive>.Instance).RecordedCountAsync(Day, CancellationToken.None);

        (await RecordedCountAsync()).ShouldBe(2);
        (await ReadArchiveAsync()).Count.ShouldBe(2);
    }

    private async IAsyncEnumerable<ArchivedEvent> BreakingOffAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await using var context = await aspire.CreateEventIngestionDbContextAsync(cancellationToken);
        await foreach (var archivedEvent in Read(context, cancellationToken))
        {
            yield return archivedEvent;
        }

        throw new IOException("the connection to the database broke");
    }

    private IAsyncEnumerable<ArchivedEvent> Read(
        EventIngestionDbContext context,
        CancellationToken cancellationToken) =>
        new PostgresEventDaySource(context).ReadAsync(Day, cancellationToken);

    private async Task<long> ArchiveAsync()
    {
        await using var context = await aspire.CreateEventIngestionDbContextAsync();
        S3EventDayArchive archive = new(store.Client, NullLogger<S3EventDayArchive>.Instance);
        return await archive.WriteAsync(Day, Read(context, CancellationToken.None), CancellationToken.None);
    }

    private async Task<long> CountAsync()
    {
        await using var context = await aspire.CreateEventIngestionDbContextAsync();
        return await new PostgresEventDaySource(context).CountAsync(Day, CancellationToken.None);
    }

    private async Task<long?> RecordedCountAsync()
    {
        S3EventDayArchive archive = new(store.Client, NullLogger<S3EventDayArchive>.Instance);
        var recorded = await archive.RecordedCountAsync(Day, CancellationToken.None);
        return recorded.HasValue ? recorded.Value : null;
    }

    private async Task<List<JsonNode>> ReadArchiveAsync()
    {
        using MemoryStream content = new(await ReadBytesAsync());
        await using GZipStream gzip = new(content, CompressionMode.Decompress);
        using StreamReader reader = new(gzip);

        List<JsonNode> rows = [];
        while (await reader.ReadLineAsync() is { } line)
        {
            rows.Add(JsonNode.Parse(line)!);
        }

        return rows;
    }

    private async Task<byte[]> ReadBytesAsync()
    {
        using var found = await store.Client.GetObjectAsync(Bucket, ContentKey);
        using MemoryStream content = new();
        await found.ResponseStream.CopyToAsync(content);
        return content.ToArray();
    }

    private async Task<string> ETagAsync() =>
        (await store.Client.GetObjectMetadataAsync(Bucket, ContentKey)).ETag;

    // In one piece, so that its ETag differs from the one an upload in parts gets.
    private async Task PutContentAsync(byte[] content) =>
        await store.Client.PutObjectAsync(
            new PutObjectRequest { BucketName = Bucket, Key = ContentKey, InputStream = new MemoryStream(content) });

    private Task InsertMinimalAsync(DateTimeOffset ingestedAt) =>
        InsertAsync(Guid.CreateVersion7(), "plc", "station-4", "Minimal", ingestedAt, ingestedAt, "{}", 0);

    private async Task InsertAsync(
        Guid identifier,
        string source,
        string device,
        string kind,
        DateTimeOffset occurredAt,
        DateTimeOffset ingestedAt,
        string payload,
        long version)
    {
        await using var context = await aspire.CreateEventIngestionDbContextAsync();
        await context.Database.ExecuteSqlAsync($"""
            INSERT INTO events (event_id, fab_id, source, device_id, kind, occurred_at, ingested_at, payload, version)
            VALUES ({identifier}, {fab}, {source}, {device}, {kind}, {occurredAt}, {ingestedAt}, {payload}::jsonb, {version})
            """);
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var context = await aspire.CreateEventIngestionDbContextAsync();
#pragma warning disable EF1002
        await context.Database.ExecuteSqlRawAsync(sql);
#pragma warning restore EF1002
    }
}
