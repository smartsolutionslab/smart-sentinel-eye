using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SmartSentinelEye.EventIngestion.Infrastructure.Persistence;
using SmartSentinelEye.EventIngestion.Infrastructure.Retention;
using SmartSentinelEye.Integration.Tests.Fixtures;

namespace SmartSentinelEye.Integration.Tests.EventIngestion;

/// <summary>The service of the shared stack takes the same lock every few seconds, so taking it is repeated.</summary>
[Collection(AspireCollection.Name)]
public sealed class EventRetentionLockIntegrationTests(AspireFixture aspire)
{
    [Fact]
    public async Task Giving_back_a_lock_whose_session_is_gone_does_not_hide_how_the_run_ended()
    {
        Warnings warnings = new();
        await using var holder = await aspire.CreateEventIngestionDbContextAsync();
        var held = await TakeAsync(holder, warnings);
        await using var other = await aspire.CreateEventIngestionDbContextAsync();
        (await other.Database
            .SqlQuery<int>($"""
                SELECT count(pg_terminate_backend(pid, 10000))::int AS "Value" FROM pg_locks
                WHERE locktype = 'advisory' AND granted
                  AND ((classid::bigint << 32) | objid::bigint) = hashtextextended('event-ingestion retention', 0)
                """)
            .SingleAsync()).ShouldBe(1);

        await Should.NotThrowAsync(async () => await held.DisposeAsync());

        warnings.Messages.ShouldHaveSingleItem().ShouldContain("could not be given back");
        await (await TakeAsync(other, warnings)).DisposeAsync();
    }

    private static async Task<IAsyncDisposable> TakeAsync(EventIngestionDbContext context, Warnings warnings)
    {
        for (var attempt = 0; attempt < 300; attempt++)
        {
            var taken = await new PostgresEventRetentionLock(context, warnings).TryTakeAsync(CancellationToken.None);
            if (taken.HasValue)
            {
                return taken.Value;
            }

            await Task.Delay(100);
        }

        throw new Xunit.Sdk.XunitException("the retention lock did not become free within 30s");
    }

    private sealed class Warnings : ILogger<PostgresEventRetentionLock>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter) => Messages.Add(formatter(state, exception));
    }
}
