using System.Net;
using Microsoft.Extensions.Logging;
using SmartSentinelEye.StreamDistribution.Domain.Stream;
using SmartSentinelEye.StreamDistribution.Infrastructure.Reconciler;
using SmartSentinelEye.StreamDistribution.Infrastructure.Tests.Fakes;

namespace SmartSentinelEye.StreamDistribution.Infrastructure.Tests.Reconciler;

/// <summary>
/// The pass adds a live stream's path that MediaMTX does not
/// report, with the database's source and nothing else.
/// </summary>
public class MediaMtxMissingPathReaddTests
{
    private const string SourceA = "rtsp://10.0.8.1/h264";
    private const string SourceB = "rtsp://10.0.8.2/h264";
    private const string SourceC = "rtsp://10.0.8.3/h264";

    private static readonly MediaMtxPath PathA = MediaMtxPath.From($"cam-{Guid.NewGuid()}");
    private static readonly MediaMtxPath PathB = MediaMtxPath.From($"cam-{Guid.NewGuid()}");
    private static readonly MediaMtxPath PathC = MediaMtxPath.From($"cam-{Guid.NewGuid()}");

    private readonly List<string> calls = [];
    private readonly PathReaddGateway gateway = new();
    private readonly SourceRepairSnapshot snapshot = new();
    private readonly CapturingLogger<MediaMtxReconciler> logger = new();
    private readonly ManualTimeProvider time = new(DateTimeOffset.Parse("2026-12-10T09:00:00Z", System.Globalization.CultureInfo.InvariantCulture));
    private readonly MediaMtxMissingPathReadd readd;

    public MediaMtxMissingPathReaddTests()
    {
        gateway.Calls = calls;
        readd = new MediaMtxMissingPathReadd(logger, time);
    }

    [Fact]
    public async Task A_live_stream_whose_path_mediamtx_does_not_report_is_added_with_its_persisted_source()
    {
        snapshot.Commit(PathA, SourceA);

        var readded = await Pass();

        readded.ShouldBe(1);
        gateway.Added.ShouldBe([(PathA, SourceA)]);
    }

    [Fact]
    public async Task Every_missing_path_is_added_after_mediamtx_lost_them_all()
    {
        snapshot.Commit(PathA, SourceA);
        snapshot.Commit(PathB, SourceB);
        snapshot.Commit(PathC, SourceC);

        var readded = await Pass();

        readded.ShouldBe(3);
        gateway.Added.ShouldBe([(PathA, SourceA), (PathB, SourceB), (PathC, SourceC)], ignoreOrder: true);
    }

