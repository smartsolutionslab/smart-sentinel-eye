using System.Globalization;
using System.Reflection;
using JasperFx.CodeGeneration.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SmartSentinelEye.Shared.Contracts;
using SmartSentinelEye.Shared.Contracts.CameraCatalog;
using SmartSentinelEye.Shared.CQRS;
using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.StreamDistribution.Application.Commands;
using SmartSentinelEye.StreamDistribution.Application.Commands.Handlers;
using SmartSentinelEye.StreamDistribution.Application.EventHandlers;
using SmartSentinelEye.StreamDistribution.Domain.Stream;
using Wolverine;
using Wolverine.ErrorHandling;
using Wolverine.Runtime;
using Wolverine.Runtime.Handlers;
using StreamAggregate = SmartSentinelEye.StreamDistribution.Domain.Stream.Stream;

namespace SmartSentinelEye.StreamDistribution.Infrastructure.Tests;

/// <summary>
/// ADR-0196. The host is built from this test's own options, because the module's real Wolverine call needs a broker
/// and a database; <c>CameraEventFailurePolicyCharacterisationTests</c> checks that the module registers the policy.
/// </summary>
public class RepointStreamFailurePolicyTests
{
    private const string OldUrl = "rtsp://10.0.5.12/h264";
    private const string CorrectedUrl = "rtsp://10.0.5.44/h264";
    private const string NewerUrl = "rtsp://10.0.5.99/h264";

    private static readonly DateTimeOffset Moment =
        DateTimeOffset.Parse("2026-08-24T11:00:00Z", CultureInfo.InvariantCulture);

    [Fact]
    public async Task A_lost_concurrency_race_on_an_address_change_is_retried_after_100_ms_500_ms_and_2_s_then_dead_lettered()
    {
        var graph = await DiscoverAsync();

        DelayOf(ContinuationFor(graph, typeof(CameraAddressChangedV1), new DbUpdateConcurrencyException(), 1))
            .ShouldBe(TimeSpan.FromMilliseconds(100));
        DelayOf(ContinuationFor(graph, typeof(CameraAddressChangedV1), new DbUpdateConcurrencyException(), 2))
            .ShouldBe(TimeSpan.FromMilliseconds(500));
        DelayOf(ContinuationFor(graph, typeof(CameraAddressChangedV1), new DbUpdateConcurrencyException(), 3))
            .ShouldBe(TimeSpan.FromSeconds(2));
        ContinuationFor(graph, typeof(CameraAddressChangedV1), new DbUpdateConcurrencyException(), 4)
            .GetType().Name.ShouldBe("MoveToErrorQueue");
    }

    [Fact]
    public async Task Any_other_failure_of_an_address_change_is_still_dead_lettered_on_the_first_attempt()
    {
        var graph = await DiscoverAsync();

        ContinuationFor(graph, typeof(CameraAddressChangedV1), new InvalidOperationException(), 1)
            .GetType().Name.ShouldBe("MoveToErrorQueue");
        ContinuationFor(graph, typeof(CameraAddressChangedV1), new DbUpdateException(), 1)
            .GetType().Name.ShouldBe("MoveToErrorQueue");
    }

    [Fact]
    public async Task A_lost_concurrency_race_on_a_registration_is_still_dead_lettered_on_the_first_attempt()
    {
        var graph = await DiscoverAsync();

        ContinuationFor(graph, typeof(CameraRegisteredV1), new DbUpdateConcurrencyException(), 1)
            .GetType().Name.ShouldBe("MoveToErrorQueue");
    }

    [Fact]
    public async Task An_address_change_that_loses_to_a_health_save_is_applied_by_the_next_attempt()
    {
        Script script = new(onLostRace: (stream, clock) => stream.ReportHealthy(TranscodeMode.Passthrough, clock));

        await DeliverAsync(script);

        script.Repositories.Count.ShouldBe(2, "each attempt runs in a new scope with its own repository");
        script.Repositories.ShouldAllBe(repository => repository.Loads == 1);
        script.Committed.SourceUrl.Value.ShouldBe(CorrectedUrl);
        script.Gateway.Repointed.ShouldBe([CorrectedUrl], "only the attempt that committed reaches MediaMTX");
    }

