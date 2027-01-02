using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SmartSentinelEye.Integration.Tests.Builders.CameraCatalog;
using SmartSentinelEye.Integration.Tests.Fixtures;

namespace SmartSentinelEye.Integration.Tests.AuditObservability;

/// <summary>
/// Spec 217 (#2517), US2 — SC-10 through SC-12. The contrast to
/// <see cref="UnresolvedFabAuditRowIntegrationTests"/>: <c>AuditChunkArchivedV1</c>
/// is fab-neutral <em>by construction</em> (spec.md §F1) rather than a
/// fab-owned row whose fab failed to resolve, and this drives a real archive
/// sweep to turn that claim from a source read into an observation.
///
/// <para>
/// Independent of <see cref="UnresolvedFabAuditRowIntegrationTests"/> — a
/// different subject (retention, not stream health), a different producer
/// (<c>AuditRetentionHostedService</c>, not the health watcher), no shared
/// helper, no shared fixture state (plan.md, "Why two new files").
/// </para>
///
/// <para>
/// <b>One arrangement, shared by every fact</b> — same reasoning and the same
/// static-cache shape as the sibling class: xUnit creates a fresh instance
/// per <c>[Fact]</c>, and the arrangement (a back-dated insert plus a real
/// sweep) must run exactly once so every fact reads the same announcement.
/// Safe without an explicit lock because the <see cref="AspireCollection"/>
/// serializes every test in it.
/// </para>
///
/// <para>
/// <b>SC-11's counterfactual is produced, not merely reused.</b> tasks.md
/// describes reading "whatever fab-carrying row the run already has"; this
/// registers one munich camera instead of relying on ambient rows from other
/// test classes, so the class proves what it claims whether it runs alone or
/// as part of the full suite. Registering a camera drives the real
/// <c>CameraRegisteredDomainEventHandler</c> publish path — the "ingestion
/// path in this run" tasks.md's own wording refers to — rather than a raw SQL
/// seed, so it is not the shortcut US2 explicitly rules out for the seeded
/// chunk row itself.
/// </para>
/// </summary>
[Collection(AspireCollection.Name)]
public class NeutralFabRetentionRowIntegrationTests(AspireFixture aspire, ITestOutputHelper output)
{
    private const string MunichAdminUsername = "admin@munich.test";
    private const string MunichAdminPassword = SeededCredentials.AdminMunich;

    /// <summary>
    /// The hypertable's chunk interval is one month;
    /// <c>RetentionRoundtripIntegrationTests</c> owns -200d and -120d. ~400d
    /// keeps this class in a distinct chunk (G3), verified below rather than
    /// assumed.
    /// </summary>
    private const int SeedAgeInDays = 400;

    private static readonly TimeSpan AnnouncementPollTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan CameraRowPollTimeout = TimeSpan.FromSeconds(20);

    private static Task<Arrangement>? cachedArrangement;

    [Fact]
    public async Task An_archived_chunks_announcement_records_no_fab()
    {
        var arranged = await ArrangedAsync();

        arranged.Announcement.GetProperty("fab").ValueKind.ShouldBe(JsonValueKind.Null);

        var payload = ParsePayload(arranged.Announcement);
        payload.GetProperty("FabId").ValueKind.ShouldBe(JsonValueKind.Null,
            "SC-10 / F1: nothing in the system could set a fab on a chunk announcement — "
            + "the hypertable is time-partitioned only, and the sole publisher passes a literal null");
    }

    [Fact]
    public async Task A_fab_carrying_row_in_the_same_window_is_not_null()
    {
        var arranged = await ArrangedAsync();

        arranged.FabCarryingRow.GetProperty("fab").GetString().ShouldBe("munich",
            "SC-11, counterfactual: this run's ingestion path can write a fab, "
            + "so the null fab on the chunk announcement is not an artefact of a broken pipeline");
    }

