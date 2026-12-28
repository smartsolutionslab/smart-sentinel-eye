using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SmartSentinelEye.EventIngestion.Infrastructure.Persistence;
using SmartSentinelEye.Integration.Tests.Fixtures;

namespace SmartSentinelEye.Integration.Tests.EventIngestion;

/// <summary>
/// Real-database behaviour of <see cref="EventPartitionRollover"/>. Each test
/// creates its own throwaway fab partitions (a hex suffix keeps them apart from
/// the realm's fabs) and drops them again, so the shared stack is left as found.
/// </summary>
[Collection(AspireCollection.Name)]
public class EventPartitionRolloverIntegrationTests(AspireFixture aspire)
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Bounds_are_utc_month_starts_even_when_the_session_time_zone_is_not_utc()
    {
        var fab = NewFab();
        await CreateFabPartitionAsync(fab);
        try
        {
            await RollCapturingAsync(await FactoryAsync("Europe/Berlin"), Now);

            var bound = await BoundAsync($"events_{fab}_202612");
            bound.ShouldBe("FOR VALUES FROM ('2026-12-01 00:00:00+00') TO ('2027-01-01 00:00:00+00')");
        }
        finally
        {
            await DropFabPartitionAsync(fab);
        }
    }

    [Fact]
    public async Task One_fabs_failing_ddl_does_not_stop_the_other_fabs_and_the_pass_still_fails()
    {
        var failing = NewFab();
        var healthyA = NewFab();
        var healthyB = NewFab();
        await CreateFabPartitionAsync(failing);
        await CreateFabPartitionAsync(healthyA);
        await CreateFabPartitionAsync(healthyB);

        // Overlaps every month the pass wants, under a name it does not know,
        // so CREATE TABLE IF NOT EXISTS cannot skip it.
        await ExecuteAsync(
            $"CREATE TABLE \"events_{failing}_wide\" PARTITION OF \"events_{failing}\" " +
            "FOR VALUES FROM ('2000-01-01 00:00:00+00') TO ('2100-01-01 00:00:00+00')");
        try
        {
            var thrown = await RollCapturingAsync(await FactoryAsync(null), Now);

            thrown.ShouldNotBeNull("the pass hid a failing fab");
            foreach (var healthy in new[] { healthyA, healthyB })
            {
                var months = await MonthlyPartitionsAsync($"events_{healthy}");
                months.ShouldBe(
                    [$"events_{healthy}_202612", $"events_{healthy}_202701", $"events_{healthy}_202702"],
                    ignoreOrder: true,
                    $"{healthy} was skipped after another fab failed");
            }
        }
        finally
        {
            await DropFabPartitionAsync(failing);
            await DropFabPartitionAsync(healthyA);
            await DropFabPartitionAsync(healthyB);
        }
    }

    [Fact]
    public async Task A_lock_held_on_one_fab_fails_that_fab_quickly_instead_of_queueing_behind_it()
    {
        var locked = NewFab();
        var other = NewFab();
        await CreateFabPartitionAsync(locked);
        await CreateFabPartitionAsync(other);

        await using var holder = await aspire.CreateEventIngestionDbContextAsync();
        await using var transaction = await holder.Database.BeginTransactionAsync();
#pragma warning disable EF1002
        await holder.Database.ExecuteSqlRawAsync($"LOCK TABLE \"events_{locked}\" IN ACCESS SHARE MODE");
#pragma warning restore EF1002
        Exception? thrown = null;
        var finished = false;
        try
        {
            var roll = RollCapturingAsync(await FactoryAsync(null), DateTimeOffset.UtcNow);
            finished = await Task.WhenAny(roll, Task.Delay(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken)) == roll;
            finished.ShouldBeTrue("the pass queued behind the open transaction instead of giving up");
            thrown = await roll;
        }
        finally
        {
            await transaction.RollbackAsync();
        }

        try
        {
            thrown.ShouldNotBeNull("the pass hid the fab it could not reach");
            (await MonthlyPartitionsAsync($"events_{other}")).Count.ShouldBe(3);
        }
        finally
        {
            await DropFabPartitionAsync(locked);
            await DropFabPartitionAsync(other);
        }
    }

    [Fact]
    public async Task A_failing_fab_is_logged_once_at_error_with_its_exception_and_nothing_claims_the_others_were_rolled()
    {
        var failing = NewFab();
        await CreateFabPartitionAsync(failing);
        await ExecuteAsync(
            $"CREATE TABLE \"events_{failing}_wide\" PARTITION OF \"events_{failing}\" " +
            "FOR VALUES FROM ('2000-01-01 00:00:00+00') TO ('2100-01-01 00:00:00+00')");
        try
        {
            CapturingLogs logs = new();
            EventPartitionRollover rollover = new(await FactoryAsync(null), logs.For<EventPartitionRollover>());
            EventPartitionRolloverHostedService service = new(
                rollover,
                TimeProvider.System,
                logs.For<EventPartitionRolloverHostedService>());

            await service.StartAsync(CancellationToken.None);
            try
            {
                await WaitUntilAsync(() => logs.Entries.Any(e => e.Level == LogLevel.Error));
                await Task.Delay(500);
            }
            finally
            {
                await service.StopAsync(CancellationToken.None);
            }

            var errors = logs.Entries.Where(e => e.Level >= LogLevel.Error).ToList();
            errors.Count.ShouldBe(1, "the failing fab was logged more than once: " + string.Join(" | ", errors.Select(e => e.Message)));
            errors[0].Exception.ShouldNotBeNull();
            logs.Entries.ShouldNotContain(e => e.Message.Contains("still rolled", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            await DropFabPartitionAsync(failing);
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(30);
        while (DateTimeOffset.UtcNow < deadline && !condition())
        {
            await Task.Delay(50);
        }
    }

    private sealed class CapturingLogs
    {
        private readonly List<(LogLevel Level, string Message, Exception? Exception)> entries = [];

        public IReadOnlyList<(LogLevel Level, string Message, Exception? Exception)> Entries
        {
            get
            {
                lock (entries)
                {
                    return [.. entries];
                }
            }
        }

        public ILogger<T> For<T>() => new Logger<T>(this);

        private sealed class Logger<T>(CapturingLogs owner) : ILogger<T>
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                lock (owner.entries)
                {
                    owner.entries.Add((logLevel, formatter(state, exception), exception));
                }
            }
        }
    }

    private static string NewFab() => $"t3294{Guid.NewGuid():N}"[..14];

    private static async Task<Exception?> RollCapturingAsync(
        IDbContextFactory<EventIngestionDbContext> contexts,
        DateTimeOffset now)
    {
        EventPartitionRollover rollover = new(contexts, NullLogger<EventPartitionRollover>.Instance);
        return await Record.ExceptionAsync(() => rollover.RollAsync(now, CancellationToken.None));
    }

    private async Task<IDbContextFactory<EventIngestionDbContext>> FactoryAsync(string? timeZone)
    {
        var connectionString = await aspire.App.GetConnectionStringAsync(AspireFixture.EventIngestionConnectionName)
            ?? throw new InvalidOperationException("event-ingestion-db was not provisioned.");
        if (timeZone is not null)
        {
            connectionString += $";Timezone={timeZone}";
        }

        DbContextOptionsBuilder<EventIngestionDbContext> options = new();
        options.UseNpgsql(connectionString);
        return new Factory(options.Options);
    }

    private async Task CreateFabPartitionAsync(string fab)
        => await ExecuteAsync(
            $"CREATE TABLE \"events_{fab}\" PARTITION OF events FOR VALUES IN ('{fab}') PARTITION BY RANGE (ingested_at)");

    private async Task DropFabPartitionAsync(string fab)
        => await ExecuteAsync($"DROP TABLE IF EXISTS \"events_{fab}\" CASCADE");

    private async Task ExecuteAsync(string sql)
    {
        await using var database = await aspire.CreateEventIngestionDbContextAsync();
#pragma warning disable EF1002
        await database.Database.ExecuteSqlRawAsync(sql);
#pragma warning restore EF1002
    }

    private async Task<string?> BoundAsync(string table)
    {
        // A UTC session, so pg_get_expr renders the instants as stored.
        await using var database = await UtcContextAsync();
        var bounds = await database.Database
            .SqlQueryRaw<string>(
                "SELECT pg_get_expr(relpartbound, oid) AS \"Value\" FROM pg_class WHERE relname = {0}",
                table)
            .ToListAsync();
        return bounds.SingleOrDefault();
    }

    private async Task<IReadOnlyList<string>> MonthlyPartitionsAsync(string fabPartition)
    {
        await using var database = await aspire.CreateEventIngestionDbContextAsync();
        return await database.Database
            .SqlQueryRaw<string>("""
                SELECT child.relname AS "Value"
                FROM   pg_inherits
                JOIN   pg_class parent ON pg_inherits.inhparent = parent.oid
                JOIN   pg_class child  ON pg_inherits.inhrelid  = child.oid
                WHERE  parent.relname = {0}
                """, fabPartition)
            .ToListAsync();
    }

    private async Task<EventIngestionDbContext> UtcContextAsync()
    {
        var contexts = await FactoryAsync("UTC");
        return await contexts.CreateDbContextAsync();
    }

    private sealed class Factory(DbContextOptions<EventIngestionDbContext> options)
        : IDbContextFactory<EventIngestionDbContext>
    {
        public EventIngestionDbContext CreateDbContext() => new(options);
    }
}
