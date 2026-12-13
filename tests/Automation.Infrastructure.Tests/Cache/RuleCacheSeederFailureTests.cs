using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SmartSentinelEye.Automation.Infrastructure.Cache;
using SmartSentinelEye.Automation.Infrastructure.Persistence;

namespace SmartSentinelEye.Automation.Infrastructure.Tests.Cache;

public class RuleCacheSeederFailureTests
{
    [Fact]
    public async Task A_database_that_cannot_be_read_is_logged_once_at_Error_and_the_host_keeps_starting()
    {
        InvalidOperationException outage = new("the rules table cannot be read");
        RecordingLogger logger = new();
        InMemoryRuleCache cache = new();
        RuleCacheSeederHostedService seeder = new(new ThrowingFactory(outage), cache, logger);

        await Should.NotThrowAsync(() => seeder.StartAsync(CancellationToken.None));

        var errors = logger.Entries.Where(entry => entry.Level == LogLevel.Error).ToList();
        errors.Count.ShouldBe(1);
        errors[0].Exception.ShouldBeSameAs(outage);
        errors[0].Message.ShouldStartWith("Rule cache seeding failed");
        cache.Count.ShouldBe(0);
    }

    [Fact]
    public async Task Cancellation_during_seeding_propagates_and_is_not_logged_as_a_failure()
    {
        RecordingLogger logger = new();
        ThrowingFactory cancelled = new(new OperationCanceledException());
        RuleCacheSeederHostedService seeder = new(cancelled, new InMemoryRuleCache(), logger);

        await Should.ThrowAsync<OperationCanceledException>(() => seeder.StartAsync(CancellationToken.None));

        logger.Entries.ShouldNotContain(entry => entry.Level >= LogLevel.Error);
    }

    private sealed class ThrowingFactory(Exception failure) : IDbContextFactory<AutomationDbContext>
    {
        public AutomationDbContext CreateDbContext() => throw failure;

        public Task<AutomationDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            Task.FromException<AutomationDbContext>(failure);
    }

    private sealed class RecordingLogger : ILogger<RuleCacheSeederHostedService>
    {
        public List<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception), exception));
    }
}