    // Spec 306 (#2540) SC-3/SC-4 — the counterfactual that matters: this
    // class's Announcement and UnresolvedFabAuditRowIntegrationTests'
    // NullFabRow both carry fab: null, but a genuinely neutral row is
    // NotApplicable while a fab-owned row whose fab failed to resolve is
    // Unresolved. Neither assertion can pass against a marker that is a
    // constant.
    [Fact]
    public async Task The_archived_chunks_announcement_is_marked_not_applicable()
    {
        var arranged = await ArrangedAsync();

        arranged.Announcement.GetProperty("fab").ValueKind.ShouldBe(JsonValueKind.Null);
        arranged.Announcement.GetProperty("fabAttribution").GetString().ShouldBe("NotApplicable",
            "SC-3 (spec 306): AuditChunkArchivedV1 is fab-neutral by construction (spec 217 F1), "
            + "distinguishing it from a fab-owned row whose fab failed to resolve");
    }

    [Fact]
    public async Task The_fab_carrying_row_in_the_same_window_is_marked_resolved()
    {
        var arranged = await ArrangedAsync();

        arranged.FabCarryingRow.GetProperty("fab").GetString().ShouldBe("munich");
        arranged.FabCarryingRow.GetProperty("fabAttribution").GetString().ShouldBe("Resolved",
            "SC-4 (spec 306) control: a real fab in the same run is Resolved, proving the marker "
            + "isn't a constant across every row this arrangement produces");
    }

    [Fact]
    public async Task The_neutral_announcement_is_reachable_from_a_fab_scoped_timeline()
    {
        var arranged = await ArrangedAsync();
        var chunkIdentifier = arranged.Announcement.GetProperty("resourceIdentifier").GetString()!;
        var announcementAuditIdentifier = arranged.Announcement.GetProperty("auditIdentifier").GetGuid();

        using var munich = await aspire.CreateAuthenticatedClientAsync(
            "audit-observability", MunichAdminUsername, MunichAdminPassword);

        var response = await munich.GetAsync($"/audit/event/{chunkIdentifier}?fabId=munich");
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());

        var page = await response.Content.ReadFromJsonAsync<JsonElement>();
        Guid[] identifiers = [.. page.GetProperty("rows").EnumerateArray()
            .Select(row => row.GetProperty("auditIdentifier").GetGuid())];

