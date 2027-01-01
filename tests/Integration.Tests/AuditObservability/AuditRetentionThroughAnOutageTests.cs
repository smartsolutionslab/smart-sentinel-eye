using System.IO;
using System.IO.Compression;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SmartSentinelEye.AuditObservability.Infrastructure.Persistence;
using SmartSentinelEye.Integration.Tests.Builders.CameraCatalog;
using SmartSentinelEye.Integration.Tests.EventIngestion;
using SmartSentinelEye.Integration.Tests.Fixtures;

namespace SmartSentinelEye.Integration.Tests.AuditObservability;

/// <summary>The running service archives and drops an old chunk, and loses the archive store on the way.</summary>
[Collection(AspireCollection.Name)]
[Trait("Category", "Disruptive")]
public sealed class AuditRetentionThroughAnOutageTests(AspireFixture aspire, ITestOutputHelper output) : IAsyncLifetime
{
    private const string Service = "audit-observability";
    private const string Store = "object-store";
    private const string SeededKind = "AuditOutageSeedV1";

    // Something in front of a stopped store may still accept connections. The client then waits its
    // two minutes, three times.
    private static readonly TimeSpan SilenceUntilReported = TimeSpan.FromMinutes(8);

    // A month that no other retention test uses.
    private static readonly DateTimeOffset OccurredAt = DateTimeOffset.UtcNow.AddDays(-500);

    private readonly ResourceSwitch resources = new(aspire, output);

    private LogCapture log = null!;

    public async ValueTask InitializeAsync()
    {
        log = aspire.CaptureLogs(Service);
        await AuditArchive.WaitUntilUpAsync(aspire);
    }

