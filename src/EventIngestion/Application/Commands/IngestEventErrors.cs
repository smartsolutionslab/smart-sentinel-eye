using System.Net;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.EventIngestion.Application.Commands;

public abstract record IngestEventError(string Code, string Message, HttpStatusCode Status)
    : ApiError(Code, Message, Status)
{
    /// <summary>
    /// The (fab, eventId) pair is already in the events table.
    /// MQTT redelivery on a flaky network is the common cause; the
    /// caller sees a 200 OK (idempotent) and no second
    /// FabEventIngestedV1 fires (spec 006 FR-002).
    /// </summary>
    public sealed record EventAlreadyIngested(Guid Identifier)
        : IngestEventError(
            "EVENT_ALREADY_INGESTED",
            $"Event {Identifier} has already been ingested for this fab.",
            HttpStatusCode.OK);

    /// <summary>
    /// The producer's clock is more than 5 minutes ahead of ours
    /// (spec 006 FR-014). Rejected so out-of-order downstream
    /// processing doesn't get fed nonsense.
    /// </summary>
    public sealed record OccurredAtTooFarInFuture(DateTimeOffset OccurredAt)
        : IngestEventError(
            "EVENT_OCCURRED_AT_TOO_FAR_IN_FUTURE",
            $"occurredAt {OccurredAt:O} is more than 5 minutes in the future; check the source's clock.",
            HttpStatusCode.BadRequest);

    /// <summary>
    /// The event is older than the retention period: usually a source whose clock was reset.
    /// </summary>
    public sealed record OccurredAtTooOld(DateTimeOffset OccurredAt)
        : IngestEventError(
            "EVENT_OCCURRED_AT_TOO_OLD",
            $"occurredAt {OccurredAt:O} is more than 90 days in the past; check the source's clock.",
            HttpStatusCode.BadRequest);

    /// <summary>
    /// The source is declared <c>strict</c> and <c>Kind</c> has no
    /// <c>Registered</c> entry for this fab (spec 269 FR-004, FR-008). Names
    /// all three so a webhook sender can act on it without reading logs, and
    /// stays well under <c>RejectionReason.MaximumLength</c> so the MQTT path
    /// can carry it into a dead letter unmodified.
    /// </summary>
    public sealed record EventTypeNotRegistered(string Fab, string Source, string Kind)
        : IngestEventError(
            "EVENT_TYPE_NOT_REGISTERED",
            $"Event type '{Kind}' is not registered for fab '{Fab}', and source '{Source}' is strict.",
            HttpStatusCode.BadRequest);

    /// <summary>
    /// The source is declared <c>discovery</c> and <c>Kind</c> has no
    /// <c>Registered</c> entry for this fab (spec 317, #2325, FR-005). Held in
    /// <c>dead_letters</c> rather than stored or fanned out (decision 018:
    /// quarantined events are audit-only); answers <c>202 Accepted</c>
    /// (A2) — a 2xx so a webhook sender does not retry, not <c>201</c>
    /// because no resource exists at <c>/events/{id}</c>.
    /// </summary>
    public sealed record EventTypeHeld(string Fab, string Source, string Kind)
        : IngestEventError(
            "EVENT_TYPE_HELD",
            $"Event type '{Kind}' is not registered for fab '{Fab}'; source '{Source}' is discovery, "
                + "so the event is held for review rather than stored.",
            HttpStatusCode.Accepted);
}

/// <summary>
/// Builds a <see cref="IngestEventError"/> as the base rather than the variant.
/// Generics are invariant, so an outcome inferred from a variant does not
/// convert to the Result a handler returns — failure call sites go through
/// here (ADR-0047).
/// </summary>
public static class IngestEventFailures
{
    public static IngestEventError EventAlreadyIngested(Guid identifier) =>
        new IngestEventError.EventAlreadyIngested(identifier);

    public static IngestEventError OccurredAtOutOfRange(DateTimeOffset occurredAt, DateTimeOffset now) =>
        occurredAt > now
            ? new IngestEventError.OccurredAtTooFarInFuture(occurredAt)
            : new IngestEventError.OccurredAtTooOld(occurredAt);

    public static IngestEventError EventTypeNotRegistered(string fab, string source, string kind) =>
        new IngestEventError.EventTypeNotRegistered(fab, source, kind);

    public static IngestEventError EventTypeHeld(string fab, string source, string kind) =>
        new IngestEventError.EventTypeHeld(fab, source, kind);
}
