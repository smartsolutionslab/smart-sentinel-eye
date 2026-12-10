using System.Diagnostics;
using Microsoft.Extensions.Logging;
using SmartSentinelEye.EventIngestion.Application.Ingress;
using SmartSentinelEye.EventIngestion.Infrastructure.Ingress;
using SmartSentinelEye.EventIngestion.Infrastructure.Tests.Fakes;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Tests;

public partial class PersistenceLoopHostedServiceTests
{
    private const string Stopping = "Persistence loop stopping (cancellation).";

    public enum LiveTokenCancellation
    {
        AnotherTokenAlreadyCancelled,
        ALinkedTokenTimingOut,
        OurOwnTokenNamedWhileLive,
    }

    public enum ShutdownCancellation
    {
        Bare,
        ThroughALinkedToken,
    }

    // The predicate reads our token, not exception.CancellationToken: each shape defeats one plausible rewrite of it.
    [Theory]
    [InlineData(LiveTokenCancellation.AnotherTokenAlreadyCancelled)]
    [InlineData(LiveTokenCancellation.ALinkedTokenTimingOut)]
    [InlineData(LiveTokenCancellation.OurOwnTokenNamedWhileLive)]
    public async Task An_acknowledgement_cancelled_while_our_token_is_live_is_a_failure_whatever_token_the_exception_carries(
        LiveTokenCancellation shape)
    {
        RecordingLogger<PersistenceLoopHostedService> logger = new();
        ScriptedCompletion cancelled = new(token => CancelAsync(shape, token));
        ScriptedCompletion next = new(_ => Task.CompletedTask);
        Harness harness = new(Delivery("a", cancelled), Delivery("b", next)) { Logger = logger };

        await harness.RunUntilAsync(() => next.Stored == 1, TokenlessTimeout);

        harness.LoopEndedBeforeConditionMet.ShouldBeFalse($"a {shape} cancellation ended the loop");
        next.Stored.ShouldBe(1);
        cancelled.Stored.ShouldBe(1, "a failed acknowledgement is not retried");
        logger.Entries.ShouldContain(entry => IsAcknowledgementWarning(entry));
    }

    // MQTTnet surfaces a socket closed by shutdown as a bare OCE; EF and Npgsql can surface ours through a linked token.
    [Theory]
    [InlineData(ShutdownCancellation.Bare)]
    [InlineData(ShutdownCancellation.ThroughALinkedToken)]
    public async Task Stopping_the_service_mid_acknowledgement_is_a_shutdown_whatever_token_the_cancellation_carries(
        ShutdownCancellation shape)
    {
        RecordingLogger<PersistenceLoopHostedService> logger = new();
        ScriptedCompletion completion = new(token => WaitForShutdownAsync(shape, token));
        Harness harness = new(Delivery("a", completion)) { Logger = logger };

        await harness.RunUntilAsync(() => completion.Stored == 1, TokenlessTimeout);

        harness.ExecuteTask.ShouldNotBeNull().IsCompletedSuccessfully.ShouldBeTrue();
        logger.Entries.ShouldContain(entry => entry.Level == LogLevel.Information && entry.Message == Stopping);
        logger.Entries.ShouldNotContain(entry => IsAcknowledgementWarning(entry));
        completion.Stored.ShouldBe(1);
    }

    [Fact]
    public async Task Stopping_the_service_mid_single_store_after_a_foreign_cancellation_failed_the_batch_is_a_shutdown()
    {
        RecordingLogger<PersistenceLoopHostedService> logger = new();
        RecordingCompletion completion = new();
        Harness harness = new(Delivery("a", completion))
        {
            Logger = logger,
            SaveFailures = [new OperationCanceledException()],
            BlockSaveAttempt = 2,
        };

        await harness.RunUntilAsync(() => harness.Attempts >= 2, TokenlessTimeout);

        harness.ExecuteTask.ShouldNotBeNull().IsCompletedSuccessfully.ShouldBeTrue();
        logger.Entries.ShouldContain(entry => entry.Level == LogLevel.Information && entry.Message == Stopping);
        logger.Entries.ShouldNotContain(entry => entry.Level >= LogLevel.Error);
        logger.Entries.ShouldNotContain(entry => entry.Message.StartsWith("Ingest interrupted", StringComparison.Ordinal));
        harness.Attempts.ShouldBe(2, "the foreign-cancelled batch, then the single the stop interrupted");
        completion.Stored.ShouldBe(0);
        completion.Abandoned.ShouldBe(0);
    }

    [Fact]
    public async Task Stopping_the_service_mid_dead_letter_write_is_a_shutdown_and_releases_nothing()
    {
        RecordingLogger<PersistenceLoopHostedService> logger = new();
        RecordingCompletion completion = new();
        Harness harness = new(Delivery("refused", completion))
        {
            Logger = logger,
            DeclareStrictForMunichPlc = true,
            BlockDeadLetterSaveUntilStopped = true,
        };

        await harness.RunUntilAsync(() => harness.DeadLetters.Count >= 1, TokenlessTimeout);

        harness.ExecuteTask.ShouldNotBeNull().IsCompletedSuccessfully.ShouldBeTrue();
        logger.Entries.ShouldContain(entry => entry.Level == LogLevel.Information && entry.Message == Stopping);
        logger.Entries.ShouldNotContain(entry => entry.Message.StartsWith("Could not record", StringComparison.Ordinal));
        harness.SavedDeadLetters.ShouldBeEmpty();
        completion.Abandoned.ShouldBe(0, "an unrecorded delivery is never released");
    }

