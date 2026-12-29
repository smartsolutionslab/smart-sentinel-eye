using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SmartSentinelEye.EventIngestion.Application.Retention;
using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.EventIngestion.Infrastructure.Persistence;
using SmartSentinelEye.EventIngestion.Infrastructure.Retention;
using SmartSentinelEye.Integration.Tests.Fixtures;
using SmartSentinelEye.ServiceDefaults;
using SmartSentinelEye.Shared.Contracts;
using SmartSentinelEye.Shared.Contracts.EventIngestion;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.Integration.Tests.EventIngestion;

/// <summary>
/// A month of events leaving the real Postgres, through a real outbox and broker. Every test has
/// fabs and an outbox schema of its own and removes them again.
/// </summary>
[Collection(AspireCollection.Name)]
public sealed class EventMonthRemovalIntegrationTests(AspireFixture aspire) : IAsyncLifetime
{
    private static readonly DateOnly May = new(2024, 5, 1);
    private static readonly DateOnly June = new(2024, 6, 1);

    private readonly string fab = $"t3732{Guid.NewGuid():N}"[..14];
    private readonly string outboxSchema = $"wolverine_t3732_{Guid.NewGuid():N}"[..24];
    private readonly ConcurrentQueue<string> warnings = [];
    private IHost host = null!;

    private string HyphenatedFab => $"{fab}-north";

    public async ValueTask InitializeAsync()
    {
        foreach (var name in new[] { fab, HyphenatedFab })
        {
            await ExecuteAsync(
                $"CREATE TABLE \"events_{name}\" PARTITION OF events FOR VALUES IN ('{name}') PARTITION BY RANGE (ingested_at)");
            await CreateMonthAsync(name, May);
            await CreateMonthAsync(name, June);
        }

        host = await StartHostAsync();

        // Rows leave the outbox once they are sent, so what was committed to it is noted here.
        await ExecuteAsync($"CREATE TABLE {outboxSchema}.announced (message_type text)");
        await ExecuteAsync($"""
            CREATE FUNCTION {outboxSchema}.note() RETURNS trigger LANGUAGE plpgsql AS
            $$ BEGIN INSERT INTO {outboxSchema}.announced VALUES (NEW.message_type); RETURN NULL; END $$
            """);
        await ExecuteAsync(
            $"CREATE TRIGGER note AFTER INSERT ON {outboxSchema}.wolverine_outgoing_envelopes "
            + $"FOR EACH ROW EXECUTE FUNCTION {outboxSchema}.note()");
    }

    public async ValueTask DisposeAsync()
    {
        await host.StopAsync();
        host.Dispose();
        await ExecuteAsync($"DROP SCHEMA IF EXISTS {outboxSchema} CASCADE");
        await ExecuteAsync($"DROP TABLE IF EXISTS \"events_{fab}\", \"events_{HyphenatedFab}\" CASCADE");
    }

    [Fact]
    public async Task Months_are_found_with_their_fab_and_first_day()
    {
        await ExecuteAsync(
            $"CREATE TABLE \"events_{fab}_wide\" PARTITION OF \"events_{fab}\" "
            + "FOR VALUES FROM ('2000-01-01 00:00:00+00') TO ('2001-01-01 00:00:00+00')");
        await ExecuteAsync($"CREATE TABLE \"events_{fab}_rest\" PARTITION OF \"events_{fab}\" DEFAULT");

        using var scope = host.Services.CreateScope();
        var months = await Inventory(scope).ListAsync(CancellationToken.None);

        months.Where(month => month.Fab.Value.StartsWith(fab, StringComparison.Ordinal))
            .OrderBy(month => month.Fab.Value, StringComparer.Ordinal).ThenBy(month => month.FirstDay)
            .ShouldBe([Month(fab, May), Month(fab, June), Month(HyphenatedFab, May), Month(HyphenatedFab, June)]);
    }

