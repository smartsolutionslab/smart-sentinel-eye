using System.Data;
using System.Globalization;
using Azure;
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
/// Characterisation (spec 352, ADR-0144), captured green on unmodified <c>develop</c> before
/// <c>AzureBlobAuditChunkArchiver.ArchiveChunkAsync</c> is split. The archiver gates a
/// destructive step: the retention sweep drops a TimescaleDB chunk only after this returned, so
/// the contract that matters is that it returns only once the blob holds the content (or its
/// stored hash matched) and that every failure propagates instead of being swallowed. Every
/// branch is pinned: the order of calls against the storage client, the object key, the
/// container name, the SELECT and its window, the decompressed body, the upload headers, the
/// result, and the log line each branch writes.
///
/// <para>
/// <b>No Azure, no database.</b> The real archiver runs over <see cref="AuditChunkArchiverHarness"/>,
/// whose storage fakes observe the upload without pinning whether it is one call or staged blocks. There is no
/// <c>*.Infrastructure.Tests</c> project for this context (spec 352 J3).
/// </para>
///
/// <para>
/// <b>One declared relation (spec 352 J).</b> The gzip bytes depend on the runtime's zlib, so
/// their MD5 cannot be a literal. The uploaded <c>ContentHash</c> is asserted to be the MD5 of the
/// uploaded bytes and the result's <c>ContentMd5</c> its lowercase hex; everything else,
/// including the decompressed NDJSON, is a literal. The NDJSON is compared with line endings
/// normalised, because <c>WriteLineAsync</c> uses the platform newline.
/// </para>
///
/// <para>
/// Counterfactuals seen to fail: always uploading (ignoring the stored hash) turns
/// <see cref="A_blob_whose_stored_hash_matches_is_not_uploaded_again"/> red; treating a 500 probe
/// as a missing blob turns <see cref="A_probe_that_fails_with_anything_but_not_found_propagates_before_any_upload"/> red.
/// </para>
/// </summary>
public class AuditChunkArchiverCharacterisationTests
{
    private const string ObjectKey = AuditChunkArchiverHarness.ObjectKey;
    private const string ExpectedSelect =
        "SELECT a.audit_id, a.occurred_at, a.actor_identifier, a.actor_username, a.event_identifier, a.event_kind, "
        + "a.fab_id, a.fab_attribution, a.handler_entered_at, a.received_at, a.resource_identifier, a.resource_kind, "
        + "a.schema_version, a.transport_received_at, a.written_at, a.payload, a.payload_size_bytes\n"
        + "FROM audit_events AS a\n"
        + "WHERE a.occurred_at::timestamptz >= @chunk_OccurredFrom AND a.occurred_at::timestamptz < @chunk_OccurredUntil";

    // "<Q>" stands for the six characters backslash-u-0-0-2-2: the JSON encoder escapes a quote inside the payload string
    // that way, and a unicode escape written out in a raw string literal is turned into a quote by the compiler.
    // "<Q>" stands for the six characters backslash-u-0-0-2-2, which is how the JSON encoder escapes a quote inside
    // the payload string. It is substituted at use because a literal unicode escape is easy to mangle in a source file.
    private const string ExpectedNdjson =
        """{"AuditIdentifier":"b1000000-0000-4000-8000-000000000001","OccurredAt":"2026-03-02T08:00:00+00:00","ReceivedAt":"2026-03-02T08:00:01+00:00","Fab":"munich","EventKind":"CameraRegisteredV1","ResourceKind":"camera","ResourceIdentifier":"cam-7","ActorIdentifier":"a1a1a1a1-0000-4000-8000-000000000001","ActorUsername":"alice@munich.test","EventIdentifier":"e1e1e1e1-0000-4000-8000-000000000002","Payload":"{<Q>camera<Q>:<Q>cam-7<Q>}","SchemaVersion":1}"""
        + "\n"
        + """{"AuditIdentifier":"b2000000-0000-4000-8000-000000000003","OccurredAt":"2026-03-03T09:30:00+00:00","ReceivedAt":"2026-03-03T09:30:02+00:00","Fab":null,"EventKind":"OverlayPublishedV1","ResourceKind":null,"ResourceIdentifier":null,"ActorIdentifier":"00000000-0000-0000-0000-000000000000","ActorUsername":null,"EventIdentifier":"e2e2e2e2-0000-4000-8000-000000000004","Payload":"{}","SchemaVersion":1}"""
        + "\n";


    private static readonly AuditChunk Chunk = AuditChunkArchiverHarness.Chunk;

    private static string[] CallsBeforeTheProbe() => AuditChunkArchiverHarness.CallsBeforeTheProbe();

