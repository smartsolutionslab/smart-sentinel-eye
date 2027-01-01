using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SmartSentinelEye.AuditObservability.Application.Retention;
using SmartSentinelEye.AuditObservability.Application.Tests.Fakes;
using SmartSentinelEye.Shared.Contracts.AuditObservability;
using SmartSentinelEye.Shared.CQRS;

namespace SmartSentinelEye.AuditObservability.Application.Tests.Retention;

/// <summary>When the retention job must leave a chunk, or all of them, where they are.</summary>
public class AuditRetentionGuardTests
{
    private static readonly DateTimeOffset Now =
        DateTimeOffset.Parse("2026-05-29T02:00:00Z", CultureInfo.InvariantCulture);

    private static readonly TimeSpan Daily = TimeSpan.FromHours(24);

    private readonly QuickTimeProvider time = new();
    private readonly CapturingLogger<AuditRetentionHostedService> logger = new();

    [Fact]
    public async Task A_chunk_whose_archive_holds_more_is_kept_and_not_announced_and_the_others_go_on()
    {
        var fuller = StaleChunk(150);
        var next = StaleChunk(91);
        FakeAuditChunkArchiver archiver = new();
        archiver.HoldsMore.Add(fuller.ChunkIdentifier);
        FakeAuditChunkInventory inventory = new([fuller, next]);
        FakeBus bus = new();
        using var worker = BuildWorker(Services(inventory, archiver, bus));

        var finished = await worker.RunOnceAsync(CancellationToken.None);

        inventory.Dropped.ShouldBe([next]);
        bus.Published.OfType<AuditChunkArchivedV1>().Select(announced => announced.ChunkIdentifier)
            .ShouldBe([next.ChunkIdentifier]);
        logger.Entries.ShouldNotContain(entry => entry.Level >= LogLevel.Error);
        finished.ShouldBeTrue("only a person can settle it, so coming back within minutes would not help");
    }

    [Fact]
    public async Task While_another_process_archives_this_one_touches_nothing_and_comes_back_within_minutes()
    {
        ScriptedRetention retention = new([StaleChunk(91)]);
        retention.RetentionLock.TakenElsewhere = true;
        using var worker = BuildWorker(retention);

        await worker.StartAsync(CancellationToken.None);
        await WaitUntilAsync(() => time.Waits.Count >= 2);

        retention.Attempts(RetentionOperation.List).ShouldBe(0);
        time.Waits.Take(2).ShouldBe([Daily, TimeSpan.FromMinutes(5)]);
        logger.Entries.ShouldNotContain(entry => entry.Level >= LogLevel.Warning);

        retention.RetentionLock.TakenElsewhere = false;
        await WaitUntilAsync(() => retention.Dropped.Count >= 1);
        await worker.StopAsync(CancellationToken.None);

        retention.Dropped.Count.ShouldBe(1);
    }

    [Fact]
    public async Task The_lock_is_held_while_a_chunk_is_archived_and_dropped_and_is_given_back_after_it()
    {
        List<bool> heldDuring = [];
        ScriptedRetention retention = null!;
        retention = new ScriptedRetention([StaleChunk(91)])
        {
            Script = (_, _) =>
            {
                heldDuring.Add(retention.RetentionLock.Held);
                return Task.CompletedTask;
            },
        };
        using var worker = BuildWorker(retention);

        await worker.RunOnceAsync(CancellationToken.None);

        heldDuring.Count.ShouldBeGreaterThanOrEqualTo(4);
        heldDuring.ShouldAllBe(held => held);
        retention.RetentionLock.Taken.ShouldBe(1);
        retention.RetentionLock.Held.ShouldBeFalse();
    }

    [Fact]
    public async Task The_lock_is_given_back_after_a_run_that_failed()
    {
        InvalidOperationException failure = new("no listing");
        ScriptedRetention retention = new([StaleChunk(91)])
        {
            Script = (call, _) => call.Operation == RetentionOperation.List ? throw failure : Task.CompletedTask,
        };
        using var worker = BuildWorker(retention);

        (await Should.ThrowAsync<InvalidOperationException>(() => worker.RunOnceAsync(CancellationToken.None)))
            .ShouldBeSameAs(failure);

        retention.RetentionLock.Taken.ShouldBe(1);
        retention.RetentionLock.Held.ShouldBeFalse();
    }

