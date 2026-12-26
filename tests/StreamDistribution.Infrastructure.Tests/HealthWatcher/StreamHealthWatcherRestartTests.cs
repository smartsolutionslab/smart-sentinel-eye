using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.StreamDistribution.Application.Commands;
using SmartSentinelEye.StreamDistribution.Application.Commands.Handlers;
using SmartSentinelEye.StreamDistribution.Domain.Stream;
using SmartSentinelEye.StreamDistribution.Domain.Stream.Events;
using SmartSentinelEye.StreamDistribution.Domain.Tests.Stream.Builders;
using SmartSentinelEye.StreamDistribution.Infrastructure.HealthWatcher;
using HealthCommandHandler = SmartSentinelEye.Shared.CQRS.ICommandHandler<
    SmartSentinelEye.StreamDistribution.Application.Commands.ReportStreamHealthCommand,
    SmartSentinelEye.Shared.Kernel.Result<
        SmartSentinelEye.StreamDistribution.Domain.Stream.StreamState,
        SmartSentinelEye.StreamDistribution.Application.Commands.ReportStreamHealthError>>;
using StreamAggregate = SmartSentinelEye.StreamDistribution.Domain.Stream.Stream;

namespace SmartSentinelEye.StreamDistribution.Infrastructure.Tests.HealthWatcher;

/// <summary>
/// The real watcher, handler and aggregate over a fake clock. A restart is a new watcher over the
/// same stored streams: the streams survive, the watcher's in-memory window does not.
/// </summary>
public class StreamHealthWatcherRestartTests
{
    private static readonly DateTimeOffset Start = DateTimeOffset.Parse(
        "2026-08-23T09:00:00Z",
        CultureInfo.InvariantCulture);

    private static readonly TimeSpan Window = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan Tick = TimeSpan.FromSeconds(2);

    [Fact]
    public async Task A_restarted_watcher_declares_a_stream_that_is_still_offline_offline_on_its_first_sweep()
    {
        using var harness = new Harness();
        await harness.SeedOfflineAsync();

        harness.Clock.Now = Start + TimeSpan.FromMinutes(10);
        harness.Restart();
        await harness.SweepAsync(ready: false);

        harness.Commands.Single().DeclareOffline.ShouldBeTrue();
    }

    [Fact]
    public async Task A_stream_offline_across_a_restart_is_never_announced_degraded_and_offline_again()
    {
        using var harness = new Harness();
        await harness.SeedOfflineAsync();
        var restartedAt = Start + TimeSpan.FromMinutes(10);
        harness.Clock.Now = restartedAt;
        harness.Restart();

        List<StreamState> states = [];
        foreach (var offset in new[] { TimeSpan.Zero, Tick, Window - Tick, Window, Window + Tick })
        {
            harness.Clock.Now = restartedAt + offset;
            states.Add(await harness.SweepAsync(ready: false));
        }

        states.ShouldSatisfyAllConditions(
            () => states.ShouldBe(
                [StreamState.Offline, StreamState.Offline, StreamState.Offline, StreamState.Offline, StreamState.Offline]),
            () => harness.Announced.ShouldBeEmpty());
    }

    [Fact]
    public async Task A_stream_offline_across_a_restart_stays_offline_when_its_path_is_missing_from_the_gateway()
    {
        using var harness = new Harness();
        await harness.SeedOfflineAsync();
        var restartedAt = Start + TimeSpan.FromMinutes(10);
        harness.Clock.Now = restartedAt;
        harness.Restart();

        List<StreamState> states = [];
        foreach (var offset in new[] { TimeSpan.Zero, Tick, Window - Tick, Window, Window + Tick })
        {
            harness.Clock.Now = restartedAt + offset;
            states.Add(await harness.SweepPathAbsentAsync());
        }

        states.ShouldSatisfyAllConditions(
            () => states.ShouldBe(
                [StreamState.Offline, StreamState.Offline, StreamState.Offline, StreamState.Offline, StreamState.Offline]),
            () => harness.Announced.ShouldBeEmpty());
    }

