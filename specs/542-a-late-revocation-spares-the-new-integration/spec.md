# Spec 542: A late revocation ends the integration it was meant for, and no other

**Status**: approved by the owner on 2027-01-01
**Issue**: #3816
**Lane**: supervised. **Phase 4a colour**: red (new behaviour).
**Governing decisions**: constitution §II (value objects); ADR-0160 (a revoked client's tokens are refused), ADR-0113
(optimistic concurrency), ADR-0185 (durable message types), ADR-0215 (a disable is retried, and names this fault)
**Latency budget**: none. Revoking and rotating are control-plane work.

## Problem

A revoked integration gives its name back, so an operator can register the name again. Identity finds a client by that
name only. It cannot tell the client of the revoked integration from the client of the new one. A revocation that
arrives late therefore acts on whichever client is active at that moment.

Three sequences were run as throwaway unit tests against the real handlers on `develop` at `b1f916cf9`:

| | Sequence | Result |
|---|---|---|
| A | Revoke while Keycloak is down, register the name again, rotate as a first rotation | Refused: `WEBHOOK_CLIENT_ALREADY_EXISTS` |
| B | As A, then rotate with the version the refusal names; the late revocation arrives | The new integration's client is disabled |
| C | The rotation's own check disables the old client first, the name is registered and rotated again; the revocation arrives | The new integration's client is disabled |

In B and C the integration is still listed as live, but its sender gets no more tokens. Nothing reports the mismatch.
The window is as long as a revocation can be delayed: about an hour when Keycloak is down.

## What is already there

- A revocation names the integration, its fab and the time. It does not say which registration of the name it ends.
- A failed disable is retried for about an hour. That keeps a revoked client from staying enabled and must stay so.
- In B the new integration takes over the old client. Tokens issued to the **old** sender are still valid then, for up
  to an hour. Today the late disable ends them, together with the new ones. **Only ignoring the late revocation would
  therefore keep the old sender's access alive.** This is why B needs more than a comparison.

## User Scenarios & Testing

**US1 (P1): a new integration survives an old revocation.** As an operator, I want an integration I registered again to
keep its access, so that a delayed message cannot silence a line that works.

```gherkin
Scenario: the old client was already disabled (sequence C)
  Given "line-4" was revoked and its client is disabled
  And "line-4" was registered again and rotated
  When the revocation of the first "line-4" arrives
  Then the client of the new "line-4" stays enabled
  And the message is handled without an error

Scenario: the old client is still enabled when the new integration is rotated (sequences A and B)
  Given "line-4" was revoked while Keycloak was down, and its client is still enabled
  And "line-4" was registered again and Keycloak is back
  When the operator rotates "line-4" for the first time
  Then the old client is ended first and the new integration gets a client of its own
  When the revocation of the first "line-4" arrives
  Then the client of the new "line-4" stays enabled

Scenario: Keycloak is still down
  Given the old client of "line-4" is still enabled and Keycloak does not answer
  When the operator rotates the new "line-4"
  Then the rotation is refused as today when Keycloak is unavailable
  And the outstanding revocation is still retried
```

**US2 (P1): a revocation still ends what it was meant for.** As a security officer, I want every revoked integration to
lose its access, so that the fix for US1 opens no gap.

```gherkin
Scenario: a revocation races a rotation of the same integration
  Given "line-4" is being rotated
  When the same "line-4" is revoked before the rotation ends
  Then its client is disabled, whichever of the two saves last

Scenario: the name is registered again while the old integration is still being rotated
  Given a rotation of the first "line-4" is under way
  When "line-4" is revoked and registered again before that rotation ends
  Then the client of the first "line-4" is disabled
  And the new "line-4" is not bound to that client

Scenario: a token of the old sender
  Given the old sender holds a token that has not expired
  When the new "line-4" has been rotated
  Then the old sender's token is refused

Scenario: nobody recorded whose client it is
  Given a client from before this change, or a message from before this change
  When a revocation of its name arrives
  Then the client is disabled, as today
```

## Requirements

- **FR-001** Identity knows for each webhook client which registration of the integration it belongs to, from the next
  rotation on, unless the name alone cannot tell (see Assumptions).
- **FR-002** A revocation disables only a client that belongs to the revoked registration.
- **FR-003** FR-002 holds for both messages that disable a client: the revocation, and the retry of a disable that
  failed during a rotation.
- **FR-004** A rotation that finds an active client of an earlier registration ends that client and creates a new one.
  It never hands the earlier client on.
- **FR-005** A rotation whose integration was revoked meanwhile disables its client, even if the name is live again.
- **FR-006** A client or a message without a recorded registration is treated as the revoked one and disabled.
- **FR-007** A revocation that is skipped because of FR-002 is logged with the name and the fab.
- **FR-008** Times are not used to decide which registration a client belongs to. A rotation that started before a
  revocation can save after it.
- **FR-009** The version of an ended client does not authorise a rotation of the next client of the name.

## Success Criteria

- **SC-001** Sequences A, B and C exist as tests. They fail on `develop` today and pass afterwards.
- **SC-002** One test on the real stack, with a real Keycloak, revokes, registers again, rotates and delivers the old
  revocation again. The new client still gets a token.
- **SC-003** The existing tests for a revocation racing a rotation pass without a changed assertion.

## Clarifications

- 2027-01-01, owner: a rotation ends a client left over from an earlier registration itself. It is not refused until
  the revocation has been carried out, because a lost revocation would then block the name for good.
- 2027-01-01, owner: a client without a recorded registration is still disabled by a revocation of its name. Leaving it
  enabled could keep a revoked client alive.

## Assumptions

- EventIngestion already publishes an identifier for each registration in its list of integrations. No new endpoint is
  needed.
- The rule of ADR-0160 stays: a client id that is used again is refused for up to five minutes after the old client
  was disabled. With FR-004 that time starts at the rotation. Today it starts at the revocation.
- An old client without a recorded registration keeps today's fault until its next rotation. If its name was already
  registered more than once, a rotation cannot tell whose client it is. It then stays unrecorded and keeps the fault.

## Out of scope

- Registering a name again in **another** fab. Identity refuses that client today, and this change leaves it so.
- Kiosks and devices. An operator disables them directly, without a message in between.
- Changing how long a failed disable is retried.
