using Microsoft.Extensions.Logging;
using SmartSentinelEye.EventIngestion.Application.Ingress;
using SmartSentinelEye.EventIngestion.Domain.DeadLetter;
using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.Shared.Kernel;
using EventAggregate = SmartSentinelEye.EventIngestion.Domain.Event.Event;

namespace SmartSentinelEye.EventIngestion.Application.Commands.Handlers;

/// <summary>
/// The batched write behind the broker ingress (spec 020 FR-010). Same three
/// steps as <see cref="IngestEventCommandHandler"/> — is it already here, build
/// it, store it — taken once for the whole batch rather than once per event.
///
/// <para>
/// Deliberately <b>not</b> an <c>ICommandHandler&lt;,&gt;</c>: nothing dispatches
/// it, the persistence loop calls it directly, and giving it the interface would
/// advertise a general batch-ingest capability that the HTTP paths must not use.
/// They store one event and answer for it (FR-001), which is the opposite trade.
/// </para>
///
/// <para>
/// All-or-nothing on purpose. One envelope the database refuses fails the whole
/// insert, and the caller falls back to storing them one at a time — which is
/// where FR-009 is kept. Salvaging the batch here would mean guessing which row
/// Postgres objected to.
/// </para>
///
/// <para>
/// Since spec 317 (#2325) a held envelope — a declared discovery pair's
/// unregistered kind — is captured via <see cref="deadLetters"/> in the same
/// commit as the batch's stored events, and is <b>not</b> reported in
/// <see cref="IngestEventBatchResult.Refused"/>: it is on the record, just not
/// as an event (decision 018, plan.md §6.3).
/// </para>
/// </summary>
public sealed class IngestEventBatchCommandHandler(
    IEventRepository events,
    IDeadLetterRepository deadLetters,
    IClock clock,
    EventTypeAdmission admission,
    ILogger<IngestEventBatchCommandHandler> logger)
{
    /// <summary>
    /// Stores what needs storing, and says which envelopes a domain rule
    /// refused.
    ///
    /// <para>
    /// The refusals are reported rather than folded into the success, because
    /// the caller owes them a dead letter before it releases the sender's copy
    /// (FR-008). Returning "all of them, acknowledge away" was the first
    /// version and it discarded a future-skewed event with nothing but a
    /// warning — the silent loss this feature exists to close, on its own fast
    /// path.
    /// </para>
    /// </summary>
    public async Task<IngestEventBatchResult> HandleAsync(
        IngestEventBatchCommand command, CancellationToken cancellationToken)
    {
        Ensure.That(command).IsNotNull();

        var envelopes = command.Envelopes;
        if (envelopes.Count == 0)
        {
            return new IngestEventBatchResult([]);
        }

        // FR-002, once for the batch. Redelivery became the ordinary way an
        // interruption ends with spec 020, so this is the common case now and
        // not an edge one.
        var already = await events.ExistingAsync(
            [.. envelopes.Select(envelope => (envelope.Fab, envelope.Identifier))],
            cancellationToken);

        // Spec 269 FR-006 / spec 317 FR-006: one assessment for the whole
        // batch, before the build loop — never one query per event.
        var verdicts = await admission.AssessAsync(envelopes, cancellationToken);

        // Seeded with what is already stored, then grown as the batch is built,
        // so one check answers both "already here" and "already in this batch",
        // per (fab, identifier). Within a batch it is the only thing that stops a
        // duplicate being stored twice: no database index rejects one.
        // Held envelopes are looked up separately: they are on the record as dead letters, not as events.
        // Only holds, because a refused envelope must still be reported as refused.
        var held = await deadLetters.ExistingAsync(
            [.. envelopes.Where(verdicts.Holds).Select(envelope => (envelope.Fab, envelope.Identifier))],
            cancellationToken);
        HashSet<(FabIdentifier Fab, EventIdentifier Identifier)> seen = [.. already, .. held];
        Dictionary<Source, long> storedBySource = [];
        var refused = StoreOrRefuse(envelopes, verdicts, seen, storedBySource);

        // Events and held rows commit together — one SaveAsync, so a held
        // envelope is on the record in the same transaction as the batch's
        // stored events (spec 317 plan.md §6.3). Both repositories resolve the
        // same scoped DbContext, so this one call flushes both.
        await events.SaveAsync(cancellationToken);

        RecordVolume(storedBySource);
        return new IngestEventBatchResult(refused);
    }

    /// <summary>
    /// One pass over the batch: skips what <paramref name="seen"/> already
    /// names, adds what builds to <see cref="events"/> and tallies it by
    /// source, captures what a declared discovery pair holds to
    /// <see cref="deadLetters"/>, and collects the rest as refusals.
    /// </summary>
    private List<RefusedEnvelope> StoreOrRefuse(
        IReadOnlyList<EventEnvelope> envelopes,
        EventTypeVerdicts verdicts,
        HashSet<(FabIdentifier Fab, EventIdentifier Identifier)> seen,
        Dictionary<Source, long> storedBySource)
    {
        List<RefusedEnvelope> refused = [];

        foreach (var envelope in envelopes)
        {
            if (!seen.Add((envelope.Fab, envelope.Identifier)))
            {
                logger.IdempotentReDelivery(envelope.Identifier, envelope.Fab);
                continue;
            }

            var built = Build(envelope, verdicts);
            if (!built.IsSuccess)
            {
                refused.Add(new RefusedEnvelope(envelope, built.Error));
                continue;
            }

            // Spec 317 FR-005: future skew and a strict refusal (both inside
            // Build, above) outrank a hold — checked only once the envelope
            // has otherwise built cleanly.
            if (verdicts.Holds(envelope))
            {
                Hold(envelope);
                continue;
            }

            events.Add(built.Value);
            storedBySource[envelope.Source] = storedBySource.GetValueOrDefault(envelope.Source) + 1;
        }

        return refused;
    }

    /// <summary>
    /// Captures a held envelope (spec 317, #2325, FR-005) — audit-only, never
    /// stored as an event and never counted in <see cref="RefusedEnvelope"/>
    /// (decision 018).
    /// </summary>
    private void Hold(EventEnvelope envelope)
    {
        logger.UnregisteredEventTypeHeld(envelope.Identifier, envelope.Fab, envelope.Source, envelope.Kind);

        IngestEventError.EventTypeHeld error = new(
            envelope.Fab.Value, envelope.Source.Value, envelope.Kind.Value);

        deadLetters.Add(DeadLetter.Capture(
            DeliveryTopic.ForEnvelope(envelope.Fab, envelope.Source, envelope.Device),
            envelope.Fab,
            RawPayload.From(envelope.Payload.Value),
            RejectionReason.From($"{error.Code}: {error.Message}"),
            DeadLetterReason.UnknownEventType,
            envelope.Kind,
            clock,
            envelope.Identifier));
    }

    /// <summary>
    /// Counts what the commit actually stored (spec 103 FR-005/FR-006), one
    /// measurement per source rather than one per envelope.
    ///
    /// <para>
    /// Called only after <c>SaveAsync</c> has returned. The insert is
    /// all-or-nothing, so a throwing save must contribute nothing before the
    /// caller retries the same envelopes one at a time — and spec 020 made that
    /// retry the ordinary way an interruption ends, so counting during the build
    /// loop would inflate the common case rather than an edge one.
    /// </para>
    ///
    /// <para>
    /// Grouped by the envelope's own source because a drained batch routinely
    /// mixes <c>plc</c> and <c>inference</c>; folding them into one bucket would
    /// need an <c>mqtt</c> token <see cref="Source"/> does not have.
    /// </para>
    /// </summary>
    private static void RecordVolume(Dictionary<Source, long> storedBySource)
    {
        foreach ((var source, var stored) in storedBySource)
        {
            IngestVolume.Record(source, stored);
        }
    }

    /// <summary>
    /// Builds the aggregate, or the reason it cannot be built. Two rules can
    /// fail it: the future-skew rule (spec 006 FR-014) and, since spec 269, a
    /// strict source's admission verdict — future skew outranks the verdict
    /// (FR-007), the same precedence as the single-event handler. The
    /// caller checks a hold only once this succeeds, so future skew and a
    /// strict refusal both outrank a hold too (spec 317 FR-005).
    /// </summary>
    private Result<EventAggregate, IngestEventError> Build(EventEnvelope envelope, EventTypeVerdicts verdicts)
    {
        EventAggregate @event;
        try
        {
            @event = EventAggregate.Ingest(
                envelope.Identifier,
                envelope.Fab,
                envelope.Source,
                envelope.Device,
                envelope.Kind,
                envelope.OccurredAt,
                envelope.Payload,
                clock);
        }
        catch (ArgumentException)
        {
            var outOfRange = IngestEventFailures.OccurredAtOutOfRange(envelope.OccurredAt.Value, clock.UtcNow);
            logger.BatchEnvelopeRejected(envelope.Identifier, envelope.Source, envelope.Device, outOfRange.Code);
            return Failure(outOfRange);
        }

        // Spec 269 FR-007: future skew (above) outranks the admission
        // verdict — the same precedence as the single-event handler.
        if (verdicts.Refuses(envelope))
        {
            var refused = IngestEventFailures.EventTypeNotRegistered(
                envelope.Fab.Value, envelope.Source.Value, envelope.Kind.Value);
            logger.BatchEnvelopeRejected(envelope.Identifier, envelope.Source, envelope.Device, refused.Code);
            return Failure(refused);
        }

        return Success(@event);
    }
}
