using System.Globalization;
using System.Net;
using Microsoft.Extensions.Logging;
using Polly.Timeout;
using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.StreamDistribution.Domain.Stream;
using SmartSentinelEye.StreamDistribution.Infrastructure.Reconciler;
using SmartSentinelEye.StreamDistribution.Infrastructure.Tests.Fakes;

namespace SmartSentinelEye.StreamDistribution.Infrastructure.Tests.Reconciler;

/// <summary>
/// Wrong implementations of the re-add pass that the behaviour and race facts let through:
/// a catch that reads every cancellation as shutdown, a re-read that acts on anything but
/// absence, a throttle keyed on the path alone or on the wall clock, a parallel burst, a
/// list read per path, and an origin computed by hand.
/// </summary>
public class MediaMtxMissingPathReaddAdversarialTests
{
    private const string Source = "rtsp://10.0.8.1/h264";
    private const string RepointedSource = "rtsp://10.0.8.9/h264";
    private const string StillFailingPrefix = "Reconciler still cannot re-add MediaMTX path";

    private static readonly MediaMtxPath Path = MediaMtxPath.From($"cam-{Guid.NewGuid()}");
    private static readonly MediaMtxPath Other = MediaMtxPath.From($"cam-{Guid.NewGuid()}");
    private static readonly MediaMtxPath Third = MediaMtxPath.From($"cam-{Guid.NewGuid()}");

    private readonly PathReaddGateway gateway = new();
    private readonly SourceRepairSnapshot snapshot = new();
    private readonly CapturingLogger<MediaMtxReconciler> logger = new();
    private readonly ManualTimeProvider time = new(DateTimeOffset.Parse("2026-12-10T09:00:00Z", CultureInfo.InvariantCulture));
    private readonly MediaMtxMissingPathReadd readd;

    public MediaMtxMissingPathReaddAdversarialTests()
    {
        readd = new MediaMtxMissingPathReadd(logger, time);
    }

    [Fact]
    public async Task A_client_timeout_surfacing_as_a_cancellation_nobody_requested_ends_the_pass_without_a_path_warning()
    {
        List<string> calls = [];
        gateway.Calls = calls;
        snapshot.Commit(Path, Source);
        snapshot.Commit(Other, Source);
        var timeout = new TaskCanceledException(
            "The request was canceled due to the configured HttpClient.Timeout of 100 seconds elapsing.",
            new TimeoutException("The operation was canceled."));
        gateway.FailEveryAddWith(timeout);

        var thrown = await Record.ExceptionAsync(Pass);

        thrown.ShouldBeSameAs(timeout);
        calls.Count(call => call.StartsWith("add ", StringComparison.Ordinal)).ShouldBe(1);
        gateway.Added.ShouldBeEmpty();
        Warnings().ShouldBeEmpty();
    }

    [Fact]
    public async Task A_repoint_the_re_read_sees_keeps_the_path_the_pass_added()
    {
        snapshot.Commit(Path, Source);
        gateway.AfterAddApplied = (_, _) => snapshot.Commit(Path, RepointedSource);

        var readded = await Pass();

        readded.ShouldBe(1);
        gateway.Added.ShouldBe([(Path, Source)]);
        gateway.Removed.ShouldBeEmpty("a moved source is the repair's to correct on the next tick, not a retirement");
        gateway.Patches.ShouldBeEmpty();
        gateway.Present.ShouldContain(Path);
    }

