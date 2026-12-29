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

public class ParseFailureRecorderReleaseTests
{
    private const string ConnectionEnded = "was not released before its connection ended";
    private const string Topic = "'fab/hamburg/plc/dev-1'";

    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan Prompt = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(200);

    [Fact]
    public async Task A_retry_pending_when_a_new_connection_begins_ends_without_releasing_its_delivery()
    {
        using var harness = new Harness();
        RecordingCompletion completion = new();
        harness.Ledger.OnSave = _ => Task.FromException(Fail());
        await harness.Recorder.RecordAsync(Delivery(), completion);
        await WaitForAsync(() => harness.Ledger.Attempts >= 2);

        await harness.Recorder.BeginConnectionAsync(CancellationToken.None).WaitAsync(Prompt);

        await WaitForAsync(() => harness.Logger.Entries.Any(entry => IsWarning(entry, ConnectionEnded)));
        var attemptsWhenEnded = harness.Ledger.Attempts;
        await Task.Delay(Settle);
        harness.Ledger.Attempts.ShouldBe(attemptsWhenEnded, "the retry kept writing after its connection ended");
        completion.Abandoned.ShouldBe(0);
        harness.Logger.Entries.Count(entry => IsWarning(entry, ConnectionEnded)).ShouldBe(1);
        harness.Logger.Entries.ShouldNotContain(entry => IsWarning(entry, "still not recorded at shutdown"));
    }

    [Fact]
    public async Task A_retry_write_that_lands_after_a_new_connection_began_is_recorded_but_not_released()
    {
        using var harness = new Harness();
        RecordingCompletion completion = new();
        TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Ledger.OnSave = attempt => attempt.Number == 1
            ? Task.FromException(Fail())
            : HoldAsync(entered, release.Task);
        await harness.Recorder.RecordAsync(Delivery(), completion);

        try
        {
            await entered.Task.WaitAsync(Deadline);

            await harness.Recorder.BeginConnectionAsync(CancellationToken.None).WaitAsync(Prompt);
        }
        finally
        {
            release.TrySetResult();
        }

        await WaitForAsync(() => harness.Logger.Entries.Any(entry => IsWarning(entry, ConnectionEnded)));
        await Task.Delay(Settle);
        harness.Ledger.Saved.Count.ShouldBe(1);
        completion.Abandoned.ShouldBe(0, "a delivery was released on a connection that did not carry it");
        harness.Logger.Entries.Count(entry => IsWarning(entry, ConnectionEnded)).ShouldBe(1);
        harness.Logger.Entries.Count(entry => IsInformation(entry, "recorded after 2 attempts")).ShouldBe(1);
    }

    [Fact]
    public async Task A_new_connection_does_not_begin_while_a_landed_write_is_still_being_released()
    {
        using var harness = new Harness();
        TaskCompletionSource releasing = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource acknowledged = new(TaskCreationOptions.RunContinuationsAsynchronously);
        RecordingCompletion completion = new()
        {
            OnAbandoned = async () =>
            {
                releasing.TrySetResult();
                await acknowledged.Task;
            },
        };
        harness.Ledger.OnSave = attempt => attempt.Number == 1 ? Task.FromException(Fail()) : Task.CompletedTask;
        await harness.Recorder.RecordAsync(Delivery(), completion);
        var beginning = Task.CompletedTask;

        try
        {
            await releasing.Task.WaitAsync(Deadline);

            beginning = harness.Recorder.BeginConnectionAsync(CancellationToken.None);

            await Task.Delay(TimeSpan.FromMilliseconds(100));
            beginning.IsCompleted.ShouldBeFalse("a new connection began while a release was still choosing its connection");
        }
        finally
        {
            acknowledged.TrySetResult();
        }

        await beginning.WaitAsync(Prompt);
        completion.Abandoned.ShouldBe(1);
        harness.Logger.Entries.ShouldNotContain(entry => IsWarning(entry, ConnectionEnded));
    }

