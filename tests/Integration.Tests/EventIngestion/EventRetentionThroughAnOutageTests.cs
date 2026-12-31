using Microsoft.EntityFrameworkCore;
using SmartSentinelEye.Integration.Tests.Builders.EventIngestion;
using SmartSentinelEye.Integration.Tests.Fixtures;

namespace SmartSentinelEye.Integration.Tests.EventIngestion;

/// <summary>The running service archives and removes an old month, and loses the archive store on the way.</summary>
[Collection(AspireCollection.Name)]
[Trait("Category", "Disruptive")]
public sealed class EventRetentionThroughAnOutageTests(AspireFixture aspire, ITestOutputHelper output) : IAsyncLifetime
{
    private const string Service = "event-ingestion";
    private const string Store = "object-store";

    // "Terminated" has no KnownResourceStates constant.
    private static readonly string[] StoppedStates =
    [
        KnownResourceStates.Finished,
        KnownResourceStates.Exited,
        "Terminated",
    ];

    // Something in front of a stopped store may still accept connections. The client then waits its
    // two minutes, three times.
    private static readonly TimeSpan SilenceUntilReported = TimeSpan.FromMinutes(8);

    private readonly string fab = $"t3799{Guid.NewGuid():N}"[..14];

    private LogCapture log = null!;

    private string MonthTable => $"events_{fab}_202405";

    public async ValueTask InitializeAsync()
    {
        log = aspire.CaptureLogs(Service);
        await ExecuteAsync(
            $"CREATE TABLE \"events_{fab}\" PARTITION OF events FOR VALUES IN ('{fab}') PARTITION BY RANGE (ingested_at)");
        await ExecuteAsync(
            $"CREATE TABLE \"{MonthTable}\" PARTITION OF \"events_{fab}\" "
            + "FOR VALUES FROM ('2024-05-01 00:00:00+00') TO ('2024-06-01 00:00:00+00')");
        await ExecuteAsync($$"""
            INSERT INTO events (event_id, fab_id, source, device_id, kind, occurred_at, ingested_at, payload, version)
            SELECT gen_random_uuid(), '{{fab}}', 'plc', 'station-4', 'Old', arrived, arrived, '{}'::jsonb, 0
            FROM unnest(ARRAY['2024-05-03 08:00:00+00', '2024-05-03 09:00:00+00', '2024-05-17 08:00:00+00']::timestamptz[]) AS arrived
            """);
    }

    // The service's own account of the runs, whether the test passed or not.
    public async ValueTask DisposeAsync()
    {
        foreach (var line in log.Lines.Where(line => !line.Contains("HTTP", StringComparison.OrdinalIgnoreCase)
            && !line.Contains("Polly", StringComparison.Ordinal)
            && !line.Contains("Execution attempt", StringComparison.Ordinal)))
        {
            output.WriteLine(line);
        }

        log.Dispose();
        await ExecuteAsync($"DROP TABLE IF EXISTS \"events_{fab}\" CASCADE");
    }

    [Fact]
    public async Task A_month_outlives_a_store_that_stops_during_the_run_and_is_archived_and_removed_once_it_is_back()
    {
        try
        {
            await StopTheStoreDuringARunAsync();
            await WaitForAsync(
                () => Task.FromResult(log.Lines.Any(line => IsAbout(line, "The event archive did not answer"))),
                "the service did not report the silent store",
                SilenceUntilReported);

            await ShouldAcceptAndStoreAnEventAsync();
            (await CountOldEventsAsync()).ShouldBe(3);
        }
        finally
        {
            await StartAsync(Store);
        }

        await RestartServiceAsync();

        await WaitForAsync(async () => !await MonthExistsAsync(), "the month was not removed after the store was back");
        await WaitForAsync(
            async () => (await AuditedAsync()).Count > 0,
            "the removal did not reach the audit trail");
        (await AuditedAsync()).ShouldBe([$"fab={fab}/year=2024/month=05"]);
        (await ArchivedObjectsAsync()).ShouldBe(
        [
            $"fab={fab}/year=2024/month=05/day=03.complete.json",
            $"fab={fab}/year=2024/month=05/day=03.ndjson.gz",
            $"fab={fab}/year=2024/month=05/day=17.complete.json",
            $"fab={fab}/year=2024/month=05/day=17.ndjson.gz",
        ]);
    }

    // The locked month holds the run up, so that the store is certain to stop in the middle of it.
    private async Task StopTheStoreDuringARunAsync()
    {
        await using var locking = await aspire.CreateEventIngestionDbContextAsync();
        await using var held = await locking.Database.BeginTransactionAsync();
#pragma warning disable EF1002
        await locking.Database.ExecuteSqlRawAsync($"LOCK TABLE \"{MonthTable}\" IN ACCESS EXCLUSIVE MODE");
#pragma warning restore EF1002

        await RestartServiceAsync();
        await WaitForAsync(IsRunWaitingAsync, "no retention run reached the month");
        await StopAsync(Store);
        output.WriteLine("the store stopped while a run was waiting for the month");
        await held.RollbackAsync();
    }