    private static string[] CallsAfterTheProbe(params string[] following) =>
        AuditChunkArchiverHarness.CallsAfterTheProbe(following);

    private static AuditChunkArchiverHarness Build(Func<DataTable>? table = null) =>
        AuditChunkArchiverHarness.Build(table);

    private static DataTable TwoRows() => AuditChunkArchiverHarness.TwoRows();

    private static DataTable EmptyTable() => AuditChunkArchiverHarness.EmptyTable();

    private static string Gunzip(byte[] bytes) => AuditChunkArchiverHarness.Gunzip(bytes);

    private static byte[] Md5Of(byte[] bytes) => AuditChunkArchiverHarness.Md5Of(bytes);

    [Fact]
    public async Task A_missing_blob_is_uploaded_with_the_ndjson_body_the_content_type_and_the_md5()
    {
        var harness = Build();

        var result = await harness.Archiver.ArchiveChunkAsync(Chunk, default);

        harness.StorageCalls().ShouldBe(
            CallsAfterTheProbe(
                "Commit",
                "log Information: Archived audit chunk c0c0c0c0-0000-4000-8000-0000000000aa (2 rows) to " + ObjectKey + "."));
        harness.Blob.CommittedContentType.ShouldBe("application/x-ndjson");
        Gunzip(harness.Blob.CommittedBytes!).ShouldBe(ExpectedNdjson.Replace("<Q>", "\\u0022", StringComparison.Ordinal));
        harness.Blob.CommittedContentHash.ShouldBe(Md5Of(harness.Blob.CommittedBytes!));
        result.ShouldBe(
            new ChunkArchiveResult(
                ObjectKey,
                Convert.ToHexStringLower(harness.Blob.CommittedContentHash!),
                2,
                AlreadyArchived: false));
        result.ContentMd5.Length.ShouldBe(32);
    }

    [Fact]
    public async Task The_rows_are_selected_for_the_chunk_window_with_a_closed_lower_and_open_upper_bound()
    {
        var harness = Build();

        await harness.Archiver.ArchiveChunkAsync(Chunk, default);

        harness.Rows.CommandText.ShouldStartWith(ExpectedSelect.Replace("\r\n", "\n", StringComparison.Ordinal));
        harness.Rows.Parameters.ShouldBe(
        [
            "@chunk_OccurredFrom=03/01/2026 00:00:00 +00:00",
            "@chunk_OccurredUntil=03/08/2026 00:00:00 +00:00",
        ]);
    }

    [Fact]
    public async Task A_blob_whose_stored_hash_matches_is_not_uploaded_again()
    {
        var first = Build();
        await first.Archiver.ArchiveChunkAsync(Chunk, default);
        var storedHash = first.Blob.CommittedContentHash!;
        var second = Build();
        second.Blob.BlobPresent = true;
        second.Blob.StoredHash = storedHash;

        var result = await second.Archiver.ArchiveChunkAsync(Chunk, default);

        second.StorageCalls().ShouldBe(
            CallsAfterTheProbe(
                "log Information: Audit chunk c0c0c0c0-0000-4000-8000-0000000000aa already archived at "
                + ObjectKey
                + "; skipping upload."));
        second.Calls.Entries.ShouldNotContain("Stage");
        second.Blob.CommittedBytes.ShouldBeNull();
        result.ShouldBe(
            new ChunkArchiveResult(ObjectKey, Convert.ToHexStringLower(storedHash), 2, AlreadyArchived: true));
    }

    [Fact]
    public async Task A_blob_whose_stored_hash_differs_is_uploaded_again()
    {
        var first = Build();
        await first.Archiver.ArchiveChunkAsync(Chunk, default);
        var lastByteFlipped = (byte[])first.Blob.CommittedContentHash!.Clone();
        lastByteFlipped[^1] ^= 0xFF;
        var firstByteFlipped = (byte[])first.Blob.CommittedContentHash.Clone();
        firstByteFlipped[0] ^= 0xFF;

        foreach (var different in new[] { new byte[16], lastByteFlipped, firstByteFlipped, [0x11, 0x22] })
        {
            var harness = Build();
            harness.Blob.BlobPresent = true;
            harness.Blob.StoredHash = different;

            var result = await harness.Archiver.ArchiveChunkAsync(Chunk, default);

            result.AlreadyArchived.ShouldBeFalse();
            harness.StorageCalls()[^2].ShouldBe("Commit");
            harness.StorageCalls()[^1].ShouldStartWith("log Information: Archived audit chunk");
        }
    }

