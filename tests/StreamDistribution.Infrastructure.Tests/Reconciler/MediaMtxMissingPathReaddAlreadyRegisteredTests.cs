using Microsoft.Extensions.Logging;
using SmartSentinelEye.StreamDistribution.Domain.Stream;
using SmartSentinelEye.StreamDistribution.Infrastructure.Reconciler;
using SmartSentinelEye.StreamDistribution.Infrastructure.Tests.Fakes;

namespace SmartSentinelEye.StreamDistribution.Infrastructure.Tests.Reconciler;

public class MediaMtxMissingPathReaddAlreadyRegisteredTests
{
    private const string Source = "rtsp://10.0.8.1/h264";

    private static readonly MediaMtxPath Path = MediaMtxPath.From($"cam-{Guid.NewGuid()}");

    private readonly PathReaddGateway gateway = new();
    private readonly SourceRepairSnapshot snapshot = new();
    private readonly CapturingLogger<MediaMtxSourceRepairSweep> logger = new();
    private readonly MediaMtxMissingPathReadd readd;

    public MediaMtxMissingPathReaddAlreadyRegisteredTests()
    {
        readd = new MediaMtxMissingPathReadd(
            logger,
            new SteppableTimeProvider(DateTimeOffset.Parse("2026-12-26T09:00:00Z", System.Globalization.CultureInfo.InvariantCulture)));
        snapshot.Commit(Path, Source);
        gateway.AfterListCaptured = captured => captured.MarkPresent(Path, "rtsp://10.0.8.7/provisioned");
    }

    [Fact]
    public async Task A_path_that_was_already_registered_is_not_deleted_when_the_database_re_read_fails()
    {
        snapshot.CommittedReadOverride = (_, _) => throw new HttpRequestException("database unavailable");

        await readd.ReaddAsync(gateway, snapshot, CancellationToken.None);

        gateway.Removed.ShouldBeEmpty();
        gateway.Present.ShouldContain(Path);
    }

    [Fact]
    public async Task A_path_that_was_already_registered_is_logged_as_such_and_not_as_re_added()
    {
        await readd.ReaddAsync(gateway, snapshot, CancellationToken.None);

        var information = logger.Entries.Where(entry => entry.Level == LogLevel.Information).Select(entry => entry.Message);
        information.ShouldBe([$"Reconciler found MediaMTX path {Path} already registered; it was not re-added."]);
    }
}
