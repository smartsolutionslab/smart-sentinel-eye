using System.Collections.Concurrent;
using System.Globalization;
using JasperFx.CodeGeneration.Model;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SmartSentinelEye.LayoutComposition.Domain.Layout;
using SmartSentinelEye.Shared.Contracts;
using SmartSentinelEye.Shared.Contracts.LayoutComposition;
using Wolverine;
using Wolverine.Runtime.Handlers;

namespace SmartSentinelEye.LayoutComposition.Infrastructure.Tests;

/// <summary>
/// The fab on the wire is a string, and it becomes the SignalR group a frame goes to.
/// A blank one or one the fab grammar refuses must reach no group, and must not
/// vanish without a trace either: the relay is the last place it can be noticed.
/// </summary>
public class LayoutLifecycleRelayAdversarialTests
{
    private static readonly DateTimeOffset Moment =
        DateTimeOffset.Parse("2026-12-13T09:00:00Z", CultureInfo.InvariantCulture);

    private static readonly TimeSpan FailureDeadline = TimeSpan.FromSeconds(10);

    [Theory]
    [InlineData(nameof(LayoutRevisionPublishedV2), "")]
    [InlineData(nameof(LayoutRevisionPublishedV2), "   ")]
    [InlineData(nameof(LayoutRevisionPublishedV2), "\t\n")]
    [InlineData(nameof(LayoutRevisionArchivedV1), "")]
    [InlineData(nameof(LayoutRevisionArchivedV1), "   ")]
    [InlineData(nameof(LayoutRevisionArchivedV1), "\t\n")]
    public async Task An_event_whose_fab_is_blank_is_not_relayed_and_says_so(string messageType, string fab)
    {
        await using var relay = await Relay.StartAsync();
        var layout = Guid.CreateVersion7();
        var message = AnEvent(messageType, layout, fab);

        relay.Graph.ChainFor(message.GetType()).ShouldNotBeNull($"nothing subscribes to {messageType}");
        await relay.InvokeAsync(message);

        relay.Broadcaster.Frames.ShouldBeEmpty("a blank fab names no group, so there is nobody to send the frame to");
        var warning = relay.Logs
            .Where(entry => entry.Level == LogLevel.Warning && entry.Message.Contains(layout.ToString(), StringComparison.OrdinalIgnoreCase))
            .ShouldHaveSingleItem();
        warning.Message.ShouldContain("not broadcast");
    }

    [Theory]
    [InlineData(nameof(LayoutRevisionPublishedV2), "Munich")]
    [InlineData(nameof(LayoutRevisionPublishedV2), " munich")]
    [InlineData(nameof(LayoutRevisionPublishedV2), "m")]
    [InlineData(nameof(LayoutRevisionPublishedV2), "1munich")]
    [InlineData(nameof(LayoutRevisionPublishedV2), "münchen")]
    [InlineData(nameof(LayoutRevisionPublishedV2), "munich-fab-with-a-name-over-limit")]
    [InlineData(nameof(LayoutRevisionArchivedV1), "Munich")]
    [InlineData(nameof(LayoutRevisionArchivedV1), " munich")]
    [InlineData(nameof(LayoutRevisionArchivedV1), "m")]
    [InlineData(nameof(LayoutRevisionArchivedV1), "1munich")]
    [InlineData(nameof(LayoutRevisionArchivedV1), "münchen")]
    [InlineData(nameof(LayoutRevisionArchivedV1), "munich-fab-with-a-name-over-limit")]
    public async Task An_event_whose_fab_the_grammar_refuses_reaches_no_group_and_does_not_fail_silently(
        string messageType,
        string fab)
    {
        await using var relay = await Relay.StartAsync();
        var layout = Guid.CreateVersion7();
        var message = AnEvent(messageType, layout, fab);

        relay.Graph.ChainFor(message.GetType()).ShouldNotBeNull($"nothing subscribes to {messageType}");
        var thrown = await Record.ExceptionAsync(() => relay.InvokeAsync(message));

        relay.Broadcaster.Frames.ShouldBeEmpty($"'{fab}' is not a fab, so no group may receive the frame");
        var reported = relay.Logs.Any(entry =>
            entry.Level >= LogLevel.Warning && entry.Message.Contains(layout.ToString(), StringComparison.OrdinalIgnoreCase));
        (thrown is not null || reported).ShouldBeTrue(
            $"a {messageType} carrying '{fab}' was dropped with neither an exception nor a log line naming the layout");
    }

