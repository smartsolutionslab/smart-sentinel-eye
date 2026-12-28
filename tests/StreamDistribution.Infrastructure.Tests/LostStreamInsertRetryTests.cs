using System.Globalization;
using System.Reflection;
using JasperFx.CodeGeneration.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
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
/// ADR-0208: a camera event whose insert loses to another event's is retried, and the next attempt finds that row. The
/// race on real Postgres is in <c>ProvisionRetireRaceIntegrationTests</c>.
/// </summary>
public class LostStreamInsertRetryTests
{
    private const string RegisteredUrl = "rtsp://10.0.5.1/h264";
    private const string ChangedUrl = "rtsp://10.0.5.2/h264";

    private static readonly DateTimeOffset Moment =
        DateTimeOffset.Parse("2026-12-27T10:00:00Z", CultureInfo.InvariantCulture);

    [Theory]
    [InlineData(typeof(CameraRegisteredV1))]
    [InlineData(typeof(CameraRetiredV1))]
    [InlineData(typeof(CameraAddressChangedV1))]
    public async Task A_lost_insert_is_retried_after_100_ms_500_ms_and_2_s_then_dead_lettered(Type messageType)
    {
        var graph = await DiscoverAsync();

        DelayOf(ContinuationFor(graph, messageType, UniqueViolationOn("streams"), 1)).ShouldBe(TimeSpan.FromMilliseconds(100));
        DelayOf(ContinuationFor(graph, messageType, UniqueViolationOn("streams"), 2)).ShouldBe(TimeSpan.FromMilliseconds(500));
        DelayOf(ContinuationFor(graph, messageType, UniqueViolationOn("streams"), 3)).ShouldBe(TimeSpan.FromSeconds(2));
        ContinuationFor(graph, messageType, UniqueViolationOn("streams"), 4).GetType().Name.ShouldBe("MoveToErrorQueue");
    }

    [Theory]
    [InlineData(typeof(CameraRegisteredV1))]
    [InlineData(typeof(CameraRetiredV1))]
    [InlineData(typeof(CameraAddressChangedV1))]
    public async Task Any_other_failed_save_is_dead_lettered_on_the_first_attempt(Type messageType)
    {
        var graph = await DiscoverAsync();
        Exception[] failures =
        [
            UniqueViolationOn("wolverine_outgoing_envelopes"),
            SaveFailure(PostgresErrorCodes.NotNullViolation, "streams"),
            new DbUpdateException("no inner exception"),
        ];

        foreach (var failure in failures)
        {
            ContinuationFor(graph, messageType, failure, 1).GetType().Name.ShouldBe("MoveToErrorQueue");
        }
    }

    [Fact]
    public async Task A_retirement_that_loses_the_insert_retires_the_registered_stream()
    {
        Script script = new();

        await DeliverAsync(script, new CameraRetiredV1(
            script.Camera.Value, "munich", "Gate 1", Moment, Guid.CreateVersion7(), Metadata(), RegisteredUrl));

        script.Repositories.ShouldBe(2, "each attempt runs in a new scope with its own repository");
        script.Existing.State.ShouldBe(StreamState.Retired);
    }

    [Fact]
    public async Task An_address_change_that_loses_the_insert_re_points_the_registered_stream()
    {
        Script script = new();

        await DeliverAsync(script, new CameraAddressChangedV1(
            script.Camera.Value,
            "munich",
            RegisteredUrl,
            ChangedUrl,
            Moment,
            Guid.CreateVersion7(),
            Metadata(),
            PreviousVersion: 0));

        script.Repositories.ShouldBe(2, "each attempt runs in a new scope with its own repository");
        script.Existing.SourceUrl.Value.ShouldBe(ChangedUrl);
    }

    [Fact]
    public async Task A_registration_that_loses_the_insert_to_an_address_change_adds_the_path_at_the_new_address()
    {
        Script script = new();
        script.Existing.RepointTo(
            StreamSourceUrl.From(ChangedUrl),
            SourceChangedAt.From(Moment),
            Option<SourceCameraVersion>.Some(SourceCameraVersion.From(1)),
            new FixedClock());

        await DeliverAsync(script, Registration(script));

        script.Repositories.ShouldBe(2, "each attempt runs in a new scope with its own repository");
        script.Gateway.Added.ShouldBe([ChangedUrl]);
        script.Existing.SourceUrl.Value.ShouldBe(ChangedUrl);
    }

    [Fact]
    public async Task A_registration_that_loses_the_insert_to_a_retirement_adds_no_path()
    {
        Script script = new();
        script.Existing.Retire(new FixedClock());

        await DeliverAsync(script, Registration(script));

        script.Repositories.ShouldBe(2, "each attempt runs in a new scope with its own repository");
        script.Gateway.Added.ShouldBeEmpty();
        script.Existing.State.ShouldBe(StreamState.Retired);
    }

