using System.Globalization;
using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SmartSentinelEye.Integration.Tests.Fixtures;
using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.StreamDistribution.Domain.Stream;
using SmartSentinelEye.StreamDistribution.Infrastructure.Persistence;
using SmartSentinelEye.StreamDistribution.Infrastructure.Reconciler;

namespace SmartSentinelEye.Integration.Tests.StreamDistribution;

/// <summary>
/// #2994 / spec 388. The real <see cref="MediaMtxSourceRepairSweep"/> over real
/// Postgres (the Aspire fixture) and a MediaMTX stand-in that refuses every PATCH:
/// the sweep must reuse one repair across its ticks, so the refusal Warns once
/// and the ticks after it log at Debug.
/// </summary>
[Collection(AspireCollection.Name)]
public sealed class MediaMtxSourceRepairLogVolumeIntegrationTests(AspireFixture aspire) : IAsyncLifetime
{
    private const string Camera = "0197a1b2-0000-7000-8000-000000000b01";
    private const string PersistedSource = "rtsp://10.0.5.2/h264";
    private const string ReportedSource = "rtsp://10.0.5.9/h264";
    private const string FailureWarning =
        "Reconciler failed to repair MediaMTX path cam-0197a1b2-0000-7000-8000-000000000b01; the next sweep retries.";
    private static readonly TimeSpan SweepBound = TimeSpan.FromSeconds(30);

