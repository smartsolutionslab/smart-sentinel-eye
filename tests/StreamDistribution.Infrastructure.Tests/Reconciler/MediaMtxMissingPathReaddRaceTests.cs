using System.Net;
using Microsoft.Extensions.Logging;
using SmartSentinelEye.StreamDistribution.Domain.Stream;
using SmartSentinelEye.StreamDistribution.Infrastructure.Reconciler;
using SmartSentinelEye.StreamDistribution.Infrastructure.Tests.Fakes;

namespace SmartSentinelEye.StreamDistribution.Infrastructure.Tests.Reconciler;

/// <summary>
/// Spec 504 plan §3. A retire commits and then deletes the path; each fact drives
/// one interleaving of that against the pass from a hook at the exact point named,
/// plus the failure isolation, cancellation and bounded-state guarantees.
/// </summary>
public class MediaMtxMissingPathReaddRaceTests
{
    private const string Source = "rtsp://10.0.8.1/h264";

    private static readonly MediaMtxPath Path = MediaMtxPath.From($"cam-{Guid.NewGuid()}");
    private static readonly MediaMtxPath Other = MediaMtxPath.From($"cam-{Guid.NewGuid()}");

    private readonly PathReaddGateway gateway = new();
    private readonly SourceRepairSnapshot snapshot = new();
    private readonly CapturingLogger<MediaMtxReconciler> logger = new();
    private readonly ManualTimeProvider time = new(DateTimeOffset.Parse("2026-12-10T09:00:00Z", System.Globalization.CultureInfo.InvariantCulture));
    private readonly MediaMtxMissingPathReadd readd;

    public MediaMtxMissingPathReaddRaceTests()
    {
        readd = new MediaMtxMissingPathReadd(logger, time);
    }

