using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.Shared.Kernel.Primitives;

namespace SmartSentinelEye.ServiceDefaults.Idempotency;

/// <summary>
/// The reservation a <see cref="IIdempotencyStore.BeginAsync"/> claim won —
/// the only thing entitled to complete or release it (#2491).
///
/// <para>
/// <b>Uniqueness rests on two facts elsewhere, not on anything this type
/// enforces itself.</b> Every successful claim writes <c>reserved_at =
/// NOW()</c> — the first insert and a reclaiming conflict action alike — so
/// <see cref="ReservedAt"/> changes on every takeover and cannot collide with
/// the value the previous holder saw. If either stops being true —
/// <c>reserved_at</c> stops being stamped by every claim, or
/// <see cref="IdempotencyReclamation.StaleAfter"/> shrinks below the
/// resolution a reclaim and its predecessor's read can land in — the fence
/// this record carries is unsound and this comment is the place that would
/// need correcting.
/// </para>
/// </summary>
public sealed record IdempotencyClaim(IdempotencyScope Scope, DateTime ReservedAt);

/// <summary>An earlier attempt holds the key and has not finished yet.</summary>
public sealed record IdempotencyInProgress;

/// <summary>
/// The key is bound to a different request: its fab or fingerprint differs, whether that attempt has finished or not.
/// </summary>
public sealed record IdempotencyKeyReused;

/// <summary>
/// The result of claiming a key: a claim to do the work under, the finished answer to replay, or why neither.
/// </summary>
public union IdempotencyReservation(IdempotencyClaim, IdempotentReplay, IdempotencyInProgress, IdempotencyKeyReused)
{
    public static IdempotencyReservation ReservedAs(IdempotencyClaim claim) => claim;

    public static IdempotencyReservation InProgress { get; } = new IdempotencyInProgress();

    public static IdempotencyReservation CompletedWith(Guid resourceIdentifier) =>
        CompletedWith(resourceIdentifier, Option<AggregateVersion>.None);

    public static IdempotencyReservation CompletedWith(Guid resourceIdentifier, Option<AggregateVersion> version) =>
        new IdempotentReplay(resourceIdentifier, version);

    public static IdempotencyReservation Mismatched { get; } = new IdempotencyKeyReused();
}

/// <summary>
/// Per-context durable record of which idempotency keys have been claimed
/// (ADR-0142). Implemented against each context's own schema, like the
/// Wolverine outbox and <c>variable_value_request_dedup</c> — there is no shared
/// database to put it in.
///
/// <para>
/// <b>Reserve then complete, rather than insert-if-absent.</b> A single
/// <c>INSERT ... ON CONFLICT DO NOTHING</c> answers "has this key been seen",
/// which is enough for message dedup and not enough here: the retry that
/// motivates the whole mechanism arrives <i>while the first attempt is still
/// running</i>, because being slow is why it was retried. A store that cannot
/// tell in-progress from completed replays nothing in exactly that window.
/// </para>
///
/// <para>
/// Nothing sensitive is stored. The row holds the scope and the created
/// resource's identifier — never a response body, never a secret. A replay
/// rebuilds its answer from the identifier.
/// </para>
/// </summary>
public interface IIdempotencyStore
{
    /// <summary>
    /// Claims <paramref name="scope"/> atomically, reporting whether this caller
    /// won the claim, is racing an unfinished attempt, or is repeating a
    /// finished one.
    /// </summary>
    Task<IdempotencyReservation> BeginAsync(IdempotencyScope scope, CancellationToken cancellationToken);

    /// <summary>
    /// Records the identifier the work produced, turning a reservation into a
    /// replayable answer. A no-op if <paramref name="claim"/> is no longer the
    /// row's current holder — reclaimed by another caller, or swept — so a late
    /// call from an overtaken attempt cannot overwrite the new holder's answer
    /// (#2491).
    /// </summary>
    Task CompleteAsync(IdempotencyClaim claim, Guid resourceIdentifier, CancellationToken cancellationToken);

    /// <summary>
    /// Spec 454 - as above, and records the version the answer carried in the same
    /// fenced write, so a replay can tell the resource has since changed.
    /// </summary>
    Task CompleteAsync(
        IdempotencyClaim claim,
        Guid resourceIdentifier,
        AggregateVersion version,
        CancellationToken cancellationToken);

    /// <summary>
    /// Drops an unfinished reservation so a later attempt can retry.
    ///
    /// <para>
    /// Without this a request that failed or was cancelled would wedge its key
    /// as permanently in-progress, and every retry — the thing the mechanism
    /// exists to serve — would be refused for as long as the row survived.
    /// </para>
    ///
    /// <para>
    /// A no-op if <paramref name="claim"/> is no longer the row's current
    /// holder, for the same reason as <see cref="CompleteAsync"/>: a late
    /// release from an overtaken attempt must not delete the new holder's live
    /// reservation (#2491).
    /// </para>
    /// </summary>
    Task ReleaseAsync(IdempotencyClaim claim, CancellationToken cancellationToken);
}
