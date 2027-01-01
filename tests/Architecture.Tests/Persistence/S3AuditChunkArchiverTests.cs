using System.Data;
using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Amazon.S3;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SmartSentinelEye.AuditObservability.Application.EventHandlers;
using SmartSentinelEye.AuditObservability.Application.Retention;
using SmartSentinelEye.AuditObservability.Domain.AuditEvent;
using SmartSentinelEye.Shared.Contracts;
using SmartSentinelEye.Shared.Contracts.CameraCatalog;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.Architecture.Tests.Persistence;

/// <summary>
/// The retention job drops a chunk once the archiver has returned a result, so a result may only follow
/// content and record that are both in the store, and no failure may be swallowed.
/// </summary>
public class S3AuditChunkArchiverTests
{
    private const string ContentKey = S3AuditChunkArchiverHarness.ContentKey;
    private const string RecordKey = S3AuditChunkArchiverHarness.RecordKey;

    private const int EightMebibytes = 8 * 1024 * 1024;
    private const int LargeChunkRows = 1000;

    private const string ExpectedSelect =
        "SELECT a.audit_id, a.occurred_at, a.actor_identifier, a.actor_username, a.event_identifier, a.event_kind, "
        + "a.fab_id, a.fab_attribution, a.handler_entered_at, a.received_at, a.resource_identifier, a.resource_kind, "
        + "a.schema_version, a.transport_received_at, a.written_at, a.payload, a.payload_size_bytes\n"
        + "FROM audit_events AS a\n"
        + "WHERE a.occurred_at >= @chunk_OccurredFrom AND a.occurred_at < @chunk_OccurredUntil";

    // "<Q>" stands for the escaped quote, which the compiler would turn into a quote.
    private const string ExpectedNdjson =
        """{"AuditIdentifier":"b1000000-0000-4000-8000-000000000001","OccurredAt":"2026-03-02T08:00:00+00:00","ReceivedAt":"2026-03-02T08:00:01+00:00","Fab":"munich","EventKind":"CameraRegisteredV1","ResourceKind":"camera","ResourceIdentifier":"cam-7","ActorIdentifier":"a1a1a1a1-0000-4000-8000-000000000001","ActorUsername":"alice@munich.test","EventIdentifier":"e1e1e1e1-0000-4000-8000-000000000002","Payload":"{<Q>camera<Q>:<Q>cam-7<Q>}","SchemaVersion":1}"""
        + "\n"
        + """{"AuditIdentifier":"b2000000-0000-4000-8000-000000000003","OccurredAt":"2026-03-03T09:30:00+00:00","ReceivedAt":"2026-03-03T09:30:02+00:00","Fab":null,"EventKind":"OverlayPublishedV1","ResourceKind":null,"ResourceIdentifier":null,"ActorIdentifier":"00000000-0000-0000-0000-000000000000","ActorUsername":null,"EventIdentifier":"e2e2e2e2-0000-4000-8000-000000000004","Payload":"{}","SchemaVersion":1}"""
        + "\n";

    private static readonly string[] Upload =
    [
        "start audit-archive/" + ContentKey,
        "complete",
        "head audit-archive/" + ContentKey,
        "put audit-archive/" + RecordKey,
    ];

    private static readonly DataTable LargeChunk = BuildLargeChunk();

    [Fact]
    public async Task A_chunk_without_an_archive_is_written_first_and_recorded_last()
    {
        using var harness = S3AuditChunkArchiverHarness.Build();

        var result = await ArchiveAsync(harness);

        harness.StoreCalls().ShouldBe(
        [
            "head audit-archive/" + ContentKey,
            "get audit-archive/" + RecordKey,
            .. Upload,
            "log Information: Archived audit chunk c0c0c0c0-0000-4000-8000-0000000000aa (2 rows) to " + ContentKey + ".",
        ]);
        var stored = harness.Store.Objects[ContentKey];
        stored.ContentType.ShouldBe("application/x-ndjson");
        AuditChunkTable.Gunzip(stored.Content)
            .ShouldBe(ExpectedNdjson.Replace("<Q>", "\\u0022", StringComparison.Ordinal));
        result.ShouldBe(new ChunkArchiveResult(
            ContentKey,
            Convert.ToHexStringLower(AuditChunkTable.Md5Of(stored.Content)),
            2,
            AlreadyArchived: false));
        harness.Calls.Entries.Count(entry => entry == "SELECT").ShouldBe(1);
    }

