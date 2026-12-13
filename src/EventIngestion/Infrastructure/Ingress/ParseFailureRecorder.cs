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
/// first attempt is inline; a failure is retried in the background so the
/// MQTT dispatch task is never held, because the broker resends an
/// unacknowledged delivery only on reconnect.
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

    public async Task RecordAsync(UnparseableDelivery delivery, IIngestCompletion completion)
    {
        Ensure.That(delivery).IsNotNull();
        Ensure.That(completion).IsNotNull();

        try
        {
            await AttemptAsync(delivery, CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.DeadLetterCaptureFailed(ex, delivery.Topic.Value, ex.Message);

            var task = RetryAsync(delivery, completion);
            pending.TryAdd(task, 0);
            _ = task.ContinueWith(
                ended => pending.TryRemove(ended, out _),
                TaskScheduler.Default);
            return;
        }

        await completion.AbandonedAsync(CancellationToken.None);
    }

    public Task BeginConnectionAsync(CancellationToken cancellationToken)
    {
        _ = (pending, cancellationToken);
        throw new NotImplementedException();
    }

    public async Task StopAsync()
    {
        await CancelOnceAsync();
        await Task.WhenAll(pending.Keys);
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

    private async Task RetryAsync(UnparseableDelivery delivery, IIngestCompletion completion)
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
                await Task.Delay(backoff, stoppingToken);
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

            await ReleaseAsync(completion, topic, attempts);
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

    private async Task ReleaseAsync(IIngestCompletion completion, string topic, int attempts)
    {
        logger.ParseFailureRecordedAfterRetry(topic, attempts);

        try
        {
            await completion.AbandonedAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.ParseFailureReleaseFailed(ex, topic);
        }
    }
}
