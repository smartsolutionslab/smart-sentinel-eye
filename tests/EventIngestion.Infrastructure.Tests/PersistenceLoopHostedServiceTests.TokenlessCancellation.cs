using Microsoft.Extensions.Logging;
using SmartSentinelEye.EventIngestion.Domain.DeadLetter;
using SmartSentinelEye.EventIngestion.Infrastructure.Ingress;
using SmartSentinelEye.EventIngestion.Infrastructure.Tests.Fakes;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Tests;

public partial class PersistenceLoopHostedServiceTests
{
    private static readonly TimeSpan TokenlessTimeout = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task An_acknowledgement_cancelled_by_no_token_of_ours_does_not_take_the_loop_down()
    {
        RecordingCompletion cancelled = new() { ThrowOnStoredWith = new OperationCanceledException() };
        RecordingCompletion next = new();
        Harness harness = new(Delivery("a", cancelled), Delivery("b", next));

        await harness.RunUntilAsync(() => next.Stored == 1, TokenlessTimeout);

        next.Stored.ShouldBe(1, "the loop stopped at the first acknowledgement a foreign cancellation failed");
        harness.LoopEndedBeforeConditionMet.ShouldBeFalse("a cancellation that is not ours ended the loop");
    }

    [Fact]
    public async Task A_batch_store_cancelled_by_no_token_of_ours_falls_back_to_storing_one_at_a_time()
    {
        RecordingCompletion completion = new();
        Harness harness = new(Delivery("a", completion))
        {
            SaveFailures = [new OperationCanceledException()],
        };

        await harness.RunUntilAsync(() => completion.Stored == 1, TokenlessTimeout);

        completion.Stored.ShouldBe(1);
        harness.Attempts.ShouldBe(2, "the failed batch, then the one-at-a-time store that landed");
    }

    [Fact]
    public async Task A_single_store_cancelled_by_no_token_of_ours_is_retried_like_any_transient_failure()
    {
        RecordingCompletion completion = new();
        Harness harness = new(Delivery("a", completion))
        {
            SaveFailures = [new InvalidOperationException("scripted persistence failure"), new OperationCanceledException()],
            // Long, so abandonment cannot be what satisfies the wait.
            Window = TimeSpan.FromMinutes(1),
        };

        await harness.RunUntilAsync(() => completion.Stored == 1, TokenlessTimeout);

        completion.Stored.ShouldBe(1);
        completion.Abandoned.ShouldBe(0);
        harness.Attempts.ShouldBe(3, "the batch, the single that was cancelled, then the retry that landed");
    }

    [Fact]
    public async Task A_dead_letter_write_cancelled_by_no_token_of_ours_keeps_the_delivery_until_it_is_recorded()
    {
        RecordingCompletion completion = new();
        Harness harness = new(Delivery("refused", completion))
        {
            DeclareStrictForMunichPlc = true,
            DeadLetterSaveFailures = [new OperationCanceledException()],
        };

        await harness.RunUntilAsync(() => completion.Abandoned >= 1, TokenlessTimeout);

        completion.Abandoned.ShouldBe(1, "the delivery is released exactly once, after it is on the record");
        var recorded = harness.SavedDeadLetters.ShouldHaveSingleItem();
        recorded.Reason.ShouldBe(DeadLetterReason.Refused);
    }

    [Fact]
    public async Task Stopping_the_service_mid_acknowledgement_still_ends_the_loop_as_a_shutdown()
    {
        RecordingCompletion completion = new() { WaitUntilStopped = true };
        RecordingLogger<PersistenceLoopHostedService> logger = new();
        Harness harness = new(Delivery("a", completion)) { Logger = logger };

        await harness.RunUntilAsync(() => completion.Stored == 1, TokenlessTimeout);

        harness.ExecuteTask.ShouldNotBeNull().IsCompletedSuccessfully.ShouldBeTrue();
        logger.Entries.ShouldContain(entry =>
            entry.Level == LogLevel.Information && entry.Message == "Persistence loop stopping (cancellation).");
        logger.Entries.ShouldNotContain(entry =>
            entry.Level == LogLevel.Warning && entry.Message.StartsWith("Could not acknowledge", StringComparison.Ordinal));
        completion.Stored.ShouldBe(1, "a shutdown is not a failed acknowledgement, so it is not retried");
    }