    [Fact]
    public async Task A_silent_store_ends_the_run_at_the_first_chunk_and_is_reported_once()
    {
        AuditArchiveUnreachableException silent = new(new TimeoutException("no answer"));
        ScriptedRetention retention = new([StaleChunk(150), StaleChunk(120), StaleChunk(91)])
        {
            Script = (call, _) => call.Operation == RetentionOperation.Archive ? throw silent : Task.CompletedTask,
        };
        using var worker = BuildWorker(retention);

        (await Should.ThrowAsync<AuditArchiveUnreachableException>(() => worker.RunOnceAsync(CancellationToken.None)))
            .ShouldBeSameAs(silent);

        retention.Attempts(RetentionOperation.Archive).ShouldBe(1);
        logger.Entries.ShouldNotContain(entry => entry.Level >= LogLevel.Error);
    }

    [Fact]
    public async Task Without_an_archive_the_service_says_so_once_and_leaves_the_chunks()
    {
        FakeAuditChunkInventory inventory = new([StaleChunk(91)]);
        ServiceCollection services = new();
        services
            .AddSingleton<IAuditRetentionLock>(new SingleHolderLock())
            .AddScoped<IAuditChunkInventory>(_ => inventory);
        using var worker = BuildWorker(services);

        await worker.StartAsync(CancellationToken.None);
        await WaitUntilAsync(() => worker.ExecuteTask!.IsCompleted);

        worker.ExecuteTask!.IsCompletedSuccessfully.ShouldBeTrue("there is nothing to come back for");
        inventory.ListingAttempts.ShouldBe(0);
        var said = logger.Entries.Where(entry => entry.Level >= LogLevel.Warning).ShouldHaveSingleItem();
        said.Message.ShouldBe("No audit archive is configured, so audit rows past their retention stay in the database.");
    }

    [Fact]
    public async Task A_wrong_setting_is_reported_once_at_the_start_and_leaves_the_chunks()
    {
        InvalidOperationException wrong = new("Endpoint is missing");
        FakeAuditChunkInventory inventory = new([StaleChunk(91)]);
        ServiceCollection services = new();
        services
            .AddSingleton<IAuditRetentionLock>(new SingleHolderLock())
            .AddScoped<IAuditChunkInventory>(_ => inventory)
            .AddScoped<IAuditChunkArchiver>(_ => throw wrong);
        using var worker = BuildWorker(services);

        await worker.StartAsync(CancellationToken.None);
        await WaitUntilAsync(() => worker.ExecuteTask!.IsCompleted);

        worker.ExecuteTask!.IsCompletedSuccessfully.ShouldBeTrue("there is nothing to come back for");
        inventory.ListingAttempts.ShouldBe(0);
        var said = logger.Entries.Where(entry => entry.Level >= LogLevel.Warning).ShouldHaveSingleItem();
        said.Level.ShouldBe(LogLevel.Error);
        said.Exception.ShouldBeSameAs(wrong);
    }

    private static AuditChunk StaleChunk(int daysOld) =>
        new(Guid.CreateVersion7(), Now.AddDays(-daysOld - 30), Now.AddDays(-daysOld));

    private static ServiceCollection Services(
        IAuditChunkInventory inventory,
        IAuditChunkArchiver archiver,
        IEventBus bus)
    {
        ServiceCollection services = new();
        services
            .AddSingleton<IAuditRetentionLock>(new SingleHolderLock())
            .AddScoped(_ => inventory)
            .AddScoped(_ => archiver)
            .AddScoped(_ => bus)
            .AddScoped<ITransactionalCommit>(_ => new NoopCommit());
        return services;
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var limit = DateTime.UtcNow.AddSeconds(5);
        while (!condition() && DateTime.UtcNow < limit)
        {
            await Task.Delay(10);
        }
    }

    private AuditRetentionHostedService BuildWorker(ScriptedRetention retention)
    {
        ServiceCollection services = new();
        retention.Register(services);
        return BuildWorker(services);
    }

    private AuditRetentionHostedService BuildWorker(ServiceCollection services) =>
        new(
            services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(),
            new FakeClock(Now),
            time,
            Options.Create(new AuditRetentionOptions { TickInterval = Daily }),
            new RecordingJourneyOrigin(),
            logger);

    private sealed class NoopCommit : ITransactionalCommit
    {
        public Task CommitAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