        identifiers.ShouldContain(announcementAuditIdentifier,
            "SC-12: #2506 working as intended on the class it was written for");
    }

    [Fact]
    public async Task A_search_for_the_empty_actor_finds_the_announcement_and_nothing_a_person_did()
    {
        var arranged = await ArrangedAsync();

        using var munich = await aspire.CreateAuthenticatedClientAsync(
            "audit-observability", MunichAdminUsername, MunichAdminPassword);

        var response = await munich.GetAsync($"/audit?actor={Guid.Empty}&pageSize=200");
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());

        var page = await response.Content.ReadFromJsonAsync<JsonElement>();
        var rows = page.GetProperty("rows").EnumerateArray().ToList();
        rows.ShouldAllBe(row => row.GetProperty("actorIsSystem").GetBoolean());
        rows.Select(row => row.GetProperty("auditIdentifier").GetGuid())
            .ShouldContain(arranged.Announcement.GetProperty("auditIdentifier").GetGuid());
    }

    /// <summary>
    /// Spec 422 (#3035) item 3. The fab-neutral disjunct of every audit read has a partial
    /// index on the hypertable. Unmeasured by owner decision: this proves the migration
    /// created it with the intended key and predicate, not that a planner uses it.
    /// </summary>
    [Fact]
    public async Task The_not_applicable_partial_index_exists_on_the_hypertable()
    {
        await using var context = await aspire.CreateAuditObservabilityDbContextAsync();

        var definitions = await context.Database
            .SqlQueryRaw<string>(
                """
                SELECT indexdef AS "Value"
                FROM pg_indexes
                WHERE tablename = 'audit_events'
                  AND indexname = 'ix_audit_not_applicable_occurred';
                """)
            .ToArrayAsync();

        var definition = definitions.ShouldHaveSingleItem();
        definition.ShouldContain("(occurred_at)");
        definition.ShouldContain("fab_attribution");
        definition.ShouldContain("'NotApplicable'");
    }

    /// <summary>
    /// Awaits the shared, once-built arrangement. <c>ArrangeOnceAsync</c> is an
    /// instance method — it closes over <c>this.aspire</c> — but is only ever
    /// actually invoked by whichever instance's fact reaches this line first;
    /// the null-coalescing assignment to the <c>static</c> field is what makes
    /// every later instance (xUnit creates one per <c>[Fact]</c>) await that
    /// same task instead of building its own. <c>aspire</c> itself is the same
    /// collection fixture in every instance regardless
    /// (<see cref="AspireCollection"/>), so which instance wins the race is
    /// immaterial.
    /// </summary>
    private Task<Arrangement> ArrangedAsync() => cachedArrangement ??= ArrangeOnceAsync();

    private async Task<Arrangement> ArrangeOnceAsync()
    {
        // Captured before anything else. The integration lane composes the AppHost
        // with E2ETests=true, which keeps Postgres out of the persistent-dev-stack
        // gate: no ContainerLifetime.Persistent, no data volume, so no earlier run's
        // rows are in audit_events. PollForCoveringAnnouncementAsync's freshness
        // check below does not rely on that — a chunk-range match alone would also
        // accept an EARLIER announcement covering the same ~400d moment — so it
        // stays correct if the lane's composition ever starts to persist.
        var arrangementStartedAt = DateTimeOffset.UtcNow;

        var seededMoment = DateTimeOffset.UtcNow.AddDays(-SeedAgeInDays);
        await SeedNullFabBackdatedRowAsync(seededMoment);
        await AssertNoChunkCollisionAsync(seededMoment);

        using var munichAudit = await aspire.CreateAuthenticatedClientAsync(
            "audit-observability", MunichAdminUsername, MunichAdminPassword);

        var announcement = await PollForCoveringAnnouncementAsync(
            munichAudit, seededMoment, arrangementStartedAt);

        using var munichCameras = await aspire.CreateAuthenticatedClientAsync(
            "camera-catalog", MunichAdminUsername, MunichAdminPassword);
        var camera = await RegisterCameraAsync(munichCameras, $"Cam-NeutralFabControl-{Guid.NewGuid():N}");
        var fabCarryingRow = await PollForCameraRowAsync(munichAudit, camera);

        output.WriteLine(
            $"Arrangement complete. seededMoment={seededMoment:O}, arrangementStartedAt={arrangementStartedAt:O}, "
            + $"announcement={announcement}, fabCarryingRow={fabCarryingRow}");

        return new Arrangement(announcement, fabCarryingRow);
    }

    private static async Task<Guid> RegisterCameraAsync(HttpClient client, string name)
    {
        var body = new RegisterCameraBodyBuilder()
            .WithName(name)
            .WithRtspUrl($"rtsp://10.0.5.{Random.Shared.Next(2, 250)}/h264")
            .Build();
        var response = await CameraRequests.RegisterAsync(client, body, "/cameras", CancellationToken.None);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<Guid>();
    }

    private static async Task<JsonElement> PollForCameraRowAsync(HttpClient audit, Guid camera)
    {
        var deadline = DateTime.UtcNow + CameraRowPollTimeout;
        while (DateTime.UtcNow < deadline)
        {
            var response = await audit.GetAsync(
                $"/audit?fabId=munich&eventKind=CameraRegisteredV1&pageSize=50");
            response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());

            var page = await response.Content.ReadFromJsonAsync<JsonElement>();
            foreach (var row in page.GetProperty("rows").EnumerateArray())
            {
                if (row.GetProperty("resourceIdentifier").GetString() == camera.ToString())
                {
                    return row;
                }
            }

            await Task.Delay(TimeSpan.FromMilliseconds(500));
        }

        throw new Xunit.Sdk.XunitException(
            $"No CameraRegisteredV1 audit row for camera {camera} appeared within {CameraRowPollTimeout.TotalSeconds:F0}s.");
    }

    /// <summary>
    /// Copies <c>RetentionRoundtripIntegrationTests.SeedBackdatedRowAsync</c>'s
    /// column list verbatim — the <c>::jsonb</c> cast and the
    /// <c>payload_size_bytes</c> value matter — changing only the timestamp and
    /// the event kind, so this seed is never mistaken for the sibling class's.
    /// </summary>
    private async Task SeedNullFabBackdatedRowAsync(DateTimeOffset occurredAt)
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
                {Guid.CreateVersion7()}, {occurredAt}, {DateTimeOffset.UtcNow}, NULL,
                'NullFabRetentionSeedV1', NULL, NULL, {Guid.Empty}, NULL,
                {Guid.CreateVersion7()}, {emptyJson}::jsonb, 2, 1)
            """);
    }

    /// <summary>
    /// G3. The interval is one month, so a naive far-past seed can still land
    /// in the same chunk as <c>RetentionRoundtripIntegrationTests</c>' -200d or
    /// -120d rows. Verified against <c>timescaledb_information.chunks</c>
    /// rather than assumed: a chunk containing both <paramref name="seededMoment"/>
    /// and one of the sibling's seeded moments is a collision.
    /// </summary>
    private async Task AssertNoChunkCollisionAsync(DateTimeOffset seededMoment)
    {
        var collidesWith200 = await ChunkContainsBothAsync(
            seededMoment, DateTimeOffset.UtcNow.AddDays(-200));
        var collidesWith120 = await ChunkContainsBothAsync(
            seededMoment, DateTimeOffset.UtcNow.AddDays(-120));

        (collidesWith200 || collidesWith120).ShouldBeFalse(
            $"G3: the seeded moment {seededMoment:O} must land in a chunk distinct from "
            + "RetentionRoundtripIntegrationTests' -200d/-120d seeds, or the two classes race for one archive. "
            + $"collidesWith200={collidesWith200}, collidesWith120={collidesWith120}");
    }

    private async Task<bool> ChunkContainsBothAsync(DateTimeOffset first, DateTimeOffset second)
    {
        await using var context = await aspire.CreateAuditObservabilityDbContextAsync();

        var result = await context.Database
            .SqlQuery<int>($"""
                SELECT count(*)::int AS "Value"
                FROM timescaledb_information.chunks
                WHERE hypertable_name = 'audit_events'
                  AND range_start <= {first} AND range_end > {first}
                  AND range_start <= {second} AND range_end > {second}
                """)
            .ToListAsync();
        return result[0] > 0;
    }

    /// <summary>
    /// Matches on chunk range <em>and</em> freshness. Chunk range alone would
    /// accept any announcement in <c>audit_events</c> whose range covers this
    /// run's <paramref name="seededMoment"/>, including one that predates the
    /// run's sweep. The integration lane is not persistent today (it composes
    /// the AppHost with <c>E2ETests=true</c>, so no <c>ContainerLifetime.Persistent</c>
    /// and no data volume), so this is a guard against a composition change, not
    /// against a hazard the lane has now. <paramref name="notBefore"/> — captured
    /// before this run seeded its own row — rules it out: only a row whose
    /// <c>receivedAt</c> postdates it can be this run's own announcement.
    /// </summary>
    private static async Task<JsonElement> PollForCoveringAnnouncementAsync(
        HttpClient audit, DateTimeOffset seededMoment, DateTimeOffset notBefore)
    {
        var deadline = DateTime.UtcNow + AnnouncementPollTimeout;
        while (DateTime.UtcNow < deadline)
        {
            var response = await audit.GetAsync(
                "/audit?eventKind=AuditChunkArchivedV1&pageSize=200");
            response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());

            var page = await response.Content.ReadFromJsonAsync<JsonElement>();
            foreach (var row in page.GetProperty("rows").EnumerateArray())
            {
                if (row.GetProperty("receivedAt").GetDateTimeOffset() < notBefore)
                {
                    continue;
                }

                var payload = ParsePayload(row);
                var from = payload.GetProperty("OccurredFrom").GetDateTimeOffset();
                var until = payload.GetProperty("OccurredUntil").GetDateTimeOffset();
                if (seededMoment >= from && seededMoment < until)
                {
                    return row;
                }
            }

            await Task.Delay(TimeSpan.FromMilliseconds(500));
        }

        throw new Xunit.Sdk.XunitException(
            $"No AuditChunkArchivedV1 announcement covering {seededMoment:O} and received at or after "
            + $"{notBefore:O} appeared within {AnnouncementPollTimeout.TotalSeconds:F0}s.");
    }

    /// <summary>
    /// <c>AuditRowDto.Payload</c> is the verbatim V1 JSON as a string
    /// property, so it is JSON-encoded a second time on the wire and needs a
    /// second parse — unlike <c>RetentionRoundtripIntegrationTests</c>, which
    /// reads the <c>payload::text</c> database column directly.
    /// </summary>
    private static JsonElement ParsePayload(JsonElement row) =>
        JsonElement.Parse(row.GetProperty("payload").GetString()!);

    private sealed record Arrangement(JsonElement Announcement, JsonElement FabCarryingRow);
}