    [Fact]
    public async Task An_address_change_that_loses_to_a_newer_one_does_not_overwrite_it()
    {
        Script script = new(onLostRace: (stream, clock) => stream.RepointTo(
            StreamSourceUrl.From(NewerUrl),
            SourceChangedAt.From(Moment.AddMinutes(1)),
            Option<SourceCameraVersion>.Some(SourceCameraVersion.From(2)),
            clock));

        await DeliverAsync(script);

        script.Repositories.Count.ShouldBe(2);
        script.Committed.SourceUrl.Value.ShouldBe(NewerUrl);
        script.Gateway.Repointed.ShouldBeEmpty();
    }

    [Fact]
    public async Task An_address_change_without_a_camera_version_does_not_overwrite_a_later_one_either()
    {
        Script script = new(onLostRace: (stream, clock) => stream.RepointTo(
            StreamSourceUrl.From(NewerUrl),
            SourceChangedAt.From(Moment.AddMinutes(1)),
            Option<SourceCameraVersion>.None,
            clock));

        await DeliverAsync(script, cameraVersion: null);

        script.Repositories.Count.ShouldBe(2);
        script.Committed.SourceUrl.Value.ShouldBe(NewerUrl);
        script.Gateway.Repointed.ShouldBeEmpty();
    }

    [Fact]
    public async Task An_address_change_that_loses_to_a_retirement_leaves_the_stream_retired()
    {
        Script script = new(onLostRace: (stream, clock) => stream.Retire(clock));

        await DeliverAsync(script);

        script.Repositories.Count.ShouldBe(2);
        script.Committed.State.ShouldBe(StreamState.Retired);
        script.Committed.SourceUrl.Value.ShouldBe(OldUrl);
        script.Gateway.Repointed.ShouldBeEmpty();
    }

    private static async Task DeliverAsync(Script script, int? cameraVersion = 1)
    {
        using var host = BuildHost(services => services
            .AddSingleton(script)
            .AddSingleton<IRtspGateway>(script.Gateway)
            .AddSingleton<IClock, FixedClock>()
            .AddScoped<IStreamRepository, RacingRepository>()
            .AddScoped<
                ICommandHandler<RepointStreamCommand, Result<Option<StreamIdentifier>, RepointStreamError>>,
                RepointStreamCommandHandler>()
            .AddScoped<CameraAddressChangedIntegrationEventHandler>());
        await host.StartAsync();

        CameraAddressChangedV1 message = new(
            script.Camera.Value,
            "munich",
            OldUrl,
            CorrectedUrl,
            Moment,
            Guid.CreateVersion7(),
            new EventMetadata(Guid.CreateVersion7(), Moment, "munich", null),
            cameraVersion);

        await host.Services.GetRequiredService<IMessageBus>().InvokeAsync(message);
    }

    private static IHost BuildHost(Action<IServiceCollection>? configureServices = null)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Services.AddLogging();
        configureServices?.Invoke(builder.Services);
        builder.UseWolverine(opts =>
        {
            opts.Discovery.IncludeAssembly(typeof(CameraRegisteredIntegrationEventHandler).Assembly);
            opts.Policies.Add<RetireStreamFailurePolicy>();
            opts.Policies.Add<RepointStreamFailurePolicy>();
            opts.ServiceLocationPolicy = ServiceLocationPolicy.AllowedButWarn;
            opts.StubAllExternalTransports();
        });

