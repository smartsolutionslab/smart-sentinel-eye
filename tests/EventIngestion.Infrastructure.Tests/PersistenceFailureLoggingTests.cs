using System.Collections.Concurrent;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SmartSentinelEye.EventIngestion.Domain.DeadLetter;
using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.EventIngestion.Infrastructure.Persistence;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Tests;

/// <summary>Every caller reports a failed write or read itself, so EF Core must not add its own error to each retry.</summary>
public class PersistenceFailureLoggingTests
{
    // Nothing listens on port 1, so every open is refused at once.
    private const string UnreachableDatabase = "Host=127.0.0.1;Port=1;Database=events;Username=u;Password=p;Timeout=2";
    private const string Delete = "DELETE FROM dead_letters";

    [Fact]
    public async Task An_unreachable_database_leaves_the_error_to_the_caller()
    {
        using var host = BuildHost(out var logs);
        await using var context = await CreateContextAsync(host);

        await Should.ThrowAsync<Exception>(() => context.DeadLetters.AsNoTracking().ToListAsync());

        logs.LoudEntityFrameworkEntries().ShouldBeEmpty();
        logs.EntityFrameworkEntries(LogLevel.Debug).ShouldContain(entry => entry.Contains("ConnectionError", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_refused_command_leaves_the_error_to_the_caller()
    {
        using var host = BuildHost(out var logs);
        await using var context = await CreateContextAsync(host, new RefusingDatabase());

        await Should.ThrowAsync<RefusedException>(() => context.Database.ExecuteSqlRawAsync(Delete));

        logs.LoudEntityFrameworkEntries().ShouldBeEmpty();
        logs.EntityFrameworkEntries(LogLevel.Debug).ShouldContain(entry => entry.Contains("CommandError", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_failed_save_leaves_the_error_to_the_caller()
    {
        using var host = BuildHost(out var logs);
        await using var context = await CreateContextAsync(host);
        context.DeadLetters.Add(ADeadLetter());

        await Should.ThrowAsync<Exception>(() => context.SaveChangesAsync());

        logs.LoudEntityFrameworkEntries().ShouldBeEmpty();
        logs.EntityFrameworkEntries(LogLevel.Debug).ShouldContain(entry => entry.Contains("SaveChangesFailed", StringComparison.Ordinal));
    }

    private static DeadLetter ADeadLetter() =>
        DeadLetter.Capture(
            DeliveryTopic.From("fab/munich/plc/press-1"),
            FabIdentifier.From("munich"),
            RawPayload.From("{}"),
            RejectionReason.From("unreadable"),
            DeadLetterReason.Refused,
            kind: null,
            new FixedClock());

    private static IHost BuildHost(out CapturingProvider logs)
    {
        CapturingProvider provider = new();
        var builder = Host.CreateEmptyApplicationBuilder(new());
        builder.Configuration.AddInMemoryCollection(
            [new($"ConnectionStrings:{EventIngestionPersistenceModule.DatabaseConnectionName}", UnreachableDatabase)]);
        builder.Logging.SetMinimumLevel(LogLevel.Debug).AddProvider(provider);
        builder.AddEventIngestionPersistence();
        logs = provider;
        return builder.Build();
    }

    private static async Task<EventIngestionDbContext> CreateContextAsync(IHost host, params IInterceptor[] interceptors)
    {
        await using var registered = await host.Services
            .GetRequiredService<IDbContextFactory<EventIngestionDbContext>>()
            .CreateDbContextAsync();
        var options = new DbContextOptionsBuilder<EventIngestionDbContext>(
                host.Services.GetRequiredService<DbContextOptions<EventIngestionDbContext>>())
            .AddInterceptors(interceptors)
            .Options;
        return new EventIngestionDbContext(options);
    }

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => new(2026, 5, 29, 2, 0, 0, TimeSpan.Zero);
    }

    private sealed class RefusedException : DbException
    {
        public RefusedException()
            : base("the database refused the write")
        {
        }
    }

    private sealed class RefusingDatabase : DbCommandInterceptor, IDbConnectionInterceptor
    {
        public ValueTask<InterceptionResult> ConnectionOpeningAsync(
            DbConnection connection,
            ConnectionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default) => new(InterceptionResult.Suppress());

        public ValueTask<InterceptionResult> ConnectionClosingAsync(
            DbConnection connection,
            ConnectionEventData eventData,
            InterceptionResult result) => new(InterceptionResult.Suppress());

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default) => throw new RefusedException();
    }

    private sealed class CapturingProvider : ILoggerProvider
    {
        private readonly ConcurrentQueue<(string Category, LogLevel Level, string Text)> entries = [];

        public IReadOnlyList<string> LoudEntityFrameworkEntries() =>
            [.. EntityFramework().Where(entry => entry.Level >= LogLevel.Warning).Select(entry => entry.Text)];

        public IReadOnlyList<string> EntityFrameworkEntries(LogLevel level) =>
            [.. EntityFramework().Where(entry => entry.Level == level).Select(entry => entry.Text)];

        public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

        public void Dispose()
        {
        }

        private IEnumerable<(string Category, LogLevel Level, string Text)> EntityFramework() =>
            entries.Where(entry => entry.Category.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal));

        private sealed class Logger(CapturingProvider owner, string category) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter) =>
                owner.entries.Enqueue((category, logLevel, $"{eventId.Name}: {formatter(state, exception)}"));
        }
    }
}