    [Fact]
    public async Task A_delivery_recorded_after_a_new_connection_began_is_retried_and_released_as_before()
    {
        using var harness = new Harness();
        RecordingCompletion completion = new();
        harness.Ledger.OnSave = attempt => attempt.Number <= 2 ? Task.FromException(Fail()) : Task.CompletedTask;
        await harness.Recorder.BeginConnectionAsync(CancellationToken.None).WaitAsync(Prompt);

        await harness.Recorder.RecordAsync(Delivery(), completion);

        await WaitForAsync(() => completion.Abandoned == 1);
        harness.Ledger.Saved.Count.ShouldBe(1);
        harness.Logger.Entries.ShouldNotContain(entry => IsWarning(entry, ConnectionEnded));
    }

    [Fact]
    public async Task Stopping_waits_for_a_first_write_already_running_and_releases_its_delivery_before_returning()
    {
        using var harness = new Harness();
        RecordingCompletion completion = new();
        TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Ledger.OnSave = attempt => attempt.Number == 1 ? HoldAsync(entered, release.Task) : Task.CompletedTask;
        var recording = harness.Recorder.RecordAsync(Delivery(), completion);
        await entered.Task.WaitAsync(Deadline);

        var stopping = harness.Recorder.StopAsync();
        try
        {
            await Task.Delay(TimeSpan.FromMilliseconds(100));
            stopping.IsCompleted.ShouldBeFalse("stopping returned while a first write was still in flight");
        }
        finally
        {
            release.TrySetResult();
        }

        await stopping.WaitAsync(Prompt);
        var releasedWhenStopped = completion.Abandoned;
        await recording.WaitAsync(Prompt);
        await Task.Delay(Settle);

        releasedWhenStopped.ShouldBe(
            1,
            "the first write landed but its delivery was not released before stopping returned");
        completion.Abandoned.ShouldBe(1);
        harness.Ledger.Saved.Count.ShouldBe(1);
        harness.Logger.Entries.ShouldNotContain(entry => IsWarning(entry, "still not recorded at shutdown"));
    }

    [Fact]
    public async Task A_release_that_throws_after_the_first_write_is_logged_and_does_not_escape()
    {
        using var harness = new Harness();
        RecordingCompletion completion = new()
        {
            OnAbandoned = () => throw new ObjectDisposedException("MqttClient"),
        };

        var escaped = await Record.ExceptionAsync(() => harness.Recorder.RecordAsync(Delivery(), completion));

        escaped.ShouldBeNull("the release's failure escaped to MQTTnet, whose dispatch loop drops it without a trace");
        harness.Logger.Entries.Count(entry => IsWarning(entry, "releasing its delivery failed")).ShouldBe(1);
        await Task.Delay(Settle);
        harness.Ledger.Attempts.ShouldBe(1);
        harness.Ledger.Saved.Count.ShouldBe(1);
        completion.Abandoned.ShouldBe(1);
    }

    [Fact]
    public async Task Recording_returns_after_the_first_attempt_even_when_the_retry_has_no_backoff()
    {
        using var harness = new Harness(
            initialBackoff: TimeSpan.Zero,
            maximumBackoff: TimeSpan.Zero,
            maximumRetryWindow: TimeSpan.FromMinutes(1));
        harness.Ledger.OnSave = _ => Task.FromException(Fail());

        var recording = Task.Run(() => harness.Recorder.RecordAsync(Delivery(), new RecordingCompletion()));

        (await Task.WhenAny(recording, Task.Delay(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken))).ShouldBe(
            recording,
            "recording did not return: the retry ran on the caller's thread, which is MQTTnet's dispatch task");
        await WaitForAsync(() => harness.Ledger.Attempts >= 3);
    }

    private static bool IsWarning(Entry entry, string phrase) =>
        entry.Level == LogLevel.Warning && entry.Message.Contains(phrase) && entry.Message.Contains(Topic);

    private static bool IsInformation(Entry entry, string phrase) =>
        entry.Level == LogLevel.Information && entry.Message.Contains(phrase) && entry.Message.Contains(Topic);

    private static TransientDatabaseException Fail() => new("the database is unreachable");

