using System.Data.Common;
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SmartSentinelEye.AuditObservability.Application.Retention;
using SmartSentinelEye.AuditObservability.Application.Tests.Fakes;
using SmartSentinelEye.Shared.Contracts.AuditObservability;
using SmartSentinelEye.Shared.CQRS;

namespace SmartSentinelEye.AuditObservability.Application.Tests.Retention;

public class AuditRetentionFailedPassTests
{
    private static readonly DateTimeOffset Now =
        DateTimeOffset.Parse("2026-05-29T02:00:00Z", CultureInfo.InvariantCulture);

    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(5);

    private readonly FakeAuditChunkArchiver archiver = new();
    private readonly FakeBus bus = new();
    private readonly RecordingJourneyOrigin journeys = new();
    private readonly CapturingLogger<AuditRetentionHostedService> logger = new();

    private static AuditChunk StaleChunk(int daysOld = 91) =>
        new(
            ChunkIdentifier: Guid.CreateVersion7(),
            OccurredFrom: Now.AddDays(-daysOld - 30),
            OccurredUntil: Now.AddDays(-daysOld));

    [Fact]
    public async Task A_database_error_while_listing_chunks_does_not_stop_the_host_and_the_next_tick_archives()
    {
        var failure = new TransientDatabaseException();
        var stale = StaleChunk();
        FakeAuditChunkInventory inventory = new([stale]) { FailNextListing = failure };
        using var host = BuildHost(inventory);
        var stopping = host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;

        await host.StartAsync();
        await WaitUntilAsync(() => inventory.Dropped.Count >= 1 || stopping.IsCancellationRequested);

        stopping.IsCancellationRequested.ShouldBeFalse();
        inventory.ListingAttempts.ShouldBeGreaterThanOrEqualTo(2);
        archiver.ArchivedChunks.Select(c => c.ChunkIdentifier).ShouldBe([stale.ChunkIdentifier]);
        inventory.Dropped.Select(c => c.ChunkIdentifier).ShouldBe([stale.ChunkIdentifier]);
        bus.Published.OfType<AuditChunkArchivedV1>().Count().ShouldBe(1);
        logger.Entries.Where(e => e.Level == LogLevel.Error).Select(e => e.Exception)
            .ShouldBe([failure]);
        logger.Entries.Single(e => e.Level == LogLevel.Error).Message
            .ShouldStartWith("Retention sweep failed");

        await host.StopAsync();
    }

    [Fact]
    public async Task An_operation_cancelled_by_something_other_than_shutdown_does_not_end_the_worker()
    {
        var stale = StaleChunk();
        FakeAuditChunkInventory inventory = new([stale])
        {
            FailNextListing = new OperationCanceledException(),
        };
        using var host = BuildHost(inventory);
        var worker = host.Services.GetServices<IHostedService>().OfType<AuditRetentionHostedService>().Single();

        await host.StartAsync();
        await WaitUntilAsync(() => inventory.Dropped.Count >= 1 || worker.ExecuteTask!.IsCompleted);

        worker.ExecuteTask!.IsCompleted.ShouldBeFalse();
        inventory.ListingAttempts.ShouldBeGreaterThanOrEqualTo(2);
        inventory.Dropped.Count.ShouldBe(1);
        logger.Entries.ShouldContain(e => e.Level == LogLevel.Error && e.Exception is OperationCanceledException);

        await host.StopAsync();
    }

    [Fact]
    public async Task A_chunk_cancelled_by_something_other_than_shutdown_is_left_in_place_and_the_sweep_moves_on()
    {
        var first = StaleChunk();
        var second = StaleChunk(120);
        FakeAuditChunkInventory inventory = new([first, second]);
        var cancelled = new OperationCanceledException();
        archiver.FailNextCall = cancelled;
        var worker = BuildWorker(inventory);

        var thrown = await Record.ExceptionAsync(() => worker.RunOnceAsync(CancellationToken.None));

        thrown.ShouldBeNull();
        inventory.Dropped.Select(c => c.ChunkIdentifier).ShouldBe([second.ChunkIdentifier]);
        bus.Published.OfType<AuditChunkArchivedV1>().Count().ShouldBe(1);
        journeys.Failure.ShouldBeSameAs(cancelled);
    }

    [Fact]
    public async Task Stopping_the_host_during_a_pass_ends_the_worker_without_logging_a_failure()
    {
        FakeAuditChunkInventory inventory = new([]) { BlockListingUntilCancelled = true };
        using var host = BuildHost(inventory);
        var worker = host.Services.GetServices<IHostedService>().OfType<AuditRetentionHostedService>().Single();

        await host.StartAsync();
        await WaitUntilAsync(() => inventory.ListingAttempts >= 1);

        var thrown = await Record.ExceptionAsync(() => host.StopAsync());

        thrown.ShouldBeNull();
        worker.ExecuteTask!.IsFaulted.ShouldBeFalse();
        logger.Entries.ShouldNotContain(e => e.Level >= LogLevel.Error);
    }

    [Fact]
    public async Task A_chunk_cancelled_by_shutdown_marks_its_journey_and_leaves_the_pass()
    {
        FakeAuditChunkInventory inventory = new([StaleChunk()]);
        using CancellationTokenSource shutdown = new();
        await shutdown.CancelAsync();
        var cancelled = new OperationCanceledException(shutdown.Token);
        archiver.FailNextCall = cancelled;
        var worker = BuildWorker(inventory);

        await Should.ThrowAsync<OperationCanceledException>(() => worker.RunOnceAsync(shutdown.Token));

        journeys.Failure.ShouldBeSameAs(cancelled);
        inventory.Dropped.ShouldBeEmpty();
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var limit = DateTime.UtcNow + Deadline;
        while (!condition() && DateTime.UtcNow < limit)
        {
            await Task.Delay(10);
        }
    }

    private ServiceCollection Collaborators(FakeAuditChunkInventory inventory)
    {
        ServiceCollection services = new();
        services
            .AddSingleton<IAuditRetentionLock>(new SingleHolderLock())
            .AddScoped<IAuditChunkInventory>(_ => inventory)
            .AddScoped<IAuditChunkArchiver>(_ => archiver)
            .AddScoped<IEventBus>(_ => bus)
            .AddScoped<ITransactionalCommit>(_ => new NoopCommit());
        return services;
    }

    private AuditRetentionHostedService BuildWorker(FakeAuditChunkInventory inventory)
    {
        var provider = Collaborators(inventory).BuildServiceProvider();
        return new AuditRetentionHostedService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            new FakeClock(Now),
            TimeProvider.System,
            Options.Create(new AuditRetentionOptions()),
            journeys,
            logger);
    }

    private IHost BuildHost(FakeAuditChunkInventory inventory)
    {
        var builder = Host.CreateEmptyApplicationBuilder(new());
        foreach (var descriptor in Collaborators(inventory))
        {
            builder.Services.Add(descriptor);
        }

        builder.Services.AddHostedService(provider => new AuditRetentionHostedService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            new FakeClock(Now),
            TimeProvider.System,
            Options.Create(new AuditRetentionOptions { TickInterval = TimeSpan.FromMilliseconds(20) }),
            journeys,
            logger));
        return builder.Build();
    }

    private sealed class NoopCommit : ITransactionalCommit
    {
        public Task CommitAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class TransientDatabaseException : DbException
    {
        public TransientDatabaseException()
            : base("the database is briefly unavailable")
        {
        }
    }
}