    [Fact]
    public async Task A_partition_that_is_no_calendar_month_is_named_in_the_log()
    {
        await ExecuteAsync(
            $"CREATE TABLE \"events_{fab}_shifted\" PARTITION OF \"events_{fab}\" "
            + "FOR VALUES FROM ('2000-04-30 22:00:00+00') TO ('2000-05-31 22:00:00+00')");

        using var scope = host.Services.CreateScope();
        await Inventory(scope).ListAsync(CancellationToken.None);

        warnings.ShouldContain(line => line.Contains($"events_{fab}_shifted", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Only_one_process_holds_the_retention_lock_at_a_time()
    {
        await using var first = await aspire.CreateEventIngestionDbContextAsync();
        await using var second = await aspire.CreateEventIngestionDbContextAsync();

        // The services of the shared stack take the same lock for a moment.
        var held = await TakeLockAsync(first);
        (await new PostgresEventRetentionLock(second).TryTakeAsync(CancellationToken.None)).HasValue.ShouldBeFalse();
        await held.DisposeAsync();

        await (await TakeLockAsync(second)).DisposeAsync();
    }

    [Fact]
    public async Task A_removed_month_is_gone_and_announced_once_and_only_that_month_of_that_fab()
    {
        await ExecuteAsync($"CREATE TABLE \"events_{fab}_202405_copy\" (note text)");
        try
        {
            (await RemoveAsync(Month(fab, May))).ShouldBe(EventMonthRemoval.Removed);

            (await MonthTablesAsync()).ShouldBe(
                [$"events_{HyphenatedFab}_202405", $"events_{HyphenatedFab}_202406", $"events_{fab}_202405_copy", $"events_{fab}_202406"],
                ignoreOrder: true);
            (await AnnouncedAsync()).ShouldBe(1);
        }
        finally
        {
            await ExecuteAsync($"DROP TABLE IF EXISTS \"events_{fab}_202405_copy\"");
        }
    }

    [Fact]
    public async Task A_removed_month_is_recorded_in_the_audit_trail()
    {
        await RemoveAsync(Month(fab, May));

        var deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(60);
        List<string> locations = [];
        while (locations.Count == 0 && DateTimeOffset.UtcNow < deadline)
        {
            await using var audit = await aspire.CreateAuditObservabilityDbContextAsync();
            locations = await audit.Database
                .SqlQuery<string>($"""
                    SELECT resource_identifier AS "Value"
                    FROM audit_events
                    WHERE event_kind = 'EventMonthArchivedV1' AND fab_id = {fab}
                    """)
                .ToListAsync();
            await Task.Delay(TimeSpan.FromMilliseconds(250));
        }

        locations.ShouldBe([$"fab={fab}/year=2024/month=05"]);
    }

    [Fact]
    public async Task A_fab_with_a_hyphen_in_its_name_loses_only_its_own_month()
    {
        (await RemoveAsync(Month(HyphenatedFab, June))).ShouldBe(EventMonthRemoval.Removed);

        (await MonthTablesAsync()).ShouldBe(
            [$"events_{HyphenatedFab}_202405", $"events_{fab}_202405", $"events_{fab}_202406"],
            ignoreOrder: true);
    }

    [Fact]
    public async Task A_month_without_events_goes_without_an_announcement()
    {
        using var scope = host.Services.CreateScope();

        (await Inventory(scope).RemoveAsync(Month(fab, May), Option<EventMonthArchivedV1>.None, CancellationToken.None))
            .ShouldBe(EventMonthRemoval.Removed);

        (await MonthTablesAsync()).ShouldNotContain($"events_{fab}_202405");
        (await AnnouncedAsync()).ShouldBe(0);
    }

    [Fact]
    public async Task A_month_that_is_already_gone_is_not_announced_again()
    {
        await RemoveAsync(Month(fab, May));

        (await RemoveAsync(Month(fab, May))).ShouldBe(EventMonthRemoval.AlreadyGone);

        (await AnnouncedAsync()).ShouldBe(1);
    }

    [Fact]
    public async Task A_removal_that_cannot_commit_keeps_the_month_and_announces_nothing()
    {
        await ExecuteAsync($"""
            CREATE FUNCTION {outboxSchema}.refuse() RETURNS trigger LANGUAGE plpgsql AS
            $$ BEGIN RAISE EXCEPTION 'refused at commit'; END $$
            """);
        await ExecuteAsync(
            $"CREATE CONSTRAINT TRIGGER refuse AFTER INSERT ON {outboxSchema}.wolverine_outgoing_envelopes "
            + $"DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION {outboxSchema}.refuse()");

        var thrown = await Record.ExceptionAsync(() => RemoveAsync(Month(fab, May)));

        thrown.ShouldNotBeNull();
        thrown.ToString().ShouldContain("refused at commit");
        (await MonthTablesAsync()).ShouldContain($"events_{fab}_202405");
        (await AnnouncedAsync()).ShouldBe(0);
    }

    [Fact]
    public async Task A_month_someone_is_reading_stays_without_making_arriving_events_wait_and_goes_later()
    {
        await using var reader = await aspire.CreateEventIngestionDbContextAsync();
        await using (var reading = await reader.Database.BeginTransactionAsync())
        {
#pragma warning disable EF1002
            await reader.Database.ExecuteSqlRawAsync($"LOCK TABLE \"events_{fab}_202405\" IN ACCESS SHARE MODE");
#pragma warning restore EF1002

            // The quickest of three, so that a busy machine does not decide the test.
            List<TimeSpan> insertTimes = [];
            for (var attempt = 0; attempt < 3; attempt++)
            {
                var removal = RemoveAsync(Month(fab, May));
                await Task.Delay(20);
                insertTimes.Add(await InsertIntoJuneAsync());
                (await removal).ShouldBe(EventMonthRemoval.Blocked);
            }

            insertTimes.Min().ShouldBeLessThan(TimeSpan.FromMilliseconds(200));
            (await MonthTablesAsync()).ShouldContain($"events_{fab}_202405");
            (await AnnouncedAsync()).ShouldBe(0);
            await reading.RollbackAsync();
        }

        (await RemoveAsync(Month(fab, May))).ShouldBe(EventMonthRemoval.Removed);
        (await AnnouncedAsync()).ShouldBe(1);
    }

    private static async Task<IAsyncDisposable> TakeLockAsync(EventIngestionDbContext context)
    {
        var deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(30);
        while (DateTimeOffset.UtcNow < deadline)
        {
            var taken = await new PostgresEventRetentionLock(context).TryTakeAsync(CancellationToken.None);
            if (taken.HasValue)
            {
                return taken.Value;
            }

            await Task.Delay(100);
        }

        throw new TimeoutException("the retention lock did not become free within 30 seconds");
    }

    private static EventMonth Month(string fabName, DateOnly firstDay) => new(FabIdentifier.From(fabName), firstDay);

    private static PostgresEventMonthInventory Inventory(IServiceScope scope) =>
        ActivatorUtilities.CreateInstance<PostgresEventMonthInventory>(scope.ServiceProvider);

    private async Task<EventMonthRemoval> RemoveAsync(EventMonth month)
    {
        EventMonthArchivedV1 announcement = new(
            month.Fab.Value,
            month.Start,
            month.End,
            7,
            "event-archive",
            $"fab={month.Fab.Value}/year=2024/month={month.FirstDay:MM}",
            new EventMetadata(Guid.CreateVersion7(), DateTimeOffset.UtcNow, month.Fab.Value, null));

        using var scope = host.Services.CreateScope();
        return await Inventory(scope).RemoveAsync(
            month,
            Option<EventMonthArchivedV1>.Some(announcement),
            CancellationToken.None);
    }

    // The production wiring of outbox and broker. A session outside UTC, as month bounds must not depend on it.
    private async Task<IHost> StartHostAsync()
    {
        var database = await aspire.App.GetConnectionStringAsync(AspireFixture.EventIngestionConnectionName)
            + ";Timezone=Europe/Berlin";
        var builder = Host.CreateEmptyApplicationBuilder(null);
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:event-ingestion-db"] = database,
            ["ConnectionStrings:rabbitmq"] = await aspire.App.GetConnectionStringAsync("rabbitmq"),
        });
        builder.Services.AddLogging(logging => logging.SetMinimumLevel(LogLevel.Warning).AddProvider(new Lines(warnings)));
        builder.Services.AddDbContext<EventIngestionDbContext>(options => options.UseNpgsql(database));
        builder.AddWolverineForContext<EventIngestionDbContext>(
            moduleQueuePrefix: outboxSchema,
            outboxSchema: outboxSchema,
            postgresConnectionName: "event-ingestion-db",
            durableOutboxMessageTypes: [typeof(EventMonthArchivedV1)],
            // Without handlers it takes no message away from the running services.
            configureMore: options => options.Discovery.DisableConventionalDiscovery());

        var started = builder.Build();
        await started.StartAsync();
        return started;
    }

    private Task CreateMonthAsync(string fabName, DateOnly firstDay) =>
        ExecuteAsync(
            $"CREATE TABLE \"events_{fabName}_{firstDay:yyyyMM}\" PARTITION OF \"events_{fabName}\" "
            + $"FOR VALUES FROM ('{firstDay:yyyy-MM-dd} 00:00:00+00') TO ('{firstDay.AddMonths(1):yyyy-MM-dd} 00:00:00+00')");

    private async Task<TimeSpan> InsertIntoJuneAsync()
    {
        var ingestedAt = Month(fab, June).Start.AddDays(3);
        await using var context = await aspire.CreateEventIngestionDbContextAsync();
        await context.Database.OpenConnectionAsync();
        var started = Stopwatch.GetTimestamp();
        await context.Database.ExecuteSqlAsync($$"""
            INSERT INTO events (event_id, fab_id, source, device_id, kind, occurred_at, ingested_at, payload, version)
            VALUES ({{Guid.CreateVersion7()}}, {{fab}}, 'plc', 'station-4', 'Arriving', {{ingestedAt}}, {{ingestedAt}}, '{}'::jsonb, 0)
            """);
        return Stopwatch.GetElapsedTime(started);
    }

    private async Task<List<string>> MonthTablesAsync()
    {
        await using var context = await aspire.CreateEventIngestionDbContextAsync();
        var pattern = $"events_{fab}%\\_2024%";
        return await context.Database
            .SqlQuery<string>($"""
                SELECT relname::text AS "Value" FROM pg_class WHERE relkind = 'r' AND relname LIKE {pattern}
                """)
            .ToListAsync();
    }

    private async Task<int> AnnouncedAsync()
    {
        await using var context = await aspire.CreateEventIngestionDbContextAsync();
#pragma warning disable EF1002
        return await context.Database
            .SqlQueryRaw<int>($"SELECT count(*)::int AS \"Value\" FROM {outboxSchema}.announced")
            .SingleAsync();
#pragma warning restore EF1002
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var context = await aspire.CreateEventIngestionDbContextAsync();
#pragma warning disable EF1002
        await context.Database.ExecuteSqlRawAsync(sql);
#pragma warning restore EF1002
    }

    private sealed class Lines(ConcurrentQueue<string> lines) : ILoggerProvider, ILogger
    {
        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter) => lines.Enqueue(formatter(state, exception));

        public void Dispose()
        {
            // nothing to release
        }
    }
}
