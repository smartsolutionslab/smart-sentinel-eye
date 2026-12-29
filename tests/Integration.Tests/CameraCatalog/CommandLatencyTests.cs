using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using SmartSentinelEye.Integration.Tests.Builders.CameraCatalog;
using SmartSentinelEye.Integration.Tests.Fixtures;
using SmartSentinelEye.StreamDistribution.Domain.Stream;

namespace SmartSentinelEye.Integration.Tests.CameraCatalog;

/// <summary>
/// Latency budget enforcement (constitution §IV + ADR-0031). The command
/// path POST /cameras must stay within 200 ms p95 against the AspireFixture
/// stack. The first request includes JIT + EF first-query overhead; we drop
/// the first N samples as warmup before measuring p95.
/// </summary>
[Collection(AspireCollection.Name)]
public sealed class CommandLatencyTests(AspireFixture aspire) : IAsyncLifetime
{
    private const int SampleCount = 100;
    private const int WarmupCount = 10;
    /// <summary>
    /// <b>Threshold 200 ms p95 — and the tightest margin of the seven budgets
    /// spec 123 measured.</b> Three observations on one dev box within twenty
    /// minutes (2026-09-10, issue #2149):
    ///
    /// <list type="bullet">
    /// <item>median 73.4 ms, <b>p95 219.4 ms — red</b>, on the first run after
    /// the machine had been busy;</item>
    /// <item>median 16.4 ms, p95 115.0 ms — green, 1.7× inside;</item>
    /// <item>median 19.7 ms, p95 49.1 ms — green.</item>
    /// </list>
    ///
    /// <para>
    /// <b>Spec 001 promised this figure and it survives only in PR #90</b>
    /// (2026-05-26): <i>median 19.7 ms, p95 98.8 ms</i> — a 2× margin then,
    /// recorded in the PR's ADR-0031 latency section and nowhere in the tree.
    /// Against that single figure, this box spreads from <b>half it to more than
    /// twice it</b> across three runs an hour apart — which is why one
    /// observation is not a margin, and why FR-004 asks for two.
    /// </para>
    ///
    /// <para>
    /// <b>The budget is not changed here, in either direction</b> (#2141,
    /// ADR-0144). What is written down is that it is close: this test breaches
    /// on a cold, contended dev box while passing on CI's Linux runner, so the
    /// margin is real but thin, and a cold-run red here is evidence about the
    /// box before it is evidence about the code.
    /// </para>
    ///
    /// <para>
    /// <b>Not one of constitution §IV's six legs.</b> §IV budgets an
    /// asynchronous event-to-overlay path; this is a synchronous HTTP command.
    /// The distinction is spec 116's (#2119), drawn for the sibling layout
    /// budget for the same reason.
    /// </para>
    /// </summary>
    private const int BudgetMilliseconds = 200;

    private static readonly TimeSpan StreamsTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(100);

    private readonly List<CameraIdentifier> registered = [];

    public async ValueTask InitializeAsync() => await aspire.ResetCameraCatalogAsync();

    // The cameras' streams are provisioned after the response; one that lands later turns up in the next test's reset.
    public async ValueTask DisposeAsync()
    {
        await using var context = await aspire.CreateStreamDistributionDbContextAsync();
        var waited = Stopwatch.StartNew();
        while (await context.Streams.CountAsync(stream => registered.Contains(stream.Camera)) < registered.Count)
        {
            waited.Elapsed.ShouldBeLessThan(StreamsTimeout, "the registered cameras' streams were not all provisioned");
            await Task.Delay(PollInterval);
        }
    }

    [Fact]
    public async Task POST_cameras_p95_stays_within_the_command_path_budget()
    {
        using var client = await aspire.CreateAdminClientAsync("camera-catalog");

        List<double> latencies = [with(capacity: SampleCount)];

        for (var index = 0; index < SampleCount + WarmupCount; index++)
        {
            var sw = Stopwatch.StartNew();
            var body = new RegisterCameraBodyBuilder()
                .WithName($"Cam-Latency-{index:D4}")
                .WithRtspUrl($"rtsp://10.0.5.{index % 250}/h264")
                .Build();
            var response = await CameraRequests.RegisterAsync(
                client,
                body,
                "/cameras",
                CancellationToken.None);
            sw.Stop();

            response.EnsureSuccessStatusCode();
            registered.Add(CameraIdentifier.From(await response.Content.ReadFromJsonAsync<Guid>()));

            if (index >= WarmupCount)
            {
                latencies.Add(sw.Elapsed.TotalMilliseconds);
            }
        }

        latencies.Sort();
        var p95 = latencies[(int)Math.Ceiling(0.95 * latencies.Count) - 1];
        var median = latencies[latencies.Count / 2];

        // Surface the measurement in test output regardless of pass/fail.
        Console.WriteLine($"POST /cameras: n={latencies.Count} median={median:F1}ms p95={p95:F1}ms budget={BudgetMilliseconds}ms");

        p95.ShouldBeLessThan(
            BudgetMilliseconds,
            customMessage: $"POST /cameras p95 was {p95:F1}ms over {latencies.Count} samples; budget is {BudgetMilliseconds}ms.");
    }
}