    [Fact]
    public async Task The_record_names_the_rows_the_length_the_md5_and_the_etag()
    {
        using var harness = S3AuditChunkArchiverHarness.Build();

        await ArchiveAsync(harness);

        JsonNode.DeepEquals(
            JsonNode.Parse(harness.Store.Record),
            new JsonObject
            {
                ["events"] = 2,
                ["md5"] = Convert.ToBase64String(AuditChunkTable.Md5Of(harness.Store.Content)),
                ["bytes"] = harness.Store.Content.Length,
                ["etag"] = "\"etag-1\"",
            }).ShouldBeTrue(harness.Store.Record);
    }

    [Fact]
    public async Task The_rows_are_read_for_the_chunks_window_without_sorting_or_tracking()
    {
        using var harness = S3AuditChunkArchiverHarness.Build();

        await ArchiveAsync(harness);

        harness.Rows.CommandText.ShouldBe(ExpectedSelect);
        harness.Rows.Parameters.ShouldBe(
        [
            "@chunk_OccurredFrom=03/01/2026 00:00:00 +00:00",
            "@chunk_OccurredUntil=03/08/2026 00:00:00 +00:00",
        ]);
        harness.Calls.Entries.ShouldNotContain("tracked");
    }

    [Fact]
    public async Task A_chunk_already_archived_is_compared_and_not_sent_again()
    {
        using var first = S3AuditChunkArchiverHarness.Build();
        var archived = await ArchiveAsync(first);
        using var second = S3AuditChunkArchiverHarness.Build(over: first.Store);

        var result = await ArchiveAsync(second);

        second.StoreCalls().ShouldBe(
        [
            "head audit-archive/" + ContentKey,
            "get audit-archive/" + RecordKey,
            "head audit-archive/" + ContentKey,
            "log Information: Audit chunk c0c0c0c0-0000-4000-8000-0000000000aa already archived at " + ContentKey
            + "; skipping upload.",
        ]);
        second.Store.Parts.ShouldBeEmpty();
        result.ShouldBe(archived! with { AlreadyArchived = true });
    }

    [Theory]
    [InlineData("""{"camera":"redacted"}""")]
    [InlineData("""{"camera":"cam-8"}""")]
    public async Task As_many_rows_with_other_content_replace_the_archive(string payload)
    {
        using var first = S3AuditChunkArchiverHarness.Build();
        (await ArchiveAsync(first)).ShouldNotBeNull();
        using var second = S3AuditChunkArchiverHarness.Build(() => TwoRowsWith(payload), over: first.Store);

        var result = await ArchiveAsync(second);

        result.ShouldNotBeNull().AlreadyArchived.ShouldBeFalse();
        second.StoreCalls()[3..^1].ShouldBe(Upload);
        AuditChunkTable.Gunzip(second.Store.Content).ShouldNotContain("cam-7<Q>");
        second.Store.Content.ShouldNotBe(first.Store.Content);
    }

