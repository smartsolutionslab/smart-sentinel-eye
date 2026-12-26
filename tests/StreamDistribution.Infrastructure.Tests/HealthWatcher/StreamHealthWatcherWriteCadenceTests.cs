using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.StreamDistribution.Application.Commands;
using SmartSentinelEye.StreamDistribution.Domain.Stream;
using SmartSentinelEye.StreamDistribution.Domain.Tests.Stream.Builders;
using SmartSentinelEye.StreamDistribution.Infrastructure.HealthWatcher;
using HealthCommandHandler = SmartSentinelEye.Shared.CQRS.ICommandHandler<
    SmartSentinelEye.StreamDistribution.Application.Commands.ReportStreamHealthCommand,
    SmartSentinelEye.Shared.Kernel.Result<
        SmartSentinelEye.StreamDistribution.Domain.Stream.StreamState,
        SmartSentinelEye.StreamDistribution.Application.Commands.ReportStreamHealthError>>;

namespace SmartSentinelEye.StreamDistribution.Infrastructure.Tests.HealthWatcher;

public class StreamHealthWatcherWriteCadenceTests
{
    private static readonly DateTimeOffset Now =
        DateTimeOffset.Parse("2026-12-26T09:00:00Z", CultureInfo.InvariantCulture);

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(29.999)]
    public async Task A_healthy_stream_recorded_less_than_30_seconds_ago_costs_no_report_and_no_scope(double secondsAgo)
    {
        (await ReportsAsync(Healthy(secondsAgo), Ready(TranscodeMode.Passthrough))).ShouldBe(0);
    }

    [Theory]
    [InlineData(30)]
    [InlineData(600)]
    public async Task A_healthy_stream_recorded_30_seconds_ago_or_more_is_reported(double secondsAgo)
    {
        (await ReportsAsync(Healthy(secondsAgo), Ready(TranscodeMode.Passthrough))).ShouldBe(1);
    }

    [Fact]
    public async Task A_changed_transcode_mode_is_reported_at_once()
    {
        (await ReportsAsync(Healthy(2), Ready(TranscodeMode.Software))).ShouldBe(1);
    }

    [Fact]
    public async Task A_healthy_stream_that_is_no_longer_ready_is_reported_at_once()
    {
        RtspPathHealth lost = new(IsReady: false, LastError: "no frames", LastFrameAt: null, TranscodeMode.Passthrough);

        (await ReportsAsync(Healthy(2), lost)).ShouldBe(1);
    }

    [Theory]
    [InlineData("Provisioning")]
    [InlineData("Degraded")]
    [InlineData("Offline")]
    public async Task A_stream_that_becomes_ready_is_reported_at_once(string state)
    {
        var recovering = Healthy(2) with { State = StreamState.From(state) };

        (await ReportsAsync(recovering, Ready(TranscodeMode.Passthrough))).ShouldBe(1);
    }

    [Fact]
    public async Task A_healthy_stream_without_a_recorded_success_is_reported()
    {
        (await ReportsAsync(Healthy(2) with { LastSuccessAt = null }, Ready(TranscodeMode.Passthrough))).ShouldBe(1);
    }

    [Fact]
    public async Task A_recorded_success_in_the_future_is_corrected_at_once()
    {
        (await ReportsAsync(Healthy(-3600), Ready(TranscodeMode.Passthrough))).ShouldBe(1);
    }

    [Fact]
    public async Task A_minute_of_healthy_two_second_sweeps_records_the_success_three_times()
    {
        var stream = new StreamBuilder().At(Now).Build();
        List<double> recordedAt = [];
        MutableClock clock = new() { UtcNow = Now };
        CallbackHandler handler = new(() =>
        {
            stream.ReportHealthy(TranscodeMode.Passthrough, clock);
            recordedAt.Add((clock.UtcNow - Now).TotalSeconds);
        });

        await using var provider = ProviderFor(handler);
        using StreamHealthWatcher watcher = new(
            provider.GetRequiredService<IServiceScopeFactory>(),
            clock,
            NullLogger<StreamHealthWatcher>.Instance);

        for (var second = 0; second <= 60; second += 2)
        {
            clock.UtcNow = Now.AddSeconds(second);
            SweptStream swept = new(
                stream.Camera.Value,
                stream.Path,
                stream.State,
                stream.DegradedSince,
                stream.TranscodeMode,
                stream.LastSuccessAt);
            await watcher.DispatchAsync(
                [swept],
                GatewayAnswering(stream.Path, Ready(TranscodeMode.Passthrough)),
                CancellationToken.None);
        }

        recordedAt.ShouldBe([0, 30, 60]);
    }

    private static async Task<int> ReportsAsync(SweptStream stream, RtspPathHealth observation)
    {
        var reports = 0;
        await using var provider = ProviderFor(new CallbackHandler(() => reports++));

        CountingScopeFactory scopes = new(provider.GetRequiredService<IServiceScopeFactory>());
        using StreamHealthWatcher watcher = new(
            scopes,
            new MutableClock { UtcNow = Now },
            NullLogger<StreamHealthWatcher>.Instance);

        await watcher.DispatchAsync([stream], GatewayAnswering(stream.Path, observation), CancellationToken.None);

        scopes.Opened.ShouldBe(reports, "a stream that is not reported costs no scope");
        return reports;
    }

    private static SweptStream Healthy(double recordedSecondsAgo)
    {
        var camera = CameraIdentifier.From(Guid.CreateVersion7());
        return new SweptStream(
            camera.Value,
            MediaMtxPath.For(camera),
            StreamState.Healthy,
            DegradedSince: null,
            TranscodeMode.Passthrough,
            LastSuccessAt.From(Now.AddSeconds(-recordedSecondsAgo)));
    }

    private static RtspPathHealth Ready(TranscodeMode mode) =>
        new(IsReady: true, LastError: null, LastFrameAt: null, DetectedMode: mode);

    private static ServiceProvider ProviderFor(HealthCommandHandler handler) =>
        new ServiceCollection().AddScoped(_ => handler).BuildServiceProvider();

    private static StubGateway GatewayAnswering(MediaMtxPath path, RtspPathHealth observation) =>
        new(new Dictionary<MediaMtxPath, RtspPathHealth> { [path] = observation });

    private sealed class MutableClock : IClock
    {
        public DateTimeOffset UtcNow { get; set; }
    }

    private sealed class CallbackHandler(Action records) : HealthCommandHandler
    {
        public Task<Result<StreamState, ReportStreamHealthError>> HandleAsync(
            ReportStreamHealthCommand command,
            CancellationToken cancellationToken)
        {
            records();
            return Task.FromResult(Result<StreamState, ReportStreamHealthError>.Success(StreamState.Healthy));
        }
    }

    private sealed class CountingScopeFactory(IServiceScopeFactory inner) : IServiceScopeFactory
    {
        public int Opened { get; private set; }

        public IServiceScope CreateScope()
        {
            Opened++;
            return inner.CreateScope();
        }
    }

    private sealed class StubGateway(IReadOnlyDictionary<MediaMtxPath, RtspPathHealth> health) : IRtspGateway
    {
        public Task<IReadOnlyDictionary<MediaMtxPath, RtspPathHealth>> GetAllPathsHealthAsync(
            CancellationToken cancellationToken) => Task.FromResult(health);

        public Task<PathRegistration> AddPathAsync(MediaMtxPath path, string rtspSourceUrl, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task RemovePathAsync(MediaMtxPath path, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task RepointPathAsync(MediaMtxPath path, string rtspSourceUrl, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<MediaMtxPath>> ListConfiguredPathsAsync(CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyDictionary<MediaMtxPath, string>> ListConfiguredPathSourcesAsync(
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
