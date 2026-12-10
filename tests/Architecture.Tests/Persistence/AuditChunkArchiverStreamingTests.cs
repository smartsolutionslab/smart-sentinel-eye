using System.Data;
using System.Globalization;
using System.Text.RegularExpressions;
using Azure.Storage;
using Shouldly;

namespace SmartSentinelEye.Architecture.Tests.Persistence;

/// <summary>
/// The archiver streams rows to storage instead of materialising a chunk (ADR-0101). R tests fail on a
/// materialising archiver; G tests hold before and after and rule out plausible wrong designs.
/// </summary>
public class AuditChunkArchiverStreamingTests
{
    private const int EightMebibytes = 8 * 1024 * 1024;
    private const int LargeChunkRows = 1000;
    private const int PayloadCharacters = 48 * 1024;

    // One shared instance: the data is held once while the gzipped archive grows with the row count.
    private static readonly string LargePayload = BuildLargePayload();

    private static readonly DataTable LargeChunk = BuildLargeChunk();

    [Fact]
    public async Task Bytes_reach_storage_before_the_last_row_is_read()
    {
        var harness = AuditChunkArchiverHarness.Build(() => LargeChunk);

        await harness.Archiver.ArchiveChunkAsync(AuditChunkArchiverHarness.Chunk, default);

        var entries = harness.Calls.Entries;
        var firstStorageWrite = entries.FindIndex(entry => entry is "Stage" or "Commit");
        var lastRowRead = entries.FindLastIndex(entry => entry == "row");
        firstStorageWrite.ShouldBeLessThan(lastRowRead);
    }

    [Fact]
    public async Task No_storage_request_carries_more_than_eight_mebibytes_and_each_block_is_md5_verified()
    {
        var harness = AuditChunkArchiverHarness.Build(() => LargeChunk);

        await harness.Archiver.ArchiveChunkAsync(AuditChunkArchiverHarness.Chunk, default);

        var pieces = harness.Blob.Pieces;
        pieces.Count.ShouldBeGreaterThanOrEqualTo(2);
        pieces.ShouldAllBe(piece => piece.Bytes <= EightMebibytes);
        pieces.ShouldAllBe(piece => piece.Validation == StorageChecksumAlgorithm.MD5);
    }

    [Fact]
    public async Task The_chunk_is_read_without_change_tracking()
    {
        var harness = AuditChunkArchiverHarness.Build();

        await harness.Archiver.ArchiveChunkAsync(AuditChunkArchiverHarness.Chunk, default);

        harness.Calls.Entries.ShouldNotContain("tracked");
    }

    [Fact]
    public async Task The_rows_are_read_ordered_by_occurred_at_then_audit_identifier()
    {
        var harness = AuditChunkArchiverHarness.Build();

        await harness.Archiver.ArchiveChunkAsync(AuditChunkArchiverHarness.Chunk, default);

        Regex.IsMatch(
                harness.Rows.CommandText!,
                @"\nORDER BY a\.occurred_at( DESC)?, a\.audit_id( DESC)?$",
                RegexOptions.None,
                TimeSpan.FromSeconds(5))
            .ShouldBeTrue(harness.Rows.CommandText);
    }

    [Fact]
    public async Task A_failing_probe_propagates_before_any_row_is_read()
    {
        var harness = AuditChunkArchiverHarness.Build();
        harness.Blob.ProbeFailsWith = new Azure.RequestFailedException(500, "storage unavailable");

        await Should.ThrowAsync<Azure.RequestFailedException>(
            () => harness.Archiver.ArchiveChunkAsync(AuditChunkArchiverHarness.Chunk, default));

        harness.Calls.Entries.ShouldNotContain("SELECT");
    }

    [Fact]
    public async Task A_matching_archive_sends_nothing_to_storage()
    {
        var first = AuditChunkArchiverHarness.Build();
        await first.Archiver.ArchiveChunkAsync(AuditChunkArchiverHarness.Chunk, default);
        var second = AuditChunkArchiverHarness.Build();
        second.Blob.BlobPresent = true;
        second.Blob.StoredHash = first.Blob.CommittedContentHash;

        var result = await second.Archiver.ArchiveChunkAsync(AuditChunkArchiverHarness.Chunk, default);

        second.Calls.Entries.ShouldNotContain("Stage");
        second.Calls.Entries.ShouldNotContain("Commit");
        result.AlreadyArchived.ShouldBeTrue();
    }

    [Fact]
    public async Task A_read_that_fails_part_way_commits_nothing_and_propagates()
    {
        var harness = AuditChunkArchiverHarness.Build(() => LargeChunk, failOnRow: LargeChunkRows);

        var thrown = await Should.ThrowAsync<InvalidOperationException>(
            () => harness.Archiver.ArchiveChunkAsync(AuditChunkArchiverHarness.Chunk, default));

        thrown.Message.ShouldBe("the read failed part way");
        harness.Calls.Entries.ShouldNotContain("Commit");
        harness.Calls.Entries.ShouldNotContain(entry => entry.StartsWith("log Information: Archived", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_missing_blob_is_read_exactly_once()
    {
        var harness = AuditChunkArchiverHarness.Build();

        await harness.Archiver.ArchiveChunkAsync(AuditChunkArchiverHarness.Chunk, default);

        harness.Calls.Entries.Count(entry => entry == "SELECT").ShouldBe(1);
    }

    private static string BuildLargePayload()
    {
        var random = new Random(20261210);
        var hex = new char[PayloadCharacters];
        for (var index = 0; index < hex.Length; index++)
        {
            hex[index] = "0123456789abcdef"[random.Next(16)];
        }

        return "{\"data\":\"" + new string(hex) + "\"}";
    }

    private static DataTable BuildLargeChunk()
    {
        var table = AuditChunkArchiverHarness.ColumnedTable();
        var start = DateTimeOffset.Parse("2026-03-02T00:00:00Z", CultureInfo.InvariantCulture);
        for (var index = 0; index < LargeChunkRows; index++)
        {
            var occurredAt = start.AddSeconds(index);
            table.Rows.Add(
                new Guid(index + 1, 0, 0, [0x80, 0, 0, 0, 0, 0, 0, 1]),
                occurredAt,
                Guid.Empty,
                DBNull.Value,
                new Guid(index + 1, 1, 0, [0x80, 0, 0, 0, 0, 0, 0, 2]),
                "CameraRegisteredV1",
                "munich",
                "Resolved",
                DBNull.Value,
                occurredAt.AddSeconds(1),
                "cam-7",
                "camera",
                (short)1,
                DBNull.Value,
                LargePayload,
                LargePayload.Length);
        }

        return table;
    }
}
