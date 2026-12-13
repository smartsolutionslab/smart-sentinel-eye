using System.Collections.Concurrent;
using System.Globalization;
using JasperFx.CodeGeneration.Model;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SmartSentinelEye.LayoutComposition.Application;
using SmartSentinelEye.LayoutComposition.Domain.Layout;
using SmartSentinelEye.Shared.Contracts;
using SmartSentinelEye.Shared.Contracts.LayoutComposition;
using Wolverine;

namespace SmartSentinelEye.LayoutComposition.Infrastructure.Tests;

/// <summary>
/// Wolverine builds a handler chain on its first message, and the first build in a process pays the
/// compiler's cold start. The observable is Wolverine's own build log, not a timing, because a
/// timing depends on the machine and on which test ran first.
/// </summary>
public class LayoutRelayWarmUpTests
{
    private const string WarmUpTypeName = "SmartSentinelEye.LayoutComposition.Infrastructure.LayoutRelayWarmUpHostedService";
    private const string GraphCategory = "Wolverine.Runtime.Handlers.HandlerGraph";

    private static readonly DateTimeOffset Moment =
        DateTimeOffset.Parse("2026-12-13T09:00:00Z", CultureInfo.InvariantCulture);

    [Fact]
    public async Task Both_layout_relay_chains_are_built_while_the_host_starts()
    {
        await using var relay = await Relay.StartAsync();

        var built = relay.Messages();
        built.ShouldContain(
            message => message.Contains("Finished building the chain", StringComparison.Ordinal)
                && message.Contains("LayoutRevisionPublishedV2", StringComparison.Ordinal),
            "the published relay's chain was not built before the first message");
        built.ShouldContain(
            message => message.Contains("Finished building the chain", StringComparison.Ordinal)
                && message.Contains("LayoutRevisionArchivedV1", StringComparison.Ordinal),
            "the archived relay's chain was not built before the first message");
    }

    [Fact]
    public async Task The_first_layout_frames_after_start_build_nothing()
    {
        await using var relay = await Relay.StartAsync();
        relay.RelayChainsBuilt().ShouldBe(2, "both relay chains should be built by the time the host has started");

        await relay.InvokeAsync(new LayoutRevisionPublishedV2(
            Guid.CreateVersion7(), 1, "Line-1", [], 1, 1, Moment, Guid.CreateVersion7(), MetadataFor("munich")));
        await relay.InvokeAsync(new LayoutRevisionArchivedV1(
            Guid.CreateVersion7(), 1, Moment, Guid.CreateVersion7(), MetadataFor("munich")));

        relay.Broadcaster.Published.ShouldHaveSingleItem();
        relay.Broadcaster.Archived.ShouldHaveSingleItem();
        relay.RelayChainsBuilt().ShouldBe(2, "the first frames built a chain on the request path");
    }

    [Fact]
    public async Task A_warm_up_that_starts_before_wolverine_fails_the_start_naming_the_type()
    {
        var thrown = await Should.ThrowAsync<InvalidOperationException>(async () =>
        {
            await using var relay = await Relay.StartAsync(warmUpBeforeWolverine: true);
        });

        thrown.Message.ShouldContain("LayoutRevisionPublishedV2");
    }

    private static EventMetadata MetadataFor(string fab) =>
        new(Guid.CreateVersion7(), Moment, fab, null);

    private sealed class Relay : IAsyncDisposable
    {
        private readonly IHost host;
        private readonly LogSink logs;

        private Relay(IHost host, RecordingBroadcaster broadcaster, LogSink logs)
        {
            this.host = host;
            this.logs = logs;
            Broadcaster = broadcaster;
        }

        public RecordingBroadcaster Broadcaster { get; }

        public static async Task<Relay> StartAsync(bool warmUpBeforeWolverine = false)
        {
            RecordingBroadcaster broadcaster = new();
            LogSink logs = new();
            var builder = Host.CreateApplicationBuilder();
            builder.Logging.AddProvider(logs);
            builder.Logging.AddFilter(GraphCategory, LogLevel.Debug);
            builder.Services.AddSingleton<ILayoutLifecycleBroadcaster>(broadcaster);
            var warmUp = typeof(LayoutCompositionInfrastructureModule).Assembly.GetType(WarmUpTypeName);
            warmUp.ShouldNotBeNull("nothing builds the layout relay chains at start-up");
            if (warmUpBeforeWolverine)
            {
                builder.Services.AddSingleton(typeof(IHostedService), warmUp);
            }

            builder.UseWolverine(options =>
            {
                options.Discovery.IncludeAssembly(typeof(Application.Queries.GetWallQuery).Assembly);
                options.ServiceLocationPolicy = ServiceLocationPolicy.AllowedButWarn;
                options.StubAllExternalTransports();
            });

            if (!warmUpBeforeWolverine)
            {
                builder.Services.AddSingleton(typeof(IHostedService), warmUp);
            }

            var host = builder.Build();
            await host.StartAsync();

            return new Relay(host, broadcaster, logs);
        }

        public List<string> Messages() => [.. logs.Entries];

        public int RelayChainsBuilt() =>
            Messages().Count(
                message => message.Contains("Finished building the chain", StringComparison.Ordinal)
                    && (message.Contains("LayoutRevisionPublishedV2", StringComparison.Ordinal)
                        || message.Contains("LayoutRevisionArchivedV1", StringComparison.Ordinal)));

        public async Task InvokeAsync(object message)
        {
            await using var scope = host.Services.CreateAsyncScope();
            var bus = scope.ServiceProvider.GetRequiredService<IMessageBus>();
            await bus.InvokeAsync(message);
        }

        public async ValueTask DisposeAsync()
        {
            await host.StopAsync();
            host.Dispose();
        }
    }

    private sealed class RecordingBroadcaster : ILayoutLifecycleBroadcaster
    {
        public List<LayoutRevisionPublishedNotification> Published { get; } = [];

        public List<LayoutRevisionArchivedNotification> Archived { get; } = [];

        public Task PublishedAsync(LayoutRevisionPublishedNotification notification, CancellationToken cancellationToken)
        {
            Published.Add(notification);
            return Task.CompletedTask;
        }

        public Task ArchivedAsync(LayoutRevisionArchivedNotification notification, CancellationToken cancellationToken)
        {
            Archived.Add(notification);
            return Task.CompletedTask;
        }

        public Task OverlayPublishedAsync(OverlayLifecyclePublishedNotification notification, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task OverlayArchivedAsync(OverlayLifecycleArchivedNotification notification, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task ResolvedOverlayTextChangedAsync(ResolvedOverlayTextChangedNotification notification, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task OverlayHighlightedAsync(OverlayHighlightedNotification notification, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task WallSceneChangedAsync(WallSceneChangedNotification notification, CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }

    private sealed class LogSink : ILoggerProvider
    {
        public ConcurrentQueue<string> Entries { get; } = new();

        public ILogger CreateLogger(string categoryName) => new SinkLogger(categoryName, Entries);

        public void Dispose()
        {
        }

        private sealed class SinkLogger(string category, ConcurrentQueue<string> entries) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => category == GraphCategory;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                if (category == GraphCategory)
                {
                    entries.Enqueue(formatter(state, exception));
                }
            }
        }
    }
}