    // The service's own account of the runs, whether the test passed or not.
    public ValueTask DisposeAsync()
    {
        foreach (var line in log.Lines.Where(line => !line.Contains("HTTP", StringComparison.OrdinalIgnoreCase)
            && !line.Contains("Polly", StringComparison.Ordinal)
            && !line.Contains("Execution attempt", StringComparison.Ordinal)))
        {
            output.WriteLine(line);
        }

        log.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task A_chunk_outlives_a_store_that_stops_during_the_run_and_is_archived_and_dropped_once_it_is_back()
    {
        try
        {
            var linesBefore = log.Lines.Count;
            await StopTheStoreDuringARunAsync();
            await WaitForAsync(
                () => Task.FromResult(log.Lines.Skip(linesBefore).Any(
                    line => line.Contains("The audit archive did not answer", StringComparison.Ordinal))),
                "the service did not report the silent store",
                SilenceUntilReported);

            await ShouldStillRecordAuditRowsAsync();
            (await CountSeededAsync()).ShouldBe(3);
            (await AnnouncedKeysAsync()).ShouldBeEmpty();
        }
        finally
        {
            await resources.StartAsync(Store);
        }

        await WaitForAsync(async () => await CountSeededAsync() == 0, "the chunk was not dropped after the store was back");
        await WaitForAsync(async () => (await AnnouncedKeysAsync()).Count > 0, "the archived chunk was not announced");
        var key = (await AnnouncedKeysAsync()).ShouldHaveSingleItem();
        using var archive = await AuditArchive.OpenAsync(aspire);
        (await CountArchivedAsync(archive, key)).ShouldBe(3);
        (await RecordedRowsAsync(archive, key)).ShouldBe(3);
    }

    private static async Task<int> CountArchivedAsync(ArchiveStore archive, string key)
    {
        using var found = await archive.Client.GetObjectAsync(AuditArchive.Bucket, key);
        await using GZipStream gzip = new(found.ResponseStream, CompressionMode.Decompress);
        using StreamReader reader = new(gzip);
        var rows = 0;
        while (await reader.ReadLineAsync() is { } line)
        {
            line.ShouldContain(SeededKind);
            rows++;
        }

        return rows;
    }

    private static async Task<int> RecordedRowsAsync(ArchiveStore archive, string key)
    {
        var record = key.Replace(".ndjson.gz", ".complete.json", StringComparison.Ordinal);
        using var found = await archive.Client.GetObjectAsync(AuditArchive.Bucket, record);
        return (await JsonSerializer.DeserializeAsync<JsonElement>(found.ResponseStream)).GetProperty("events").GetInt32();
    }

    // The locked chunk holds the run up, so that the store is certain to stop in the middle of it.
    private async Task StopTheStoreDuringARunAsync()
    {
        await using var locking = await aspire.CreateAuditObservabilityDbContextAsync();
        await using var pause = await TakeRetentionLockAsync();
        await SeedAsync();
        var chunk = await ChunkTableAsync();
        await using var held = await locking.Database.BeginTransactionAsync();
#pragma warning disable EF1002
        await locking.Database.ExecuteSqlRawAsync($"LOCK TABLE {chunk} IN ACCESS EXCLUSIVE MODE");
#pragma warning restore EF1002

        await pause.DisposeAsync();
        await WaitForAsync(() => IsRunWaitingAsync(chunk), "no retention run reached the chunk");
        await resources.StopAsync(Store);
        output.WriteLine("the store stopped while a run was waiting for the chunk");
        await held.RollbackAsync();
    }

    private async Task<Pause> TakeRetentionLockAsync()
    {
        PostgresAuditRetentionLock retentionLock = new(new Contexts(aspire), NullLogger<PostgresAuditRetentionLock>.Instance);
        IAsyncDisposable? held = null;
        await WaitForAsync(
            async () =>
            {
                var taken = await retentionLock.TryTakeAsync(CancellationToken.None);
                held = taken.HasValue ? taken.Value : null;
                return taken.HasValue;
            },
            "the retention lock did not become free");
        return new Pause(held!);
    }

    private async Task SeedAsync()
    {
        await using var context = await aspire.CreateAuditObservabilityDbContextAsync();
        await context.Database.ExecuteSqlAsync($$"""
            INSERT INTO audit_events (
                audit_id, occurred_at, received_at, event_kind, actor_identifier,
                event_identifier, payload, payload_size_bytes, schema_version)
            SELECT gen_random_uuid(), {{OccurredAt}} + number * interval '1 second', now(), {{SeededKind}},
                {{Guid.Empty}}, gen_random_uuid(), '{}'::jsonb, 2, 1
            FROM generate_series(1, 3) AS number
            """);
    }

    private async Task ShouldStillRecordAuditRowsAsync()
    {
        using var admin = await aspire.CreateAdminClientAsync("camera-catalog");
        var body = new RegisterCameraBodyBuilder()
            .WithName($"Audit-Outage-{Guid.CreateVersion7():N}")
            .WithRtspUrl("rtsp://10.0.9.43/h264")
            .Build();

        using var registered = await CameraRequests.RegisterAsync(admin, body, "/cameras", CancellationToken.None);

        registered.StatusCode.ShouldBe(HttpStatusCode.Created);
        var camera = (await registered.Content.ReadFromJsonAsync<Guid>()).ToString();
        await WaitForAsync(
            async () =>
            {
                await using var context = await aspire.CreateAuditObservabilityDbContextAsync();
                return await context.Database
                    .SqlQuery<int>($"""
                        SELECT count(*)::int AS "Value" FROM audit_events
                        WHERE event_kind = 'CameraRegisteredV1' AND resource_identifier = {camera}
                          AND occurred_at > now() - interval '1 day'
                        """)
                    .SingleAsync() == 1;
            },
            "the camera's registration was not recorded");
        output.WriteLine("an audit row was recorded while the store was down");
    }

    private async Task<string> ChunkTableAsync()
    {
        await using var context = await aspire.CreateAuditObservabilityDbContextAsync();
        return await context.Database
            .SqlQuery<string>($"""
                SELECT format('%I.%I', chunk_schema, chunk_name) AS "Value"
                FROM timescaledb_information.chunks
                WHERE hypertable_name = 'audit_events' AND range_start <= {OccurredAt} AND range_end > {OccurredAt}
                """)
            .SingleAsync();
    }

    private async Task<bool> IsRunWaitingAsync(string chunk)
    {
        await using var context = await aspire.CreateAuditObservabilityDbContextAsync();
        return await context.Database
            .SqlQuery<int>($"""
                SELECT count(*)::int AS "Value"
                FROM pg_locks JOIN pg_stat_activity USING (pid)
                WHERE relation = {chunk}::regclass AND NOT granted AND query LIKE 'SELECT a.audit_id%'
                """)
            .SingleAsync() > 0;
    }

    private async Task<int> CountSeededAsync()
    {
        await using var context = await aspire.CreateAuditObservabilityDbContextAsync();
        return await context.Database
            .SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM audit_events WHERE event_kind = {SeededKind}")
            .SingleAsync();
    }

    private async Task<List<string>> AnnouncedKeysAsync()
    {
        await using var context = await aspire.CreateAuditObservabilityDbContextAsync();
        return await context.Database
            .SqlQuery<string>($"""
                SELECT payload ->> 'ArchiveObjectKey' AS "Value"
                FROM audit_events
                WHERE event_kind = 'AuditChunkArchivedV1'
                  AND (payload ->> 'OccurredFrom')::timestamptz <= {OccurredAt}
                  AND (payload ->> 'OccurredUntil')::timestamptz > {OccurredAt}
                """)
            .ToListAsync();
    }

    private static async Task WaitForAsync(Func<Task<bool>> condition, string otherwise, TimeSpan? patience = null)
    {
        var deadline = DateTimeOffset.UtcNow + (patience ?? TimeSpan.FromMinutes(2));
        while (!await condition())
        {
            if (DateTimeOffset.UtcNow > deadline)
            {
                throw new TimeoutException(otherwise);
            }

            await Task.Delay(TimeSpan.FromMilliseconds(250));
        }
    }

    /// <summary>Given back in the middle of the test, and again by a test that failed before.</summary>
    private sealed class Pause(IAsyncDisposable held) : IAsyncDisposable
    {
        private bool ended;

        public async ValueTask DisposeAsync()
        {
            if (!ended)
            {
                ended = true;
                await held.DisposeAsync();
            }
        }
    }

    private sealed class Contexts(AspireFixture aspire) : IDbContextFactory<AuditObservabilityDbContext>
    {
        public AuditObservabilityDbContext CreateDbContext() => throw new NotSupportedException();

        public Task<AuditObservabilityDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            aspire.CreateAuditObservabilityDbContextAsync(cancellationToken);
    }
}
