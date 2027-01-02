# ADR-0216: The value a rule sets may retry a lost race once

**Status:** **Accepted** by the owner on 2027-01-02.
**Date:** 2027-01-02
**Amends:** ADR-0182 (Decision 3, one more named write and one more way to meet "terminal"), ADR-0113 (through ADR-0182)
**Relates to:** ADR-0088, ADR-0124, ADR-0126, ADR-0189, ADR-0196, ADR-0215, specs 007 and 528

## Context

When a rule fires, `SystemVariableValueRequestedV1` drives `SetVariableValueCommand`: reserve the request, load the
variable, set the value, save. An operator can set the same variable at the same time. If that save lands between the
rule's load and its save, the rule's save throws `DbUpdateConcurrencyException`, and the request goes to the error queue
on its first attempt. The rule fired, but its value never appears, and readiness stays Degraded (ADR-0189) until someone
removes the message.

Had the request arrived a moment later, it would have overwritten the operator's value. So the outcome depends on a few
milliseconds, and the value that is lost is the newer one.

**Observed** on the real Aspire stack. Twenty rules set one variable from the same event, while another writer moved the
variable's version about every 30 ms. Two runs of 50 s each way:

| | Requests | Dead-lettered |
|---|---|---|
| Without a retry | 965 | 79 |
| With the retry below | 966 | 1 |

An operator does not save every 30 ms, so the loss is rare in practice. The rate shows that the race is real.

ADR-0113 forbids a retry, and ADR-0182 allows one only for a write that an ADR names, with its showing. The write is not
terminal: a variable changes all the time.

## Decision

**1. The condition "terminal" may be met another way: the write is unconditional.** "Terminal" is there so that a retry
cannot overwrite something the writer was not meant to overwrite. A rule's request carries no expected version. It says
"set this to X now" and overwrites whatever it finds, by design. A retry does what the same message would have done had it
been delivered a moment later.

**2. `SystemVariableValueRequestedV1` → `SetVariableValueCommand` is the one write this ADR adds.** Its showing:

| Condition | How the value meets it |
|---|---|
| Cannot overwrite what it must not (in place of "terminal") | The request is unconditional. Requests of later rules cannot be overtaken: see decision 3. |
| Idempotent | The reservation is in the same transaction as the value. A lost save takes it back, a saved one refuses every repeat. |
| Not computed from what it read | The value comes from the message. The loaded variable only decides its type, which never changes. |
| Reloading | `RetryOnce` re-enters the handler with a new scope and repository. A test pins this. |

**3. One retry, at once and in place.** The queue has one inline listener, so the next request waits until this one is
done, and the last rule still wins (spec 528). There is no cooldown, because this is the event-to-overlay path and a delay
would hold every request behind it. A request that loses twice goes to the error queue, as does every other failure at once.

Everything else keeps ADR-0113. An operator's write that loses still answers 409, and the person decides.

Latency budget: the leg *event → overlay state* (≤ 200 ms). Nothing changes for a request that does not lose. One that
loses takes one more load and save.

## Consequences

- **Positive:** a rule's value is no longer lost because an operator saved a moment earlier.
- **Positive:** no dead letter for it, so readiness says Degraded for real faults.
- **Negative:** one more exception from ADR-0113. The guard is the same: the write is named, with its own showing.
- **Negative:** the safety rests on the single inline listener. Giving this context more listeners (ADR-0124) would make
  the order, and with it this retry, unsafe.
- **Residual:** two lost races in a row still dead-letter the request.
- **Residual:** an operator who sets a value while a rule fires may see it replaced at once. That was already so whenever
  the rule's request arrived second.

## Alternatives considered

- **Leave it.** The newer value is lost, and someone has to clear a dead letter that needs no action.
- **The ladder of ADR-0182 (100 ms, 500 ms, 2 s).** It would hold every later request for up to 2.6 s on a path with a
  budget of 200 ms.
- **Let the rule's write skip the version check.** The check also stops a write to a variable that was archived meanwhile.
- **Catch the conflict in the command handler.** ADR-0182 rejected this, because it hides a retry in Application code.

## Checklist

- [x] Changes a locked decision? It extends the retry exception of ADR-0182. No agent brief names it.
