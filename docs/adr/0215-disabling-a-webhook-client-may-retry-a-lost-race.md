# ADR-0215: Disabling a webhook client may retry a lost race

**Status:** **Accepted** by the owner on 2027-01-01, on PR #3815.
**Date:** 2027-01-01
**Amends:** ADR-0182 (Decision 3, one more named write), ADR-0113 (through ADR-0182)
**Relates to:** ADR-0088, ADR-0160, ADR-0189, ADR-0196, specs 264, 318 and 328, issue 3567

## Context

When a webhook integration is revoked, `WebhookIntegrationRevokedV1` drives `DisableWebhookClientCommand` in Identity:
load the row, disable the client in Keycloak, save the row. A rotation of the same integration can run at the same
time. It saves the row before it rolls the secret, and afterwards checks whether the integration was revoked meanwhile.
If so, it runs the same command.

So up to two other saves compete with the revocation's save. If one of them lands between its load and its save, the
revocation throws `DbUpdateConcurrencyException`. The failure policy on that chain covers a Keycloak failure only, so
the message goes to the error queue on its first attempt.

**Observed** on the real Aspire stack with `RotateRevokeRaceIntegrationTests`, which races a revoke against a secret
roll ten times per run:

| | Runs | Dead-lettered revocations |
|---|---|---|
| Without a retry | 18 | 8 |
| With the retry below | 24 | 0 |

All eight were `DbUpdateConcurrencyException` after one attempt, and all came from the secret roll. No client was left
enabled, because the rotation's own check disabled it. What remains is a dead letter that means nothing, and readiness
that stays Degraded (ADR-0189) until someone removes it.

It also turns CI red. `DeadLetterDepthReadinessTests` needs an empty error queue. A full run keeps the two test classes
in separate shards, but a selective run that includes Identity puts them on one stack. That failed twice on PR 3812.

ADR-0182 allows a retry only for a write that an ADR names, with its showing.

## Decision

**1. `DisableWebhookClientCommand` may retry a lost race, from both messages that drive it:**
`WebhookIntegrationRevokedV1` and `WebhookClientRaceDisableFailed`. The second was not seen to fail. It is included
because it runs the same write against the same competitors.

| Condition of ADR-0182 | How the disable meets it |
|---|---|
| Terminal | Nothing clears `RegisteredClient.DisabledAt`. A later registration of the same name is a new row. |
| Idempotent | The lookup skips disabled rows, so a second attempt finds nothing and acknowledges the message. `Disable` itself returns early. Disabling the client in Keycloak twice has the same result as once. |
| Not computed from what it read | The message alone decides the transition. |
| Reloading | `RetryWithCooldown` re-enters the handler with a new scope and repository. Tests pin this for both messages. |

**2. The retry is the ladder of ADR-0182 and ADR-0196:** 100 ms, 500 ms and 2 s, on `DbUpdateConcurrencyException`
only, scoped to these two chains. After that the message goes to the error queue as before. The long ladder for a
Keycloak failure does not change.

Everything else keeps ADR-0113 and ADR-0182 unchanged. A rotation that loses a race still answers 409 or 412.

Latency budget: **N/A.** A revocation is control-plane work off every §IV leg.

## Consequences

- **Positive:** a revocation that was carried out no longer ends on the error queue.
- **Positive:** a pull request that touches Identity no longer goes red for this reason.
- **Negative:** one more exception from ADR-0113. The guard is the same: the write is named, with its own showing.
- **Negative:** the inline delay cannot be cancelled. It holds the listener for up to 2.6 s.
- **Residual:** both ladders count the same attempts. A race lost on the fourth attempt or later, after Keycloak
  failures, still goes to the error queue at once.
- **Residual:** a revocation finds its client by name. If the name is registered again before a late revocation is
  handled, the new client is disabled. That fault exists today, mainly through the long ladder. This retry adds at most
  2.6 s to the window and does not fix it. `specs/542-a-late-revocation-spares-the-new-integration` does.

## Alternatives considered

- **Leave it.** Someone has to clear a dead letter that needs no action, and CI stays unreliable for Identity.
- **Empty the error queue at the start of the readiness test.** Makes CI green and hides the next real dead letter.
- **Catch the conflict in the command handler.** ADR-0182 rejected this, because it hides a retry in Application code.
- **Drop the message on a conflict.** Wrong when the other save was the rotation's: the row would stay active.

## Checklist

- [x] Changes a locked decision? It extends the retry exception of ADR-0182. No agent brief names it.