    [Fact]
    public async Task An_offline_stream_whose_path_is_ready_after_a_restart_recovers_to_healthy()
    {
        using var harness = new Harness();
        await harness.SeedOfflineAsync();
        var restartedAt = Start + TimeSpan.FromMinutes(10);
        harness.Clock.Now = restartedAt;
        harness.Restart();
        await harness.SweepAsync(ready: false);

        harness.Clock.Now = restartedAt + TimeSpan.FromMinutes(1);
        var state = await harness.SweepAsync(ready: true);

        state.ShouldSatisfyAllConditions(
            () => state.ShouldBe(StreamState.Healthy),
            () => harness.Announced[^1].ToState.ShouldBe(StreamState.Healthy),
            () => harness.Commands[^1].DeclareOffline.ShouldBeFalse());
    }

    [Fact]
    public async Task A_healthy_stream_whose_path_is_not_ready_after_a_restart_is_degraded_not_offline()
    {
        using var harness = new Harness();
        await harness.SeedHealthyAsync();
        harness.Clock.Now = Start + TimeSpan.FromMinutes(10);
        harness.Restart();

        var state = await harness.SweepAsync(ready: false);

        state.ShouldSatisfyAllConditions(
            () => harness.Commands.Single().DeclareOffline.ShouldBeFalse(),
            () => state.ShouldBe(StreamState.Degraded),
            () => harness.Announced.Select(change => (change.FromState, change.ToState))
                .ShouldBe([(StreamState.Healthy, StreamState.Degraded)]));
    }

    [Fact]
    public async Task A_degraded_stream_is_not_declared_offline_by_a_restart_until_a_full_window_has_passed()
    {
        using var harness = new Harness();
        await harness.SeedDegradedAsync();
        var restartedAt = Start + TimeSpan.FromMinutes(4);
        harness.Clock.Now = restartedAt;
        harness.Restart();

        var firstState = await harness.SweepAsync(ready: false);
        var firstCommand = harness.Commands.Single();
        var firstAnnounced = harness.Announced.ToArray();

        harness.Clock.Now = restartedAt + Window;
        var secondState = await harness.SweepAsync(ready: false);

        // No sweep in between: when inside the window a restarted watcher may declare Offline is deliberately unpinned.
        secondState.ShouldSatisfyAllConditions(
            () => firstCommand.DeclareOffline.ShouldBeFalse(),
            () => firstState.ShouldBe(StreamState.Degraded),
            () => firstAnnounced.ShouldBeEmpty(),
            () => harness.Commands[^1].DeclareOffline.ShouldBeTrue(),
            () => secondState.ShouldBe(StreamState.Offline),
            () => harness.Announced.Select(change => (change.FromState, change.ToState))
                .ShouldBe([(StreamState.Degraded, StreamState.Offline)]));
    }

    [Fact]
    public async Task A_restarted_watcher_declares_a_stream_offline_that_was_degraded_for_longer_than_the_window_before_the_restart()
    {
        using var harness = new Harness();
        await harness.SeedDegradedAsync();

        harness.Clock.Now = Start + Window + TimeSpan.FromMinutes(1);
        harness.Restart();
        var state = await harness.SweepAsync(ready: false);

        state.ShouldSatisfyAllConditions(
            () => harness.Commands.Single().DeclareOffline.ShouldBeTrue(),
            () => state.ShouldBe(StreamState.Offline),
            () => harness.Announced.Select(change => (change.FromState, change.ToState))
                .ShouldBe([(StreamState.Degraded, StreamState.Offline)]));
    }

