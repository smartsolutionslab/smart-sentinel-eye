using System.Data.Common;
using System.Globalization;
using System.Net.Sockets;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SmartSentinelEye.AuditObservability.Application.Retention;
using SmartSentinelEye.AuditObservability.Application.Tests.Fakes;

namespace SmartSentinelEye.AuditObservability.Application.Tests.Retention;

public class AuditRetentionOutageTests
{
    private static readonly DateTimeOffset Now =
        DateTimeOffset.Parse("2026-05-29T02:00:00Z", CultureInfo.InvariantCulture);

    private static readonly TimeSpan Daily = TimeSpan.FromHours(24);

    private readonly QuickTimeProvider time = new();
    private readonly RecordingJourneyOrigin journeys = new();
    private readonly CapturingLogger<AuditRetentionHostedService> logger = new();

    [Fact]
    public async Task A_failed_pass_is_retried_within_minutes_and_a_good_one_returns_to_the_daily_tick()
    {
        ScriptedRetention retention = new([StaleChunk()])
        {
            Script = (call, _) => call is { Operation: RetentionOperation.List, Attempt: 1 }
                ? throw new BrokenDatabaseException()
                : Task.CompletedTask,
        };
        using var worker = BuildWorker(retention, Daily);

        await worker.StartAsync(CancellationToken.None);
        await WaitUntilAsync(() => time.Waits.Count >= 3);
        await worker.StopAsync(CancellationToken.None);

        time.Waits.ShouldBe([Daily, TimeSpan.FromMinutes(5), Daily]);
        retention.Dropped.Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_chunk_that_failed_is_tried_again_within_minutes_and_the_others_go_on()
    {
        var failing = StaleChunk(150);
        var failures = 0;
        ScriptedRetention retention = new([failing, StaleChunk()])
        {
            Script = (call, _) => call.Operation == RetentionOperation.Archive && failures++ == 0
                ? throw new InvalidOperationException("access denied")
                : Task.CompletedTask,
        };
        using var worker = BuildWorker(retention, Daily);

        await worker.StartAsync(CancellationToken.None);
        await WaitUntilAsync(() => time.Waits.Count >= 3);
        await worker.StopAsync(CancellationToken.None);

        time.Waits.ShouldBe([Daily, TimeSpan.FromMinutes(5), Daily]);
        retention.Dropped[^1].ShouldBe(failing.ChunkIdentifier);
        retention.Dropped.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Repeated_failures_are_tried_less_and_less_often_but_at_least_hourly()
    {
        ScriptedRetention retention = new([StaleChunk()])
        {
            Script = (call, _) => call is { Operation: RetentionOperation.Archive, Attempt: <= 6 }
                ? throw new InvalidOperationException("access denied")
                : Task.CompletedTask,
        };
        using var worker = BuildWorker(retention, Daily);

        await worker.StartAsync(CancellationToken.None);
        await WaitUntilAsync(() => time.Waits.Count >= 8);
        await worker.StopAsync(CancellationToken.None);

        // The second hour shows that each wait begins after its run, however long that took.
        time.Waits.Select(wait => wait.TotalMinutes).ShouldBe([24 * 60, 5, 10, 20, 40, 60, 60, 24 * 60]);
    }

    [Fact]
    public async Task A_failed_pass_never_waits_longer_than_the_configured_tick()
    {
        var tick = TimeSpan.FromSeconds(3);
        ScriptedRetention retention = new([StaleChunk()])
        {
            Script = (call, _) => call is { Operation: RetentionOperation.List, Attempt: 1 }
                ? throw new BrokenDatabaseException()
                : Task.CompletedTask,
        };
        using var worker = BuildWorker(retention, tick);

        await worker.StartAsync(CancellationToken.None);
        await WaitUntilAsync(() => retention.Attempts(RetentionOperation.List) >= 2);
        await worker.StopAsync(CancellationToken.None);

        time.Waits.ShouldAllBe(wait => wait == tick);
    }

    [Fact]
    public async Task An_unreachable_backend_ends_the_pass_at_the_first_chunk_with_one_error()
    {
        var unreachable = new InvalidOperationException(
            "Retry failed after 4 tries.",
            new AggregateException(new IOException("wrapped", new SocketException((int)SocketError.ConnectionRefused))));
        var passes = 0;
        ScriptedRetention retention = new([StaleChunk(150), StaleChunk(120), StaleChunk()])
        {
            Script = (call, _) =>
            {
                passes += call.Operation == RetentionOperation.List ? 1 : 0;
                return call.Operation == RetentionOperation.Archive && passes == 1
                    ? throw unreachable
                    : Task.CompletedTask;
            },
        };
        using var worker = BuildWorker(retention, Daily);

        await worker.StartAsync(CancellationToken.None);
        await WaitUntilAsync(() => retention.Dropped.Count >= 3);
        await worker.StopAsync(CancellationToken.None);

        Errors().ShouldBe([unreachable]);
        retention.Attempts(RetentionOperation.List).ShouldBeGreaterThanOrEqualTo(2);
        retention.Dropped.Count.ShouldBe(3);
        journeys.Failure.ShouldBeSameAs(unreachable);
    }

    [Fact]
    public async Task A_chunk_failure_during_shutdown_is_not_logged_as_an_error()
    {
        var torn = new BrokenDatabaseException();
        ScriptedRetention retention = new([StaleChunk()])
        {
            Script = async (call, cancellationToken) =>
            {
                if (call.Operation == RetentionOperation.Archive)
                {
                    await FailOnceCancelledAsync(torn, cancellationToken);
                }
            },
        };
        using var worker = BuildWorker(retention, Daily);

        await worker.StartAsync(CancellationToken.None);
        await WaitUntilAsync(() => retention.Attempts(RetentionOperation.Archive) >= 1);
        await worker.StopAsync(CancellationToken.None);

        worker.ExecuteTask!.IsFaulted.ShouldBeFalse();
        Errors().ShouldBeEmpty();
        logger.Entries.ShouldContain(entry => entry.Level == LogLevel.Information && ReferenceEquals(entry.Exception, torn));
        journeys.Failure.ShouldBeSameAs(torn);
    }

    private static AuditChunk StaleChunk(int daysOld = 91) =>
        new(
            ChunkIdentifier: Guid.CreateVersion7(),
            OccurredFrom: Now.AddDays(-daysOld - 30),
            OccurredUntil: Now.AddDays(-daysOld));

    private static async Task FailOnceCancelledAsync(Exception failure, CancellationToken cancellationToken)
    {
        TaskCompletionSource cancelled = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await using (cancellationToken.Register(() => cancelled.TrySetResult()))
        {
            await cancelled.Task;
        }

        throw failure;
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var limit = DateTime.UtcNow.AddSeconds(5);
        while (!condition() && DateTime.UtcNow < limit)
        {
            await Task.Delay(10);
        }
    }

    private List<Exception?> Errors() =>
        [.. logger.Entries.Where(entry => entry.Level >= LogLevel.Error).Select(entry => entry.Exception)];

    private AuditRetentionHostedService BuildWorker(ScriptedRetention retention, TimeSpan tick)
    {
        ServiceCollection services = new();
        retention.Register(services);
        return new AuditRetentionHostedService(
            services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(),
            new FakeClock(Now),
            time,
            Options.Create(new AuditRetentionOptions { TickInterval = tick }),
            journeys,
            logger);
    }

    private sealed class BrokenDatabaseException : DbException
    {
        public BrokenDatabaseException()
            : base("the database is briefly unavailable")
        {
        }
    }
}
