using System.IO;
using System.IO.Compression;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Specialized;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SmartSentinelEye.AuditObservability.Application.Retention;
using SmartSentinelEye.AuditObservability.Infrastructure.Archive;
using SmartSentinelEye.AuditObservability.Infrastructure.Persistence;
using SmartSentinelEye.Integration.Tests.Fixtures;

namespace SmartSentinelEye.Integration.Tests.AuditObservability;

/// <summary>
/// Spec 199 (#2425), SC-1. <c>TimescaleAuditChunkInventory.DropChunkAsync</c>
/// calls <c>drop_chunks(older_than =&gt; chunk.OccurredUntil)</c> with no lower
/// bound, so it drops every chunk whose <c>range_end</c> is at or before that
/// instant — not just the one chunk it was asked to drop. When an older chunk
/// was left behind because its archive failed, dropping a later chunk takes
/// the older one with it, silently and permanently.
///
/// <para>
/// This drives <c>DropChunkAsync</c> directly against a real TimescaleDB
/// instance rather than through <c>AuditRetentionHostedService</c>: the
/// worker runs out of process in the Aspire fixture (no seam to call
/// <c>RunOnceAsync</c> in-process) and there is no fault-injection seam for
/// the archiver, so a sweep-driven test cannot fail an archive at all. The
/// sweep's half of this story — an archive failure leaves its chunk in place
/// for the next sweep — is already pinned by
/// <c>Archiver_failure_leaves_the_chunk_in_place_for_next_sweep</c>. A test
/// that only counted chunks, or asserted against the bounds it just
/// constructed, would pass on today's broken SQL for the wrong reason — see
/// the premise assertion below and the fresh re-read after the drop.
/// </para>
///
/// <para>
/// <c>FakeAuditChunkInventory</c> already drops by identity — the
/// intended contract, and exactly why no unit test caught this — so it is not
/// touched here. This regression lives where the untested code is.
/// </para>
/// </summary>
[Collection(AspireCollection.Name)]
public class DropChunkIdentityIntegrationTests(AspireFixture aspire)
{
    private const string SeedEventKind = "DropIdentitySeedV1";
    private const string ArchiveContainerName = "audit-archive-late-rows";

    /// <summary>
    /// Exactly one 30-day chunk interval apart, so the two rows land in
    /// adjacent, contiguous chunks (<c>older.RangeEnd == newer.RangeStart</c>)
    /// — the shared-boundary case where a <c>newer_than</c> off-by-one would
    /// show. Both stay inside the ambient 90-day retention window, so the
    /// production retention worker (which sweeps every few seconds in this
    /// environment) never lists either chunk and cannot race this test, and
    /// nothing aged past the boundary is left behind for
    /// <c>RetentionRoundtripIntegrationTests</c>'s whole-hypertable
    /// <c>ShouldBe(0)</c> to trip over.
    /// </summary>
    private static readonly DateTimeOffset OlderOccurredAt = DateTimeOffset.UtcNow.AddDays(-85);
    private static readonly DateTimeOffset NewerOccurredAt = DateTimeOffset.UtcNow.AddDays(-55);

