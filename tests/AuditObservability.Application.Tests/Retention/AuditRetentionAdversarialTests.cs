using System.Data.Common;
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SmartSentinelEye.AuditObservability.Application.Retention;
using SmartSentinelEye.AuditObservability.Application.Tests.Fakes;

namespace SmartSentinelEye.AuditObservability.Application.Tests.Retention;

public class AuditRetentionAdversarialTests
{
    private static readonly DateTimeOffset Now =
        DateTimeOffset.Parse("2026-05-29T02:00:00Z", CultureInfo.InvariantCulture);

    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(20);

    private readonly RecordingJourneyOrigin journeys = new();
    private readonly CapturingLogger<AuditRetentionHostedService> logger = new();

    public enum FailureKind
    {
        DatabaseError,
        CancellationWithoutToken,
        TimeoutWithItsOwnToken,
    }

    [Fact]
    public async Task A_database_error_on_a_tick_pass_after_a_clean_startup_pass_does_not_stop_the_host()
    {
        var failure = new TransientDatabaseException();
        ScriptedRetention retention = new([StaleChunk()])
        {
            Script = (call, _) => call is { Operation: RetentionOperation.List, Attempt: 2 }
                ? FailAsync(failure)
                : Task.CompletedTask,
        };
        using var host = BuildHost(retention);
        var stopping = Stopping(host);

        await host.StartAsync();
        await WaitUntilAsync(() => retention.Attempts(RetentionOperation.List) >= 3 || stopping.IsCancellationRequested);

        stopping.IsCancellationRequested.ShouldBeFalse("the tick pass needs the same guard as the startup pass");
        retention.Attempts(RetentionOperation.List).ShouldBeGreaterThanOrEqualTo(3);
        Errors().ShouldBe([failure]);

        await host.StopAsync();
    }

    [Fact]
    public async Task A_database_outage_across_several_passes_logs_one_error_per_failed_pass_and_the_first_good_pass_archives()
    {
        var stale = StaleChunk();
        List<Exception> failures =
        [
            new TransientDatabaseException(),
            new TransientDatabaseException(),
            new TransientDatabaseException(),
            new TransientDatabaseException(),
        ];
        ScriptedRetention retention = new([stale])
        {
            Script = (call, _) => call.Operation == RetentionOperation.List && call.Attempt <= failures.Count
                ? FailAsync(failures[call.Attempt - 1])
                : Task.CompletedTask,
        };
        using var host = BuildHost(retention);
        var stopping = Stopping(host);

        await host.StartAsync();
        await WaitUntilAsync(() => retention.Dropped.Count >= 1 || stopping.IsCancellationRequested);
        var stoppedOnItsOwn = stopping.IsCancellationRequested;
        await host.StopAsync();

        stoppedOnItsOwn.ShouldBeFalse();
        retention.Dropped.ShouldBe([stale.ChunkIdentifier]);
        retention.ReleasedFor(stale.ChunkIdentifier).ShouldBe(1);
        Errors().ShouldBe([.. failures], "one Error per failed pass: never silent, never repeated");
        retention.ScopesDisposed.ShouldBe(retention.ScopesOpened, "a pass that throws still disposes every scope it opened");
    }

    [Fact]
    public async Task A_timeout_from_the_listing_that_carries_its_own_cancelled_token_is_a_failed_pass_not_a_shutdown()
    {
        var stale = StaleChunk();
        var timedOut = TimeoutWithItsOwnToken();
        ScriptedRetention retention = new([stale])
        {
            Script = (call, _) => call is { Operation: RetentionOperation.List, Attempt: 1 }
                ? FailAsync(timedOut)
                : Task.CompletedTask,
        };
        using var host = BuildHost(retention);
        var stopping = Stopping(host);
        var worker = Worker(host);

        await host.StartAsync();
        await WaitUntilAsync(() =>
            retention.Dropped.Count >= 1 || worker.ExecuteTask!.IsCompleted || stopping.IsCancellationRequested);

        worker.ExecuteTask!.IsCompleted.ShouldBeFalse("only our own token being cancelled is shutdown, whatever token the exception carries");
        stopping.IsCancellationRequested.ShouldBeFalse();
        retention.Dropped.ShouldBe([stale.ChunkIdentifier]);
        Errors().ShouldBe([timedOut]);

        await host.StopAsync();
    }

    [Fact]
    public async Task A_timeout_from_one_chunk_archive_that_carries_its_own_cancelled_token_leaves_that_chunk_and_the_sweep_moves_on()
    {
        var first = StaleChunk(120);
        var second = StaleChunk();
        var timedOut = TimeoutWithItsOwnToken();
        ScriptedRetention retention = new([first, second])
        {
            Script = (call, _) => call.Operation == RetentionOperation.Archive && call.ChunkIdentifier == first.ChunkIdentifier
                ? FailAsync(timedOut)
                : Task.CompletedTask,
        };
        var worker = BuildWorker(retention);
        using CancellationTokenSource running = new();

        var thrown = await Record.ExceptionAsync(() => worker.RunOnceAsync(running.Token));

        thrown.ShouldBeNull();
        retention.Dropped.ShouldBe([second.ChunkIdentifier]);
        journeys.Failure.ShouldBeSameAs(timedOut);
        Errors().ShouldBe([timedOut]);
    }

