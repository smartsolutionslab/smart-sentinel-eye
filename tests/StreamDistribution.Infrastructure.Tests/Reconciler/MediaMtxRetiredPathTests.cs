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
    private readonly CapturingLogger<MediaMtxReconciler> logger = new();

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

    // Provisioning may add a path before its stream is readable, so "no stream" must not mean "retired".
    [Fact]
    public async Task A_path_without_a_stream_is_left_alone()
    {
        await Pass();

        gateway.Removed.ShouldBeEmpty();
    }

    private Task<int> Pass() =>
        new MediaMtxMissingPathReadd(logger, TimeProvider.System).ReaddAsync(gateway, snapshot, CancellationToken.None);
}
