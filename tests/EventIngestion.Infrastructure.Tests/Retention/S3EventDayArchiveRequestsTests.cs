using System.IO.Compression;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using SmartSentinelEye.EventIngestion.Application.Retention;
using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.EventIngestion.Infrastructure.Retention;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Tests.Retention;

/// <summary>What the archive of a day asks the store for, and in which order.</summary>
public sealed class S3EventDayArchiveRequestsTests : IDisposable
{
    private const string Content = "fab=munich/year=2026/month=05/day=17.ndjson.gz";
    private const string Record = "fab=munich/year=2026/month=05/day=17.complete.json";

    private static readonly EventDay Day = new(FabIdentifier.From("munich"), new DateOnly(2026, 5, 17));

    private readonly StoreInMemory store = new();

    private S3EventDayArchive Archive => new(store, NullLogger<S3EventDayArchive>.Instance);

    public void Dispose() => store.Dispose();

    [Fact]
    public async Task A_day_is_uploaded_then_checked_and_its_record_comes_last()
    {
        (await WriteAsync(3)).ShouldBe(3);

        store.Requests.ShouldBe(
        [
            $"head event-archive/{Content}",
            $"start event-archive/{Content} application/x-ndjson",
            "part 1",
            "complete",
            $"head event-archive/{Content}",
            $"put event-archive/{Record} application/json if any",
        ]);
    }

    [Fact]
    public async Task The_record_names_the_number_of_events_the_length_the_md5_and_the_etag_of_the_content()
    {
        await WriteAsync(3);

        var content = store.ContentOf(Content);
        JsonNode.DeepEquals(
            JsonNode.Parse(store.TextOf(Record)),
            new JsonObject
            {
                ["events"] = 3,
                ["md5"] = StoreInMemory.Md5Of(content),
                ["bytes"] = content.Length,
                ["etag"] = "\"etag-1\"",
            }).ShouldBeTrue(store.TextOf(Record));
        (await ReadLinesAsync(content)).Count.ShouldBe(3);
    }

    [Fact]
    public async Task A_missing_bucket_is_created_and_the_upload_starts_again()
    {
        store.BucketMissing = true;

        await WriteAsync(1);

        store.Requests.Skip(1).Take(3).ShouldBe(
        [
            $"start event-archive/{Content} application/x-ndjson",
            "create event-archive",
            $"start event-archive/{Content} application/x-ndjson",
        ]);
    }

    [Fact]
    public async Task A_day_without_events_writes_nothing()
    {
        (await WriteAsync(0)).ShouldBe(0);

        store.Requests.ShouldBe([$"head event-archive/{Content}"]);
    }

    [Fact]
    public async Task Events_that_break_off_abort_the_upload_and_leave_no_object()
    {
        await Should.ThrowAsync<IOException>(
            () => Archive.WriteAsync(Day, BreaksOffAsync(), TestContext.Current.CancellationToken));

        store.Requests.ShouldBe(
            [$"head event-archive/{Content}", $"start event-archive/{Content} application/x-ndjson", "abort"]);
        (await FindAsync()).ShouldBeNull();
    }

    [Fact]
    public async Task A_complete_day_is_recognised_without_reading_its_content()
    {
        await WriteAsync(3);
        store.Requests.Clear();

        (await FindAsync()).ShouldBe(3);

        store.Requests.ShouldBe([$"get event-archive/{Record}", $"head event-archive/{Content}"]);
    }

    [Fact]
    public async Task Content_with_another_etag_is_read_back_and_its_record_renewed_if_it_is_still_the_old_one()
    {
        await WriteAsync(3);
        store.Put(Content, store.ContentOf(Content), "\"moved\"");
        store.Requests.Clear();

        (await FindAsync()).ShouldBe(3);

        store.Requests.ShouldBe(
        [
            $"get event-archive/{Record}",
            $"head event-archive/{Content}",
            $"get event-archive/{Content}",
            $"put event-archive/{Record} application/json if \"etag-2\"",
        ]);
        JsonNode.Parse(store.TextOf(Record))!["etag"]!.GetValue<string>().ShouldBe("\"moved\"");
        JsonNode.Parse(store.TextOf(Record))!["events"]!.GetValue<long>().ShouldBe(3);
    }

    [Fact]
    public async Task Content_without_an_etag_counts_by_its_md5_and_its_record_stays()
    {
        await WriteAsync(3);
        store.Put(Content, store.ContentOf(Content), etag: null);
        store.Requests.Clear();

        (await FindAsync()).ShouldBe(3);

        store.Requests[^1].ShouldBe($"get event-archive/{Content}");
    }

    [Fact]
    public async Task Other_content_of_the_same_length_does_not_count()
    {
        await WriteAsync(3);
        store.Put(Content, new byte[store.ContentOf(Content).Length], "\"replaced\"");

        (await FindAsync()).ShouldBeNull();
    }

    [Fact]
    public async Task Content_of_another_length_does_not_count_and_is_not_read()
    {
        await WriteAsync(3);
        store.Put(Content, store.ContentOf(Content)[..20], "\"etag-1\"");
        store.Requests.Clear();

        (await FindAsync()).ShouldBeNull();

        store.Requests.ShouldBe([$"get event-archive/{Record}", $"head event-archive/{Content}"]);
    }

    [Theory]
    [InlineData(Content)]
    [InlineData(Record)]
    public async Task A_day_without_one_of_its_two_objects_does_not_count(string missing)
    {
        await WriteAsync(3);
        store.Remove(missing);

        (await FindAsync()).ShouldBeNull();
    }

    private static IEnumerable<ArchivedEvent> Events(int count) =>
        Enumerable.Range(0, count).Select(number => new ArchivedEvent(
            Guid.CreateVersion7(), "munich", "plc", "station-4", "Alarm", Day.Start, Day.Start, $$"""{"n": {{number}}}""", 0));

    private static async IAsyncEnumerable<ArchivedEvent> BreaksOffAsync()
    {
        yield return Events(1).Single();
        await Task.Yield();
        throw new IOException("the source broke off");
    }

    private static async Task<List<string>> ReadLinesAsync(byte[] content)
    {
        await using GZipStream gzip = new(new MemoryStream(content), CompressionMode.Decompress);
        using StreamReader reader = new(gzip);
        List<string> lines = [];
        while (await reader.ReadLineAsync(TestContext.Current.CancellationToken) is { } line)
        {
            lines.Add(line);
        }

        return lines;
    }

    private Task<long> WriteAsync(int count) =>
        Archive.WriteAsync(Day, Events(count).ToAsyncEnumerable(), TestContext.Current.CancellationToken);

    private async Task<long?> FindAsync()
    {
        var recorded = await Archive.RecordedCountAsync(Day, TestContext.Current.CancellationToken);
        return recorded.HasValue ? recorded.Value : null;
    }
}