    [Fact]
    public async Task Stopping_the_host_while_a_chunk_archive_waits_on_a_linked_token_logs_no_failure_and_drops_nothing()
    {
        ScriptedRetention retention = new([StaleChunk()])
        {
            Script = (call, cancellationToken) => call.Operation == RetentionOperation.Archive
                ? WaitOnALinkedTokenAsync(cancellationToken)
                : Task.CompletedTask,
        };
        using var host = BuildHost(retention);
        var worker = Worker(host);

        await host.StartAsync();
        await WaitUntilAsync(() => retention.Attempts(RetentionOperation.Archive) >= 1);
        var thrown = await Record.ExceptionAsync(() => host.StopAsync());

        thrown.ShouldBeNull();
        worker.ExecuteTask!.IsFaulted.ShouldBeFalse();
        logger.Entries.ShouldNotContain(entry => entry.Level >= LogLevel.Error);
        retention.Attempts(RetentionOperation.Archive).ShouldBe(1);
        retention.Dropped.ShouldBeEmpty();
        journeys.Failure.ShouldBeOfType<TaskCanceledException>("an archive cut short by shutdown is still an archive that did not happen");
    }

    [Fact]
    public async Task A_database_error_that_races_shutdown_is_not_an_error_and_the_worker_still_ends_cleanly()
    {
        var torn = new TransientDatabaseException();
        ScriptedRetention retention = new([])
        {
            Script = (call, cancellationToken) => call.Operation == RetentionOperation.List
                ? FailOnceCancelledAsync(torn, cancellationToken)
                : Task.CompletedTask,
        };
        using var host = BuildHost(retention);
        var worker = Worker(host);

        await host.StartAsync();
        await WaitUntilAsync(() => retention.Attempts(RetentionOperation.List) >= 1);
        var thrown = await Record.ExceptionAsync(() => host.StopAsync());

        thrown.ShouldBeNull();
        worker.ExecuteTask!.IsFaulted.ShouldBeFalse("a pass that fails during shutdown is a failed pass, not a faulted worker");
        Errors().ShouldBeEmpty();
        logger.Entries.Count(entry => ReferenceEquals(entry.Exception, torn)).ShouldBe(1);
    }

    [Theory]
    [InlineData(RetentionOperation.Archive, FailureKind.DatabaseError)]
    [InlineData(RetentionOperation.Archive, FailureKind.CancellationWithoutToken)]
    [InlineData(RetentionOperation.Archive, FailureKind.TimeoutWithItsOwnToken)]
    [InlineData(RetentionOperation.Publish, FailureKind.DatabaseError)]
    [InlineData(RetentionOperation.Publish, FailureKind.CancellationWithoutToken)]
    [InlineData(RetentionOperation.Publish, FailureKind.TimeoutWithItsOwnToken)]
    [InlineData(RetentionOperation.Commit, FailureKind.DatabaseError)]
    [InlineData(RetentionOperation.Commit, FailureKind.CancellationWithoutToken)]
    [InlineData(RetentionOperation.Commit, FailureKind.TimeoutWithItsOwnToken)]
    [InlineData(RetentionOperation.Drop, FailureKind.DatabaseError)]
    [InlineData(RetentionOperation.Drop, FailureKind.CancellationWithoutToken)]
    [InlineData(RetentionOperation.Drop, FailureKind.TimeoutWithItsOwnToken)]
    public async Task A_chunk_that_fails_at_any_step_is_dropped_only_after_its_archive_and_a_released_announcement(
        RetentionOperation step,
        FailureKind kind)
    {
        var stale = StaleChunk();
        var failure = Failure(kind);
        ScriptedRetention retention = new([stale])
        {
            Script = (call, _) => call.Operation == step && call.Attempt == 1 ? FailAsync(failure) : Task.CompletedTask,
        };
        var worker = BuildWorker(retention);
        using CancellationTokenSource running = new();

        var failedPass = await Record.ExceptionAsync(() => worker.RunOnceAsync(running.Token));
        var retryPass = await Record.ExceptionAsync(() => worker.RunOnceAsync(running.Token));

        failedPass.ShouldBeNull("a chunk failure that is not our shutdown stays inside that chunk");
        retryPass.ShouldBeNull();
        retention.Dropped.ShouldBe([stale.ChunkIdentifier]);
        retention.Completed.Select(call => call.Operation).TakeLast(step == RetentionOperation.Drop ? 5 : 4).ShouldBe(
            step == RetentionOperation.Drop
                ? [RetentionOperation.Archive, RetentionOperation.Publish, RetentionOperation.Commit, RetentionOperation.Archive, RetentionOperation.Drop]
                : [RetentionOperation.Archive, RetentionOperation.Publish, RetentionOperation.Commit, RetentionOperation.Drop]);
        retention.ReleasedFor(stale.ChunkIdentifier).ShouldBe(1, "a chunk is announced once, whichever step failed");
    }

