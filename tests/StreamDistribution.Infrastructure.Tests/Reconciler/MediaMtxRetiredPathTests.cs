using SmartSentinelEye.StreamDistribution.Domain.Stream;
using SmartSentinelEye.StreamDistribution.Infrastructure.Reconciler;
using SmartSentinelEye.StreamDistribution.Infrastructure.Tests.Fakes;

namespace SmartSentinelEye.StreamDistribution.Infrastructure.Tests.Reconciler;

public class MediaMtxRetiredPathTests
{
    private const string Source = "rtsp://10.0.8.1/h264";

    private static readonly MediaMtxPath Path = MediaMtxPath.From($"cam-{Guid.NewGuid()}");

    private readonly PathReaddGateway gateway = new();
    private readonly SourceRepairSnapshot snapshot = new();
    private readonly CapturingLogger<MediaMtxSourceRepairSweep> logger = new();

    public MediaMtxRetiredPathTests() => gateway.MarkPresent(Path, Source);

    [Fact]
    public async Task A_path_left_behind_by_a_retired_stream_is_removed()
    {
        snapshot.Commit(Path, Source);
        snapshot.Retire(Path);

        await Pass();

        gateway.Removed.ShouldBe([Path]);
        logger.Entries.ShouldContain(entry => entry.Message.Contains(Path.Value, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_live_stream_keeps_its_path()
    {
        snapshot.Commit(Path, Source);

        await Pass();

        gateway.Removed.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_path_no_stream_stands_behind_is_removed()
    {
        await Pass();

        gateway.Removed.ShouldBe([Path]);
    }

    [Fact]
    public async Task A_camera_provisioned_while_the_pass_runs_keeps_its_path()
    {
        var added = MediaMtxPath.From($"cam-{Guid.NewGuid()}");
        snapshot.Commit(Path, Source);
        gateway.AfterListCaptured = target =>
        {
            snapshot.Commit(added, Source);
            target.MarkPresent(added, Source);
        };

        await Pass();

        gateway.Removed.ShouldBeEmpty("MediaMTX is read first, so the pass has not seen this path as an orphan");
    }

    private Task<int> Pass() =>
        new MediaMtxMissingPathReadd(logger, TimeProvider.System).ReaddAsync(gateway, snapshot, CancellationToken.None);
}
