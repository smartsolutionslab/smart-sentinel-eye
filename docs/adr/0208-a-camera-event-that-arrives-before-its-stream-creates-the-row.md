# ADR-0208: A camera event that arrives before its stream exists creates the stream row

**Status:** **Accepted** by the owner on 2026-12-27 (issue 3434), over the alternatives below.
**Date:** 2026-12-27
**Amended:** 2026-12-28 by the owner: a registration that loses the insert is retried too (Decision 4)
**Amends:** ADR-0182 and ADR-0196 (one more exception on the two retry chains they already name, and a retry for the
registration chain they left without one)
**Relates to:** ADR-0073, ADR-0088, ADR-0179, ADR-0184, ADR-0185, ADR-0189, ADR-0199; specs 016, 309, 318, 385, 403, 504 and 526

## Context

StreamDistribution receives each camera event type on its own queue (ADR-0088), so nothing orders a registration
before a later retirement or address change of the same camera. When no stream row exists yet, both later events are
acknowledged and dropped. A registration handled afterwards creates a live stream for a retired camera, or one at the
old address.

Two routes lead there: a backlog on the registration queue, and a registration that failed before its save and is
replayed from the error queue, which keeps it for 14 days (ADR-0189).

Nothing corrects it. The sweep restores MediaMTX from the database, and the database is wrong. The WHEP hook refuses
only a stream the database calls retired (ADR-0199).

It was first established by reading the code, then reproduced on a running stack
(`specs/536-a-camera-event-that-arrives-first-is-remembered/verification.md`). Whether it has happened in operation is
unknown.

## Decision

**1. A retirement or an address change that finds no stream row creates it.** The row then exists before the late
registration, which already handles an existing row: it adds no path for a retired stream, and uses the row's own
address for a live one (specs 309 and 526).

- **Address change:** the stream is provisioned at the new address, and the change's time and camera version are
  recorded, so an older change arriving later is still refused.
- **Retirement:** the stream is provisioned and retired in one save. It is never live in the database.

The fab comes from the event. It is stated by CameraCatalog, not guessed, so spec 016 FR-004 holds. `Provisioning.By`
records the operator who caused the event that created the row.

**2. `CameraRetiredV1` gains an optional `Url`,** the camera's address at retirement. A stream cannot exist without a
source, and this keeps that invariant. The field is additive, so the version stays V1 (ADR-0073). The audit copy
stores its origin only. The outbox copy meets ADR-0185 decision 4, because the camera row in the same database holds
the same address.

**3. The retirement and address-change chains also retry a lost insert.** If the registration inserts the row first,
the unique index on the camera rejects the other insert. The retry uses the existing ladder (100 ms, 500 ms, 2 s) and
matches only a unique violation on the `streams` table. It is safe because the failed insert wrote nothing, and the
next attempt loads the row and follows the path ADR-0182 or ADR-0196 already covers.

**4. The registration chain retries a lost insert, and nothing else** (added 2026-12-28). It uses the same ladder and
the same match. The next attempt finds the later event's row and handles it like any existing one: it adds the path at
the row's own address, or none for a retired stream.

As accepted on 2026-12-27, `CameraRegisteredV1` got no retry, because the row already holds the newer state. The state
is right, but the message went to the error queue, so readiness turned Degraded (ADR-0189) with nothing wrong. That
probably also explains three CI failures of `DeadLetterDepthReadinessTests` on 2026-12-27. A lost concurrency race and every other failure of a
registration still go to the error queue on the first attempt.

Latency budget: **N/A.** This is control-plane work off every §IV leg.

## Consequences

- **Positive:** the order of arrival no longer decides whether a retired camera streams, or from which address.
- **Positive:** a registration that fails before its save could now be retried safely (spec 526, R1). That is a
  separate change.
- **Neutral:** an address change can now give a stream to a camera that never got one, for example because its
  registration was refused.
- **Neutral:** a retirement that creates its row announces `StreamHealthChangedV1` from Provisioning to Retired, as it
  would have in the normal order.
- **Negative:** one more message carries a full camera address, also in the error queue for up to 14 days.
- **Neutral:** a registration that loses the insert is handled again up to three times, within 2.6 s of delay. If it
  still fails, it goes to the error queue as before (Decision 4).
- **Residual:** a retirement published before this change has no `Url` and is still dropped when no row exists.
- **Residual:** an address StreamDistribution refuses cannot create a row, so that event is still not remembered.
- **Residual:** rows that are already wrong are not repaired.

## Alternatives considered

- **One ordered queue for camera events.** Departs from ADR-0088 and does not cover a late replay.
- **A periodic reconcile against CameraCatalog.** Would also repair rows that are already wrong, but needs a new
  cross-context read, and the wrong stream runs until the next pass.
- **Accept the residual.** The wrong stream stays until someone corrects it by hand.
- **A retired row without a source, or a separate table of early events.** Avoids the contract field. The first
  weakens an invariant of every stream; the second adds a second place that must be checked under a race.

## Checklist

- [x] Changes a locked decision? It extends two retry exceptions. No agent brief was found naming these events.
