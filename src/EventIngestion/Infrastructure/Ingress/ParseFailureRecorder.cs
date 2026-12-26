using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SmartSentinelEye.EventIngestion.Application.Ingress;
using SmartSentinelEye.EventIngestion.Domain.DeadLetter;
using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Ingress;

internal sealed record UnparseableDelivery(
    DeliveryTopic Topic,
    FabIdentifier? Fab,
    RawPayload Payload,
    RejectionReason Reason);

/// <summary>
/// Records an unparseable delivery as a dead letter, then releases it. The
/// first attempt is inline, so dispatch is held for it and never for a retry;
/// a failure is retried in the background because the broker resends an
/// unacknowledged delivery only on reconnect. A delivery is released only on
/// the connection that delivered it.
/// </summary>
internal sealed class ParseFailureRecorder : IDisposable
{
    private readonly IServiceScopeFactory scopeFactory;
    private readonly IngestRetryOptions retry;
    private readonly IClock clock;
    private readonly ILogger logger;
    private readonly CancellationTokenSource stopping = new();

    // Copied once: Token throws once the source is disposed.
    private readonly CancellationToken stoppingToken;

    private readonly ConcurrentDictionary<Task, byte> pending = new();

    // Never disposed: a retry whose write lands after Dispose still takes it.
    private readonly SemaphoreSlim gate = new(1, 1);

    private long generation;

    public ParseFailureRecorder(
        IServiceScopeFactory scopeFactory,
        IngestRetryOptions retry,
        IClock clock,
        ILogger logger)
    {
        this.scopeFactory = scopeFactory;
        this.retry = retry;
        this.clock = clock;
        this.logger = logger;
        stoppingToken = stopping.Token;
    }

    public Task RecordAsync(UnparseableDelivery delivery, IIngestCompletion completion)
    {
        Ensure.That(delivery).IsNotNull();
        Ensure.That(completion).IsNotNull();

        var captured = Volatile.Read(ref generation);

        // Tracked before the write can begin: StopAsync may run the moment the write signals that it started.
        TaskCompletionSource tracked = new();
        var work = FirstAttemptAsync(delivery, completion, captured, tracked.Task);
        Track(work);
        tracked.SetResult();

        return work;
    }

    public long CurrentGeneration => Volatile.Read(ref generation);

    public async Task BeginConnectionAsync(CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            Interlocked.Increment(ref generation);
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task StopAsync()
    {
        await CancelOnceAsync();

        while (true)
        {
            var running = pending.Keys.Where(task => !task.IsCompleted).ToArray();
            if (running.Length == 0)
            {
                return;
            }

            await Task.WhenAll(running);
        }
    }

    public void Dispose()
    {
        if (!stopping.IsCancellationRequested)
        {
            stopping.Cancel();
        }

        stopping.Dispose();
    }

    private async Task CancelOnceAsync()
    {
        if (!stopping.IsCancellationRequested)
        {
            await stopping.CancelAsync();
        }
    }

    private async Task FirstAttemptAsync(
        UnparseableDelivery delivery,
        IIngestCompletion completion,
        long captured,
        Task tracked)
    {
        await tracked;

        try
        {
            await AttemptAsync(delivery, CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.DeadLetterCaptureFailed(ex, delivery.Topic.Value, ex.Message);

            _ = Track(RetryOffDispatchAsync(delivery, completion, captured));
            return;
        }

        await ReleaseAsync(completion, delivery.Topic.Value, captured);
    }

    private Task Track(Task task)
    {
        pending.TryAdd(task, 0);
        _ = task.ContinueWith(
            ended => pending.TryRemove(ended, out _),
            TaskScheduler.Default);
        return task;
    }

    private async Task AttemptAsync(UnparseableDelivery delivery, CancellationToken cancellationToken)
    {
        var (topic, fab, payload, reason) = delivery;

        await using var scope = scopeFactory.CreateAsyncScope();
        var deadLetters = scope.ServiceProvider.GetRequiredService<IDeadLetterRepository>();
        deadLetters.Add(DeadLetter.Capture(
            topic,
            fab,
            payload,
            reason,
            DeadLetterReason.ParseFailure,
            null,
            clock));
        await deadLetters.SaveAsync(cancellationToken);
    }

    // A zero backoff would otherwise run the retry on the dispatch task, which the first attempt holds.
    private async Task RetryOffDispatchAsync(
        UnparseableDelivery delivery,
        IIngestCompletion completion,
        long captured)
    {
        await Task.Yield();
        await RetryAsync(delivery, completion, captured);
    }

    private async Task ReleaseRecordedAsync(
        IIngestCompletion completion,
        string topic,
        int attempts,
        long captured)
    {
        logger.ParseFailureRecordedAfterRetry(topic, attempts);
        await ReleaseAsync(completion, topic, captured);
    }

    private async Task RetryAsync(
        UnparseableDelivery delivery,
        IIngestCompletion completion,
        long captured)
    {
        var topic = delivery.Topic.Value;
        var backoff = retry.InitialBackoff;
        var since = clock.UtcNow;
        var attempts = 1;
        var escalated = false;

        while (true)
        {
            try
            {
                if (!await WakeOnOwnConnectionAsync(backoff, captured, topic))
                {
                    return;
                }

                attempts++;
                await AttemptAsync(delivery, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                logger.ParseFailureUnrecordedAtShutdown(topic);
                return;
            }
            catch (Exception ex)
            {
                escalated = EscalateOnce(escalated, ex, topic, since);
                backoff = TimeSpan.FromTicks(Math.Min(backoff.Ticks * 2, retry.MaximumBackoff.Ticks));
                continue;
            }

            await ReleaseRecordedAsync(completion, topic, attempts, captured);
            return;
        }
    }

    private bool EscalateOnce(bool escalated, Exception exception, string topic, DateTimeOffset since)
    {
        var elapsed = clock.UtcNow - since;
        if (escalated || elapsed < retry.MaximumRetryWindow)
        {
            return escalated;
        }

        logger.ParseFailureStillUnrecorded(exception, topic, elapsed);
        return true;
    }

    private async Task<bool> WakeOnOwnConnectionAsync(TimeSpan backoff, long captured, string topic)
    {
        await Task.Delay(backoff, stoppingToken);
        return !ConnectionEnded(captured, topic);
    }

    private bool ConnectionEnded(long captured, string topic)
    {
        if (Volatile.Read(ref generation) == captured)
        {
            return false;
        }

        logger.ParseFailureConnectionEnded(topic);
        return true;
    }

    private async Task ReleaseAsync(IIngestCompletion completion, string topic, long captured)
    {
        var sent = await SendOnConnectionAsync(
            captured,
            async () =>
            {
                try
                {
                    await completion.AbandonedAsync(CancellationToken.None);
                }
                catch (Exception ex)
                {
                    logger.ParseFailureReleaseFailed(ex, topic);
                }
            });

        if (!sent)
        {
            logger.ParseFailureConnectionEnded(topic);
        }
    }

    /// <summary>
    /// Runs <paramref name="send"/> only while the connection that delivered is still the current one. The gate is
    /// held across it so it goes out, or fails, before the next connection exists. Returns whether it ran.
    /// </summary>
    public async Task<bool> SendOnConnectionAsync(long captured, Func<Task> send)
    {
        await gate.WaitAsync(CancellationToken.None);
        try
        {
            if (Volatile.Read(ref generation) != captured)
            {
                return false;
            }

            await send();
            return true;
        }
        finally
        {
            gate.Release();
        }
    }
}