    [Fact]
    public async Task More_rows_than_archived_replace_the_archive()
    {
        using var first = S3AuditChunkArchiverHarness.Build(OneRow);
        (await ArchiveAsync(first)).ShouldNotBeNull();
        using var second = S3AuditChunkArchiverHarness.Build(over: first.Store);

        var result = await ArchiveAsync(second);

        result.ShouldNotBeNull().RowCount.ShouldBe(2);
        JsonNode.Parse(second.Store.Record)!["events"]!.GetValue<int>().ShouldBe(2);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(0)]
    public async Task An_archive_with_more_rows_than_the_chunk_stays_and_a_warning_names_both_numbers(int left)
    {
        using var first = S3AuditChunkArchiverHarness.Build();
        (await ArchiveAsync(first)).ShouldNotBeNull();
        using var second = S3AuditChunkArchiverHarness.Build(
            left == 1 ? OneRow : AuditChunkTable.EmptyTable,
            over: first.Store);

        var result = await ArchiveAsync(second);

        result.ShouldBeNull("a result would let the chunk be announced and dropped");
        second.Store.Objects.ShouldBe(first.Store.Objects);
        second.StoreCalls().ShouldBe(
        [
            "head audit-archive/" + ContentKey,
            "get audit-archive/" + RecordKey,
            "head audit-archive/" + ContentKey,
            "log Warning: The archive of audit chunk c0c0c0c0-0000-4000-8000-0000000000aa at " + ContentKey
            + $" holds 2 rows, the database {left}. Both stay as they are until a person decides.",
        ]);
    }

    [Theory]
    [InlineData(ContentKey)]
    [InlineData(RecordKey)]
    public async Task An_archive_without_its_content_or_its_record_is_written_again(string missing)
    {
        using var first = S3AuditChunkArchiverHarness.Build();
        (await ArchiveAsync(first)).ShouldNotBeNull();
        first.Store.Objects.Remove(missing);
        using var second = S3AuditChunkArchiverHarness.Build(over: first.Store);

        var result = await ArchiveAsync(second);

        result.ShouldNotBeNull().AlreadyArchived.ShouldBeFalse();
        second.StoreCalls()[^5..^1].ShouldBe(Upload);
    }

    [Fact]
    public async Task Content_of_another_length_than_recorded_is_written_again()
    {
        using var first = S3AuditChunkArchiverHarness.Build();
        (await ArchiveAsync(first)).ShouldNotBeNull();
        first.Store.Objects[ContentKey] = first.Store.Objects[ContentKey] with { Content = first.Store.Content[..20] };
        using var second = S3AuditChunkArchiverHarness.Build(over: first.Store);

        (await ArchiveAsync(second)).ShouldNotBeNull().AlreadyArchived.ShouldBeFalse();

        second.Store.Content.Length.ShouldBeGreaterThan(20);
    }

    [Fact]
    public async Task A_chunk_without_rows_is_a_complete_gzip_member_that_standard_tools_accept()
    {
        byte[] finalBlockAndZeroTrailer = [0x03, 0x00, 0, 0, 0, 0, 0, 0, 0, 0];
        using var harness = S3AuditChunkArchiverHarness.Build(AuditChunkTable.EmptyTable);

        var result = await ArchiveAsync(harness);

        result.ShouldNotBeNull().RowCount.ShouldBe(0);
        AuditChunkTable.Gunzip(harness.Store.Content).ShouldBe(string.Empty);
        harness.Store.Content.TakeLast(finalBlockAndZeroTrailer.Length).ShouldBe(finalBlockAndZeroTrailer);
    }

    [Fact]
    public async Task A_large_chunk_goes_up_in_checked_parts_while_it_is_still_read()
    {
        using var harness = S3AuditChunkArchiverHarness.Build(() => LargeChunk);
        using CancellationTokenSource source = new();

        await harness.Archiver.ArchiveChunkAsync(AuditChunkTable.Chunk, source.Token);

        harness.Store.Parts.Count.ShouldBeGreaterThanOrEqualTo(2);
        harness.Store.Parts.ShouldAllBe(part => part.Bytes <= EightMebibytes && part.Md5Matches);
        harness.Store.PartTokens.ShouldAllBe(token => token == source.Token);
        harness.Calls.Entries.IndexOf("part 1").ShouldBeLessThan(harness.Calls.Entries.LastIndexOf("row"));
    }

    [Fact]
    public async Task A_refused_question_propagates_before_any_row_is_read()
    {
        using var harness = S3AuditChunkArchiverHarness.Build();
        AmazonS3Exception refused = new("denied") { StatusCode = HttpStatusCode.Forbidden };
        harness.Store.ProbeFailsWith = refused;

        (await FailureOf(harness)).ShouldBeSameAs(refused);

        harness.Calls.Entries.ShouldBe(["head audit-archive/" + ContentKey]);
    }