    [Fact]
    public async Task Stopping_the_service_mid_batch_store_is_a_shutdown_not_a_store_failure()
    {
        RecordingCompletion completion = new();
        RecordingLogger<PersistenceLoopHostedService> logger = new();
        Harness harness = new(Delivery("a", completion)) { Logger = logger, BlockSaveUntilStopped = true };

        await harness.RunUntilAsync(() => harness.Attempts >= 1, TokenlessTimeout);

        harness.ExecuteTask.ShouldNotBeNull().IsCompletedSuccessfully.ShouldBeTrue();
        logger.Entries.ShouldContain(entry =>
            entry.Level == LogLevel.Information && entry.Message == "Persistence loop stopping (cancellation).");
        logger.Entries.ShouldNotContain(entry => entry.Message.Contains("could not be stored together", StringComparison.Ordinal));
        logger.Entries.ShouldNotContain(entry => entry.Level >= LogLevel.Error);
        harness.Attempts.ShouldBe(1, "a shutdown does not fall back to storing one at a time");
    }

    [Fact]
    public async Task A_cancelled_acknowledgement_no_token_of_ours_raised_is_logged_as_a_failed_acknowledgement()
    {
        RecordingLogger<PersistenceLoopHostedService> logger = new();
        RecordingCompletion cancelled = new() { ThrowOnStoredWith = new OperationCanceledException() };
        Harness harness = new(Delivery("a", cancelled)) { Logger = logger };

        await harness.RunUntilAsync(() => logger.Entries.Any(IsAcknowledgementWarning), TokenlessTimeout);

        logger.Entries.ShouldContain(entry => IsAcknowledgementWarning(entry));
    }

    [Fact]
    public async Task A_batch_store_cancelled_by_no_token_of_ours_is_logged_as_a_fallback()
    {
        RecordingLogger<PersistenceLoopHostedService> logger = new();
        RecordingCompletion completion = new();
        Harness harness = new(Delivery("a", completion))
        {
            Logger = logger,
            SaveFailures = [new OperationCanceledException()],
        };

        await harness.RunUntilAsync(() => completion.Stored == 1, TokenlessTimeout);

        logger.Entries.ShouldContain(entry =>
            entry.Message.Contains("could not be stored together", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_single_store_cancelled_by_no_token_of_ours_is_logged_as_a_faulted_dispatch()
    {
        RecordingLogger<PersistenceLoopHostedService> logger = new();
        RecordingCompletion completion = new();
        Harness harness = new(Delivery("a", completion))
        {
            Logger = logger,
            SaveFailures = [new InvalidOperationException("scripted persistence failure"), new OperationCanceledException()],
            Window = TimeSpan.FromMinutes(1),
        };

        await harness.RunUntilAsync(() => completion.Stored == 1, TokenlessTimeout);

        logger.Entries.Count(entry =>
            entry.Level == LogLevel.Error
            && entry.Message.StartsWith("Ingest dispatch faulted", StringComparison.Ordinal))
            .ShouldBe(1, "the cancelled single store is a failure like any other");
    }

    [Fact]
    public async Task A_dead_letter_write_cancelled_by_no_token_of_ours_is_logged_as_a_failed_record()
    {
        RecordingLogger<PersistenceLoopHostedService> logger = new();
        RecordingCompletion completion = new();
        Harness harness = new(Delivery("refused", completion))
        {
            Logger = logger,
            DeclareStrictForMunichPlc = true,
            DeadLetterSaveFailures = [new OperationCanceledException()],
        };

        await harness.RunUntilAsync(() => completion.Abandoned >= 1, TokenlessTimeout);

        logger.Entries.ShouldContain(entry =>
            entry.Level == LogLevel.Error
            && entry.Message.StartsWith("Could not record", StringComparison.Ordinal));
    }

    private static bool IsAcknowledgementWarning((LogLevel Level, string Message) entry) =>
        entry.Level == LogLevel.Warning
        && entry.Message.StartsWith("Could not acknowledge", StringComparison.Ordinal);
}