    [Fact]
    public async Task A_re_read_that_fails_takes_the_add_back_and_ends_the_pass()
    {
        List<string> calls = [];
        gateway.Calls = calls;
        snapshot.Commit(Path, Source);
        snapshot.Commit(Other, Source);
        var outage = new InvalidOperationException("An exception has been raised that is likely due to a transient failure.");
        snapshot.CommittedReadOverride = (_, _) => throw outage;

        var thrown = await Record.ExceptionAsync(Pass);

        thrown.ShouldBeSameAs(outage);
        var writes = calls.Where(call => call.StartsWith("add ", StringComparison.Ordinal)
            || call.StartsWith("remove ", StringComparison.Ordinal)).ToList();
        writes.Count.ShouldBe(2);
        writes[0].ShouldStartWith("add ");
        writes[1].ShouldBe($"remove {writes[0]["add ".Length..]}");
        var taken = MediaMtxPath.From(writes[0]["add ".Length..]);
        gateway.Present.ShouldNotContain(taken);
        logger.Entries.Where(entry => entry.Level == LogLevel.Information).Select(entry => entry.Message).ShouldBe(
            [$"Reconciler removed re-added MediaMTX path {taken}: its stream could not be confirmed live; the next sweep retries."]);
        Warnings().ShouldBeEmpty();
        logger.Entries.ShouldNotContain(entry => entry.Message.StartsWith("Reconciler re-added missing MediaMTX path", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Cancellation_during_the_re_read_propagates_and_leaves_the_added_path_alone()
    {
        using CancellationTokenSource cancel = new();
        snapshot.Commit(Path, Source);
        snapshot.Commit(Other, Source);
        snapshot.CommittedReadOverride = (_, _) =>
        {
            cancel.Cancel();
            throw new OperationCanceledException(cancel.Token);
        };

        await Should.ThrowAsync<OperationCanceledException>(
            () => readd.ReaddAsync(gateway, snapshot, cancel.Token));

        gateway.Added.Select(added => added.Path).ShouldBe([Path]);
        gateway.Removed.ShouldBeEmpty();
    }

    [Fact]
    public async Task Only_a_path_the_pass_added_is_re_read_and_only_once()
    {
        var reported = Path;
        var lost = Other;
        var refused = Third;
        snapshot.Commit(reported, Source);
        snapshot.Commit(lost, Source);
        snapshot.Commit(refused, Source);
        gateway.MarkPresent(MediaMtxPath.From(reported.Value));
        gateway.FailAddsFor(refused, Refusal());

        await Pass();

        snapshot.CommittedReads.ShouldBe([lost]);
    }

    [Fact]
    public async Task A_systemic_failure_between_two_refusals_neither_warns_for_the_path_nor_re_arms_its_refusal_warning()
    {
        snapshot.Commit(Path, Source);
        gateway.FailAddsFor(Path, Refusal());
        await Pass();

        var systemic = new HttpRequestException("unavailable", null, HttpStatusCode.ServiceUnavailable);
        gateway.FailAddsFor(Path, systemic);
        var thrown = await Record.ExceptionAsync(Pass);
        thrown.ShouldBeSameAs(systemic);

        gateway.FailAddsFor(Path, Refusal());
        await Pass();

        Warnings().Count.ShouldBe(1);
        StillFailing().ShouldHaveSingleItem().Message.ShouldContain("(HttpRequestException 400)");
    }

    [Fact]
    public async Task A_path_another_writer_restored_starts_a_fresh_throttle_when_it_is_lost_again()
    {
        snapshot.Commit(Path, Source);
        gateway.FailAddsFor(Path, Refusal());
        await Pass();

        gateway.MarkPresent(Path);
        await Pass();

        await gateway.RemovePathAsync(Path, CancellationToken.None);
        await Pass();

        Warnings().Count.ShouldBe(2, "a path that no longer needed adding leaves the throttle state");
    }

    [Fact]
    public async Task A_wall_clock_step_does_not_reopen_the_warning_for_a_path_still_failing()
    {
        snapshot.Commit(Path, Source);
        gateway.FailAddsFor(Path, Refusal());
        await Pass();

        time.StepWallClock(TimeSpan.FromMinutes(11));
        await Pass();

        Warnings().Count.ShouldBe(1, "the repeat interval runs on the monotonic clock");
        StillFailing().Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_burst_of_lost_paths_is_added_one_at_a_time()
    {
        for (var index = 0; index < 50; index++)
        {
            snapshot.Commit(MediaMtxPath.From($"cam-{Guid.NewGuid()}"), Source);
        }

        ConcurrencyProbeGateway probe = new(gateway);

        var readded = await readd.ReaddAsync(probe, snapshot, CancellationToken.None);

        readded.ShouldBe(50);
        probe.MostAddsInFlight.ShouldBe(1, "a parallel burst multiplies the authorize-hook rate and shares one DbContext");
    }

    [Fact]
    public async Task Mediamtx_and_the_database_are_each_listed_once_per_pass_however_many_paths_are_missing()
    {
        List<string> calls = [];
        gateway.Calls = calls;
        var databaseLists = 0;
        snapshot.AfterListCaptured = _ => databaseLists++;
        for (var index = 0; index < 250; index++)
        {
            snapshot.Commit(MediaMtxPath.From($"cam-{Guid.NewGuid()}"), Source);
        }

        await Pass();

        calls.Count(call => call == "mediamtx-list").ShouldBe(1, "a list read per path is a page read per path against the api partition");
        databaseLists.ShouldBe(1);
    }

    [Fact]
    public async Task A_list_read_that_times_out_adds_nothing_and_propagates()
    {
        snapshot.Commit(Path, Source);
        var timeout = new TimeoutRejectedException("The operation didn't complete within the allowed timeout of '00:00:30'.");
        gateway.ListFailure = timeout;

        var thrown = await Should.ThrowAsync<TimeoutRejectedException>(Pass);

        thrown.ShouldBeSameAs(timeout);
        gateway.Added.ShouldBeEmpty();
        snapshot.Served.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_stored_source_a_hand_rolled_origin_would_misread_is_logged_as_the_placeholder()
    {
        const string stored = "rtsp://operator:2468#@cam/x";
        snapshot.Commit(Path, stored);

        await Pass();

        gateway.Added.ShouldBe([(Path, stored)]);
        logger.Entries.ShouldContain(entry =>
            entry.Message == $"Reconciler re-added missing MediaMTX path {Path} -> <unparseable url>.");
        logger.Entries.ShouldAllBe(entry => !entry.Message.Contains("2468", StringComparison.Ordinal));
    }

    private static HttpRequestException Refusal() =>
        new("refused", null, HttpStatusCode.BadRequest);

    private Task<int> Pass() => readd.ReaddAsync(gateway, snapshot, CancellationToken.None);

    private List<(LogLevel Level, string Message, Exception? Exception)> Warnings() =>
        [.. logger.Entries.Where(entry => entry.Level == LogLevel.Warning)];

    private List<(LogLevel Level, string Message, Exception? Exception)> StillFailing() =>
        [.. logger.Entries.Where(entry => entry.Level == LogLevel.Debug
            && entry.Message.StartsWith(StillFailingPrefix, StringComparison.Ordinal))];

    private sealed class ConcurrencyProbeGateway(PathReaddGateway inner) : IRtspGateway
    {
        private readonly Lock gate = new();
        private int addsInFlight;
        private int mostAddsInFlight;

        public int MostAddsInFlight
        {
            get
            {
                lock (gate)
                {
                    return mostAddsInFlight;
                }
            }
        }

        public async Task AddPathAsync(MediaMtxPath path, string rtspSourceUrl, CancellationToken cancellationToken)
        {
            lock (gate)
            {
                addsInFlight++;
                mostAddsInFlight = Math.Max(mostAddsInFlight, addsInFlight);
            }

            try
            {
                // Yield so a caller that does not await one add before starting the next overlaps them.
                await Task.Yield();
                await inner.AddPathAsync(path, rtspSourceUrl, cancellationToken);
            }
            finally
            {
                lock (gate)
                {
                    addsInFlight--;
                }
            }
        }

        public Task RemovePathAsync(MediaMtxPath path, CancellationToken cancellationToken) =>
            inner.RemovePathAsync(path, cancellationToken);

        public Task RepointPathAsync(MediaMtxPath path, string rtspSourceUrl, CancellationToken cancellationToken) =>
            inner.RepointPathAsync(path, rtspSourceUrl, cancellationToken);

        public Task<IReadOnlyDictionary<MediaMtxPath, RtspPathHealth>> GetAllPathsHealthAsync(CancellationToken cancellationToken) =>
            inner.GetAllPathsHealthAsync(cancellationToken);

        public Task<IReadOnlyList<MediaMtxPath>> ListConfiguredPathsAsync(CancellationToken cancellationToken) =>
            inner.ListConfiguredPathsAsync(cancellationToken);

        public Task<IReadOnlyDictionary<MediaMtxPath, string>> ListConfiguredPathSourcesAsync(CancellationToken cancellationToken) =>
            inner.ListConfiguredPathSourcesAsync(cancellationToken);
    }
}
