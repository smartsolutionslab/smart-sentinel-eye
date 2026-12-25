using System.Data.Common;
using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SmartSentinelEye.EventIngestion.Application.Ingress;
using SmartSentinelEye.EventIngestion.Domain.DeadLetter;
using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.EventIngestion.Infrastructure.Ingress;
using SmartSentinelEye.EventIngestion.Infrastructure.Tests.Fakes;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Tests;

public class ParseFailureRecorderTests
{
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task A_dead_letter_written_at_the_first_attempt_releases_its_delivery_before_recording_returns()
    {
        using var harness = new Harness();
        var delivery = Delivery();

        await harness.Recorder.RecordAsync(delivery, harness.Completion);

        harness.Repository.Saved.Count.ShouldBe(1);
        var saved = harness.Repository.Saved[0];
        saved.Topic.ShouldBe(delivery.Topic);
        saved.Fab.ShouldBe(delivery.Fab);
        saved.RawPayload.ShouldBe(delivery.Payload);
        saved.Error.ShouldBe(delivery.Reason);
        saved.Reason.ShouldBe(DeadLetterReason.ParseFailure);
        saved.Kind.ShouldBeNull();
        harness.Completion.Abandoned.ShouldBe(1);
    }

    [Fact]
    public async Task A_dead_letter_whose_first_write_fails_is_retried_in_process_and_its_delivery_released_once_it_lands()
    {
        using var harness = new Harness();
        harness.Repository.Script(Fail(), Fail(), Succeed());

        await harness.Recorder.RecordAsync(Delivery(), harness.Completion);

        harness.Completion.Abandoned.ShouldBe(0);
        await WaitForAsync(() => harness.Completion.Abandoned == 1);
        harness.Repository.Attempts.ShouldBe(3);
        harness.Repository.Saved.Count.ShouldBe(1);
        harness.Logger.Entries
            .Count(entry => entry.Level == LogLevel.Error && entry.Message.Contains("Failed to capture dead letter"))
            .ShouldBe(1);
        harness.Logger.Entries
            .Count(entry => entry.Level == LogLevel.Information && entry.Message.Contains("recorded after 3 attempts"))
            .ShouldBe(1);
    }

    [Fact]
    public async Task Recording_returns_while_the_write_is_still_failing_so_the_next_delivery_is_not_held_behind_it()
    {
        using var harness = new Harness();
        harness.Repository.FailAlways = true;

        await harness.Recorder.RecordAsync(Delivery(), harness.Completion).WaitAsync(TimeSpan.FromSeconds(1));

        await WaitForAsync(() => harness.Repository.Attempts >= 3);
    }

    [Fact]
    public async Task A_delivery_is_never_released_while_its_dead_letter_is_unwritten()
    {
        using var harness = new Harness();
        harness.Repository.FailAlways = true;

        await harness.Recorder.RecordAsync(Delivery(), harness.Completion);

        await WaitForAsync(() => harness.Repository.Attempts >= 5);
        harness.Completion.Abandoned.ShouldBe(0);
    }

    [Fact]
    public async Task A_failing_write_is_retried_at_the_backoff_rate_not_in_a_tight_loop()
    {
        using var harness = new Harness(
            initialBackoff: TimeSpan.FromMilliseconds(50),
            maximumBackoff: TimeSpan.FromMilliseconds(50));
        harness.Repository.FailAlways = true;
        var stopwatch = Stopwatch.StartNew();

        await harness.Recorder.RecordAsync(Delivery(), harness.Completion);

        await WaitForAsync(() => harness.Repository.Attempts >= 3);
        stopwatch.Elapsed.ShouldBeGreaterThanOrEqualTo(TimeSpan.FromMilliseconds(100));
    }

    [Fact]
    public async Task Stopping_ends_the_retries_and_leaves_the_delivery_with_the_broker()
    {
        using var harness = new Harness();
        harness.Repository.FailAlways = true;
        await harness.Recorder.RecordAsync(Delivery(), harness.Completion);
        await WaitForAsync(() => harness.Repository.Attempts >= 2);

        await harness.Recorder.StopAsync().WaitAsync(Deadline);

        var snapshot = harness.Repository.Attempts;
        await Task.Delay(TimeSpan.FromMilliseconds(5 * 20));
        harness.Repository.Attempts.ShouldBe(snapshot);
        harness.Completion.Abandoned.ShouldBe(0);
        harness.Logger.Entries
            .Count(entry => entry.Level == LogLevel.Warning && entry.Message.Contains("still not recorded at shutdown"))
            .ShouldBe(1);
    }

