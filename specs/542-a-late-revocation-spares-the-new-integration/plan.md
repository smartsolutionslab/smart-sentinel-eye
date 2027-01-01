# Plan 542: A late revocation ends the integration it was meant for, and no other

**Spec**: [spec.md](spec.md) · **Issue**: #3816 · **ADR**: 0073, 0113, 0160, 0212, 0215 · **Phase**: 2 · **Status**: approved by the owner on 2027-01-01

## 1. Approach

EventIngestion already gives every registration an identifier. The revocation carries it, Identity stores it on the
client, and a disable acts only when the two agree.

1. **The messages name the registration.** EventIngestion puts the identifier into the revocation. Nobody reads it yet.
2. **Identity records it.** The status lookup also returns the identifier of the live registration. A rotation stores it
   on the client it creates, and on an existing client when it is certain whose client that is.
3. **A rotation does not hand on an old client.** If the active client belongs to an earlier registration, the rotation
   disables it and creates a new one. The check after the save compares identifiers, not only the name.
4. **A disable acts only on its own registration**, for the revocation and for the retry message of a rotation.
5. **EventIngestion binds a client only to the registration that was rotated.** The rotation message carries the
   identifier too. Today two times are compared, which the spec rules out.

**The order protects access.** Step 4 before step 3 would skip the late revocation while the new integration still uses
the old client, and the old sender's tokens would stay valid. All five steps go into one PR, one or two commits each.

The HTTP contracts, the realm, the AppHost and the retry ladders do not change.

## 2. Where the change lives

| File | Change |
|---|---|
| `src/Shared.Contracts/EventIngestion/WebhookIntegrationRevokedV1.cs` | `Guid? Integration = null` as the last field |
| `src/Shared.Contracts/Identity/WebhookIntegrationRotatedV1.cs` | the same |
| `src/EventIngestion/Domain/WebhookIntegration/` | The revoked domain event carries the identifier |
| `src/EventIngestion/Application/EventHandlers/` | Publish it; compare it when a rotation arrives |
| `src/Identity/Domain/RegisteredClient/WebhookIntegrationIdentifier.cs` | New value object |
| `src/Identity/Domain/RegisteredClient/RegisteredClient.cs` | `WebhookIntegration`, set once and never changed |
| `src/Identity/Application/WebhookIntegrations/` | The lookup answers with the status, the live identifier and whether the name was released before |
| `src/Identity/Application/Commands/` | Rotation, check after the save, and disable compare the identifier |
| `src/Identity/Application/EventHandlers/` | Both disabling messages pass it on; a skipped disable is logged |
| `src/Identity/Infrastructure/` | Lookup adapter, column mapping, migration |
| `docs/adr/0215-*.md` | The residual names spec 542 as its fix |

**Contention file (ADR-0109):** `src/Shared.Contracts`. No other open PR may touch it meanwhile.

**Migration:** one nullable column, `webhook_integration_id uuid`, on `registered_clients`. No backfill, no index.

## 3. Decisions

- **An optional field, not a `V2`.** ADR-0073 allows it when the default is safe. Here the default is today's behaviour:
  without an identifier the client is disabled. Messages already in a queue during an update therefore still work.
- **An existing client is recorded only when its name was registered once.** The lookup already reads revoked
  registrations too. If there is one beside the live one, the client may belong to either. Recording the live one would
  make the late revocation skip a client the old sender can still use.
- **A leftover client counts as absent for the precondition.** The first rotation of the new integration sends
  `If-None-Match: *`, as for any new one. `If-Match` is answered with 412. *Rejected:* accepting both, because a caller
  who wants to rotate would silently get a different client.
- **The leftover is ended through `DisableWebhookClientCommand`.** It disables in Keycloak first and then saves. If
  Keycloak does not answer, the rotation is refused with the existing 502. If the late revocation saves first, the
  caller gets the existing 409 and can try again.
- **The lookup returns one record with the status in it.** *Rejected:* a second method, because two calls could see two
  different states.
- **The registration is asked for again before a leftover is ended.** If the name moved on since the first answer, the
  client found is the next holder's, and the rotation is refused as for a revoked integration.
- **Not a comparison of times** (FR-008), and **not a client id per registration**. The second would change the id that
  senders have configured.

*Added after the reviews:*

- **The Keycloak client carries the registration too**, as the attribute `sse.integrationIdentifier`. The row is compared
  before Keycloak is asked, and by then the client id can already belong to the next client. The attribute and
  Keycloak's own identifier come in one answer, so the client that is disabled is the one that was compared. A client
  without the attribute is disabled, as before. Rolling a secret compares it in the same way. *Rejected:* a row lock
  held during the call to Keycloak.
- **A new client continues the versions of the one before** (FR-009), as EventIngestion, Automation and SystemVariables
  do for a released name.

## 4. Tests

Phase 4a is red for every step. Tests that build the status lookup change in their setup, because its return type
changes. No assertion about a race changes (SC-003).

| Step | Project | What is proved |
|---|---|---|
| 1 | `EventIngestion.Application.Tests`, `Shared.Contracts.Tests` | The revocation carries the identifier; a message without one can still be read |
| 2 | `Identity.Application.Tests`, `Identity.Infrastructure.Tests` | A created client is recorded; an existing one only if the name was registered once; the adapter reads the live row |
| 3 | `Identity.Application.Tests` | Sequences A and B: the old client is ended first, then a new one is created. Keycloak down: 502, nothing created. Revoked and registered again during the rotation: client disabled, no announcement |
| 4 | `Identity.Application.Tests` | Sequence C for both messages: the new client stays enabled and the skip is logged. No identifier on either side: disabled |
| 5 | `EventIngestion.Application.Tests` | A rotation of an earlier registration does not bind the new one |
| all | `Integration.Tests` | SC-002: register, rotate, revoke, register and rotate again, deliver the old revocation once more. The new client still gets a token from Keycloak |

Each step gets at least one counter-check: with the comparison removed, its test must fail.

## 5. Verification (phase 5)

On a running stack: sequence A with Keycloak paused during the revocation. Afterwards the new client gets a token, the
old sender's token is refused, and no message is on the dead-letter queue. `RotateRevokeRaceIntegrationTests` runs in a
loop, as for ADR-0215. Latency: N/A, control plane.

## 6. Risks

- **A revoked client stays enabled because a disable was skipped wrongly.** The disable is skipped only when both sides
  have an identifier and they differ. Every unknown case disables. `security-reviewer` checks this in phase 6.
- **The new client is refused for up to five minutes** after the leftover is ended, by the rule of ADR-0160. Known and
  accepted in the spec.
- **The rotation is interrupted after ending the leftover and before creating the new client.** Then there is no client.
  The next rotation with `If-None-Match: *` creates one.
- **The revocation of a later registration no longer ends an earlier one's client.** It matters only if the earlier
  revocation ended on the dead-letter queue, which has its own metric, and the later registration was never rotated.
  EventIngestion still refuses the deliveries of a revoked integration.
- **Existing clients whose name was registered more than once** keep today's fault. They are never recorded.

## 7. Constitution and ADR check

- §II value objects: the identifier is a value object in Identity's domain. `Shared.Contracts` keeps `Guid` (exemption 4).
- §III context boundaries: Identity gets its own type, no reference to EventIngestion. The lookup uses the existing call.
- §IV latency: N/A, off every leg.
- ADR-0185: both messages are already declared durable. No change to the list.
- ADR-0113, ADR-0215: no new retry.
- No new ADR is needed: the owner's two decisions are in the spec, and no locked decision changes.
- Agent briefs: none states how a revocation finds its client.
