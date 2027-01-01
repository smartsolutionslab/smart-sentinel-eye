using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SmartSentinelEye.Integration.Tests.EventIngestion;
using SmartSentinelEye.Integration.Tests.Fixtures;

namespace SmartSentinelEye.Integration.Tests.AuditObservability;

/// <summary>
/// The object the retention sweep writes holds exactly what the announcement says it does: the recorded MD5 is
/// that of the bytes in the real store, it is the announced <c>ContentMd5</c>, and the gunzipped lines carry the
/// seeded rows. Row order is deliberately not asserted.
/// </summary>
[Collection(AspireCollection.Name)]
public class ArchivedChunkContentIntegrationTests(AspireFixture aspire)
{
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(60);

    // A month no sibling retention test seeds (-400, -200 and -120 days), so this chunk is its own.
    private const int SeededAgeInDays = 300;

    [Fact]
    public async Task An_archived_chunk_carries_the_announced_hash_the_content_type_and_the_seeded_rows()
    {
        using var archive = await AuditArchive.OpenAsync(aspire);
        var baseMoment = DateTimeOffset.UtcNow.AddDays(-SeededAgeInDays);
        Dictionary<Guid, DateTimeOffset> seeded = [];
        for (var index = 0; index < 3; index++)
        {
            seeded[Guid.CreateVersion7()] = baseMoment.AddSeconds(index * 5);
        }

        foreach (var (auditIdentifier, occurredAt) in seeded)
        {
            await SeedBackdatedRowAsync(auditIdentifier, occurredAt);
        }

        var announcements = await WaitForAnnouncementsCoveringAsync([.. seeded.Values]);

        foreach (var (auditIdentifier, occurredAt) in seeded)
        {
            var announcement = announcements.First(candidate => Covers(candidate, occurredAt));
            var objectKey = announcement.GetProperty("ArchiveObjectKey").GetString()!;
            using var content = await archive.Client.GetObjectAsync(AuditArchive.Bucket, objectKey);
            using MemoryStream read = new();
            await content.ResponseStream.CopyToAsync(read);
            var bytes = read.ToArray();
            var recordedMd5 = Convert.FromBase64String(
                (await ReadRecordAsync(archive, objectKey)).GetProperty("md5").GetString()!);

            content.Headers.ContentType.ShouldBe("application/x-ndjson");
            recordedMd5.ShouldBe(Md5Of(bytes));
            Convert.ToHexStringLower(recordedMd5).ShouldBe(announcement.GetProperty("ContentMd5").GetString());
            Gunzip(bytes).ShouldContain(auditIdentifier.ToString());
        }
    }

    private static async Task<JsonElement> ReadRecordAsync(ArchiveStore archive, string objectKey)
    {
        var key = objectKey.Replace(".ndjson.gz", ".complete.json", StringComparison.Ordinal);
        using var found = await archive.Client.GetObjectAsync(AuditArchive.Bucket, key);
        return await JsonSerializer.DeserializeAsync<JsonElement>(found.ResponseStream);
    }

    private static byte[] Md5Of(byte[] bytes)
    {
#pragma warning disable CA5351, S4790 // Content-MD5 is an integrity check, not a security primitive.
        return MD5.HashData(bytes);
#pragma warning restore CA5351, S4790
    }

    private static string Gunzip(byte[] bytes)
    {
        using MemoryStream source = new(bytes);
        using GZipStream gzip = new(source, CompressionMode.Decompress);
        using StreamReader reader = new(gzip, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private async Task SeedBackdatedRowAsync(Guid auditIdentifier, DateTimeOffset occurredAt)
    {
        await using var context = await aspire.CreateAuditObservabilityDbContextAsync();

        var emptyJson = "{}";
        await context.Database.ExecuteSqlAsync($"""
            INSERT INTO audit_events (
                audit_id, occurred_at, received_at, fab_id, event_kind,
                resource_kind, resource_identifier, actor_identifier,
                actor_username, event_identifier, payload, payload_size_bytes,
                schema_version)
            VALUES (
                {auditIdentifier}, {occurredAt}, {DateTimeOffset.UtcNow}, NULL,
                'ArchiveBlobSeedV1', NULL, NULL, {Guid.Empty}, NULL,
                {Guid.CreateVersion7()}, {emptyJson}::jsonb, 2, 1)
            """);
    }

    private async Task<IReadOnlyList<JsonElement>> WaitForAnnouncementsCoveringAsync(DateTimeOffset[] moments)
    {
        var clock = Stopwatch.StartNew();
        IReadOnlyList<JsonElement> announcements = [];
        while (clock.Elapsed < Deadline)
        {
            announcements = await ReadArchiveAnnouncementsAsync();
            if (moments.All(moment => announcements.Any(announcement => Covers(announcement, moment)))
                && await SeededRowsRemainingAsync() == 0)
            {
                return announcements;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(500));
        }

        throw new Xunit.Sdk.XunitException(
            $"No AuditChunkArchivedV1 covering every seeded moment arrived within {Deadline.TotalSeconds}s "
            + $"({announcements.Count} announcement(s) seen) or the seeded rows were not dropped.");
    }

    private async Task<int> SeededRowsRemainingAsync()
    {
        await using var context = await aspire.CreateAuditObservabilityDbContextAsync();

        var result = await context.Database
            .SqlQuery<int>($"""
                SELECT count(*)::int AS "Value"
                FROM audit_events
                WHERE event_kind = 'ArchiveBlobSeedV1'
                """)
            .ToListAsync();
        return result[0];
    }

    private async Task<IReadOnlyList<JsonElement>> ReadArchiveAnnouncementsAsync()
    {
        await using var context = await aspire.CreateAuditObservabilityDbContextAsync();

        var payloads = await context.Database
            .SqlQuery<string>($"""
                SELECT payload::text AS "Value"
                FROM audit_events
                WHERE event_kind = 'AuditChunkArchivedV1'
                """)
            .ToListAsync();

        return [.. payloads.Select(payload => JsonElement.Parse(payload))];
    }

    private static bool Covers(JsonElement announcement, DateTimeOffset moment) =>
        moment >= announcement.GetProperty("OccurredFrom").GetDateTimeOffset()
        && moment < announcement.GetProperty("OccurredUntil").GetDateTimeOffset();
}
