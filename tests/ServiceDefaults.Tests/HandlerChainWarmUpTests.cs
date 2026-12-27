using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Wolverine;

namespace SmartSentinelEye.ServiceDefaults.Tests;

/// <summary>
/// Wolverine builds a handler chain on its first message, and the first build in a process pays the
/// compiler's cold start. The observable is Wolverine's own build log, not a timing.
/// </summary>
public sealed class HandlerChainWarmUpTests
{
    private const string GraphCategory = "Wolverine.Runtime.Handlers.HandlerGraph";

    public sealed record FirstProbeV1(Guid Identifier);

    public sealed record SecondProbeV1(Guid Identifier);

    public sealed record UnbuildableProbeV1(Guid Identifier);

    public interface INeverRegistered;

    private sealed class ProbeDbContext(DbContextOptions<ProbeDbContext> options) : DbContext(options);

    public static class FirstProbeHandler
    {
        public static Task Handle(FirstProbeV1 message) => Task.CompletedTask;
    }

    public static class SecondProbeHandler
    {
        public static Task Handle(SecondProbeV1 message) => Task.CompletedTask;
    }

    public static class UnbuildableProbeHandler
    {
        public static Task Handle(UnbuildableProbeV1 message, INeverRegistered dependency) => Task.CompletedTask;
    }

    [Fact]
    public async Task Every_handler_chain_is_built_by_the_time_the_host_has_started()
    {
        var logs = new LogSink();

        using var host = await StartAsync(logs, typeof(FirstProbeHandler), typeof(SecondProbeHandler));

        logs.Built(nameof(FirstProbeV1)).ShouldBeTrue("the first chain was left for its first message");
        logs.Built(nameof(SecondProbeV1)).ShouldBeTrue("the second chain was left for its first message");
    }

    [Fact]
    public async Task A_chain_that_cannot_be_built_is_logged_and_neither_stops_the_start_nor_the_other_chains()
    {
        var logs = new LogSink();

        using var host = await StartAsync(logs, typeof(UnbuildableProbeHandler), typeof(FirstProbeHandler));

        logs.Built(nameof(FirstProbeV1)).ShouldBeTrue("one broken chain must not cost the others their warm-up");
        logs.Entries.ShouldContain(
            entry => entry.Level == LogLevel.Warning
                && entry.Message.Contains(nameof(UnbuildableProbeV1), StringComparison.Ordinal),
            "the failed build was not reported");
    }

    private static async Task<IHost> StartAsync(LogSink logs, params Type[] handlerTypes)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Logging.AddProvider(logs);
        builder.Logging.AddFilter<LogSink>(GraphCategory, LogLevel.Debug);
        builder.Configuration.AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["ConnectionStrings:probe-db"] = "Host=127.0.0.1;Database=unused;Username=unused;Password=unused",
                ["ConnectionStrings:rabbitmq"] = "amqp://guest:guest@127.0.0.1:5672",
            });

        builder.AddWolverineForContext<ProbeDbContext>(
            moduleQueuePrefix: "probe",
            outboxSchema: "wolverine_probe",
            postgresConnectionName: "probe-db",
            configureMore: opts =>
            {
                opts.Discovery.DisableConventionalDiscovery();
                foreach (var handlerType in handlerTypes)
                {
                    opts.Discovery.IncludeType(handlerType);
                }

                opts.StubAllExternalTransports();
            });

        builder.Services.DisableAllWolverineMessagePersistence();

        var host = builder.Build();
        await host.StartAsync();
        return host;
    }

    private sealed class LogSink : ILoggerProvider
    {
        public ConcurrentQueue<(LogLevel Level, string Message)> Entries { get; } = new();

        public bool Built(string messageType) =>
            Entries.Any(entry => entry.Message.Contains("Finished building the chain", StringComparison.Ordinal)
                && entry.Message.Contains(messageType, StringComparison.Ordinal));

        public ILogger CreateLogger(string categoryName) => new SinkLogger(Entries);

        public void Dispose()
        {
        }

        private sealed class SinkLogger(ConcurrentQueue<(LogLevel Level, string Message)> entries) : ILogger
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
                entries.Enqueue((logLevel, formatter(state, exception)));
        }
    }
}
