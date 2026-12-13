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
using SmartSentinelEye.Shared.Kernel;
using Wolverine;
using Wolverine.Runtime.Handlers;

namespace SmartSentinelEye.LayoutComposition.Infrastructure.Tests;

/// <summary>
/// The layout hub frames leave from Wolverine subscribers, which Wolverine runs
/// only once the outbox releases the message after the commit. Driving them
/// through a Wolverine host also proves they are discovered, which constructing
/// them directly would not.
/// </summary>
public class LayoutLifecycleRelayTests
{
    private static readonly DateTimeOffset Moment =
        DateTimeOffset.Parse("2026-12-13T09:00:00Z", CultureInfo.InvariantCulture);

    [Fact]
    public async Task A_LayoutRevisionPublishedV2_is_relayed_as_a_lean_published_frame_to_its_fab()
    {
        await using var relay = await Relay.StartAsync();
        var layout = Guid.CreateVersion7();
        var message = new LayoutRevisionPublishedV2(
            layout, 2, "Line-1", [], 1, 2, Moment, Guid.CreateVersion7(), MetadataFor("munich"));

        relay.Graph.ChainFor<LayoutRevisionPublishedV2>().ShouldNotBeNull("nothing subscribes to LayoutRevisionPublishedV2");
        await relay.InvokeAsync(message);

        var frame = relay.Broadcaster.Published.ShouldHaveSingleItem();
        frame.Fab.ShouldBe(FabIdentifier.From("munich"));
        frame.Layout.ShouldBe(LayoutIdentifier.From(layout));
        frame.RevisionNumber.ShouldBe(LayoutRevisionNumber.From(2));
        frame.Name.ShouldBe(LayoutName.From("Line-1"));
        frame.PublishedAt.ShouldBe(Moment);
    }

    [Fact]
    public async Task A_LayoutRevisionArchivedV1_is_relayed_as_an_archived_frame_to_its_fab()
    {
        await using var relay = await Relay.StartAsync();
        var layout = Guid.CreateVersion7();
        var message = new LayoutRevisionArchivedV1(
            layout, 1, Moment, Guid.CreateVersion7(), MetadataFor("munich"));

        relay.Graph.ChainFor<LayoutRevisionArchivedV1>().ShouldNotBeNull("nothing subscribes to LayoutRevisionArchivedV1");
        await relay.InvokeAsync(message);

        var frame = relay.Broadcaster.Archived.ShouldHaveSingleItem();
        frame.Fab.ShouldBe(FabIdentifier.From("munich"));
        frame.Layout.ShouldBe(LayoutIdentifier.From(layout));
        frame.RevisionNumber.ShouldBe(LayoutRevisionNumber.One);
        frame.ArchivedAt.ShouldBe(Moment);
    }

    [Theory]
    [InlineData(nameof(LayoutRevisionPublishedV2))]
    [InlineData(nameof(LayoutRevisionArchivedV1))]
    public async Task An_event_with_no_fab_is_not_relayed_and_says_so(string messageType)
    {
        await using var relay = await Relay.StartAsync();
        var layout = Guid.CreateVersion7();
        object message = messageType == nameof(LayoutRevisionPublishedV2)
            ? new LayoutRevisionPublishedV2(
                layout, 2, "Line-1", [], 1, 2, Moment, Guid.CreateVersion7(), MetadataFor(null))
            : new LayoutRevisionArchivedV1(
                layout, 1, Moment, Guid.CreateVersion7(), MetadataFor(null));

        relay.Graph.ChainFor(message.GetType()).ShouldNotBeNull($"nothing subscribes to {messageType}");
        await relay.InvokeAsync(message);

        relay.Broadcaster.Published.ShouldBeEmpty();
        relay.Broadcaster.Archived.ShouldBeEmpty();
        var warning = relay.Logs.Where(entry => entry.Level == LogLevel.Warning && entry.Message.Contains(layout.ToString(), StringComparison.OrdinalIgnoreCase))
            .ShouldHaveSingleItem();
        warning.Message.ShouldContain("not broadcast");
    }

    private static EventMetadata MetadataFor(string? fab) =>
        new(Guid.CreateVersion7(), Moment, fab, null);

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

        public ConcurrentQueue<(LogLevel Level, string Message)> Logs { get; }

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
        public ConcurrentQueue<(LogLevel Level, string Message)> Entries { get; } = new();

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