    [Fact]
    public async Task Stopping_the_service_during_the_backoff_a_foreign_cancellation_started_ends_the_loop_without_retrying()
    {
        RecordingCompletion completion = new();
        Harness harness = new(Delivery("a", completion))
        {
            SaveFailures = [new InvalidOperationException("scripted persistence failure"), new OperationCanceledException()],
            Window = TimeSpan.FromMinutes(1),
            Backoff = TimeSpan.FromSeconds(30),
        };
        var elapsed = Stopwatch.StartNew();

        await harness.RunUntilAsync(() => harness.Attempts >= 2, TokenlessTimeout);

        elapsed.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(10), "the stop waited out the backoff");
        harness.ExecuteTask.ShouldNotBeNull().IsCompletedSuccessfully.ShouldBeTrue();
        harness.Attempts.ShouldBe(2, "nothing is retried once the service is stopping");
        completion.Stored.ShouldBe(0);
        completion.Abandoned.ShouldBe(0);
    }

    [Fact]
    public async Task A_delivery_whose_acknowledgement_a_foreign_cancellation_failed_is_never_acknowledged_twice()
    {
        RecordingCompletion cancelled = new() { ThrowOnStoredWith = new OperationCanceledException() };
        RecordingCompletion poison = new();
        Harness harness = new(Delivery("a", cancelled), Delivery("poison", poison))
        {
            PoisonPayload = "poison",
            Window = TimeSpan.FromMinutes(1),
        };

        await harness.RunUntilAsync(() => harness.Attempts >= 6, TokenlessTimeout);

        harness.Attempts.ShouldBeGreaterThanOrEqualTo(6, "the loop kept cycling on the poison delivery");
        cancelled.Stored.ShouldBe(1, "a stored delivery is acknowledged once, even when that acknowledgement failed");
        cancelled.Abandoned.ShouldBe(0);
        poison.Stored.ShouldBe(0);
    }

    [Fact]
    public async Task Repeated_foreign_cancellations_back_off_rather_than_retrying_in_a_tight_loop()
    {
        RecordingCompletion completion = new();
        var running = Stopwatch.StartNew();
        Harness harness = new(Delivery("a", completion))
        {
            SaveFailures = [.. Enumerable.Range(0, 10_000).Select(_ => new OperationCanceledException())],
            Window = TimeSpan.FromMinutes(1),
        };

        await harness.RunUntilAsync(() => running.Elapsed >= TimeSpan.FromSeconds(1), TokenlessTimeout);

        // 10 ms doubling to 50 ms allows ~24 attempts in a second; no backoff allows thousands.
        harness.Attempts.ShouldBeInRange(3, 40);
        harness.LoopEndedBeforeConditionMet.ShouldBeFalse();
        completion.Stored.ShouldBe(0);
        completion.Abandoned.ShouldBe(0);
    }

    private static async Task CancelAsync(LiveTokenCancellation shape, CancellationToken ours)
    {
        switch (shape)
        {
            case LiveTokenCancellation.AnotherTokenAlreadyCancelled:
                throw new TaskCanceledException("timed out", null, new CancellationToken(canceled: true));
            case LiveTokenCancellation.ALinkedTokenTimingOut:
                using (var linked = CancellationTokenSource.CreateLinkedTokenSource(ours))
                {
                    linked.CancelAfter(TimeSpan.FromMilliseconds(1));
                    await Task.Delay(Timeout.Infinite, linked.Token);
                }

                break;
            case LiveTokenCancellation.OurOwnTokenNamedWhileLive:
                throw new OperationCanceledException(ours);
        }
    }

    private static async Task WaitForShutdownAsync(ShutdownCancellation shape, CancellationToken ours)
    {
        if (shape == ShutdownCancellation.ThroughALinkedToken)
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ours);
            await Task.Delay(Timeout.Infinite, linked.Token);
            return;
        }

        try
        {
            await Task.Delay(Timeout.Infinite, ours);
        }
        catch (OperationCanceledException)
        {
            throw new OperationCanceledException();
        }
    }

    private sealed class ScriptedCompletion(Func<CancellationToken, Task> acknowledge) : IIngestCompletion
    {
        public int Stored { get; private set; }

        public int Abandoned { get; private set; }

        public async Task StoredAsync(CancellationToken cancellationToken)
        {
            Stored++;
            await acknowledge(cancellationToken);
        }

        public Task AbandonedAsync(CancellationToken cancellationToken)
        {
            Abandoned++;
            return Task.CompletedTask;
        }
    }
}