    public async ValueTask InitializeAsync()
    {
        await aspire.ResetStreamDistributionAsync();
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task The_sweep_warns_once_for_a_patch_mediamtx_keeps_refusing()
    {
        await SeedAsync();
        RefusingGateway gateway = new();
        SynchronizedLogger<MediaMtxSourceRepairSweep> logger = new();
        using var provider = await BuildProviderAsync(gateway);
        using MediaMtxSourceRepairSweep sweep = new(
            provider.GetRequiredService<IServiceScopeFactory>(),
            new StartedLifetime(),
            Options.Create(new MediaMtxSourceRepairOptions { Interval = TimeSpan.FromMilliseconds(50) }),
            TimeProvider.System,
            logger);

        await sweep.StartAsync(CancellationToken.None);
        await WaitUntilAsync(() => gateway.Patches >= 4 && logger.Count(PathText) >= 4);
        await sweep.StopAsync(CancellationToken.None);

        var entries = logger.Snapshot();
        entries.Where(entry => entry.Level == LogLevel.Warning).Select(entry => entry.Message)
            .ShouldBe([FailureWarning]);
        entries.Count(entry => entry.Level == LogLevel.Debug && entry.Message.Contains(PathText, StringComparison.Ordinal))
            .ShouldBeGreaterThanOrEqualTo(3);
    }

    [Fact]
    public async Task The_sweep_tries_a_refused_re_add_once_and_warns_once_across_ticks()
    {
        await SeedAsync();
        AddRefusingGateway gateway = new();
        SynchronizedLogger<MediaMtxSourceRepairSweep> logger = new();
        using var provider = await BuildProviderAsync(gateway);
        using MediaMtxSourceRepairSweep sweep = new(
            provider.GetRequiredService<IServiceScopeFactory>(),
            new StartedLifetime(),
            Options.Create(new MediaMtxSourceRepairOptions { Interval = TimeSpan.FromMilliseconds(50) }),
            TimeProvider.System,
            logger);

        await sweep.StartAsync(CancellationToken.None);
        await WaitUntilAsync(() => gateway.RuntimeLists >= 4);
        await sweep.StopAsync(CancellationToken.None);

        gateway.Adds.ShouldBe(1);
        logger.Snapshot().Where(entry => entry.Level == LogLevel.Warning).Select(entry => entry.Message).ShouldBe(
            ["Reconciler failed to re-add missing MediaMTX path cam-0197a1b2-0000-7000-8000-000000000b01; it is retried in 10 minutes, or sooner if its source changes."]);
    }

    [Fact]
    public async Task The_sweep_warns_once_for_a_404_on_a_stream_the_database_still_holds_live()
    {
        await SeedAsync();
        RefusingGateway gateway = new(HttpStatusCode.NotFound);
        SynchronizedLogger<MediaMtxSourceRepairSweep> logger = new();
        using var provider = await BuildProviderAsync(gateway);
        using MediaMtxSourceRepairSweep sweep = new(
            provider.GetRequiredService<IServiceScopeFactory>(),
            new StartedLifetime(),
            Options.Create(new MediaMtxSourceRepairOptions { Interval = TimeSpan.FromMilliseconds(50) }),
            TimeProvider.System,
            logger);

        await sweep.StartAsync(CancellationToken.None);
        await WaitUntilAsync(() => gateway.Patches >= 4 && logger.Count(PathText) >= 4);
        await sweep.StopAsync(CancellationToken.None);

        var entries = logger.Snapshot();
        entries.Where(entry => entry.Level == LogLevel.Warning).Select(entry => entry.Message)
            .ShouldBe([FailureWarning]);
        entries.ShouldNotContain(entry => entry.Message.Contains("path gone", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_successful_pass_resets_the_sweep_failure_warning()
    {
        ListFailingGateway gateway = new(new HttpRequestException("list-boom", null, HttpStatusCode.ServiceUnavailable))
        {
            FailsOnCall = [true, true, false, true],
        };
        SynchronizedLogger<MediaMtxSourceRepairSweep> logger = new();
        using var provider = await BuildProviderAsync(gateway);
        using MediaMtxSourceRepairSweep sweep = new(
            provider.GetRequiredService<IServiceScopeFactory>(),
            new StartedLifetime(),
            Options.Create(new MediaMtxSourceRepairOptions { Interval = TimeSpan.FromMilliseconds(50) }),
            TimeProvider.System,
            logger);

        await sweep.StartAsync(CancellationToken.None);
        await WaitUntilAsync(() => gateway.ListCalls >= 5);
        await sweep.StopAsync(CancellationToken.None);

        logger.Snapshot().Count(entry => entry.Level == LogLevel.Warning)
            .ShouldBe(2, "fail, fail (debug), succeed, fail, fail (debug): the success resets the throttle");
    }

    private static string PathText => $"cam-{Camera}";

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + SweepBound;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("the sweep did not reach the expected number of passes in time");
            }

            await Task.Delay(10);
        }
    }

    private async Task SeedAsync()
    {
        await using var context = await aspire.CreateStreamDistributionDbContextAsync();
        var operatorIdentifier = OperatorIdentifier.From(
            Guid.Parse("0197a1b2-0000-7000-8000-000000000001", CultureInfo.InvariantCulture));
        TestClock clock = new(DateTimeOffset.Parse("2026-10-14T09:00:00Z", CultureInfo.InvariantCulture));

        var stream = Stream.Provision(
            FabIdentifier.From("munich"),
            CameraIdentifier.From(Guid.Parse(Camera, CultureInfo.InvariantCulture)),
            StreamSourceUrl.From(PersistedSource),
            operatorIdentifier,
            clock);

        context.Streams.Add(stream);
        await context.SaveChangesAsync();
    }

    private async Task<ServiceProvider> BuildProviderAsync(IRtspGateway gateway)
    {
        var connection = await aspire.App
            .GetConnectionStringAsync(AspireFixture.StreamDistributionConnectionName);
        if (connection is null)
        {
            throw new InvalidOperationException("missing connection string");
        }

        ServiceCollection services = new();
        services.AddDbContextFactory<StreamDistributionDbContext>(options => options.UseNpgsql(connection));
        services.AddSingleton(gateway);

        return services.BuildServiceProvider();
    }

    private sealed class RefusingGateway(HttpStatusCode status = HttpStatusCode.BadRequest) : IRtspGateway
    {
        private int patches;

        public int Patches => Volatile.Read(ref patches);

        private static MediaMtxPath PathOf() =>
            MediaMtxPath.For(CameraIdentifier.From(Guid.Parse(Camera, CultureInfo.InvariantCulture)));

        public Task<IReadOnlyDictionary<MediaMtxPath, string>> ListConfiguredPathSourcesAsync(
            CancellationToken cancellationToken)
        {
            IReadOnlyDictionary<MediaMtxPath, string> sources = new Dictionary<MediaMtxPath, string>
            {
                [PathOf()] = ReportedSource,
            };

            return Task.FromResult(sources);
        }

        public Task RepointPathAsync(MediaMtxPath path, string rtspSourceUrl, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref patches);

            var reason = status == HttpStatusCode.NotFound ? "Not Found" : "Bad Request";

            throw new HttpRequestException(
                $"Response status code does not indicate success: {(int)status} ({reason}).",
                null,
                status);
        }

        public Task<PathRegistration> AddPathAsync(MediaMtxPath path, string rtspSourceUrl, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The source repair never adds a path.");

        public Task RemovePathAsync(MediaMtxPath path, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The source repair never removes a path.");

        public Task<IReadOnlyDictionary<MediaMtxPath, RtspPathHealth>> GetAllPathsHealthAsync(
            CancellationToken cancellationToken)
        {
            IReadOnlyDictionary<MediaMtxPath, RtspPathHealth> present = new Dictionary<MediaMtxPath, RtspPathHealth>
            {
                [PathOf()] = new(IsReady: false, LastError: "not ready", LastFrameAt: null, DetectedMode: TranscodeMode.Unknown),
            };

            return Task.FromResult(present);
        }
    }

    private sealed class AddRefusingGateway : IRtspGateway
    {
        private int runtimeLists;
        private int adds;

        public int RuntimeLists => Volatile.Read(ref runtimeLists);

        public int Adds => Volatile.Read(ref adds);

        public Task<IReadOnlyDictionary<MediaMtxPath, string>> ListConfiguredPathSourcesAsync(
            CancellationToken cancellationToken)
        {
            IReadOnlyDictionary<MediaMtxPath, string> none = new Dictionary<MediaMtxPath, string>();

            return Task.FromResult(none);
        }

        public Task<IReadOnlyDictionary<MediaMtxPath, RtspPathHealth>> GetAllPathsHealthAsync(
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref runtimeLists);
            IReadOnlyDictionary<MediaMtxPath, RtspPathHealth> none = new Dictionary<MediaMtxPath, RtspPathHealth>();

            return Task.FromResult(none);
        }

        public Task<PathRegistration> AddPathAsync(MediaMtxPath path, string rtspSourceUrl, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref adds);

            throw new HttpRequestException(
                "Response status code does not indicate success: 400 (Bad Request).",
                null,
                HttpStatusCode.BadRequest);
        }

        public Task RemovePathAsync(MediaMtxPath path, CancellationToken cancellationToken) =>
            throw new NotSupportedException("A refused add leaves nothing to remove.");

        public Task RepointPathAsync(MediaMtxPath path, string rtspSourceUrl, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The repair has nothing to repoint.");
    }

    private sealed class ListFailingGateway(Exception failure) : IRtspGateway
    {
        private int listCalls;

        public IReadOnlyList<bool>? FailsOnCall { get; init; }

        public int ListCalls => Volatile.Read(ref listCalls);

        public Task<IReadOnlyDictionary<MediaMtxPath, string>> ListConfiguredPathSourcesAsync(
            CancellationToken cancellationToken)
        {
            var call = Interlocked.Increment(ref listCalls);

            if (FailsOnCall is { } sequence && call <= sequence.Count && !sequence[call - 1])
            {
                IReadOnlyDictionary<MediaMtxPath, string> none = new Dictionary<MediaMtxPath, string>();

                return Task.FromResult(none);
            }

            throw failure;
        }

        public Task RepointPathAsync(MediaMtxPath path, string rtspSourceUrl, CancellationToken cancellationToken) =>
            throw new NotSupportedException("Nothing is diverged when the list cannot be read.");

        public Task<PathRegistration> AddPathAsync(MediaMtxPath path, string rtspSourceUrl, CancellationToken cancellationToken) =>
            throw new NotSupportedException("Nothing is seeded, so nothing is re-added.");

        public Task RemovePathAsync(MediaMtxPath path, CancellationToken cancellationToken) =>
            throw new NotSupportedException("Nothing is configured, so nothing is removed.");

        public Task<IReadOnlyDictionary<MediaMtxPath, RtspPathHealth>> GetAllPathsHealthAsync(
            CancellationToken cancellationToken)
        {
            IReadOnlyDictionary<MediaMtxPath, RtspPathHealth> none = new Dictionary<MediaMtxPath, RtspPathHealth>();

            return Task.FromResult(none);
        }
    }

    private sealed class SynchronizedLogger<T> : ILogger<T>
    {
        private readonly Lock gate = new();
        private readonly List<(LogLevel Level, string Message)> entries = [];

        public List<(LogLevel Level, string Message)> Snapshot()
        {
            lock (gate)
            {
                return [.. entries];
            }
        }

        public int Count(string containing)
        {
            lock (gate)
            {
                return entries.Count(entry => entry.Message.Contains(containing, StringComparison.Ordinal));
            }
        }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            lock (gate)
            {
                entries.Add((logLevel, formatter(state, exception)));
            }
        }
    }

    private sealed class StartedLifetime : IHostApplicationLifetime
    {
        public CancellationToken ApplicationStarted => new(canceled: true);

        public CancellationToken ApplicationStopping => CancellationToken.None;

        public CancellationToken ApplicationStopped => CancellationToken.None;

        public void StopApplication()
        {
        }
    }

    private sealed class TestClock(DateTimeOffset moment) : IClock
    {
        public DateTimeOffset UtcNow { get; } = moment;
    }
}