    [Fact]
    public async Task A_path_mediamtx_reports_is_not_added_again()
    {
        snapshot.Commit(PathA, SourceA);

        await Pass();
        await Pass();

        gateway.Added.Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_retired_stream_s_missing_path_is_not_added()
    {
        snapshot.Commit(PathA, SourceA);
        snapshot.Retire(PathA);

        var readded = await Pass();

        readded.ShouldBe(0);
        gateway.Added.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_stream_retired_after_the_database_read_has_the_path_it_just_got_removed_again()
    {
        snapshot.Commit(PathA, SourceA);
        gateway.AfterAddApplied = (_, _) => snapshot.Retire(PathA);

        var readded = await Pass();

        readded.ShouldBe(0);
        gateway.Added.Select(added => added.Path).ShouldBe([PathA]);
        gateway.Removed.ShouldBe([PathA]);
        var information = logger.Entries.Where(entry => entry.Level == LogLevel.Information).ToList();
        information.Select(entry => entry.Message).ShouldContain(
            $"Reconciler removed re-added MediaMTX path {PathA}: its stream was retired during the pass.");
    }

    [Fact]
    public async Task The_pass_never_patches_and_never_removes_a_path_it_did_not_add()
    {
        snapshot.Commit(PathA, SourceA);
        gateway.MarkPresent(PathA);
        gateway.MarkPresent(PathB);

        await Pass();

        gateway.Removed.ShouldBeEmpty();
        gateway.Patches.ShouldBeEmpty();
        gateway.Present.ShouldContain(PathB);
    }

    [Fact]
    public async Task An_unreadable_mediamtx_list_adds_nothing_and_propagates()
    {
        snapshot.Commit(PathA, SourceA);
        var failure = new HttpRequestException("bad page", null, HttpStatusCode.OK);
        gateway.ListFailure = failure;

        var thrown = await Should.ThrowAsync<HttpRequestException>(Pass);

        thrown.ShouldBeSameAs(failure);
        gateway.Added.ShouldBeEmpty();
        snapshot.Served.ShouldBeEmpty("the database is not listed when MediaMTX could not be read");
    }

    [Fact]
    public async Task Mediamtx_is_read_before_the_database()
    {
        snapshot.AfterListCaptured = _ => calls.Add("database-list");
        snapshot.Commit(PathA, SourceA);

        await Pass();

        calls.ShouldBe(["mediamtx-list", "database-list", $"add {PathA}"]);
    }

    [Fact]
    public async Task A_refused_add_is_logged_with_its_path_and_the_other_missing_paths_are_still_added()
    {
        snapshot.Commit(PathA, SourceA);
        snapshot.Commit(PathB, SourceB);
        var refusal = new HttpRequestException("refused", null, HttpStatusCode.BadRequest);
        gateway.FailAddsFor(PathA, refusal);

        var readded = await Pass();

        readded.ShouldBe(1);
        gateway.Added.ShouldBe([(PathB, SourceB)]);
        var warnings = logger.Entries.Where(entry => entry.Level == LogLevel.Warning).ToList();
        warnings.Count.ShouldBe(1);
        warnings[0].Message.ShouldBe($"Reconciler failed to re-add missing MediaMTX path {PathA}; it is retried in 10 minutes, or sooner if its source changes.");
        warnings[0].Exception.ShouldBeSameAs(refusal);
    }

    [Fact]
    public async Task A_refused_source_is_tried_once_and_warned_once_until_ten_minutes_pass()
    {
        snapshot.Commit(PathA, SourceA);
        gateway.FailAddsFor(PathA, new HttpRequestException("refused", null, HttpStatusCode.BadRequest));

        await Pass();
        await Pass();
        await Pass();

        Attempts().ShouldBe(1);
        Warnings().Count.ShouldBe(1);
        logger.Entries.ShouldNotContain(entry => entry.Level == LogLevel.Debug
            && entry.Message.Contains(PathA.ToString(), StringComparison.Ordinal));

        time.Advance(TimeSpan.FromMinutes(10));
        await Pass();

        Attempts().ShouldBe(2);
        Warnings().Count.ShouldBe(2);
    }

    [Fact]
    public async Task A_refused_path_is_tried_again_at_once_when_its_source_changes()
    {
        snapshot.Commit(PathA, SourceA);
        gateway.FailAddsFor(PathA, new HttpRequestException("refused", null, HttpStatusCode.BadRequest));
        await Pass();

        snapshot.Commit(PathA, "rtsp://10.0.8.9/fixed");
        gateway.StopFailingAddsFor(PathA);
        var readded = await Pass();

        gateway.Added.ShouldBe([(PathA, "rtsp://10.0.8.9/fixed")]);
        readded.ShouldBe(1);
    }

    [Fact]
    public async Task No_log_line_carries_the_full_source_only_its_origin()
    {
        snapshot.Commit(PathA, "rtsp://cam/SECRET?token=SECRET");

        await Pass();

        var information = logger.Entries.Single(entry => entry.Level == LogLevel.Information);
        information.Message.ShouldEndWith("-> rtsp://cam.");
        logger.Entries.ShouldNotContain(entry =>
            entry.Message.Contains("SECRET", StringComparison.Ordinal)
            || (entry.Exception != null && entry.Exception.ToString().Contains("SECRET", StringComparison.Ordinal)));
    }

    private int Attempts() => calls.Count(call => call.StartsWith("add ", StringComparison.Ordinal));

    private Task<int> Pass() => readd.ReaddAsync(gateway, snapshot, CancellationToken.None);

    private List<(LogLevel Level, string Message, Exception? Exception)> Warnings() =>
        [.. logger.Entries.Where(entry => entry.Level == LogLevel.Warning)];
}
