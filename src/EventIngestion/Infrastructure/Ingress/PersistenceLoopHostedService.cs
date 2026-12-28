using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using SmartSentinelEye.EventIngestion.Application.Commands;
using SmartSentinelEye.EventIngestion.Application.Commands.Handlers;
using SmartSentinelEye.EventIngestion.Application.Ingress;
using SmartSentinelEye.EventIngestion.Domain.DeadLetter;
using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Ingress;

/// <summary>
/// Drains the bounded ingest channel and stores what it finds. Single reader over
/// a FIFO channel, and a device's later events wait behind its failing one, so what
/// one device sent is stored in the order it arrived.
///
/// <para>
/// Since spec 020 nothing is acknowledged before it is stored, so a failure
/// leaves the sender holding its copy and a crash leaves the batch
/// unacknowledged — which is why the in-memory channel is no longer a place
/// events can be lost.
/// </para>
///
/// <para>
/// Every delivery ends in exactly one of three states, and keeping them apart
/// is most of what this class does. <b>Stored</b> is acknowledged.
/// <b>Rejected</b> — a domain rule refuses it and always will — is recorded as
/// a dead letter and then acknowledged, because redelivering it forever helps
/// nobody and dropping it silently is the defect this feature exists to close.
/// <b>Failed</b> is transient: it is carried into the next cycle, and only
/// after the retry window expires does it become Rejected. A fab without storage
/// is Rejected at once: waiting for it would only hold up the other fabs.
/// </para>
///
/// <para>
/// Arrivals and retries are kept in separate passes on purpose. Arrivals go
/// through the batch, which is all-or-nothing; retries go one at a time,
/// because they are the deliveries already known to fail and mixing them into
/// the batch would fail it every cycle and put every healthy event on the slow
/// path for the whole retry window (FR-009, FR-010 — one bad row must not cost
/// the throughput of everything behind it).
/// </para>
/// </summary>
public sealed partial class PersistenceLoopHostedService(
    IIngestChannel channel,
    IServiceScopeFactory scopeFactory,
    IOptions<IngestRetryOptions> retry,
    IngestProgress progress,
    IClock clock,
    ILogger<PersistenceLoopHostedService> logger) : BackgroundService
{
    /// <summary>
    /// How many arrivals are committed together. Large enough that the database
    /// round trip is amortised at the rate this path was sized for (spec 006:
    /// 5 000 events/s), small enough to stay far inside the broker's in-flight
    /// window.
    /// </summary>
    public const int BatchSize = 200;

    /// <summary>
    /// How many failing deliveries may be held before arrivals stop being
    /// taken. Half the broker's in-flight window, so below it healthy arrivals
    /// still flow past what is failing. At the cap no arrivals are taken, healthy
    /// ones included, so one fab's stall pauses every fab until the retry window
    /// ends; the broker queues the rest and the plant is not slowed.
    /// </summary>
    public const int MaximumCarried = 1_000;

    /// <summary>
    /// How many deliveries of one device may wait behind its failing one. Past it the
    /// next retry stores them without it, so that one unstorable event of a busy
    /// device cannot fill <see cref="MaximumCarried"/> and pause every fab.
    /// </summary>
    public const int MaximumWaitingPerDevice = 100;

    /// <summary>
    /// When each delivery was first seen failing, so the bound can be a
    /// duration. Bounded at all because QoS 1 redelivers forever: without a
    /// stopping rule, one permanently unstorable delivery is retried for ever.
    /// </summary>
    private readonly Dictionary<(FabIdentifier Fab, EventIdentifier Identifier), DateTimeOffset> failingSince = [];

    /// <summary>Deliveries still failing, and those waiting behind one of the same device; retried on the next cycle.</summary>
    private readonly List<IngestDelivery> carried = [];

    private TimeSpan backoff;
    private long backoffStarted;
    private int affected;
    private int recovered;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.PersistenceLoopStarted();
        backoff = retry.Value.InitialBackoff;

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                if (!await RunCycleAsync(stoppingToken))
                {
                    return;
                }
            }
        }
        catch (OperationCanceledException ex) when (stoppingToken.IsCancellationRequested)
        {
            // Whatever was in flight is unacknowledged, so the broker still has
            // it. Stopping here costs a redelivery, not an event.
            logger.PersistenceLoopStopping(ex);
        }
    }

    /// <summary>
    /// One pass: retry what is failing, store what has arrived. Returns false
    /// when the channel is closed and there is nothing left to do — without
    /// that the loop would spin at full tilt on a completed channel.
    /// </summary>
    private async Task<bool> RunCycleAsync(CancellationToken cancellationToken)
    {
        List<IngestDelivery> retrying = [];
        IReadOnlyList<IngestDelivery> arrived;
        var arrivalsOnly = false;
        if (carried.Count == 0)
        {
            arrived = await channel.ReadBatchAsync(BatchSize, cancellationToken);
            if (arrived.Count == 0)
            {
                return false;
            }
        }
        else
        {
            arrivalsOnly = await ArrivesDuringBackoffAsync(cancellationToken);
            arrived = carried.Count < MaximumCarried
                ? channel.TakeAvailable(BatchSize)
                : [];

            if (!arrivalsOnly)
            {
                retrying = [.. carried];
                carried.Clear();
            }
        }

        progress.EventsWaiting();
        var free = LineUpBehindFailing(arrived, retrying);

        var stored = 0;
        if (free.Count > 0)
        {
            var troubled = failingSince.Keys.Select(key => key.Fab).ToHashSet();
            foreach (var batch in free.GroupBy(delivery => troubled.Contains(delivery.Envelope.Fab)))
            {
                stored += await StoreArrivalsAsync([.. batch], cancellationToken);
            }
        }

        if (retrying.Count > 0)
        {
            stored += await RetryAsync(retrying, cancellationToken);
        }

        if (carried.Count == 0)
        {
            progress.NothingWaiting();
        }

        NoteProgress(stored, carried.Count, arrivalsOnly);
        return true;
    }

    /// <summary>
    /// Puts each arrival whose device has a delivery failing behind that one, and
    /// returns the others, which nothing holds up.
    /// </summary>
    private List<IngestDelivery> LineUpBehindFailing(
        IReadOnlyList<IngestDelivery> arrived, List<IngestDelivery> retrying)
    {
        var failingDevices = carried.Concat(retrying).Select(DeviceOf).ToHashSet();
        List<IngestDelivery> free = [];
        foreach (var delivery in arrived)
        {
            if (!failingDevices.Contains(DeviceOf(delivery)))
            {
                free.Add(delivery);
            }
            else if (retrying.Count > 0)
            {
                retrying.Add(delivery);
            }
            else
            {
                KeepWaiting(delivery);
            }
        }

        return free;
    }

    /// <summary>
    /// Waits for whichever comes first: something new to store, or the end of the backoff.
    /// Returns true when it is an arrival, and then what is failing keeps waiting.
    /// </summary>
    private async Task<bool> ArrivesDuringBackoffAsync(CancellationToken cancellationToken)
    {
        if (BackoffLeft() == TimeSpan.Zero)
        {
            return false;
        }

        if (carried.Count < MaximumCarried)
        {
            using var untilRetry = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            untilRetry.CancelAfter(BackoffLeft());
            try
            {
                if (await channel.WaitForArrivalAsync(untilRetry.Token))
                {
                    return true;
                }
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return false;
            }
        }

        await Task.Delay(BackoffLeft(), cancellationToken);
        return false;
    }

    private TimeSpan BackoffLeft()
    {
        var left = backoff - Stopwatch.GetElapsedTime(backoffStarted);
        return left > TimeSpan.Zero ? left : TimeSpan.Zero;
    }

    /// <summary>
    /// Stores newly arrived deliveries, as a batch if it will go and one at a
    /// time if it will not.
    ///
    /// <para>
    /// The batch is one existence query and one insert for the lot, because
    /// FR-010 forbids ingest becoming a round trip per event. It is
    /// all-or-nothing, so one row the database refuses fails it — and then the
    /// deliveries are stored individually, which is the only way to find out
    /// which row it was without costing the other 199.
    /// </para>
    /// </summary>
    private async Task<int> StoreArrivalsAsync(
        IReadOnlyList<IngestDelivery> arrived, CancellationToken cancellationToken)
    {
        Option<IngestEventBatchResult> result;
        try
        {
            result = await TryStoreBatchAsync(arrived, cancellationToken);
        }
        catch (Exception ex) when (IsMissingPartition(ex))
        {
            return await StoreWithoutPartitionAsync(arrived, ex, cancellationToken);
        }

        if (!result.HasValue)
        {
            return await RetryAsync(arrived, cancellationToken);
        }

        // A refused envelope is one no rule will ever accept, so it gets the
        // dead letter it is owed rather than an acknowledgement into silence —
        // and now carries the typed reason it was refused for (spec 213).
        //
        // Built by indexer assignment rather than ToDictionary: a duplicate
        // key throws from ToDictionary, and this dictionary feeds an unguarded
        // Option.Value read a few lines down — a throw here would take the
        // whole host down (spec 018), not just drop a row. IngestEventBatchCommandHandler
        // is the only producer today and it already de-duplicates, so this is
        // a tolerance kept rather than a bug being fixed.
        Dictionary<(FabIdentifier Fab, EventIdentifier Identifier), IngestEventError> refused = [];
        foreach (var refusal in result.Value.Refused)
        {
            refused[(refusal.Envelope.Fab, refusal.Envelope.Identifier)] = refusal.Reason;
        }

        var stored = 0;
        foreach (var delivery in arrived)
        {
            var ending = refused.TryGetValue((delivery.Envelope.Fab, delivery.Envelope.Identifier), out var reason)
                ? Ending.Rejected(Because(reason))
                : Ending.Stored;
            if (ending.Outcome == Outcome.Stored)
            {
                stored++;
            }

            await CompleteAsync(delivery, ending, cancellationToken);
        }

        return stored;
    }

    /// <summary>
    /// Finds the fab whose storage is missing by trying each fab's events alone, and
    /// records that fab's events together: one by one they would hold up the other fabs.
    /// </summary>
    private async Task<int> StoreWithoutPartitionAsync(
        IReadOnlyList<IngestDelivery> arrived, Exception missingPartition, CancellationToken cancellationToken)
    {
        IngestDelivery[][] perFab = [.. arrived.GroupBy(delivery => delivery.Envelope.Fab).Select(fab => fab.ToArray())];
        if (perFab.Length > 1)
        {
            var stored = 0;
            foreach (var deliveries in perFab)
            {
                stored += await StoreArrivalsAsync(deliveries, cancellationToken);
            }

            return stored;
        }

        var fab = arrived[0].Envelope.Fab;
        logger.NoStorageForFab(fab, arrived.Count, missingPartition);
        if (!await RecordRejectionsAsync(arrived, NoStorage(fab), cancellationToken))
        {
            return await RetryAsync(arrived, cancellationToken);
        }

        foreach (var delivery in arrived)
        {
            await ReleaseAsync(delivery, Outcome.Rejected, cancellationToken);
        }

        return 0;
    }

    private static RejectionReason NoStorage(FabIdentifier fab) =>
        RejectionReason.From($"not storable: no storage for fab {fab}");

    /// <summary>
    /// Stores deliveries one at a time and gives each its own ending. Behind one that
    /// stays, the rest of its device is not tried, unless too many wait already.
    /// </summary>
    private async Task<int> RetryAsync(
        IReadOnlyList<IngestDelivery> deliveries, CancellationToken cancellationToken)
    {
        var window = retry.Value.MaximumRetryWindow;
        var stored = 0;
        var perDevice = deliveries.CountBy(DeviceOf).ToDictionary();
        HashSet<(FabIdentifier Fab, Source Source, DeviceIdentifier Device)> stuck = [];

        foreach (var delivery in deliveries)
        {
            var device = DeviceOf(delivery);
            if (stuck.Contains(device))
            {
                KeepWaiting(delivery);
                continue;
            }

            var ending = await StoreOneAsync(delivery, cancellationToken);
            if (ending.Outcome == Outcome.Failed && Exhausted(delivery.Envelope, window))
            {
                ending = Ending.Rejected(RejectionReason.From($"not storable after {window} of retrying"));
            }

            if (ending.Outcome == Outcome.Stored)
            {
                stored++;
            }

            var released = await CompleteAsync(delivery, ending, cancellationToken);
            if (!released && perDevice[device] <= MaximumWaitingPerDevice)
            {
                stuck.Add(device);
            }
        }

        return stored;
    }

    /// <summary>
    /// Keeps a delivery behind its device's failing one. Its retry window starts now:
    /// were it to start at its first attempt, events that all fail would each add a
    /// full window to the wait of the next.
    /// </summary>
    private void KeepWaiting(IngestDelivery delivery)
    {
        NoteFailure(delivery.Envelope);
        carried.Add(delivery);
    }

    /// <summary>
    /// Ends a delivery: acknowledged, recorded then acknowledged, or kept.
    /// Returns false when it was kept.
    ///
    /// <para>
    /// Every acknowledgement in this class goes through here, and it is guarded.
    /// Acknowledging an MQTT delivery puts a PUBACK on the wire, which throws
    /// on a dropped connection — and an exception escaping the loop faults the
    /// <see cref="BackgroundService"/>, whose default behaviour stops the host.
    /// That is the defect spec 018 fixed, and a broker blip is exactly the
    /// scenario this feature is built for.
    /// </para>
    /// </summary>
    private async Task<bool> CompleteAsync(
        IngestDelivery delivery, Ending ending, CancellationToken cancellationToken)
    {
        if (ending.Outcome == Outcome.Failed)
        {
            carried.Add(delivery);
            return false;
        }

        if (ending.Outcome == Outcome.Rejected
            && !await RecordRejectionsAsync([delivery], ending.Reason.Value, cancellationToken))
        {
            // Not recorded, so not released. During an outage this write fails
            // for the same reason the event write did, and releasing an
            // unrecorded delivery is the original defect with a bound on it.
            carried.Add(delivery);
            return false;
        }

        await ReleaseAsync(delivery, ending.Outcome, cancellationToken);
        return true;
    }

    private async Task ReleaseAsync(
        IngestDelivery delivery, Outcome outcome, CancellationToken cancellationToken)
    {
        try
        {
            if (outcome == Outcome.Stored)
            {
                NoteRecovery(delivery.Envelope);
                await delivery.Completion.StoredAsync(cancellationToken);
            }
            else
            {
                // Before the release: if that throws, the redelivery must not inherit the used-up window.
                failingSince.Remove(KeyOf(delivery.Envelope));
                await delivery.Completion.AbandonedAsync(cancellationToken);
            }
        }
        catch (Exception ex) when (!IsShutdown(ex, cancellationToken))
        {
            // The sender was not told. It still holds its copy, so the event is
            // safe; what is at risk is a duplicate on redelivery, which the
            // idempotency check absorbs.
            logger.AcknowledgementFailed(delivery.Envelope.Identifier, ex);
        }

        progress.EventReleased();
    }

    /// <summary>
    /// Records deliveries nothing will ever store, so they are never merely gone
    /// (FR-008). Returns whether all of them are now on the record.
    ///
    /// <para>
    /// Reason is always <see cref="DeadLetterReason.Refused"/> here — a
    /// declared discovery pair's hold is written by the handler itself in the
    /// same commit as the batch (spec 317, #2325, plan.md §7); this path only
    /// ever sees a strict refusal or a future-skew rejection, both reached
    /// after the envelope parsed, so the kind is always known.
    /// </para>
    /// </summary>
    private async Task<bool> RecordRejectionsAsync(
        IReadOnlyList<IngestDelivery> deliveries, RejectionReason reason, CancellationToken cancellationToken)
    {
        EventEnvelope[] envelopes = [.. deliveries.Select(delivery => delivery.Envelope)];

        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var deadLetters =
                scope.ServiceProvider.GetRequiredService<IDeadLetterRepository>();

            // A redelivery, or a save that committed and then failed, is already on the record.
            HashSet<(FabIdentifier Fab, EventIdentifier Identifier)> recorded =
                [.. await deadLetters.ExistingAsync([.. envelopes.Select(KeyOf)], cancellationToken)];
            EventEnvelope[] unrecorded = [.. envelopes.Where(envelope => recorded.Add(KeyOf(envelope)))];
            foreach (var envelope in unrecorded)
            {
                deadLetters.Add(Domain.DeadLetter.DeadLetter.Capture(
                    DeliveryTopic.ForEnvelope(envelope.Fab, envelope.Source, envelope.Device),
                    envelope.Fab,
                    RawPayload.From(envelope.Payload.Value),
                    reason,
                    DeadLetterReason.Refused,
                    envelope.Kind,
                    clock,
                    envelope.Identifier));
            }

            if (unrecorded.Length > 0)
            {
                await deadLetters.SaveAsync(cancellationToken);
            }
        }
        catch (Exception ex) when (!IsShutdown(ex, cancellationToken))
        {
            // The honest hole, left open on purpose: when the database is away
            // this write fails for the same reason as the event write. The
            // delivery stays unacknowledged and keeps being retried, which
            // during an outage is exactly right — the escape is for a bad row
            // against a healthy database, not for an outage.
            logger.IngestAbandonFailed(envelopes[0].Identifier, envelopes.Length, ex);
            return false;
        }

        foreach (var envelope in envelopes)
        {
            logger.IngestAbandoned(envelope.Identifier, envelope.Fab, reason);
        }

        return true;
    }

    /// <summary>
    /// Composes the dead-letter reason once, from the typed error already in
    /// hand, rather than fabricating one from a setting (spec 213, issue
    /// #2428).
    ///
    /// <para>
    /// Internal rather than private: <c>EventIngestion.Infrastructure.Tests</c>
    /// already holds an <c>InternalsVisibleTo</c> grant, and a direct unit test
    /// on the 512-character truncation bound below has no other seam to reach
    /// it through.
    /// </para>
    /// </summary>
    internal static RejectionReason Because(IngestEventError error)
    {
        var text = $"{error.Code}: {error.Message}";

        // Every attempt composes the same text, so text the column refuses would
        // keep the delivery retrying forever.
        return RejectionReason.Truncating(text);
    }

    private async Task<Option<IngestEventBatchResult>> TryStoreBatchAsync(
        IReadOnlyList<IngestDelivery> arrived, CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var handler =
                scope.ServiceProvider.GetRequiredService<IngestEventBatchCommandHandler>();

            return Option<IngestEventBatchResult>.Some(await handler.HandleAsync(
                new IngestEventBatchCommand([.. arrived.Select(delivery => delivery.Envelope)]),
                cancellationToken));
        }
        catch (Exception ex) when (!IsShutdown(ex, cancellationToken) && !IsMissingPartition(ex))
        {
            logger.BatchFellBackToSingles(arrived.Count, ex);
            return Option<IngestEventBatchResult>.None;
        }
    }

    private async Task<Ending> StoreOneAsync(
        IngestDelivery delivery, CancellationToken cancellationToken)
    {
        var envelope = delivery.Envelope;
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var handler =
                scope.ServiceProvider.GetRequiredService<IngestEventCommandHandler>();

            var result = await handler
                .HandleAsync(new IngestEventCommand(envelope), cancellationToken);

            if (result.IsSuccess)
            {
                return Ending.Stored;
            }

            logger.IngestFailed(envelope.Identifier, envelope.Source, envelope.Device, result.Error.Code);

            // Already ingested means it IS stored — the redelivery is the
            // idempotency rule working. A hold is also on the record already:
            // the handler itself wrote the one dead letter, in the same
            // commit, before returning this failure (spec 317, #2325,
            // plan.md §7) — a second write here would duplicate it. Anything
            // else is a rule that refused the envelope and will refuse it
            // identically next time, so it is recorded — with the reason
            // already in hand — rather than acknowledged into silence.
            return result.Error is IngestEventError.EventAlreadyIngested or IngestEventError.EventTypeHeld
                ? Ending.Stored
                : Ending.Rejected(Because(result.Error));
        }
        catch (Exception ex) when (!IsShutdown(ex, cancellationToken))
        {
            NoteFailure(envelope);
            if (IsMissingPartition(ex))
            {
                logger.NoStorageForFab(envelope.Fab, 1, ex);
                return Ending.Rejected(NoStorage(envelope.Fab));
            }

            logger.IngestDispatchFaulted(envelope.Identifier, envelope.Fab, ex);
            return Ending.Failed;
        }
    }

    /// <summary>
    /// FR-006. An interruption and its recovery are both recorded with how many
    /// events they covered, because a recovery nobody can see afterwards is
    /// indistinguishable from a loss.
    ///
    /// <para>
    /// The backoff grows only while <b>nothing at all</b> is landing. A cycle
    /// that stored something is evidence that storage works and the failure is
    /// specific to particular deliveries, so waiting longer would punish the
    /// healthy traffic for the sake of one bad row.
    /// </para>
    /// </summary>
    private void NoteProgress(int stored, int failed, bool arrivalsOnly)
    {
        var options = retry.Value;

        if (failed > 0 && affected == 0)
        {
            affected = failed;
            logger.IngestInterrupted(failed);
        }

        if (stored > 0)
        {
            backoff = options.InitialBackoff;
        }
        else if (failed > 0 && !arrivalsOnly)
        {
            backoff = TimeSpan.FromTicks(Math.Min(backoff.Ticks * 2, options.MaximumBackoff.Ticks));
        }

        if (!arrivalsOnly)
        {
            backoffStarted = Stopwatch.GetTimestamp();
        }

        if (carried.Count == 0 && affected > 0)
        {
            // What actually came back, not what was affected. An interruption
            // can also end by the last delivery being abandoned, and calling
            // that a recovery would report the loss this feature exists to
            // stop as a success. Abandonment has its own line.
            if (recovered > 0)
            {
                logger.IngestRecovered(recovered);
            }

            affected = 0;
            recovered = 0;
        }
    }

    /// <summary>
    /// This delivery stored. If it had been failing, that is a recovery and is
    /// counted as one — separately from the interruption's own total, because a
    /// delivery can also leave the interruption by being abandoned, and
    /// reporting those as recovered would be the loss this feature exists to
    /// stop, reported as a success.
    /// </summary>
    private void NoteRecovery(EventEnvelope envelope)
    {
        if (failingSince.Remove(KeyOf(envelope)))
        {
            recovered++;
        }
    }

    /// <summary>
    /// Notes when this event first started failing. In memory and reset on
    /// restart, deliberately: persisting it would mean a durable write per
    /// failed attempt, on the path that is failing because writes are failing.
    /// A restart costs the delivery a fresh window, which during an outage is
    /// the right answer anyway.
    /// </summary>
    private void NoteFailure(EventEnvelope envelope) => failingSince.TryAdd(KeyOf(envelope), clock.UtcNow);

    // An identifier is unique within a fab only.
    private static (FabIdentifier Fab, EventIdentifier Identifier) KeyOf(EventEnvelope envelope) =>
        (envelope.Fab, envelope.Identifier);

    private static (FabIdentifier Fab, Source Source, DeviceIdentifier Device) DeviceOf(IngestDelivery delivery) =>
        (delivery.Envelope.Fab, delivery.Envelope.Source, delivery.Envelope.Device);

    private bool Exhausted(EventEnvelope envelope, TimeSpan window) =>
        failingSince.TryGetValue(KeyOf(envelope), out var since)
        && clock.UtcNow - since >= window;

    /// <summary>
    /// Whether this is Postgres refusing the row because no partition covers its
    /// fab (spec 019 FR-008).
    ///
    /// <para>
    /// Unwrapped rather than matched directly: the insert goes through EF, which
    /// wraps every provider exception in <see cref="DbUpdateException"/>. A
    /// <c>catch (PostgresException)</c> never fires — it was written that way
    /// first, and the envelope got the same "something faulted" line this exists
    /// to replace.
    /// </para>
    /// </summary>
    private static bool IsMissingPartition(Exception exception) => exception switch
    {
        PostgresException postgres => postgres.SqlState == PostgresErrorCodes.CheckViolation,
        DbUpdateException { InnerException: PostgresException inner } =>
            inner.SqlState == PostgresErrorCodes.CheckViolation,
        _ => false,
    };

    // The exception's type does not say whose cancellation it is (MQTTnet throws a bare one when a PUBACK's socket dies); only our token being cancelled means shutdown.
    private static bool IsShutdown(Exception exception, CancellationToken cancellationToken) =>
        exception is OperationCanceledException && cancellationToken.IsCancellationRequested;
}