    private static CameraRegisteredV1 Registration(Script script) =>
        new(script.Camera.Value, "Gate 1", RegisteredUrl, Moment, Guid.CreateVersion7(), Metadata());

    private static EventMetadata Metadata() => new(Guid.CreateVersion7(), Moment, "munich", null);

    private static DbUpdateException UniqueViolationOn(string table) =>
        SaveFailure(PostgresErrorCodes.UniqueViolation, table);

    private static DbUpdateException SaveFailure(string sqlState, string table) =>
        new("the save failed", new PostgresException("refused", "ERROR", "ERROR", sqlState, tableName: table));

    private static async Task DeliverAsync(Script script, object message)
    {
        using var host = BuildHost(services => services
            .AddSingleton(script)
            .AddSingleton<IRtspGateway>(script.Gateway)
            .AddSingleton<IClock, FixedClock>()
            .AddScoped<IStreamRepository, LosingRepository>()
            .AddScoped<
                ICommandHandler<RetireStreamCommand, Result<Option<StreamIdentifier>, RetireStreamError>>,
                RetireStreamCommandHandler>()
            .AddScoped<
                ICommandHandler<RepointStreamCommand, Result<Option<StreamIdentifier>, RepointStreamError>>,
                RepointStreamCommandHandler>()
            .AddScoped<
                ICommandHandler<ProvisionStreamCommand, Result<StreamIdentifier, ProvisionStreamError>>,
                ProvisionStreamCommandHandler>()
            .AddScoped<CameraRegisteredIntegrationEventHandler>()
            .AddScoped<CameraRetiredIntegrationEventHandler>()
            .AddScoped<CameraAddressChangedIntegrationEventHandler>());
        await host.StartAsync();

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
            opts.Policies.Add<ProvisionStreamFailurePolicy>();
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

    public sealed class Script
    {
        public Script() =>
            Existing = StreamAggregate.Provision(
                FabIdentifier.From("munich"),
                Camera,
                StreamSourceUrl.From(RegisteredUrl),
                OperatorIdentifier.From(Guid.CreateVersion7()),
                new FixedClock());

        public CameraIdentifier Camera { get; } = CameraIdentifier.From(Guid.CreateVersion7());

        public StreamAggregate Existing { get; }

        public AcceptingGateway Gateway { get; } = new();

        public int Repositories { get; set; }
    }

    /// <summary>
    /// The first scope finds no stream and loses its insert; the next scope finds the row that won.
    /// </summary>
    public sealed class LosingRepository : IStreamRepository
    {
        private readonly Script script;
        private readonly bool losesTheInsert;

        public LosingRepository(Script script)
        {
            this.script = script;
            losesTheInsert = script.Repositories == 0;
            script.Repositories++;
        }

        public Task<Option<StreamAggregate>> GetByCameraAsync(CameraIdentifier camera, CancellationToken cancellationToken) =>
            Task.FromResult(losesTheInsert
                ? Option<StreamAggregate>.None
                : Option<StreamAggregate>.Some(script.Existing));

        public void Add(StreamAggregate stream) => losesTheInsert.ShouldBeTrue("the row exists by now");

        public Task SaveAsync(CancellationToken cancellationToken) =>
            losesTheInsert ? throw UniqueViolationOn("streams") : Task.CompletedTask;

        public Task<Option<StreamAggregate>> GetByIdentifierAsync(StreamIdentifier stream, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Option<StreamAggregate>> GetByPathAsync(MediaMtxPath path, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<bool> IsUnchangedSinceLoadAsync(StreamAggregate stream, CancellationToken cancellationToken) =>
            Task.FromResult(true);

        public Task<StreamState> ReadCommittedStateAsync(StreamIdentifier stream, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    public sealed class AcceptingGateway : IRtspGateway
    {
        public List<string> Added { get; } = [];

        public Task RemovePathAsync(MediaMtxPath path, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task RepointPathAsync(MediaMtxPath path, string rtspSourceUrl, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task<PathRegistration> AddPathAsync(MediaMtxPath path, string rtspSourceUrl, CancellationToken cancellationToken)
        {
            Added.Add(rtspSourceUrl);
            return Task.FromResult(PathRegistration.Created);
        }

        public Task<IReadOnlyDictionary<MediaMtxPath, RtspPathHealth>> GetAllPathsHealthAsync(CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyDictionary<MediaMtxPath, string>> ListConfiguredPathSourcesAsync(CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
