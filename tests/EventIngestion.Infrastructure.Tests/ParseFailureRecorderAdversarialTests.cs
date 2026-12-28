using System.Data.Common;
using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SmartSentinelEye.EventIngestion.Application.Ingress;
using SmartSentinelEye.EventIngestion.Domain.DeadLetter;
using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.EventIngestion.Infrastructure.Ingress;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Tests;

public class ParseFailureRecorderAdversarialTests
{
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan Prompt = TimeSpan.FromSeconds(2);

    // Ten maximum backoffs at the default options: long enough for a stray retry or release to show.
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(200);

    public enum ForeignCancellation
    {
        Tokenless,
        AnotherTokenAlreadyCancelled,
        ALinkedTokenTimingOut,
        OurOwnTokenNamedWhileLive,
    }

    public enum CaptureStage
    {
        OpeningTheUnitOfWork,
        AddingTheLetter,
    }

    [Theory]
    [InlineData(1, ForeignCancellation.AnotherTokenAlreadyCancelled)]
    [InlineData(1, ForeignCancellation.ALinkedTokenTimingOut)]
    [InlineData(2, ForeignCancellation.Tokenless)]
    [InlineData(2, ForeignCancellation.AnotherTokenAlreadyCancelled)]
    [InlineData(2, ForeignCancellation.ALinkedTokenTimingOut)]
    [InlineData(2, ForeignCancellation.OurOwnTokenNamedWhileLive)]
    public async Task A_cancellation_raised_while_we_are_not_stopping_is_retried_like_any_other_failure(
        int cancelledAttempt,
        ForeignCancellation shape)
    {
        using var harness = new Harness();
        RecordingCompletion completion = new();
        harness.Ledger.OnSave = Outcome;

        await harness.Recorder.RecordAsync(Delivery(), completion);

        await WaitForAsync(() => completion.Abandoned == 1);
        harness.Ledger.Saved.Count.ShouldBe(1);
        harness.Logger.Entries.ShouldNotContain(entry => entry.Message.Contains("still not recorded at shutdown"));

        Task Outcome(SaveAttempt attempt)
        {
            if (attempt.Number < cancelledAttempt)
            {
                return Task.FromException(Fail());
            }

            return attempt.Number == cancelledAttempt ? CancelAsync(shape, attempt.Token) : Task.CompletedTask;
        }
    }