    [Fact]
    public async Task Dropping_a_chunk_leaves_the_older_unarchived_chunk_in_place()
    {
        var olderAuditId = await SeedBackdatedRowAsync(OlderOccurredAt);
        var newerAuditId = await SeedBackdatedRowAsync(NewerOccurredAt);

        // Assert the premise before acting (plan.md R1): if the two seeded
        // instants happened to land in one chunk, nothing could be
        // over-dropped and this test would pass on today's code for the
        // wrong reason — reading as "already fixed" when it is not.
        var beforeDrop = await ReadChunksAsync();
        var olderChunk = ChunkContaining(beforeDrop, OlderOccurredAt,
            "the older seeded instant");
        var newerChunk = ChunkContaining(beforeDrop, NewerOccurredAt,
            "the newer seeded instant");

        olderChunk.ChunkName.ShouldNotBe(newerChunk.ChunkName,
            "the two seeded instants must land in two distinct chunks, or dropping one "
            + "chunk can never be observed taking the other with it");
        olderChunk.RangeEnd.ShouldBe(newerChunk.RangeStart,
            "the two chunks must be contiguous (older.RangeEnd == newer.RangeStart) — "
            + "that shared boundary instant is exactly where a newer_than off-by-one "
            + "would show, and a gap between them would make this test pass for a "
            + "weaker reason");

        var inventory = await InventoryAsync();

        // Listed rather than constructed: the drop also checks the chunk's identifier,
        // and the hashing scheme behind it is not this test's business.
        var newerChunkToDrop = await ListedChunkContainingAsync(inventory, NewerOccurredAt);

        await inventory.DropChunkAsync(
            newerChunkToDrop, await CountRowsInAsync(newerChunkToDrop), default);

        // Re-read fresh from the database rather than from `beforeDrop` or
        // anything else this test wrote (plan.md R2) — otherwise the
        // assertion would be checking its own input and could not fail.
        var afterDrop = await ReadChunksAsync();

        afterDrop.Select(row => row.ChunkName).ShouldContain(olderChunk.ChunkName,
            "chunk A was never archived, so dropping chunk B must not take it with it — "
            + "on today's unbounded `older_than` call, this is exactly what fails");
        (await CountRowsWithAuditIdAsync(olderAuditId)).ShouldBe(1,
            "the older chunk's own audit row must still be readable from audit_events");

        afterDrop.Select(row => row.ChunkName).ShouldNotContain(newerChunk.ChunkName,
            "the chunk that was actually named in the DropChunkAsync call must be gone");
        (await CountRowsWithAuditIdAsync(newerAuditId)).ShouldBe(0,
            "the dropped chunk's own row must no longer be readable");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_row_that_arrives_between_archive_and_drop_keeps_the_chunk_and_is_archived_on_the_next_pass(
        bool compressed)
    {
        var archivedRow = await SeedBackdatedRowAsync(NewerOccurredAt);
        if (compressed)
        {
            await CompressChunkContainingAsync(NewerOccurredAt);
        }

        var inventory = await InventoryAsync();
        var chunk = await ListedChunkContainingAsync(inventory, NewerOccurredAt);
        var container = await ArchiveContainerAsync();
        var archiver = await ArchiverAsync(container);

        var first = await archiver.ArchiveChunkAsync(chunk, default);
        var lateRow = await SeedBackdatedRowAsync(NewerOccurredAt.AddMinutes(1));

        (await inventory.DropChunkAsync(chunk, first.RowCount, default)).ShouldBeFalse(
            "the late row is in no archive yet");
        (await CountRowsWithAuditIdAsync(archivedRow)).ShouldBe(1);
        (await CountRowsWithAuditIdAsync(lateRow)).ShouldBe(1);

        var second = await archiver.ArchiveChunkAsync(chunk, default);

        second.AlreadyArchived.ShouldBeFalse("the content changed, so the first archive must not count as this one");
        second.RowCount.ShouldBe(first.RowCount + 1);
        second.ArchiveObjectKey.ShouldBe(first.ArchiveObjectKey);
        var archive = await DownloadArchiveAsync(container, second.ArchiveObjectKey);
        archive.ShouldContain(archivedRow.ToString());
        archive.ShouldContain(lateRow.ToString());

        (await inventory.DropChunkAsync(chunk, second.RowCount, default)).ShouldBeTrue();
        (await CountRowsWithAuditIdAsync(archivedRow)).ShouldBe(0);
        (await CountRowsWithAuditIdAsync(lateRow)).ShouldBe(0);
    }

    [Fact]
    public async Task A_chunk_with_an_insert_still_in_flight_is_kept_and_dropped_once_the_insert_is_archived()
    {
        await SeedBackdatedRowAsync(NewerOccurredAt);
        var inventory = await InventoryAsync();
        var chunk = await ListedChunkContainingAsync(inventory, NewerOccurredAt);
        var archivedRowCount = await CountRowsInAsync(chunk);

        await using (var writer = await aspire.CreateAuditObservabilityDbContextAsync())
        await using (var transaction = await writer.Database.BeginTransactionAsync())
        {
            var inFlightRow = await SeedBackdatedRowAsync(writer, NewerOccurredAt.AddMinutes(2));

            (await inventory.DropChunkAsync(chunk, archivedRowCount, default)).ShouldBeFalse(
                "an insert holding the chunk is a lock timeout, which is a chunk not dropped in this pass");

            await transaction.CommitAsync();
            (await CountRowsWithAuditIdAsync(inFlightRow)).ShouldBe(1);
        }

        (await inventory.DropChunkAsync(chunk, archivedRowCount + 1, default)).ShouldBeTrue();
    }

    private static ChunkRow ChunkContaining(
        IReadOnlyList<ChunkRow> chunks, DateTimeOffset instant, string label)
    {
        var match = chunks.FirstOrDefault(
            row => instant >= row.RangeStart && instant < row.RangeEnd);

        return match ?? throw new Xunit.Sdk.XunitException(
            $"No chunk in timescaledb_information.chunks covers {label} ({instant:O}). "
            + "Seeded chunks: "
            + string.Join(", ", chunks.Select(row => $"{row.ChunkName} [{row.RangeStart:O}, {row.RangeEnd:O})")));
    }

    private async Task<Guid> SeedBackdatedRowAsync(DateTimeOffset occurredAt)
    {
        await using var context =
            await aspire.CreateAuditObservabilityDbContextAsync();

        return await SeedBackdatedRowAsync(context, occurredAt);
    }

    private static async Task<Guid> SeedBackdatedRowAsync(
        AuditObservabilityDbContext context, DateTimeOffset occurredAt)
    {
        var auditId = Guid.CreateVersion7();
        var emptyJson = "{}";
        await context.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO audit_events (
                audit_id, occurred_at, received_at, fab_id, event_kind,
                resource_kind, resource_identifier, actor_identifier,
                actor_username, event_identifier, payload, payload_size_bytes,
                schema_version)
            VALUES (
                {auditId}, {occurredAt}, {DateTimeOffset.UtcNow}, NULL,
                {SeedEventKind}, NULL, NULL, {Guid.Empty}, NULL,
                {Guid.CreateVersion7()}, {emptyJson}::jsonb, 2, 1)
            """);

        return auditId;
    }

    private async Task<TimescaleAuditChunkInventory> InventoryAsync() =>
        new(
            new ConnectionStringDbContextFactory(await ConnectionStringAsync()),
            NullLogger<TimescaleAuditChunkInventory>.Instance);

    private static async Task<AuditChunk> ListedChunkContainingAsync(
        TimescaleAuditChunkInventory inventory, DateTimeOffset instant)
    {
        var chunks = await inventory.ListChunksOlderThanAsync(DateTimeOffset.UtcNow, default);
        return chunks.Single(chunk => instant >= chunk.OccurredFrom && instant < chunk.OccurredUntil);
    }

    private async Task<AzureBlobAuditChunkArchiver> ArchiverAsync(BlobContainerClient container) =>
        new(
            container.GetParentBlobServiceClient(),
            new ConnectionStringDbContextFactory(await ConnectionStringAsync()),
            Options.Create(new AuditArchiveOptions { ContainerName = container.Name }),
            NullLogger<AzureBlobAuditChunkArchiver>.Instance);

    private async Task<BlobContainerClient> ArchiveContainerAsync()
    {
        var connectionString = await aspire.App.GetConnectionStringAsync("blobs");
        return new BlobServiceClient(connectionString).GetBlobContainerClient(ArchiveContainerName);
    }

    private static async Task<string> DownloadArchiveAsync(BlobContainerClient container, string objectKey)
    {
        await using var source = await container.GetBlobClient(objectKey).OpenReadAsync();
        await using GZipStream gzip = new(source, CompressionMode.Decompress);
        using StreamReader reader = new(gzip);
        return await reader.ReadToEndAsync();
    }

    private async Task CompressChunkContainingAsync(DateTimeOffset instant)
    {
        await using var context =
            await aspire.CreateAuditObservabilityDbContextAsync();

        await context.Database.ExecuteSqlInterpolatedAsync($"""
            SELECT compress_chunk(format('%I.%I', chunk_schema, chunk_name)::regclass, if_not_compressed => true)
            FROM timescaledb_information.chunks
            WHERE hypertable_name = 'audit_events'
              AND range_start <= {instant} AND range_end > {instant}
            """);
    }

    private async Task<int> CountRowsInAsync(AuditChunk chunk)
    {
        await using var context =
            await aspire.CreateAuditObservabilityDbContextAsync();

        return await context.AuditEvents.CountAsync(
            row => row.OccurredAt >= chunk.OccurredFrom && row.OccurredAt < chunk.OccurredUntil);
    }

    private async Task<IReadOnlyList<ChunkRow>> ReadChunksAsync()
    {
        await using var context =
            await aspire.CreateAuditObservabilityDbContextAsync();

        return await context.Database
            .SqlQuery<ChunkRow>(
                $"""
                SELECT
                    chunk_name AS "ChunkName",
                    range_start AS "RangeStart",
                    range_end AS "RangeEnd"
                FROM timescaledb_information.chunks
                WHERE hypertable_name = 'audit_events'
                ORDER BY range_end ASC
                """)
            .ToListAsync();
    }

    private async Task<int> CountRowsWithAuditIdAsync(Guid auditId)
    {
        await using var context =
            await aspire.CreateAuditObservabilityDbContextAsync();

        var result = await context.Database
            .SqlQuery<int>($"""
                SELECT count(*)::int AS "Value"
                FROM audit_events
                WHERE audit_id = {auditId}
                """)
            .ToListAsync();
        return result[0];
    }

    private async Task<string> ConnectionStringAsync()
    {
        var connectionString = await aspire.App
            .GetConnectionStringAsync(AspireFixture.AuditObservabilityConnectionName);

        return connectionString
            ?? throw new InvalidOperationException(
                $"Connection string '{AspireFixture.AuditObservabilityConnectionName}' was not provisioned by Aspire.");
    }

    /// <summary>
    /// <c>TimescaleAuditChunkInventory</c> needs an
    /// <c>IDbContextFactory&lt;AuditObservabilityDbContext&gt;</c>; the fixture
    /// exposes a context, not a factory. This is a test-local seam only —
    /// <c>AspireFixture</c> itself gains nothing from carrying it.
    /// </summary>
    private sealed class ConnectionStringDbContextFactory(string connectionString)
        : IDbContextFactory<AuditObservabilityDbContext>
    {
        public AuditObservabilityDbContext CreateDbContext()
        {
            DbContextOptionsBuilder<AuditObservabilityDbContext> optionsBuilder = new();
            optionsBuilder.UseNpgsql(connectionString);
            return new AuditObservabilityDbContext(optionsBuilder.Options);
        }
    }

    private sealed record ChunkRow(string ChunkName, DateTimeOffset RangeStart, DateTimeOffset RangeEnd);
}