    [Theory]
    [InlineData(nameof(LayoutRevisionPublishedV2))]
    [InlineData(nameof(LayoutRevisionArchivedV1))]
    public async Task A_refused_fab_on_the_local_queue_is_reported_rather_than_dropped(string messageType)
    {
        await using var relay = await Relay.StartAsync();
        var layout = Guid.CreateVersion7();
        var message = AnEvent(messageType, layout, "Munich");

        relay.Graph.ChainFor(message.GetType()).ShouldNotBeNull($"nothing subscribes to {messageType}");
        await relay.PublishAsync(message);

        var reported = await relay.WaitForAsync(
            entry => entry.Level >= LogLevel.Warning
                && (entry.Exception is not null || entry.Message.Contains(layout.ToString(), StringComparison.OrdinalIgnoreCase)),
            FailureDeadline);
        reported.ShouldBeTrue($"a {messageType} with a refused fab left the local queue without a Warning or an Error");
        relay.Broadcaster.Frames.ShouldBeEmpty("'Munich' is not a fab, so no group may receive the frame");
    }

    private static object AnEvent(string messageType, Guid layout, string fab)
    {
        EventMetadata metadata = new(Guid.CreateVersion7(), Moment, fab, Guid.CreateVersion7());

        return messageType == nameof(LayoutRevisionPublishedV2)
            ? new LayoutRevisionPublishedV2(layout, 2, "Line-1", [], 1, 2, Moment, Guid.CreateVersion7(), metadata)
            : new LayoutRevisionArchivedV1(layout, 1, Moment, Guid.CreateVersion7(), metadata);
    }

    private sealed record LogEntry(LogLevel Level, string Message, Exception? Exception);

    private sealed class Relay : IAsyncDisposable
    {
        private readonly IHost host;

        private Relay(IHost host, RecordingBroadcaster broadcaster, LogSink logs)
        {
            this.host = host;
            Broadcaster = broadcaster;
            Logs = logs.Entries;
            Graph = host.Services.GetRequiredService<HandlerGraph>();
        }

        public RecordingBroadcaster Broadcaster { get; }

        public ConcurrentQueue<LogEntry> Logs { get; }

        public HandlerGraph Graph { get; }

        public static async Task<Relay> StartAsync()
        {
            RecordingBroadcaster broadcaster = new();
            LogSink logs = new();
            var builder = Host.CreateApplicationBuilder();
            builder.Logging.AddProvider(logs);
            builder.Services.AddSingleton<ILayoutLifecycleBroadcaster>(broadcaster);
            builder.UseWolverine(options =>
            {
                options.Discovery.IncludeAssembly(typeof(Application.Queries.GetWallQuery).Assembly);
                options.ServiceLocationPolicy = ServiceLocationPolicy.AllowedButWarn;
                options.StubAllExternalTransports();
            });

            var host = builder.Build();
            await host.StartAsync();

            return new Relay(host, broadcaster, logs);
        }

        public async Task InvokeAsync(object message)
        {
            await using var scope = host.Services.CreateAsyncScope();
            var bus = scope.ServiceProvider.GetRequiredService<IMessageBus>();
            await bus.InvokeAsync(message);
        }

        public async Task PublishAsync(object message)
        {
            await using var scope = host.Services.CreateAsyncScope();
            var bus = scope.ServiceProvider.GetRequiredService<IMessageBus>();
            await bus.PublishAsync(message);
        }

        public async Task<bool> WaitForAsync(Func<LogEntry, bool> condition, TimeSpan deadline)
        {
            var giveUpAt = DateTimeOffset.UtcNow + deadline;
            while (!Logs.Any(condition) && DateTimeOffset.UtcNow < giveUpAt)
            {
                await Task.Delay(50);
            }

            return Logs.Any(condition);
        }

        public async ValueTask DisposeAsync()
        {
            await host.StopAsync();
            host.Dispose();
        }
    }

    private sealed class RecordingBroadcaster : ILayoutLifecycleBroadcaster
    {
        public ConcurrentQueue<string> Frames { get; } = new();

        public Task PublishedAsync(LayoutRevisionPublishedNotification notification, CancellationToken cancellationToken)
        {
            Frames.Enqueue($"Published to {notification.Fab.Value}");
            return Task.CompletedTask;
        }

        public Task ArchivedAsync(LayoutRevisionArchivedNotification notification, CancellationToken cancellationToken)
        {
            Frames.Enqueue($"Archived to {notification.Fab.Value}");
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
        public ConcurrentQueue<LogEntry> Entries { get; } = new();

        public ILogger CreateLogger(string categoryName) => new SinkLogger(Entries);

        public void Dispose()
        {
        }

        private sealed class SinkLogger(ConcurrentQueue<LogEntry> entries) : ILogger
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
                entries.Enqueue(new LogEntry(logLevel, formatter(state, exception), exception));
        }
    }
}