    [Fact]
    public async Task A_provisioning_stream_seen_for_the_first_time_and_not_ready_is_degraded()
    {
        using var harness = new Harness();
        harness.Store(Provisioned());

        var state = await harness.SweepAsync(ready: false);

        state.ShouldSatisfyAllConditions(
            () => harness.Commands.Single().DeclareOffline.ShouldBeFalse(),
            () => state.ShouldBe(StreamState.Degraded),
            () => harness.Announced.Select(change => (change.FromState, change.ToState))
                .ShouldBe([(StreamState.Provisioning, StreamState.Degraded)]));
    }

    [Fact]
    public async Task Without_a_restart_a_lost_stream_stays_degraded_for_the_window_then_goes_offline_once()
    {
        using var harness = new Harness();
        await harness.SeedHealthyAsync();
        var lostAt = Start + Tick;

        List<StreamState> states = [];
        foreach (var offset in new[] { TimeSpan.Zero, Tick, Window - Tick, Window, Window + Tick, TimeSpan.FromMinutes(10) })
        {
            harness.Clock.Now = lostAt + offset;
            states.Add(await harness.SweepAsync(ready: false));
        }

        states.ShouldSatisfyAllConditions(
            () => states.ShouldBe(
                [
                    StreamState.Degraded,
                    StreamState.Degraded,
                    StreamState.Degraded,
                    StreamState.Offline,
                    StreamState.Offline,
                    StreamState.Offline,
                ]),
            () => harness.Announced.Select(change => (change.FromState, change.ToState))
                .ShouldBe(
                    [
                        (StreamState.Healthy, StreamState.Degraded),
                        (StreamState.Degraded, StreamState.Offline),
                    ]));
    }

    private static StreamAggregate Provisioned()
    {
        var stream = new StreamBuilder().At(Start).Build();
        stream.ClearPendingEvents();
        return stream;
    }

    private sealed class Harness : IDisposable
    {
        private readonly StoredStreams streams = new();
        private readonly StubGateway gateway = new();
        private readonly ServiceProvider provider;
        private StreamHealthWatcher watcher;
        private StreamAggregate? stored;

        public Harness()
        {
            Clock = new MutableClock { Now = Start };

            ServiceCollection services = new();
            ReportStreamHealthCommandHandler inner = new(
                streams,
                Clock,
                NullLogger<ReportStreamHealthCommandHandler>.Instance);
            services.AddScoped<HealthCommandHandler>(_ => new RecordingHandler(Commands, inner));
            provider = services.BuildServiceProvider();

            watcher = NewWatcher();
        }

        public MutableClock Clock { get; }

        public List<ReportStreamHealthCommand> Commands { get; } = [];

        public List<StreamHealthChangedDomainEvent> Announced => streams.Announced;

        public void Store(StreamAggregate stream)
        {
            stored = stream;
            streams.Add(stream);
        }

        public void Restart()
        {
            watcher.Dispose();
            watcher = NewWatcher();
        }

        public Task<StreamState> SweepAsync(bool ready)
        {
            var stream = stored ?? throw new InvalidOperationException("No stream stored.");
            gateway.Answer = new Dictionary<MediaMtxPath, RtspPathHealth>
            {
                [stream.Path] = new(
                    IsReady: ready,
                    LastError: ready ? null : "no frames",
                    LastFrameAt: null,
                    DetectedMode: TranscodeMode.Unknown),
            };

            return DispatchAsync(stream);
        }

        public Task<StreamState> SweepPathAbsentAsync()
        {
            var stream = stored ?? throw new InvalidOperationException("No stream stored.");
            gateway.Answer = [];

            return DispatchAsync(stream);
        }

        private async Task<StreamState> DispatchAsync(StreamAggregate stream)
        {
            await watcher.DispatchAsync(
                [new SweptStream(stream.Camera.Value, stream.Path, stream.State, stream.DegradedSince, stream.TranscodeMode, stream.LastSuccessAt)],
                gateway,
                CancellationToken.None);

            return stream.State;
        }