    [Fact]
    public async Task A_dead_letter_still_unwritten_after_the_retry_window_is_reported_once_at_error()
    {
        using var harness = new Harness(maximumRetryWindow: TimeSpan.FromMilliseconds(50));
        harness.Repository.FailAlways = true;
        await harness.Recorder.RecordAsync(Delivery(), harness.Completion);

        await WaitForAsync(() => harness.Logger.Entries.Any(IsEscalation));
        var attemptsAtEscalation = harness.Repository.Attempts;
        await WaitForAsync(() => harness.Repository.Attempts >= attemptsAtEscalation + 5);

        harness.Logger.Entries.Count(IsEscalation).ShouldBe(1);
    }

    [Fact]
    public async Task Every_attempt_writes_a_fresh_dead_letter()
    {
        using var harness = new Harness();
        harness.Repository.Script(Fail(), Succeed());

        await harness.Recorder.RecordAsync(Delivery(), harness.Completion);

        await WaitForAsync(() => harness.Completion.Abandoned == 1);
        harness.Repository.Added.Count.ShouldBe(2);
        harness.Repository.Added[0].Id.ShouldNotBe(harness.Repository.Added[1].Id);
        harness.Repository.Saved[0].Id.ShouldBe(harness.Repository.Added[1].Id);
    }

    [Fact]
    public async Task A_release_that_fails_after_a_retried_write_is_logged_and_does_not_fault_stopping()
    {
        using var harness = new Harness();
        harness.Repository.Script(Fail(), Succeed());
        harness.Completion.ThrowOnAbandoned = true;

        await harness.Recorder.RecordAsync(Delivery(), harness.Completion);

        await WaitForAsync(() => harness.Completion.Abandoned == 1);
        await harness.Recorder.StopAsync().WaitAsync(Deadline);
        await WaitForAsync(() => harness.Logger.Entries.Any(
            entry => entry.Level == LogLevel.Warning && entry.Message.Contains("releasing its delivery failed")));
        harness.Logger.Entries
            .Count(entry => entry.Level == LogLevel.Warning && entry.Message.Contains("releasing its delivery failed"))
            .ShouldBe(1);
    }