    [Theory]
    [InlineData(CaptureStage.OpeningTheUnitOfWork)]
    [InlineData(CaptureStage.AddingTheLetter)]
    public async Task A_failure_while_building_the_write_rather_than_saving_it_is_retried_and_never_escapes(CaptureStage stage)
    {
        using var harness = new Harness();
        RecordingCompletion completion = new();
        harness.Ledger.OpensToRefuse = stage == CaptureStage.OpeningTheUnitOfWork ? 2 : 0;
        harness.Ledger.AddsToRefuse = stage == CaptureStage.AddingTheLetter ? 2 : 0;

        await harness.Recorder.RecordAsync(Delivery(), completion);

        await WaitForAsync(() => completion.Abandoned == 1);
        await harness.Recorder.StopAsync().WaitAsync(Prompt);
        harness.Ledger.Saved.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Stopping_cancels_a_retry_write_that_is_still_in_flight_rather_than_waiting_for_it()
    {
        using var harness = new Harness();
        RecordingCompletion completion = new();
        TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Ledger.OnSave = attempt => attempt.Number == 1
            ? Task.FromException(Fail())
            : HangUntilCancelledAsync(entered, attempt.Token);
        var delivery = Delivery();
        await harness.Recorder.RecordAsync(delivery, completion);
        await entered.Task.WaitAsync(Deadline);

        await harness.Recorder.StopAsync().WaitAsync(Prompt);

        completion.Abandoned.ShouldBe(0);
        harness.Logger.Entries.Count(entry => IsShutdownWarning(entry, delivery)).ShouldBe(1);
    }

    [Fact]
    public async Task Stopping_does_not_wait_out_a_pending_backoff()
    {
        using var harness = new Harness(
            initialBackoff: TimeSpan.FromSeconds(30),
            maximumBackoff: TimeSpan.FromSeconds(30),
            maximumRetryWindow: TimeSpan.FromMinutes(5));
        RecordingCompletion completion = new();
        harness.Ledger.OnSave = _ => Task.FromException(Fail());
        var delivery = Delivery();
        await harness.Recorder.RecordAsync(delivery, completion);

        await harness.Recorder.StopAsync().WaitAsync(Prompt);

        harness.Ledger.Attempts.ShouldBe(1);
        completion.Abandoned.ShouldBe(0);
        harness.Logger.Entries.Count(entry => IsShutdownWarning(entry, delivery)).ShouldBe(1);
    }

    // The write ignores our token, as a commit already on the wire does; stopping must wait for it, not race it.
    [Fact]
    public async Task A_retry_write_that_lands_while_stopping_is_released_once_and_before_stopping_returns()
    {
        using var harness = new Harness();
        RecordingCompletion completion = new();
        TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Ledger.OnSave = attempt => attempt.Number == 1
            ? Task.FromException(Fail())
            : HoldAsync(entered, release.Task);
        await harness.Recorder.RecordAsync(Delivery(), completion);
        await entered.Task.WaitAsync(Deadline);

        var stopping = harness.Recorder.StopAsync();
        try
        {
            await Task.Delay(TimeSpan.FromMilliseconds(100));
            stopping.IsCompleted.ShouldBeFalse("stopping returned while a retry write was still in flight");
        }
        finally
        {
            release.SetResult();
        }

        await stopping.WaitAsync(Prompt);
        var releasedWhenStopped = completion.Abandoned;
        await Task.Delay(Settle);

        releasedWhenStopped.ShouldBe(1, "a dead letter that landed was not released before stopping returned");
        completion.Abandoned.ShouldBe(1, "the delivery was released again, or after stopping returned");
        harness.Ledger.Saved.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Every_pending_delivery_ends_either_recorded_and_released_once_or_named_at_shutdown_never_both_never_neither()
    {
        using var harness = new Harness();
        harness.Ledger.OnSave = attempt => attempt.NumberForTopic <= FailuresFor(attempt.Topic)
            ? Task.FromException(Fail())
            : Task.CompletedTask;
        List<(UnparseableDelivery Delivery, RecordingCompletion Completion)> deliveries =
            [.. Enumerable.Range(0, 64).Select(index => (Delivery($"dev-{index}"), new RecordingCompletion()))];
        foreach (var (delivery, completion) in deliveries)
        {
            await harness.Recorder.RecordAsync(delivery, completion);
        }

        await WaitForAsync(() => harness.Ledger.Saved.Count >= 24);
        await harness.Recorder.StopAsync().WaitAsync(Deadline);
        List<int> releasedWhenStopped = [.. deliveries.Select(entry => entry.Completion.Abandoned)];
        await Task.Delay(Settle);

        deliveries.Select(entry => entry.Completion.Abandoned)
            .ShouldBe(releasedWhenStopped, "a delivery was released after stopping returned");
        foreach (var (delivery, completion) in deliveries)
        {
            var outcome = (
                Saved: harness.Ledger.Saved.Count(letter => letter.Topic == delivery.Topic),
                Released: completion.Abandoned,
                Named: harness.Logger.Entries.Count(entry => IsShutdownWarning(entry, delivery)));
            outcome.ShouldBeOneOf([(1, 1, 0), (0, 0, 1)], $"{delivery.Topic} ended as {outcome}");
        }
    }

    // EF keeps a failed SaveChanges' rows tracked, so one unit of work reused across attempts inserts them all on success.
    [Fact]
    public async Task Every_attempt_has_its_own_unit_of_work_so_a_landed_retry_never_carries_an_earlier_attempts_row()
    {
        using var harness = new Harness();
        RecordingCompletion completion = new();
        harness.Ledger.OnSave = attempt => attempt.Number <= 3 ? Task.FromException(Fail()) : Task.CompletedTask;

        await harness.Recorder.RecordAsync(Delivery(), completion);

        await WaitForAsync(() => completion.Abandoned == 1);
        await harness.Recorder.StopAsync().WaitAsync(Prompt);
        harness.Ledger.Saved.Count.ShouldBe(1, "a retry reused a unit of work that still held an earlier attempt's row");
        harness.Ledger.Disposed.ShouldBe(harness.Ledger.Opened, "an attempt's unit of work was never disposed");
    }

    [Fact]
    public async Task Two_failing_deliveries_are_escalated_once_each_and_each_is_released_by_its_own_write_alone()
    {
        using var harness = new Harness(maximumRetryWindow: TimeSpan.FromMilliseconds(50));
        var first = Delivery("dev-first");
        var second = Delivery("dev-second");
        RecordingCompletion firstCompletion = new();
        RecordingCompletion secondCompletion = new();
        TaskCompletionSource firstRecovers = new();
        TaskCompletionSource secondRecovers = new();
        harness.Ledger.OnSave = attempt =>
            (attempt.Topic == first.Topic.Value && !firstRecovers.Task.IsCompleted)
            || (attempt.Topic == second.Topic.Value && !secondRecovers.Task.IsCompleted)
                ? Task.FromException(Fail())
                : Task.CompletedTask;
        await harness.Recorder.RecordAsync(first, firstCompletion);
        await WaitForAsync(() => harness.Logger.Entries.Any(entry => IsEscalation(entry, first)));

        // Arriving only after the first has escalated, so a flag shared by the recorder is already spent.
        await harness.Recorder.RecordAsync(second, secondCompletion);

        await WaitForAsync(() => harness.Logger.Entries.Any(entry => IsEscalation(entry, second)));
        firstRecovers.SetResult();
        await WaitForAsync(() => firstCompletion.Abandoned == 1);
        secondCompletion.Abandoned.ShouldBe(0, "one delivery's write released another");
        secondRecovers.SetResult();
        await WaitForAsync(() => secondCompletion.Abandoned == 1);
        await Task.Delay(Settle);

        harness.Logger.Entries.Count(entry => IsEscalation(entry, first)).ShouldBe(1);
        harness.Logger.Entries.Count(entry => IsEscalation(entry, second)).ShouldBe(1);
        firstCompletion.Abandoned.ShouldBe(1);
        secondCompletion.Abandoned.ShouldBe(1);
        harness.Ledger.Saved.Count(letter => letter.Topic == first.Topic).ShouldBe(1);
        harness.Ledger.Saved.Count(letter => letter.Topic == second.Topic).ShouldBe(1);
    }

    [Fact]
    public async Task A_retry_write_that_hangs_does_not_hold_the_next_deliverys_first_write()
    {
        using var harness = new Harness();
        var stuck = Delivery("dev-stuck");
        TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Ledger.OnSave = Outcome;
        await harness.Recorder.RecordAsync(stuck, new RecordingCompletion()).WaitAsync(TimeSpan.FromSeconds(1));
        await entered.Task.WaitAsync(Deadline);
        RecordingCompletion next = new();

        await harness.Recorder.RecordAsync(Delivery("dev-next"), next).WaitAsync(TimeSpan.FromSeconds(1));

        next.Abandoned.ShouldBe(1);

        Task Outcome(SaveAttempt attempt)
        {
            if (attempt.Topic != stuck.Topic.Value)
            {
                return Task.CompletedTask;
            }

            return attempt.NumberForTopic == 1 ? Task.FromException(Fail()) : HangUntilCancelledAsync(entered, attempt.Token);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task A_delivery_is_released_only_once_its_write_has_completed_never_while_it_is_in_flight(int landingAttempt)
    {
        using var harness = new Harness();
        RecordingCompletion completion = new();
        TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Ledger.OnSave = attempt => attempt.Number < landingAttempt
            ? Task.FromException(Fail())
            : HoldAsync(entered, release.Task.WaitAsync(attempt.Token));

        var recording = harness.Recorder.RecordAsync(Delivery(), completion);
        await entered.Task.WaitAsync(Deadline);
        await Task.Delay(TimeSpan.FromMilliseconds(50));

        completion.Abandoned.ShouldBe(0, "released while its dead letter was still being written");
        release.SetResult();
        await recording.WaitAsync(Deadline);
        await WaitForAsync(() => completion.Abandoned == 1);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task A_delivery_whose_write_has_landed_is_released_once_and_never_written_again(int failuresFirst)
    {
        using var harness = new Harness();
        RecordingCompletion completion = new();
        harness.Ledger.OnSave = attempt => attempt.Number <= failuresFirst
            ? Task.FromException(Fail())
            : Task.CompletedTask;

        await harness.Recorder.RecordAsync(Delivery(), completion);

        await WaitForAsync(() => completion.Abandoned == 1);
        await Task.Delay(Settle);
        completion.Abandoned.ShouldBe(1);
        harness.Ledger.Attempts.ShouldBe(failuresFirst + 1, "the write was attempted again after it landed");
        harness.Ledger.Saved.Count.ShouldBe(1);
    }

    // Whether the inline release's failure escapes is the caller's business; it must not be mistaken for a failed write.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task A_release_that_throws_never_causes_the_dead_letter_to_be_written_again(int failuresFirst)
    {
        using var harness = new Harness();
        RecordingCompletion completion = new() { ThrowOnAbandoned = true };
        harness.Ledger.OnSave = attempt => attempt.Number <= failuresFirst
            ? Task.FromException(Fail())
            : Task.CompletedTask;

        var escaped = await Record.ExceptionAsync(() => harness.Recorder.RecordAsync(Delivery(), completion));

        (escaped is null or InvalidOperationException).ShouldBeTrue($"recording failed with {escaped}");
        await WaitForAsync(() => completion.Abandoned == 1);
        await Task.Delay(Settle);
        completion.Abandoned.ShouldBe(1, "the release was retried");
        harness.Ledger.Attempts.ShouldBe(failuresFirst + 1, "a failed release re-ran the write");
        harness.Ledger.Saved.Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_long_outage_is_retried_at_the_maximum_backoff_rather_than_at_ever_widening_intervals()
    {
        using var harness = new Harness(maximumRetryWindow: TimeSpan.FromMinutes(1));
        harness.Ledger.OnSave = _ => Task.FromException(Fail());

        await harness.Recorder.RecordAsync(Delivery(), new RecordingCompletion());

        // Capped at 20 ms, fourteen attempts take about a quarter of a second; doubling unbounded, over five.
        await WaitForAsync(() => harness.Ledger.Attempts >= 14);
    }

    [Fact]
    public async Task The_backoff_doubles_from_the_initial_delay_rather_than_staying_at_it()
    {
        using var harness = new Harness(
            initialBackoff: TimeSpan.FromMilliseconds(20),
            maximumBackoff: TimeSpan.FromMilliseconds(80),
            maximumRetryWindow: TimeSpan.FromMinutes(1));
        harness.Ledger.OnSave = _ => Task.FromException(Fail());
        var elapsed = Stopwatch.StartNew();

        await harness.Recorder.RecordAsync(Delivery(), new RecordingCompletion());

        await WaitForAsync(() => harness.Ledger.Attempts >= 5);
        // 20 + 40 + 80 + 80 ms doubled; 4 x 20 ms if it never doubles. A lower bound only.
        elapsed.Elapsed.ShouldBeGreaterThanOrEqualTo(TimeSpan.FromMilliseconds(190));
    }

    [Fact]
    public async Task The_retry_window_is_measured_on_the_injected_clock()
    {
        ManualClock clock = new();
        using var harness = new Harness(maximumRetryWindow: TimeSpan.FromMilliseconds(50), clock: clock);
        harness.Ledger.OnSave = _ => Task.FromException(Fail());
        await harness.Recorder.RecordAsync(Delivery(), new RecordingCompletion());

        await WaitForAsync(() => harness.Ledger.Attempts >= 12);
        harness.Logger.Entries.ShouldNotContain(
            entry => IsEscalation(entry, null),
            "escalated by wall-clock time while the injected clock stood still");
        clock.Advance(TimeSpan.FromMinutes(1));

        await WaitForAsync(() => harness.Logger.Entries.Any(entry => IsEscalation(entry, null)));
    }

    [Fact]
    public async Task The_escalation_carries_the_latest_failure_not_the_first()
    {
        using var harness = new Harness(maximumRetryWindow: TimeSpan.FromMilliseconds(50));
        harness.Ledger.OnSave = attempt => Task.FromException(Fail($"attempt {attempt.Number}"));

        await harness.Recorder.RecordAsync(Delivery(), new RecordingCompletion());

        await WaitForAsync(() => harness.Logger.Entries.Any(entry => IsEscalation(entry, null)));
        var escalation = harness.Logger.Entries.Single(entry => IsEscalation(entry, null));
        escalation.Exception.ShouldNotBeNull("the escalation was logged without an exception")
            .Message.ShouldBe($"attempt {escalation.AttemptsSoFar}");
    }

    [Fact]
    public async Task A_long_outage_logs_the_failure_once_and_the_escalation_once_and_nothing_per_attempt()
    {
        using var harness = new Harness(maximumRetryWindow: TimeSpan.FromMilliseconds(50));
        harness.Ledger.OnSave = _ => Task.FromException(Fail());
        await harness.Recorder.RecordAsync(Delivery(), new RecordingCompletion());

        await WaitForAsync(() => harness.Logger.Entries.Any(entry => IsEscalation(entry, null)));
        var attemptsAtEscalation = harness.Ledger.Attempts;
        await WaitForAsync(() => harness.Ledger.Attempts >= attemptsAtEscalation + 10);

        List<string> loud = [.. harness.Logger.Entries
            .Where(entry => entry.Level >= LogLevel.Warning)
            .Select(entry => entry.Message)];
        loud.Count.ShouldBe(2, $"a long outage logged per attempt rather than once and once: {string.Join(" | ", loud)}");
    }

    [Fact]
    public async Task Stopping_twice_names_a_pending_delivery_once_and_does_not_throw()
    {
        using var harness = new Harness();
        harness.Ledger.OnSave = _ => Task.FromException(Fail());
        var delivery = Delivery();
        await harness.Recorder.RecordAsync(delivery, new RecordingCompletion());
        await WaitForAsync(() => harness.Ledger.Attempts >= 2);

        await harness.Recorder.StopAsync().WaitAsync(Prompt);
        await harness.Recorder.StopAsync().WaitAsync(Prompt);

        harness.Logger.Entries.Count(entry => IsShutdownWarning(entry, delivery)).ShouldBe(1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_delivery_recorded_after_stopping_gets_its_one_inline_attempt_and_no_retry(bool inlineLands)
    {
        using var harness = new Harness();
        RecordingCompletion completion = new();
        harness.Ledger.OnSave = _ => inlineLands ? Task.CompletedTask : Task.FromException(Fail());
        await harness.Recorder.StopAsync().WaitAsync(Prompt);

        await harness.Recorder.RecordAsync(Delivery(), completion).WaitAsync(Prompt);

        await Task.Delay(Settle);
        harness.Ledger.Attempts.ShouldBe(1, "a retry ran after stopping");
        completion.Abandoned.ShouldBe(inlineLands ? 1 : 0);
        await harness.Recorder.StopAsync().WaitAsync(Prompt);
    }

    [Fact]
    public async Task Recording_without_a_delivery_or_a_completion_is_refused_before_any_write()
    {
        using var harness = new Harness();

        await Should.ThrowAsync<ArgumentNullException>(
            async () => await harness.Recorder.RecordAsync(null!, new RecordingCompletion()));
        await Should.ThrowAsync<ArgumentNullException>(
            async () => await harness.Recorder.RecordAsync(Delivery(), null!));

        await Task.Delay(Settle);
        harness.Ledger.Attempts.ShouldBe(0);
    }

    // Seven deliveries in eight land after 0-6 failures, so retries are still landing while stopping runs; the eighth never does.
    private static int FailuresFor(string topic)
    {
        var failures = int.Parse(topic[(topic.LastIndexOf('-') + 1)..], CultureInfo.InvariantCulture) % 8;

        return failures == 7 ? int.MaxValue : failures;
    }

    private static bool IsShutdownWarning(Entry entry, UnparseableDelivery delivery) =>
        entry.Level == LogLevel.Warning
        && entry.Message.Contains("still not recorded at shutdown")
        && entry.Message.Contains($"'{delivery.Topic}'");

    private static bool IsEscalation(Entry entry, UnparseableDelivery? delivery) =>
        entry.Level == LogLevel.Error
        && entry.Message.Contains("is still not recorded after")
        && (delivery is null || entry.Message.Contains($"'{delivery.Topic}'"));

    private static TransientDatabaseException Fail(string message = "the database is unreachable") => new(message);

    private static UnparseableDelivery Delivery(string device = "dev-1") => new(
        DeliveryTopic.From($"fab/hamburg/plc/{device}"),
        FabIdentifier.From("hamburg"),
        RawPayload.From("{not json"),
        RejectionReason.From("envelope parse failed: bad"));

    private static async Task CancelAsync(ForeignCancellation shape, CancellationToken ours)
    {
        switch (shape)
        {
            case ForeignCancellation.Tokenless:
                throw new OperationCanceledException();
            case ForeignCancellation.AnotherTokenAlreadyCancelled:
                throw new TaskCanceledException("timed out", null, new CancellationToken(canceled: true));
            case ForeignCancellation.ALinkedTokenTimingOut:
                using (var linked = CancellationTokenSource.CreateLinkedTokenSource(ours))
                {
                    linked.CancelAfter(TimeSpan.FromMilliseconds(1));
                    await Task.Delay(Timeout.Infinite, linked.Token);
                }

                break;
            case ForeignCancellation.OurOwnTokenNamedWhileLive:
                throw new OperationCanceledException(ours);
        }
    }

    private static async Task HangUntilCancelledAsync(TaskCompletionSource entered, CancellationToken cancellationToken)
    {
        entered.TrySetResult();
        await Task.Delay(Timeout.Infinite, cancellationToken);
    }

    private static async Task HoldAsync(TaskCompletionSource entered, Task release)
    {
        entered.TrySetResult();
        await release;
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        var deadline = Stopwatch.StartNew();
        while (!condition())
        {
            deadline.Elapsed.ShouldBeLessThan(Deadline, "the condition was not reached before the deadline");
            await Task.Delay(TimeSpan.FromMilliseconds(10));
        }
    }

    private sealed record SaveAttempt(int Number, string Topic, int NumberForTopic, CancellationToken Token);

    private sealed record Entry(LogLevel Level, string Message, Exception? Exception, int AttemptsSoFar);

    private sealed class Harness : IDisposable
    {
        private readonly ServiceProvider provider;

        public Harness(
            TimeSpan? initialBackoff = null,
            TimeSpan? maximumBackoff = null,
            TimeSpan? maximumRetryWindow = null,
            IClock? clock = null)
        {
            Logger = new CapturingLogger(() => Ledger.Attempts);
            provider = new ServiceCollection()
                .AddScoped<IDeadLetterRepository>(_ => Ledger.Open())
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
                clock ?? new AdvancingClock(),
                Logger);
        }

        public Ledger Ledger { get; } = new();

        public CapturingLogger Logger { get; }

        public ParseFailureRecorder Recorder { get; }

        public void Dispose()
        {
            Recorder.StopAsync().WaitAsync(Deadline).GetAwaiter().GetResult();
            Recorder.Dispose();
            provider.Dispose();
        }
    }

    /// <summary>
    /// What reached the database across every unit of work. Each unit of work keeps the rows a failed save left
    /// behind, as EF's change tracker does.
    /// </summary>
    private sealed class Ledger
    {
        private readonly Lock gate = new();
        private readonly List<DeadLetter> saved = [];
        private readonly Dictionary<string, int> attemptsByTopic = [with(StringComparer.Ordinal)];
        private int attempts;
        private int opened;
        private int adds;
        private int disposed;

        public Func<SaveAttempt, Task> OnSave { get; set; } = _ => Task.CompletedTask;

        public int OpensToRefuse { get; set; }

        public int AddsToRefuse { get; set; }

        public int Attempts => Volatile.Read(ref attempts);

        public int Opened => Volatile.Read(ref opened);

        public int Disposed => Volatile.Read(ref disposed);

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

        public IDeadLetterRepository Open() =>
            Interlocked.Increment(ref opened) <= OpensToRefuse
                ? throw new InvalidOperationException("the data source is not ready")
                : new UnitOfWork(this);

        private void NoteAdd()
        {
            if (Interlocked.Increment(ref adds) <= AddsToRefuse)
            {
                throw new InvalidOperationException("the change tracker refused the row");
            }
        }

        private SaveAttempt NoteAttempt(string topic, CancellationToken cancellationToken)
        {
            var number = Interlocked.Increment(ref attempts);
            lock (gate)
            {
                attemptsByTopic[topic] = attemptsByTopic.GetValueOrDefault(topic) + 1;
                return new SaveAttempt(number, topic, attemptsByTopic[topic], cancellationToken);
            }
        }

        private void NoteSaved(IEnumerable<DeadLetter> letters)
        {
            lock (gate)
            {
                saved.AddRange(letters);
            }
        }

        private void NoteDisposed() => Interlocked.Increment(ref disposed);

        private sealed class UnitOfWork(Ledger ledger) : IDeadLetterRepository, IDisposable, IAsyncDisposable
        {
            private readonly List<DeadLetter> tracked = [];
            private int closed;

            public void Add(DeadLetter deadLetter)
            {
                ledger.NoteAdd();
                tracked.Add(deadLetter);
            }

            public async Task SaveAsync(CancellationToken cancellationToken)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var topic = tracked.Count > 0 ? tracked[^1].Topic.Value : string.Empty;

                await ledger.OnSave(ledger.NoteAttempt(topic, cancellationToken));

                ledger.NoteSaved(tracked);
                tracked.Clear();
            }

            public Task<IReadOnlySet<(FabIdentifier Fab, EventIdentifier Identifier)>> ExistingAsync(
                IReadOnlyCollection<(FabIdentifier Fab, EventIdentifier Identifier)> candidates,
                CancellationToken cancellationToken) =>
                Task.FromResult<IReadOnlySet<(FabIdentifier Fab, EventIdentifier Identifier)>>(
                    new HashSet<(FabIdentifier Fab, EventIdentifier Identifier)>());

            public Task<int> PromoteHeldAsync(FabIdentifier fab, Kind kind, CancellationToken cancellationToken) =>
                throw new NotSupportedException();

            public void Dispose()
            {
                if (Interlocked.Exchange(ref closed, 1) == 0)
                {
                    ledger.NoteDisposed();
                }
            }

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }

    private sealed class CapturingLogger(Func<int> attempts) : ILogger
    {
        private readonly List<Entry> entries = [];

        public IReadOnlyList<Entry> Entries
        {
            get
            {
                lock (entries)
                {
                    return [.. entries];
                }
            }
        }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            var entry = new Entry(logLevel, formatter(state, exception), exception, attempts());
            lock (entries)
            {
                entries.Add(entry);
            }
        }
    }

    private sealed class RecordingCompletion : IIngestCompletion
    {
        private int abandoned;

        public bool ThrowOnAbandoned { get; init; }

        public int Abandoned => Volatile.Read(ref abandoned);

        public Task StoredAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task AbandonedAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref abandoned);
            return ThrowOnAbandoned ? throw new InvalidOperationException("the client is gone") : Task.CompletedTask;
        }
    }

    private sealed class AdvancingClock : IClock
    {
        private static readonly DateTimeOffset Start = DateTimeOffset.Parse("2026-12-13T09:00:00Z", CultureInfo.InvariantCulture);

        private readonly Stopwatch elapsed = Stopwatch.StartNew();

        public DateTimeOffset UtcNow => Start + elapsed.Elapsed;
    }

    private sealed class ManualClock : IClock
    {
        private long ticks = DateTimeOffset.Parse("2026-12-13T09:00:00Z", CultureInfo.InvariantCulture).UtcTicks;

        public DateTimeOffset UtcNow => new(Interlocked.Read(ref ticks), TimeSpan.Zero);

        public void Advance(TimeSpan by) => Interlocked.Add(ref ticks, by.Ticks);
    }

    private sealed class TransientDatabaseException(string message) : DbException(message);
}
