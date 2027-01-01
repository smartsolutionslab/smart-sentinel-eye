using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SmartSentinelEye.AuditObservability.Application.Retention;
using SmartSentinelEye.AuditObservability.Application.Tests.Fakes;
using SmartSentinelEye.Shared.Contracts.AuditObservability;
using SmartSentinelEye.Shared.CQRS;

namespace SmartSentinelEye.AuditObservability.Application.Tests.Retention;

public class AuditRetentionKeptChunkTests
{
    private static readonly DateTimeOffset Now =
        DateTimeOffset.Parse("2026-05-29T02:00:00Z", CultureInfo.InvariantCulture);

    private readonly FakeAuditChunkArchiver archiver = new();
    private readonly FakeBus bus = new();
    private readonly CapturingLogger<AuditRetentionHostedService> logger = new();

    [Fact]
    public async Task A_chunk_that_grew_after_its_archive_is_archived_and_announced_again_with_the_new_content()
    {
        var stale = StaleChunk();
        FakeAuditChunkInventory inventory = new([stale]) { KeepOnce = stale.ChunkIdentifier };
        var worker = BuildWorker(inventory);

        await worker.RunOnceAsync(CancellationToken.None);
        inventory.Dropped.ShouldBeEmpty();

        archiver.AddLateRow(stale);
        await worker.RunOnceAsync(CancellationToken.None);

        inventory.Dropped.ShouldBe([stale]);
        inventory.ArchivedRowCounts.ShouldBe([42, 43], "the drop is only safe against the count this pass archived");
        var announcements = bus.Published.OfType<AuditChunkArchivedV1>().ToArray();
        announcements.Select(announcement => announcement.RowCount).ShouldBe([42, 43]);
        announcements[1].ContentMd5.ShouldNotBe(announcements[0].ContentMd5);
    }

    [Fact]
    public async Task A_chunk_kept_with_unchanged_content_is_announced_once()
    {
        var stale = StaleChunk();
        FakeAuditChunkInventory inventory = new([stale]) { KeepOnce = stale.ChunkIdentifier };
        var worker = BuildWorker(inventory);

        await worker.RunOnceAsync(CancellationToken.None);
        await worker.RunOnceAsync(CancellationToken.None);

        inventory.Dropped.ShouldBe([stale]);
        bus.Published.OfType<AuditChunkArchivedV1>().Count().ShouldBe(1);
    }

    [Fact]
    public async Task A_kept_chunk_is_not_reported_as_done_or_failed_and_the_pass_moves_on()
    {
        var kept = StaleChunk(120);
        var next = StaleChunk();
        FakeAuditChunkInventory inventory = new([kept, next]) { KeepOnce = kept.ChunkIdentifier };
        var worker = BuildWorker(inventory);

        (await worker.RunOnceAsync(CancellationToken.None)).ShouldBeTrue("the daily run is soon enough");

        inventory.Dropped.ShouldBe([next]);
        logger.Entries.ShouldNotContain(entry => entry.Level >= LogLevel.Error);
        logger.Entries.Count(entry => entry.Message.StartsWith("Archived chunk", StringComparison.Ordinal)).ShouldBe(1);
    }

    private static AuditChunk StaleChunk(int daysOld = 91) =>
        new(
            ChunkIdentifier: Guid.CreateVersion7(),
            OccurredFrom: Now.AddDays(-daysOld - 30),
            OccurredUntil: Now.AddDays(-daysOld));

    private AuditRetentionHostedService BuildWorker(FakeAuditChunkInventory inventory)
    {
        ServiceCollection services = new();
        services
            .AddSingleton<IAuditRetentionLock>(new SingleHolderLock())
            .AddScoped<IAuditChunkInventory>(_ => inventory)
            .AddScoped<IAuditChunkArchiver>(_ => archiver)
            .AddScoped<IEventBus>(_ => bus)
            .AddScoped<ITransactionalCommit>(_ => new NoopCommit());
        return new AuditRetentionHostedService(
            services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(),
            new FakeClock(Now),
            TimeProvider.System,
            Options.Create(new AuditRetentionOptions()),
            new RecordingJourneyOrigin(),
            logger);
    }

    private sealed class NoopCommit : ITransactionalCommit
    {
        public Task CommitAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