    private bool IsAbout(string line, string message) =>
        line.Contains(message, StringComparison.Ordinal) && line.Contains(fab, StringComparison.Ordinal);

    private async Task ShouldAcceptAndStoreAnEventAsync()
    {
        var kind = $"Outage{Guid.NewGuid():N}"[..20];
        using var client = await aspire.CreateAdminClientAsync(Service);
        var body = new IngestManualEventBodyBuilder()
            .WithDeviceId("station-4")
            .WithKind(kind)
            .WithOccurredAt(DateTimeOffset.UtcNow)
            .WithNote("while the archive store is down")
            .Build();

        using var answer = await EventRequests.IngestManualAsync(client, body, "munich", null, CancellationToken.None);

        answer.StatusCode.ShouldBe(HttpStatusCode.Created);
        await WaitForAsync(
            async () => await CountAsync($"SELECT count(*)::int AS \"Value\" FROM events WHERE kind = '{kind}'") == 1,
            "the accepted event was not stored");
        output.WriteLine("an event was accepted and stored while the store was down");
    }

    private Task<int> CountOldEventsAsync() => CountAsync($"SELECT count(*)::int AS \"Value\" FROM \"{MonthTable}\"");

    private async Task<bool> MonthExistsAsync() =>
        await CountAsync($"SELECT count(*)::int AS \"Value\" FROM pg_class WHERE relname = '{MonthTable}'") > 0;

    private async Task<bool> IsRunWaitingAsync() =>
        await CountAsync(
            "SELECT count(*)::int AS \"Value\" FROM pg_locks JOIN pg_class ON pg_class.oid = relation "
            + $"WHERE relname = '{MonthTable}' AND NOT granted") > 0;

    private async Task<List<string>> AuditedAsync()
    {
        await using var audit = await aspire.CreateAuditObservabilityDbContextAsync();
        return await audit.Database
            .SqlQuery<string>($"""
                SELECT resource_identifier AS "Value"
                FROM audit_events
                WHERE event_kind = 'EventMonthArchivedV1' AND fab_id = {fab}
                """)
            .ToListAsync();
    }

    private async Task<List<string>> ArchivedObjectsAsync()
    {
        using var store = ArchiveStore.From(await aspire.App.GetConnectionStringAsync("event-archive"));
        var found = await store.Client.ListObjectsV2Async(
            new() { BucketName = "event-archive", Prefix = $"fab={fab}/" });
        return [.. (found.S3Objects ?? []).Select(item => item.Key).Order(StringComparer.Ordinal)];
    }

    private async Task<int> CountAsync(string sql)
    {
        await using var context = await aspire.CreateEventIngestionDbContextAsync();
#pragma warning disable EF1002
        return await context.Database.SqlQueryRaw<int>(sql).SingleAsync();
#pragma warning restore EF1002
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var context = await aspire.CreateEventIngestionDbContextAsync();
        await context.Database.OpenConnectionAsync();
        await using var command = context.Database.GetDbConnection().CreateCommand();
#pragma warning disable CA2100
        command.CommandText = sql;
#pragma warning restore CA2100
        await command.ExecuteNonQueryAsync();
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

    // A restart that failed must not leave the service down for the tests that follow.
    private async Task RestartServiceAsync()
    {
        try
        {
            await StopAsync(Service);
        }
        finally
        {
            await StartAsync(Service);
        }
    }

    private async Task StopAsync(string resource)
    {
        await CommandAsync(resource, KnownResourceCommands.StopCommand);
        await aspire.App.ResourceNotifications
            .WaitForResourceAsync(
                resource,
                found => found.Snapshot.State?.Text is { } state
                    && StoppedStates.Contains(state, StringComparer.OrdinalIgnoreCase),
                CancellationToken.None)
            .WaitAsync(TimeSpan.FromMinutes(1));
    }

    private async Task StartAsync(string resource)
    {
        await CommandAsync(resource, KnownResourceCommands.StartCommand);

        // On its way up a resource passes through an unavailable state, at which the default gives up.
        await aspire.App.ResourceNotifications
            .WaitForResourceHealthyAsync(resource, WaitBehavior.WaitOnResourceUnavailable, CancellationToken.None)
            .WaitAsync(TimeSpan.FromMinutes(2));
    }

    private async Task CommandAsync(string resource, string command)
    {
        var commands = aspire.App.Services.GetRequiredService<ResourceCommandService>();
        var result = await commands.ExecuteCommandAsync(resource, command, CancellationToken.None);
        output.WriteLine($"{DateTimeOffset.UtcNow:O} {command} {resource}: success={result.Success} {result.Message}");
    }
}