    [Fact]
    public async Task A_cancellation_that_is_not_ours_is_retried_like_any_other_failure()
    {
        using var harness = new Harness();
        harness.Repository.Script(new OperationCanceledException(), Succeed());

        await harness.Recorder.RecordAsync(Delivery(), harness.Completion);

        await WaitForAsync(() => harness.Completion.Abandoned == 1);
        harness.Repository.Saved.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Disposing_without_stopping_ends_every_pending_retry_and_releases_nothing()
    {
        using var harness = new Harness();
        harness.Repository.FailAlways = true;
        await harness.Recorder.RecordAsync(Delivery(), harness.Completion);
        await WaitForAsync(() => harness.Repository.Attempts >= 2);

        harness.Recorder.Dispose();

        await WaitForAsync(() => harness.Logger.Entries.Any(IsShutdownWarning));
        var snapshot = harness.Repository.Attempts;
        await Task.Delay(TimeSpan.FromMilliseconds(10 * 20));
        harness.Repository.Attempts.ShouldBe(snapshot);
        harness.Completion.Abandoned.ShouldBe(0);
        harness.Logger.Entries.Count(IsShutdownWarning).ShouldBe(1);
    }

    [Fact]
    public async Task A_delivery_recorded_after_disposal_gets_its_inline_attempt_and_no_retry()
    {
        using var harness = new Harness();
        harness.Repository.FailAlways = true;
        harness.Recorder.Dispose();

        await harness.Recorder.RecordAsync(Delivery(), harness.Completion).WaitAsync(TimeSpan.FromSeconds(1));

        await WaitForAsync(() => harness.Logger.Entries.Any(IsShutdownWarning));
        await Task.Delay(TimeSpan.FromMilliseconds(10 * 20));
        harness.Repository.Attempts.ShouldBe(1);
        harness.Completion.Abandoned.ShouldBe(0);
    }

    private static bool IsShutdownWarning((LogLevel Level, string Message) entry) =>
        entry.Level == LogLevel.Warning && entry.Message.Contains("still not recorded at shutdown");

    private static bool IsEscalation((LogLevel Level, string Message) entry) =>
        entry.Level == LogLevel.Error && entry.Message.Contains("is still not recorded after");

    private static TransientDatabaseException Fail() => new TransientDatabaseException();

    private static Exception? Succeed() => null;

    private static UnparseableDelivery Delivery() => new(
        DeliveryTopic.From("fab/hamburg/plc/dev-1"),
        FabIdentifier.From("hamburg"),
        RawPayload.From("{not json"),
        RejectionReason.From("envelope parse failed: bad"));

    private static async Task WaitForAsync(Func<bool> condition)
    {
        var deadline = Stopwatch.StartNew();
        while (!condition())
        {
            deadline.Elapsed.ShouldBeLessThan(Deadline, "the condition was not reached before the deadline");
            await Task.Delay(TimeSpan.FromMilliseconds(10));
        }
    }

    private sealed class Harness : IDisposable
    {
        private readonly ServiceProvider provider;

        public Harness(
            TimeSpan? initialBackoff = null,
            TimeSpan? maximumBackoff = null,
            TimeSpan? maximumRetryWindow = null)
        {
            provider = new ServiceCollection()
                .AddSingleton<IDeadLetterRepository>(Repository)
                .BuildServiceProvider();

            IngestRetryOptions options = new()
            {
                InitialBackoff = initialBackoff ?? TimeSpan.FromMilliseconds(5),
                MaximumBackoff = maximumBackoff ?? TimeSpan.FromMilliseconds(20),
                MaximumRetryWindow = maximumRetryWindow ?? TimeSpan.FromMilliseconds(100),
            };
            Recorder = new ParseFailureRecorder(
                provider.GetRequiredService<IServiceScopeFactory>(),
                options,
                new AdvancingClock(),
                Logger);
        }

        public ScriptedDeadLetterRepository Repository { get; } = new();

        public RecordingCompletion Completion { get; } = new();

        public RecordingLogger Logger { get; } = new();

        public ParseFailureRecorder Recorder { get; }

        public void Dispose()
        {
            Recorder.StopAsync().GetAwaiter().GetResult();
            Recorder.Dispose();
            provider.Dispose();
        }
    }

    private sealed class ScriptedDeadLetterRepository : IDeadLetterRepository
    {
        private readonly Lock gate = new();
        private readonly Queue<Exception?> script = new();
        private readonly List<DeadLetter> added = [];
        private readonly List<DeadLetter> saved = [];
        private int attempts;

        public bool FailAlways { get; set; }

        public int Attempts => Volatile.Read(ref attempts);

        public IReadOnlyList<DeadLetter> Added
        {
            get
            {
                lock (gate)
                {
                    return [.. added];
                }
            }
        }

        public IReadOnlyList<DeadLetter> Saved
        {
            get
            {
                lock (gate)
                {
                    return [.. saved];
                }
            }
        }

        public void Script(params Exception?[] outcomes)
        {
            lock (gate)
            {
                foreach (var outcome in outcomes)
                {
                    script.Enqueue(outcome);
                }
            }
        }

        public void Add(DeadLetter deadLetter)
        {
            lock (gate)
            {
                added.Add(deadLetter);
            }
        }

        public Task SaveAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Interlocked.Increment(ref attempts);

            lock (gate)
            {
                var failure = script.Count > 0 ? script.Dequeue() : DefaultOutcome();
                if (failure is not null)
                {
                    throw failure;
                }

                saved.Add(added[^1]);
            }

            return Task.CompletedTask;
        }

        private TransientDatabaseException? DefaultOutcome() => FailAlways ? new TransientDatabaseException() : null;

        public Task<IReadOnlySet<(FabIdentifier Fab, EventIdentifier Identifier)>> ExistingAsync(
            IReadOnlyCollection<(FabIdentifier Fab, EventIdentifier Identifier)> candidates,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlySet<(FabIdentifier Fab, EventIdentifier Identifier)>>(
                new HashSet<(FabIdentifier Fab, EventIdentifier Identifier)>());

        public Task<int> PromoteHeldAsync(FabIdentifier fab, Kind kind, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class RecordingCompletion : IIngestCompletion
    {
        private int abandoned;

        public bool ThrowOnAbandoned { get; set; }

        public int Abandoned => Volatile.Read(ref abandoned);

        public Task StoredAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task AbandonedAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref abandoned);
            return ThrowOnAbandoned
                ? throw new InvalidOperationException("the client is gone")
                : Task.CompletedTask;
        }
    }

    private sealed class AdvancingClock : IClock
    {
        private static readonly DateTimeOffset Start = DateTimeOffset.Parse("2026-12-13T09:00:00Z", CultureInfo.InvariantCulture);

        private readonly Stopwatch elapsed = Stopwatch.StartNew();

        public DateTimeOffset UtcNow => Start + elapsed.Elapsed;
    }

    private sealed class TransientDatabaseException : DbException
    {
        public TransientDatabaseException()
            : base("the database is unreachable")
        {
        }
    }
}