    [Fact]
    public async Task A_silent_store_is_reported_as_unreachable()
    {
        using var harness = S3AuditChunkArchiverHarness.Build();
        TimeoutException silent = new("no answer");
        harness.Store.ProbeFailsWith = silent;

        var failure = (await FailureOf(harness)).ShouldBeOfType<AuditArchiveUnreachableException>();

        failure.GetBaseException().ShouldBeSameAs(silent);
        harness.Calls.Entries.ShouldBe(["head audit-archive/" + ContentKey]);
    }

    [Fact]
    public async Task A_refused_confirmation_propagates_and_leaves_no_record()
    {
        using var harness = S3AuditChunkArchiverHarness.Build();
        AmazonS3Exception refused = new("full") { StatusCode = HttpStatusCode.InsufficientStorage };
        harness.Store.CompleteFailsWith = refused;

        (await FailureOf(harness)).ShouldBeSameAs(refused);

        harness.StoreCalls()[2..].ShouldBe(["start audit-archive/" + ContentKey, "complete", "abort"]);
        harness.Store.Objects.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_refused_record_propagates_although_the_content_is_there()
    {
        using var harness = S3AuditChunkArchiverHarness.Build();
        AmazonS3Exception refused = new("full") { StatusCode = HttpStatusCode.InsufficientStorage };
        harness.Store.PutFailsWith = refused;

        (await FailureOf(harness)).ShouldBeSameAs(refused);

        harness.Store.Objects.Keys.ShouldBe([ContentKey]);
    }

    [Fact]
    public async Task Content_replaced_right_after_the_upload_gets_no_record()
    {
        using var harness = S3AuditChunkArchiverHarness.Build();
        harness.Store.AfterComplete = () => harness.Store.Objects[ContentKey] = new StoredObject([1], "\"other\"", "any");

        (await FailureOf(harness)).ShouldBeOfType<IOException>().Message.ShouldContain("Another process");

        harness.Store.Objects.Keys.ShouldBe([ContentKey]);
    }

    [Fact]
    public async Task A_record_that_names_another_md5_is_written_again_with_its_content()
    {
        using var first = S3AuditChunkArchiverHarness.Build();
        (await ArchiveAsync(first)).ShouldNotBeNull();
        var md5 = Convert.ToBase64String(AuditChunkTable.Md5Of(first.Store.Content));
        first.Store.ReplaceRecord(md5, Convert.ToBase64String(new byte[16]));
        using var second = S3AuditChunkArchiverHarness.Build(over: first.Store);

        (await ArchiveAsync(second)).ShouldNotBeNull().AlreadyArchived.ShouldBeFalse();

        JsonNode.Parse(second.Store.Record)!["md5"]!.GetValue<string>().ShouldBe(md5);
    }

    [Fact]
    public async Task A_part_the_store_refuses_is_not_followed_by_another()
    {
        using var harness = S3AuditChunkArchiverHarness.Build(() => LargeChunk);
        AmazonS3Exception refused = new("full") { StatusCode = HttpStatusCode.InsufficientStorage };
        harness.Store.PartFailsWith = refused;

        (await FailureOf(harness)).ShouldBeSameAs(refused);

        harness.Store.Parts.Count.ShouldBe(1);
        harness.StoreCalls()[^1].ShouldBe("abort");
    }

    [Fact]
    public async Task A_read_that_fails_part_way_leaves_nothing_in_the_store()
    {
        using var harness = S3AuditChunkArchiverHarness.Build(() => LargeChunk, failOnRow: LargeChunkRows);

        (await FailureOf(harness)).ShouldBeOfType<InvalidOperationException>().Message.ShouldBe("the read failed part way");

        harness.StoreCalls()[^1].ShouldBe("abort");
        harness.Store.Objects.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_cancellation_after_the_first_part_ends_the_upload()
    {
        using var harness = S3AuditChunkArchiverHarness.Build(() => LargeChunk);
        using CancellationTokenSource source = new();
        harness.Store.AfterPart = source.Cancel;

        (await FailureOf(harness, source.Token)).ShouldBeAssignableTo<OperationCanceledException>();

        harness.Store.Parts.Count.ShouldBe(1);
        harness.StoreCalls()[^1].ShouldBe("abort");
        harness.Store.Objects.ShouldBeEmpty();
    }

    [Fact]
    public async Task An_archived_chunk_carries_the_payload_as_redacted_when_written()
    {
        CapturingAuditEventRepository repository = new();
        IntegrationEventAuditHandler handler = new(new AuditingMessageHandler(
            repository,
            V1ResourceMap.Default,
            new SystemClock(),
            Options.Create(new AuditMeasurementOptions()),
            NullLogger<AuditingMessageHandler>.Instance));
        var occurredAt = DateTimeOffset.Parse("2026-03-02T08:00:00Z", CultureInfo.InvariantCulture);
        CameraRegisteredV1 registered = new(
            Guid.CreateVersion7(),
            "north-gate",
            "rtsp://cam/stream?token=SECRET",
            occurredAt,
            Guid.CreateVersion7(),
            new EventMetadata(Guid.CreateVersion7(), occurredAt, Fab: "munich", Actor: null));
        await handler.Handle(registered, default);
        var table = AuditChunkTable.TwoRows();
        table.Rows[0]["payload"] = repository.Staged.Single().Payload.Content.Value;
        using var harness = S3AuditChunkArchiverHarness.Build(() => table);

        await ArchiveAsync(harness);

        var archived = AuditChunkTable.Gunzip(harness.Store.Content);
        archived.ShouldNotContain("SECRET");
        var firstLine = archived.Split('\n')[0];
        using var line = System.Text.Json.JsonDocument.Parse(firstLine);
        using var payload = System.Text.Json.JsonDocument.Parse(line.RootElement.GetProperty("Payload").GetString()!);
        payload.RootElement.GetProperty("Url").GetString().ShouldBe("rtsp://cam");
    }

    private static async Task<ChunkArchiveResult?> ArchiveAsync(S3AuditChunkArchiverHarness harness)
    {
        var result = await harness.Archiver.ArchiveChunkAsync(
            AuditChunkTable.Chunk,
            TestContext.Current.CancellationToken);
        return result.HasValue ? result.Value : null;
    }

    private static async Task<Exception?> FailureOf(
        S3AuditChunkArchiverHarness harness,
        CancellationToken cancellationToken = default) =>
        await Record.ExceptionAsync(
            () => harness.Archiver.ArchiveChunkAsync(AuditChunkTable.Chunk, cancellationToken));

    private static DataTable OneRow()
    {
        var table = AuditChunkTable.TwoRows();
        table.Rows.RemoveAt(1);
        return table;
    }

    private static DataTable TwoRowsWith(string payload)
    {
        var table = AuditChunkTable.TwoRows();
        table.Rows[0]["payload"] = payload;
        return table;
    }

    private static DataTable BuildLargeChunk()
    {
        Random random = new(20261210);
        var payload = $$"""{"data":"{{string.Concat(Enumerable.Range(0, 48 * 1024).Select(_ => "0123456789abcdef"[random.Next(16)]))}}"}""";
        var table = AuditChunkTable.TwoRows();
        var template = table.Rows[1].ItemArray;
        table.Rows.Clear();
        var start = DateTimeOffset.Parse("2026-03-02T00:00:00Z", CultureInfo.InvariantCulture);
        for (var index = 0; index < LargeChunkRows; index++)
        {
            var row = table.Rows.Add(template);
            row["audit_id"] = new Guid(index + 1, 0, 0, [0x80, 0, 0, 0, 0, 0, 0, 1]);
            row["occurred_at"] = start.AddSeconds(index);
            row["payload"] = payload;
        }

        return table;
    }

    private sealed class CapturingAuditEventRepository : IAuditEventRepository
    {
        public List<AuditEvent> Staged { get; } = [];

        public void Add(AuditEvent audit) => Staged.Add(audit);

        public Task SaveAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
