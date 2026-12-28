# ADR-0196: A re-point may retry a lost race, because the stream refuses an older change

**Status:** **Accepted** by the owner on 2026-12-24, on #3570, over the two alternatives below.
**Date:** 2026-12-24
**Amends:** ADR-0182 (Decision 3, the condition "terminal", for one more named write), ADR-0113 (through ADR-0182)
**Amended by:** ADR-0208 — the re-point chain also retries an insert lost on the unique index of `streams`, and so does the
registration chain, which has no other retry
**Relates to:** ADR-0088, ADR-0189, specs 385, 403 and 436, issues 2783 and 3567

## Context

When an operator corrects a camera's address, `CameraAddressChangedV1` drives `RepointStreamCommandHandler`:
load the stream, `Stream.RepointTo`, save, then patch MediaMTX. The health sweep loads and saves the same row
every two seconds, and each healthy report bumps its version. A re-point whose load precedes a sweep's save
therefore loses and throws `DbUpdateConcurrencyException`. No failure policy covers this chain, so the message
is dead-lettered on its first attempt.

The stream then keeps its old address, and nothing corrects it. The source repair sweep copies the database's
address to MediaMTX, and the database holds the old one. The camera streams from the wrong address until someone
corrects it again or replays the message.

**Observed** on the real Aspire stack at `5636b4f5`. The row's version was moved continuously for 400 ms around
each of eight address changes. Seven were dead-lettered with `DbUpdateConcurrencyException`, and seven
streams kept the old address. Without forcing it, 1 of 1,560 cameras kept the old address in the runs on #3567; the
exception was not captured there.

ADR-0182 allows a retry for a write that is terminal, idempotent, not computed from what it read, and reloading.
Spec 436 left the re-point out because it "decides against the recorded camera version". It is indeed not terminal:
an address can change again.

## Decision

**1. The condition "terminal" may be met another way: the aggregate itself refuses a change older than the one it
has recorded.** "Terminal" is there so that a retry cannot overwrite something newer. An ordering check that runs on
every attempt, against freshly loaded state, gives the same guarantee.

**2. `CameraAddressChangedV1` → `RepointStreamCommand` is the one write this ADR adds.** Its showing:

| Condition | How the re-point meets it |
|---|---|
| Cannot overwrite something newer (in place of "terminal") | `Stream.RepointTo` returns `false` for a camera version lower than the recorded one, and for a message without a version, for an earlier `ChangedAt`. One gap is listed under Consequences. A retired stream is skipped by the handler. |
| Idempotent | Applying the same change again records the same address, stamp and version, and raises no event. |
| Not computed from what it read | The address, stamp and version all come from the message. The loaded state only decides whether the change is too old to apply. |
| Reloading | `RetryWithCooldown` re-enters the handler with a new scope and repository, as ADR-0182 verified for the retire. |

**3. The retry is the retire's ladder:** 100 ms, 500 ms and 2 s, on `DbUpdateConcurrencyException` only, scoped to
this chain. After that, or on any other failure, the message goes to the error queue as before.

Everything else keeps ADR-0113 and ADR-0182 unchanged. `CameraRegisteredV1` gets no retry. Another write needs its
own named showing.

Latency budget: **N/A.** An address change is control-plane work off every §IV leg.

## Consequences

**Positive:** a corrected address is no longer lost because a health sweep saved first.

**Negative:** a second carve-out from ADR-0113. The guard is the same as in ADR-0182: each write is named, with its
own showing.

**Negative:** the safety rests on `Stream.RepointTo`'s ordering check. Removing or weakening it would make this
retry unsafe; tests pin that a retry does not overwrite a newer change.

**Residual:** four lost races in a row still dead-letter the message. ADR-0189's 14 days apply.

**Residual:** a message without a camera version is ordered by `ChangedAt`, a clock. A message with a version is
always applied over a recorded change that has none. Both are the existing rules of specs 385 and 403, they apply to
any late delivery, and they only matter for messages from a publisher older than spec 403.

## Alternatives Considered

**Leave it.** The affected camera has to be found in the dead-letter queue and corrected by hand. Not chosen by the
owner.

**Stop the health sweep from causing the conflict.** This removes the race at its source, but changes what the health
record means and what every other concurrency check on the stream sees. ADR-0182 set it aside for that reason. Not
chosen by the owner.

**Catch the conflict in the handler and reload.** ADR-0182 rejected this, because it hides a retry in Application
code.