        public async Task SeedOfflineAsync()
        {
            Store(Provisioned());
            await SweepAsync(ready: false);
            Clock.Now = Start + Window;
            await SweepAsync(ready: false);
            stored!.State.ShouldBe(StreamState.Offline);
            ClearRecords();
        }

        public async Task SeedHealthyAsync()
        {
            Store(Provisioned());
            await SweepAsync(ready: true);
            stored!.State.ShouldBe(StreamState.Healthy);
            ClearRecords();
        }

        public async Task SeedDegradedAsync()
        {
            Store(Provisioned());
            await SweepAsync(ready: false);
            stored!.State.ShouldBe(StreamState.Degraded);
            ClearRecords();
        }

        public void Dispose()
        {
            watcher.Dispose();
            provider.Dispose();
        }

        private StreamHealthWatcher NewWatcher() => new(
            provider.GetRequiredService<IServiceScopeFactory>(),
            Clock,
            NullLogger<StreamHealthWatcher>.Instance);

        private void ClearRecords()
        {
            Announced.Clear();
            Commands.Clear();
        }
    }

    private sealed class MutableClock : IClock
    {
        public DateTimeOffset Now { get; set; }

        public DateTimeOffset UtcNow => Now;
    }

    private sealed class RecordingHandler(List<ReportStreamHealthCommand> commands, HealthCommandHandler inner)
        : HealthCommandHandler
    {
        public Task<Result<StreamState, ReportStreamHealthError>> HandleAsync(
            ReportStreamHealthCommand command,
            CancellationToken cancellationToken)
        {
            commands.Add(command);
            return inner.HandleAsync(command, cancellationToken);
        }
    }

    // SaveAsync moves pending events to Announced, as the real repository dispatches and clears them.
    private sealed class StoredStreams : IStreamRepository
    {
        private readonly List<StreamAggregate> all = [];

        public List<StreamHealthChangedDomainEvent> Announced { get; } = [];

        public void Add(StreamAggregate stream) => all.Add(stream);

        public Task<Option<StreamAggregate>> GetByCameraAsync(CameraIdentifier camera, CancellationToken cancellationToken)
        {
            var found = all.SingleOrDefault(stream => stream.Camera == camera);
            return Task.FromResult(found is null ? Option<StreamAggregate>.None : Option<StreamAggregate>.Some(found));
        }

        public Task SaveAsync(CancellationToken cancellationToken)
        {
            foreach (var stream in all)
            {
                Announced.AddRange(stream.PendingEvents.OfType<StreamHealthChangedDomainEvent>());
                stream.ClearPendingEvents();
            }

            return Task.CompletedTask;
        }

        public Task<Option<StreamAggregate>> GetByIdentifierAsync(StreamIdentifier stream, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Option<StreamAggregate>> GetByPathAsync(MediaMtxPath path, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<bool> IsUnchangedSinceLoadAsync(StreamAggregate stream, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<StreamState> ReadCommittedStateAsync(StreamIdentifier stream, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class StubGateway : IRtspGateway
    {
        public Dictionary<MediaMtxPath, RtspPathHealth> Answer { get; set; } = [];

        public Task<PathRegistration> AddPathAsync(MediaMtxPath path, string rtspSourceUrl, CancellationToken cancellationToken) =>
            Task.FromResult(PathRegistration.Created);

        public Task RemovePathAsync(MediaMtxPath path, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task RepointPathAsync(MediaMtxPath path, string rtspSourceUrl, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task<IReadOnlyDictionary<MediaMtxPath, RtspPathHealth>> GetAllPathsHealthAsync(
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<MediaMtxPath, RtspPathHealth>>(Answer);

        public Task<IReadOnlyList<MediaMtxPath>> ListConfiguredPathsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<MediaMtxPath>>([]);

        public Task<IReadOnlyDictionary<MediaMtxPath, string>> ListConfiguredPathSourcesAsync(
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<MediaMtxPath, string>>(new Dictionary<MediaMtxPath, string>());
    }
}