        return builder.Build();
    }

    private static async Task<HandlerGraph> DiscoverAsync()
    {
        using var host = BuildHost();
        await host.StartAsync();
        var graph = host.Services.GetRequiredService<HandlerGraph>();
        await host.StopAsync();
        return graph;
    }

    private static IContinuation ContinuationFor(HandlerGraph graph, Type messageType, Exception exception, int attempt)
    {
        var chain = graph.ChainFor(messageType).ShouldNotBeNull();
        var rules = (FailureRuleCollection)Internal("CombineRules").Invoke(chain.Failures, [graph.Failures])!;
        Envelope envelope = new() { Attempts = attempt };
        return (IContinuation)Internal("DetermineExecutionContinuation").Invoke(rules, [exception, envelope])!;
    }

    private static MethodInfo Internal(string name) =>
        typeof(FailureRuleCollection).GetMethod(
            name,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
        ?? throw new InvalidOperationException($"Wolverine no longer has FailureRuleCollection.{name}.");

    private static TimeSpan DelayOf(IContinuation continuation)
    {
        continuation.GetType().Name.ShouldBe("RetryInlineContinuation");
        var delay = continuation.GetType().GetProperty(
                "Delay",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("RetryInlineContinuation no longer exposes Delay.");
        return (TimeSpan)delay.GetValue(continuation)!;
    }

    public sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => Moment;
    }

    /// <summary>
    /// The first save loses to <paramref name="onLostRace"/>, which every later load then sees as committed.
    /// </summary>
    public sealed class Script(Action<StreamAggregate, IClock> onLostRace)
    {
        public CameraIdentifier Camera { get; } = CameraIdentifier.From(Guid.CreateVersion7());

        public RecordingGateway Gateway { get; } = new();

        public List<RacingRepository> Repositories { get; } = [];

        public StreamAggregate Committed => Repositories[^1].Loaded!;

        public StreamAggregate Load(bool raceLost)
        {
            FixedClock clock = new();
            var stream = StreamAggregate.Provision(
                FabIdentifier.From("munich"),
                Camera,
                StreamSourceUrl.From(OldUrl),
                OperatorIdentifier.From(Guid.CreateVersion7()),
                clock);
            if (raceLost)
            {
                onLostRace(stream, clock);
            }

            return stream;
        }
    }

    public sealed class RacingRepository : IStreamRepository
    {
        private readonly Script script;
        private readonly bool losesTheRace;

        public RacingRepository(Script script)
        {
            this.script = script;
            losesTheRace = script.Repositories.Count == 0;
            script.Repositories.Add(this);
        }

        public int Loads { get; private set; }

        public StreamAggregate? Loaded { get; private set; }

        public Task<Option<StreamAggregate>> GetByCameraAsync(CameraIdentifier camera, CancellationToken cancellationToken)
        {
            Loads++;
            Loaded = script.Load(raceLost: !losesTheRace);
            return Task.FromResult(Option<StreamAggregate>.Some(Loaded));
        }

        public Task SaveAsync(CancellationToken cancellationToken) =>
            losesTheRace
                ? throw new DbUpdateConcurrencyException("another writer saved first")
                : Task.CompletedTask;

        public Task<Option<StreamAggregate>> GetByIdentifierAsync(
            StreamIdentifier stream,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Option<StreamAggregate>> GetByPathAsync(MediaMtxPath path, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public void Add(StreamAggregate stream) => throw new NotSupportedException();

        public Task<bool> IsUnchangedSinceLoadAsync(StreamAggregate stream, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<StreamState> ReadCommittedStateAsync(StreamIdentifier stream, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    public sealed class RecordingGateway : IRtspGateway
    {
        public List<string> Repointed { get; } = [];

        public Task RepointPathAsync(MediaMtxPath path, string rtspSourceUrl, CancellationToken cancellationToken)
        {
            Repointed.Add(rtspSourceUrl);
            return Task.CompletedTask;
        }

        public Task<PathRegistration> AddPathAsync(MediaMtxPath path, string rtspSourceUrl, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task RemovePathAsync(MediaMtxPath path, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyDictionary<MediaMtxPath, RtspPathHealth>> GetAllPathsHealthAsync(
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<MediaMtxPath>> ListConfiguredPathsAsync(CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyDictionary<MediaMtxPath, string>> ListConfiguredPathSourcesAsync(
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