    private static UnparseableDelivery Delivery() => new(
        DeliveryTopic.From("fab/hamburg/plc/dev-1"),
        FabIdentifier.From("hamburg"),
        RawPayload.From("{not json"),
        RejectionReason.From("envelope parse failed: bad"));

    // The write ignores cancellation, as a commit already on the wire does.
    private static async Task HoldAsync(TaskCompletionSource entered, Task release)
    {
        entered.TrySetResult();
        await release;
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        var elapsed = Stopwatch.StartNew();
        while (!condition())
        {
            elapsed.Elapsed.ShouldBeLessThan(Deadline, "the condition was not reached before the deadline");
            await Task.Delay(TimeSpan.FromMilliseconds(10));
        }
    }

    private sealed record SaveAttempt(int Number);

    private sealed record Entry(LogLevel Level, string Message);

    private sealed class Harness : IDisposable
    {
        private readonly ServiceProvider provider;

        public Harness(
            TimeSpan? initialBackoff = null,
            TimeSpan? maximumBackoff = null,
            TimeSpan? maximumRetryWindow = null)
        {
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
                new AdvancingClock(),
                Logger);
        }

        public Ledger Ledger { get; } = new();

        public CapturingLogger Logger { get; } = new();

        public ParseFailureRecorder Recorder { get; }

        public void Dispose()
        {
            Recorder.StopAsync().WaitAsync(Deadline).GetAwaiter().GetResult();
            Recorder.Dispose();
            provider.Dispose();
        }
    }

    private sealed class Ledger
    {
        private readonly Lock gate = new();
        private readonly List<DeadLetter> saved = [];
        private int attempts;

        public Func<SaveAttempt, Task> OnSave { get; set; } = _ => Task.CompletedTask;

        public int Attempts => Volatile.Read(ref attempts);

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

        public IDeadLetterRepository Open() => new UnitOfWork(this);

        private sealed class UnitOfWork(Ledger ledger) : IDeadLetterRepository
        {
            private readonly List<DeadLetter> tracked = [];

            public void Add(DeadLetter deadLetter) => tracked.Add(deadLetter);

            public async Task SaveAsync(CancellationToken cancellationToken)
            {
                cancellationToken.ThrowIfCancellationRequested();

                await ledger.OnSave(new SaveAttempt(Interlocked.Increment(ref ledger.attempts)));

                lock (ledger.gate)
                {
                    ledger.saved.AddRange(tracked);
                }

                tracked.Clear();
            }

            public Task<IReadOnlySet<(FabIdentifier Fab, EventIdentifier Identifier)>> ExistingAsync(
                IReadOnlyCollection<(FabIdentifier Fab, EventIdentifier Identifier)> candidates,
                CancellationToken cancellationToken) =>
                Task.FromResult<IReadOnlySet<(FabIdentifier Fab, EventIdentifier Identifier)>>(
                    new HashSet<(FabIdentifier Fab, EventIdentifier Identifier)>());

            public Task<int> PromoteHeldAsync(FabIdentifier fab, Kind kind, CancellationToken cancellationToken) =>
                throw new NotSupportedException();
        }
    }

    private sealed class CapturingLogger : ILogger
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
            lock (entries)
            {
                entries.Add(new Entry(logLevel, formatter(state, exception)));
            }
        }
    }

    private sealed class RecordingCompletion : IIngestCompletion
    {
        private int abandoned;

        public Func<Task>? OnAbandoned { get; init; }

        public int Abandoned => Volatile.Read(ref abandoned);

        public Task StoredAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task AbandonedAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref abandoned);
            return OnAbandoned?.Invoke() ?? Task.CompletedTask;
        }
    }

    private sealed class AdvancingClock : IClock
    {
        private static readonly DateTimeOffset Start = DateTimeOffset.Parse("2026-12-13T09:00:00Z", CultureInfo.InvariantCulture);

        private readonly Stopwatch elapsed = Stopwatch.StartNew();

        public DateTimeOffset UtcNow => Start + elapsed.Elapsed;
    }

    private sealed class TransientDatabaseException(string message) : DbException(message);
}