    [Fact]
    public async Task A_failure_resolving_collaborators_for_the_second_chunk_costs_one_pass_not_the_host()
    {
        var older = StaleChunk(120);
        var newer = StaleChunk();
        var unresolvable = new InvalidOperationException("the outbox for this scope could not be created");
        ScriptedRetention retention = new([older, newer])
        {
            BusResolutionFailure = resolution => resolution == 2 ? unresolvable : null,
        };
        using var host = BuildHost(retention);
        var stopping = Stopping(host);

        await host.StartAsync();
        await WaitUntilAsync(() => retention.Dropped.Count >= 2 || stopping.IsCancellationRequested);

        stopping.IsCancellationRequested.ShouldBeFalse("resolving a chunk's collaborators sits outside the per-chunk catch");
        retention.Dropped.ShouldBe([older.ChunkIdentifier, newer.ChunkIdentifier]);
        retention.ReleasedFor(older.ChunkIdentifier).ShouldBe(1);
        retention.ReleasedFor(newer.ChunkIdentifier).ShouldBe(1);
        Errors().ShouldContain(unresolvable);

        await host.StopAsync();
    }

    private static AuditChunk StaleChunk(int daysOld = 91) =>
        new(
            ChunkIdentifier: Guid.CreateVersion7(),
            OccurredFrom: Now.AddDays(-daysOld - 30),
            OccurredUntil: Now.AddDays(-daysOld));

    private static async Task FailAsync(Exception failure)
    {
        await Task.Yield();
        throw failure;
    }

    // EF, Npgsql and Azure.Core link the caller's token with their own timeouts, so the cancellation that
    // surfaces carries their token even when ours is the one that fired.
    private static async Task WaitOnALinkedTokenAsync(CancellationToken cancellationToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await Task.Delay(Timeout.Infinite, linked.Token);
    }

    // A connection torn down as the host stops can surface as a database error rather than a cancellation.
    private static async Task FailOnceCancelledAsync(Exception failure, CancellationToken cancellationToken)
    {
        TaskCompletionSource cancelled = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await using (cancellationToken.Register(() => cancelled.TrySetResult()))
        {
            await cancelled.Task;
        }

        throw failure;
    }

    // HttpClient.Timeout's shape: cancelled, but by a token that is not ours.
    private static TaskCanceledException TimeoutWithItsOwnToken() =>
        new(
            "The operation was canceled because its timeout elapsed.",
            new TimeoutException(),
            new CancellationToken(canceled: true));

    private static Exception Failure(FailureKind kind) => kind switch
    {
        FailureKind.DatabaseError => new TransientDatabaseException(),
        FailureKind.CancellationWithoutToken => new OperationCanceledException(),
        _ => TimeoutWithItsOwnToken(),
    };

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var limit = DateTime.UtcNow + Deadline;
        while (!condition() && DateTime.UtcNow < limit)
        {
            await Task.Delay(10);
        }
    }

    private static CancellationToken Stopping(IHost host) =>
        host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;

    private static AuditRetentionHostedService Worker(IHost host) =>
        host.Services.GetServices<IHostedService>().OfType<AuditRetentionHostedService>().Single();

    private List<Exception?> Errors() =>
        [.. logger.Entries.Where(entry => entry.Level >= LogLevel.Error).Select(entry => entry.Exception)];

    private AuditRetentionHostedService NewWorker(IServiceProvider provider) =>
        new(
            provider.GetRequiredService<IServiceScopeFactory>(),
            new FakeClock(Now),
            TimeProvider.System,
            Options.Create(new AuditRetentionOptions { TickInterval = Tick }),
            journeys,
            logger);

    private AuditRetentionHostedService BuildWorker(ScriptedRetention retention)
    {
        ServiceCollection services = new();
        retention.Register(services);
        return NewWorker(services.BuildServiceProvider());
    }

    private IHost BuildHost(ScriptedRetention retention)
    {
        var builder = Host.CreateEmptyApplicationBuilder(new());
        retention.Register(builder.Services);
        builder.Services.AddHostedService(NewWorker);
        return builder.Build();
    }

    private sealed class TransientDatabaseException : DbException
    {
        public TransientDatabaseException()
            : base("the database is briefly unavailable")
        {
        }
    }
}