    [Fact]
    public async Task A_retire_between_the_mediamtx_read_and_the_database_read_gives_no_add()
    {
        snapshot.Commit(Path, Source);
        gateway.AfterListCaptured = _ => snapshot.Retire(Path);

        var readded = await Pass();

        readded.ShouldBe(0);
        gateway.Added.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_retire_whose_delete_landed_before_our_add_is_undone_by_our_own_delete()
    {
        snapshot.Commit(Path, Source);
        gateway.BeforeAddApplied = (_, _) => snapshot.Retire(Path);

        var readded = await Pass();

        readded.ShouldBe(0);
        gateway.Added.Select(added => added.Path).ShouldBe([Path]);
        gateway.Removed.ShouldBe([Path]);
        gateway.Present.ShouldNotContain(Path);
    }

    [Fact]
    public async Task A_retire_whose_delete_lands_after_our_add_leaves_the_path_to_that_delete()
    {
        snapshot.Commit(Path, Source);
        gateway.AfterAddApplied = (_, _) => snapshot.Retire(Path);

        await Pass();
        await gateway.RemovePathAsync(Path, CancellationToken.None);

        gateway.Present.ShouldNotContain(Path);
        gateway.Added.Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_retire_after_our_re_read_keeps_the_add_and_counts_it()
    {
        snapshot.Commit(Path, Source);
        snapshot.AfterCommittedReadCaptured = (_, _) => snapshot.Retire(Path);

        var readded = await Pass();

        readded.ShouldBe(1);
        gateway.Removed.ShouldBeEmpty("the retire's own delete lands last and is not ours to send");
    }

    [Fact]
    public async Task A_non_http_failure_for_one_path_is_isolated_to_that_path()
    {
        snapshot.Commit(Path, Source);
        snapshot.Commit(Other, Source);
        gateway.FailAddsFor(Path, new TimeoutException("timed out"));

        var readded = await Pass();

        readded.ShouldBe(1);
        gateway.Added.Select(added => added.Path).ShouldBe([Other]);
    }

    [Fact]
    public async Task A_failing_compensating_delete_is_logged_and_the_pass_continues()
    {
        snapshot.Commit(Path, Source);
        snapshot.Commit(Other, Source);
        gateway.AfterAddApplied = (_, added) =>
        {
            if (added == Path)
            {
                snapshot.Retire(Path);
            }
        };
        var failing = new FailingRemoveGateway(gateway);

        var readded = await readd.ReaddAsync(failing, snapshot, CancellationToken.None);

        readded.ShouldBe(1);
        logger.Entries.Select(entry => entry.Message).ShouldContain(message =>
            message.StartsWith($"Reconciler failed to remove re-added MediaMTX path {Path} after its stream was retired;", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Cancellation_mid_pass_propagates_and_nothing_further_is_added()
    {
        using CancellationTokenSource cancel = new();
        snapshot.Commit(Path, Source);
        snapshot.Commit(Other, Source);
        gateway.AfterAddApplied = (_, _) => cancel.Cancel();

        await Should.ThrowAsync<OperationCanceledException>(
            () => readd.ReaddAsync(new CancellingGateway(gateway, cancel.Token), snapshot, cancel.Token));

        gateway.Added.Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_burst_of_two_hundred_and_fifty_lost_paths_gets_exactly_one_add_each_in_one_pass()
    {
        List<MediaMtxPath> paths = [.. Enumerable.Range(0, 250).Select(_ => MediaMtxPath.From($"cam-{Guid.NewGuid()}"))];
        foreach (var path in paths)
        {
            snapshot.Commit(path, Source);
        }

        var readded = await Pass();

        readded.ShouldBe(250);
        gateway.Added.Select(added => added.Path).ShouldBe(paths, ignoreOrder: true);
    }

    [Fact]
    public async Task A_concurrent_provision_s_add_between_our_list_and_our_add_gives_no_exception_and_one_path()
    {
        snapshot.Commit(Path, Source);
        gateway.AfterListCaptured = captured => captured.MarkPresent(Path);

        var readded = await Pass();

        readded.ShouldBeLessThanOrEqualTo(1);
        gateway.Present.Count(path => path == Path).ShouldBe(1);
    }

    [Fact]
    public async Task Two_failing_paths_give_two_warnings_because_the_throttle_is_per_path()
    {
        snapshot.Commit(Path, Source);
        snapshot.Commit(Other, Source);
        gateway.FailAddsFor(Path, new HttpRequestException("refused", null, HttpStatusCode.BadRequest));
        gateway.FailAddsFor(Other, new HttpRequestException("refused", null, HttpStatusCode.BadRequest));

        await Pass();

        logger.Entries.Count(entry => entry.Level == LogLevel.Warning).ShouldBe(2);
    }

    [Fact]
    public async Task A_path_that_recovers_starts_a_fresh_throttle_when_it_fails_again()
    {
        snapshot.Commit(Path, Source);
        gateway.FailAddsFor(Path, new HttpRequestException("refused", null, HttpStatusCode.BadRequest));
        await Pass();

        gateway.StopFailingAddsFor(Path);
        await Pass();
        await gateway.RemovePathAsync(Path, CancellationToken.None);
        gateway.FailAddsFor(Path, new HttpRequestException("refused", null, HttpStatusCode.BadRequest));
        await Pass();

        logger.Entries.Count(entry => entry.Level == LogLevel.Warning).ShouldBe(2);
    }

    [Fact]
    public async Task A_path_that_leaves_the_database_forgets_its_throttle_state()
    {
        snapshot.Commit(Path, Source);
        gateway.FailAddsFor(Path, new HttpRequestException("refused", null, HttpStatusCode.BadRequest));
        await Pass();

        snapshot.Retire(Path);
        await Pass();
        snapshot.Commit(Path, Source);
        await Pass();

        logger.Entries.Count(entry => entry.Level == LogLevel.Warning).ShouldBe(2, "a path that left starts a fresh throttle");
    }

    [Fact]
    public async Task A_repoint_between_the_database_read_and_the_add_writes_only_the_snapshot_value_and_sends_no_patch()
    {
        snapshot.Commit(Path, Source);
        snapshot.AfterListCaptured = captured => captured.Commit(Path, "rtsp://10.0.8.9/newer");

        await Pass();

        gateway.Added.ShouldBe([(Path, Source)]);
        gateway.Patches.ShouldBeEmpty("divergence is the repair's job on the next tick");
    }

    private Task<int> Pass() => readd.ReaddAsync(gateway, snapshot, CancellationToken.None);

    private sealed class FailingRemoveGateway(PathReaddGateway inner) : IRtspGateway
    {
        public Task AddPathAsync(MediaMtxPath path, string rtspSourceUrl, CancellationToken cancellationToken) =>
            inner.AddPathAsync(path, rtspSourceUrl, cancellationToken);

        public Task RemovePathAsync(MediaMtxPath path, CancellationToken cancellationToken) =>
            throw new HttpRequestException("delete refused", null, HttpStatusCode.InternalServerError);

        public Task RepointPathAsync(MediaMtxPath path, string rtspSourceUrl, CancellationToken cancellationToken) =>
            inner.RepointPathAsync(path, rtspSourceUrl, cancellationToken);

        public Task<IReadOnlyDictionary<MediaMtxPath, RtspPathHealth>> GetAllPathsHealthAsync(CancellationToken cancellationToken) =>
            inner.GetAllPathsHealthAsync(cancellationToken);

        public Task<IReadOnlyList<MediaMtxPath>> ListConfiguredPathsAsync(CancellationToken cancellationToken) =>
            inner.ListConfiguredPathsAsync(cancellationToken);

        public Task<IReadOnlyDictionary<MediaMtxPath, string>> ListConfiguredPathSourcesAsync(CancellationToken cancellationToken) =>
            inner.ListConfiguredPathSourcesAsync(cancellationToken);
    }

    private sealed class CancellingGateway(PathReaddGateway inner, CancellationToken token) : IRtspGateway
    {
        public Task AddPathAsync(MediaMtxPath path, string rtspSourceUrl, CancellationToken cancellationToken)
        {
            token.ThrowIfCancellationRequested();

            return inner.AddPathAsync(path, rtspSourceUrl, cancellationToken);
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