    [Fact]
    public async Task A_blob_that_exists_without_a_stored_hash_is_uploaded_again()
    {
        var harness = Build();
        harness.Blob.BlobPresent = true;
        harness.Blob.StoredHash = null;

        var result = await harness.Archiver.ArchiveChunkAsync(Chunk, default);

        result.AlreadyArchived.ShouldBeFalse();
        harness.StorageCalls()[^2].ShouldBe("Commit");
    }

    [Fact]
    public async Task A_chunk_with_no_rows_uploads_an_empty_body_and_reports_zero_rows()
    {
        var harness = Build(EmptyTable);

        var result = await harness.Archiver.ArchiveChunkAsync(Chunk, default);

        Gunzip(harness.Blob.CommittedBytes!).ShouldBe(string.Empty);
        result.RowCount.ShouldBe(0);
        harness.StorageCalls()[^1].ShouldBe(
            "log Information: Archived audit chunk c0c0c0c0-0000-4000-8000-0000000000aa (0 rows) to " + ObjectKey + ".");
    }

    [Fact]
    public async Task A_chunk_with_no_rows_is_a_complete_gzip_member_that_standard_tools_accept()
    {
        byte[] finalBlockAndZeroTrailer = [0x03, 0x00, 0, 0, 0, 0, 0, 0, 0, 0];
        var harness = Build(EmptyTable);

        await harness.Archiver.ArchiveChunkAsync(Chunk, default);

        harness.Blob.CommittedBytes!.TakeLast(finalBlockAndZeroTrailer.Length).ShouldBe(finalBlockAndZeroTrailer);
    }

    [Fact]
    public async Task A_probe_that_fails_with_anything_but_not_found_propagates_before_any_upload()
    {
        var harness = Build();
        harness.Blob.ProbeFailsWith = new RequestFailedException(500, "storage unavailable");

        var thrown = await Should.ThrowAsync<RequestFailedException>(
            () => harness.Archiver.ArchiveChunkAsync(Chunk, default));

        thrown.GetType().ShouldBe(typeof(RequestFailedException));
        thrown.Status.ShouldBe(500);
        thrown.Message.ShouldBe("storage unavailable");
        harness.StorageCalls().ShouldBe(CallsBeforeTheProbe());
        harness.Calls.Entries.ShouldNotContain("Stage");
        harness.Blob.CommittedBytes.ShouldBeNull();
    }

    [Fact]
    public async Task A_probe_that_fails_with_a_non_storage_exception_propagates_too()
    {
        var harness = Build();
        harness.Blob.ProbeFailsWith = new TimeoutException("probe timed out");

        var thrown = await Should.ThrowAsync<TimeoutException>(
            () => harness.Archiver.ArchiveChunkAsync(Chunk, default));

        thrown.Message.ShouldBe("probe timed out");
        harness.StorageCalls().ShouldBe(CallsBeforeTheProbe());
        harness.Calls.Entries.ShouldNotContain("Stage");
    }

    [Fact]
    public async Task An_upload_that_fails_propagates_with_no_success_log_and_no_result()
    {
        var harness = Build();
        harness.Blob.CommitFailsWith = new RequestFailedException(503, "upload refused");

        var thrown = await Should.ThrowAsync<RequestFailedException>(
            () => harness.Archiver.ArchiveChunkAsync(Chunk, default));

        thrown.GetType().ShouldBe(typeof(RequestFailedException));
        thrown.Status.ShouldBe(503);
        thrown.Message.ShouldBe("upload refused");
        harness.StorageCalls().ShouldBe(CallsAfterTheProbe("Commit"));
    }

    // Spec 377 (#2977): the archive inherits the payload as written. The payload is produced by the real
    // handler, put in the harness's payload column, and read back out of the gunzipped chunk.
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
        var table = TwoRows();
        table.Rows[0]["payload"] = repository.Staged.Single().Payload.Content.Value;
        var harness = Build(() => table);

        await harness.Archiver.ArchiveChunkAsync(Chunk, default);

        var archived = Gunzip(harness.Blob.CommittedBytes!);
        archived.ShouldNotContain("SECRET");
        var firstLine = archived.Split('\n')[0];
        using var line = System.Text.Json.JsonDocument.Parse(firstLine);
        using var payload = System.Text.Json.JsonDocument.Parse(line.RootElement.GetProperty("Payload").GetString()!);
        payload.RootElement.GetProperty("Url").GetString().ShouldBe("rtsp://cam");
    }

    private sealed class CapturingAuditEventRepository : IAuditEventRepository
    {
        public List<SmartSentinelEye.AuditObservability.Domain.AuditEvent.AuditEvent> Staged { get; } = [];

        public void Add(SmartSentinelEye.AuditObservability.Domain.AuditEvent.AuditEvent audit) => Staged.Add(audit);

        public Task SaveAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
