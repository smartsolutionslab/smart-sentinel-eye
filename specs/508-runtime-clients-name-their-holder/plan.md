# Implementation Plan: A client created at runtime names its holder, and a test says so

**Branch**: `fix/3308-runtime-clients-get-identity-scope` | **Date**: 2026-12-10 | **Spec**: [spec.md](./spec.md) | **Issue**: #3308

## Summary

The issue predicts that runtime-created kiosk, device and webhook clients mint tokens without `sub`. That does not happen: Keycloak
writes `sub` into every `client_credentials` token from the client's service-account user. Spec 042 measured this, and CI re-observes it
on Keycloak 26.6.4 in every full run (spec P4). So no client, realm entry or endpoint changes. This plan adds one integration class
that names the property for all three kinds of client, and for its two consumers (WHEP admission and the attributed `Idempotency-Key`
write). It also adds a two-line *why* to `KeycloakScopeBundles` at the spot where the absence was misread. If the tests come back red,
the premise was right after all, and D6 takes over.

## Technical Context

**Language/Version**: C# / .NET 10. **Primary Dependencies**: none new. **Storage**: none.
**Testing**: xUnit + Shouldly on the live Aspire stack via `AspireFixture` (ADR-0103, `[Collection(AspireCollection.Name)]`, no
Testcontainers). Keycloak 26.6.4 as pinned in `src/AppHost/AppHost.cs`.
**Target Platform**: `Integration.Tests`, plus a comment in `Identity.Application`.
**Performance Goals**: n/a; no §IV leg touched (spec header).
**Constraints**: FR-006, zero production behaviour change. One Aspire stack per machine: the test-writer must not stop a stack it did
not start (a dev stack was observed running on this machine on 2026-12-10).
**Scale/Scope**: one new test class (~6 facts), one shard-filter line, one two-line comment.

## Constitution Check

| Gate | Result |
| ---- | ------ |
| §Testing, two obligations (ADR-0139) | **Characterisation.** Nothing is missing, so no honest red exists (spec A3). Covering tests are written first and observed green, and the existing ones stay unmodified. FR-007 / D6 is the loud path if green does not arrive. |
| §VIII safe by default at trust boundaries | Strengthened, not changed. The new tests pin the subject that WHEP admission and caller-scoped idempotency (ADR-0142) rely on, with a tampered-token control so a 200 cannot come from an open gate. |
| §III bounded-context isolation | The tests live in `Integration.Tests`, which already talks to every context over HTTP. No project reference is added. |
| §II no primitives on domain models | Untouched. No domain code. |
| ADR-0159 | Unchanged. Fab membership still reaches tokens via `sse-groups`. The subject plays no part in the fab decision. |
| ADR-0144 lane limits | No ADR written, constitution untouched, no gate weakened. A2/A3 are recorded as decisions *not* to change architecture. |
| CLAUDE.md comment rule | The comment states a trap in two lines and points at a test. No spec, task or issue number goes in source. |
| ADR-0030 / ADR-0086 | Conventional commits. No `Co-Authored-By` (the repo rule overrides the session's attribution line). |

**No new ADR is needed.** Every option that would need one is out of scope (spec "Out of scope").

## Design decisions

### D1 — Do not append `sse-identity` (status quo, spec 042 R3)

| Option | Effect on tokens | Cost | Verdict |
| ------ | ---------------- | ---- | ------- |
| **A.** Append `KeycloakScopeBundles.IdentityScope` at the three call sites, as #2619 did for groups | None: the `oidc-sub-mapper` writes the value the grant already wrote | Three representation edits, three exact-list characterisation assertions re-baselined, a new constant, unit tests for configuration | **Rejected, reversible.** Inert today. The one real argument is **uniformity** with the realm file, which gives `sse-identity` to service accounts "anyway, so no future client needs a judgement about which kind it is" (spec 042 Edge Cases). That is hygiene, not a fix. If a maintainer wants it, it is its own behaviour-preserving issue, and this spec's tests then become its characterisation net. |
| **B.** One factory (`KeycloakScopeBundles.ForRuntimeClient(bundle)`) adding identity, audience and groups | Same as A | A plus a new abstraction over three call sites | Rejected with A. It may be worth doing *if* A is ever taken, since two of the three carriers were already forgotten once each (spec 069, #2619). |
| **C.** Make `sse-identity` a realm default (`defaultDefaultClientScopes`) | None for these clients | Realm-wide policy change, a stated test premise broken (`MqttAudienceIntegrationTests.cs:62-64`), and import-time behaviour that differs between new and existing deployments | Rejected. It is ADR-level, and the problem it solves does not exist. |
| **D.** Name the property in a test and the reason in a comment | None | One class, one comment | **Chosen.** |

### D2 — Already-enrolled clients: nothing to reconcile

No client changes, so no migration and no sweep. For the record, had A been taken, existing clients would *still* have needed nothing:
their tokens carry `sub` from the grant (P4). A reconciliation would be cost without effect, so it is not even a follow-up.

### D3 — Which claims each runtime client carries (least privilege)

Observed shape, unchanged by this plan. `scope` is the only permission-bearing claim.

| Client | `sub` | `azp` | `aud` (`sse-audience`) | `groups` (`sse-groups`) | `scope` | Consumer of `sub` |
| ------ | ----- | ----- | ---------------------- | ----------------------- | ------- | ----------------- |
| Kiosk (`kiosk.<fab>.<name>`) | service-account user, from the grant | clientId | `smart-sentinel-eye-api` | `/fabs/<fab>` | `KeycloakScopeBundles.Kiosk` (6) | WHEP (`WhepAuthValidator.cs:222`), keyed `POST /events/manual` (`EventsEndpoints.Writes.cs:140`) |
| Device (`<type>.<fab>.<id>`) | same | clientId (= MQTT username, ADR-0100) | same | same | `.Device` (2) | none today |
| Webhook (`webhook-<name>`) | same | clientId | same | same | `.WebhookIntegration` (1) | keyed `POST /events/manual` |

**Does a webhook client need `sub`? Yes.** It holds `sse.events.write`, and its keyed writes are attributed through
`ToOperatorIdentifier`. Without `sub` they would answer 401. **Does a device?** Not today. That is still no reason to withhold `sub`:
`sub` names the holder and grants nothing, RFC 9068 §2.2 makes it REQUIRED, and Keycloak sets it from the grant whatever the mappers
say, so withholding it would take a custom mapper to *remove* a standard claim. Least privilege here is the `scope` set and the single
fab group, and both are already narrow and already guarded (`RuntimeClientAudienceTests`, `KioskScopeParityTests`).

### D4 — Test design

New class `tests/Integration.Tests/Identity/RuntimeClientSubjectIntegrationTests.cs`, with `[Collection(AspireCollection.Name)]` and
`RealmProbe realm = new(aspire)`. No category trait, so it runs in the default lane like `RevokedTokenRefusedIntegrationTests`. Fab is
`munich`. Names are unique per run (`Guid.CreateVersion7():N`).

Helpers mirror existing shapes and are not shared refactors:
- enrol a kiosk: `RevokedTokenRefusedIntegrationTests.EnrollKioskAsync`;
- register a device: `TokenAudienceIntegrationTests` (`POST /devices/register?fabId=munich`);
- register and rotate a webhook: `WebhookRevocationDisablesClientIntegrationTests.RegisterAsync`/`RotateAsync` (event-ingestion's
  `POST /webhook-integrations`, then identity's `POST /webhook-integrations/{name}/rotate` with `If-None-Match: *`);
- `client_credentials` token: `RevokedTokenRefusedIntegrationTests.ClientCredentialsTokenAsync`;
- service-account user id: `realm.AuthorisedAdminClientAsync`, then `GET clients?clientId=…` for the uuid, then
  `GET clients/{uuid}/service-account-user`, reading `id`.

| Test (sentence-style, ADR-0053) | Asserts | Expected today | Fails when |
| ------------------------------- | ------- | -------------- | ---------- |
| `An_enrolled_kiosks_token_names_its_own_service_account_as_its_subject` | `sub` is a non-empty GUID **and** equals the service-account user's `id`. `azp` equals the clientId | green | Keycloak stops writing `sub` for service accounts, or writes another holder's |
| `An_enrolled_kiosks_token_is_admitted_by_the_whep_gate_and_a_tampered_one_is_not` | `/streams/authorize` `{token, path: cam-<guid>, action: read}` gives 200, and the same token with one signature character changed gives 401 (not the last one, whose low bits are base64url padding and may decode to the same bytes) | green | `sub` missing (`TokenRejected`), or the gate stops validating |
| `An_enrolled_kiosks_keyed_event_write_is_attributed_rather_than_refused` | `POST /events/manual?fabId=munich` with `Idempotency-Key: <guid>` and a valid body gives 201 | green | `sub` missing or not a GUID (`UnattributableOperatorException` gives 401) |
| `A_registered_devices_token_names_its_own_service_account_as_its_subject` | as the first row | green | as the first row |
| `A_rotated_webhook_clients_token_names_its_own_service_account_as_its_subject` | as the first row | green | as the first row |
| `A_rotated_webhook_clients_keyed_event_write_is_attributed_rather_than_refused` | as the third row | green | as the third row |

Each assertion's `customMessage` says which consumer breaks, so a future red reads as the property and not as a precondition.

**Unit tests for the representations: none added on this path.** The representations do not change, and the exact lists are already
pinned (`ClientRegistrationOrderCharacterisationTests.cs:197`, `:372`; `RotateWebhookClientOrderCharacterisationTests.cs:280`). A new
unit test asserting the *absence* of `sse-identity` would encode a non-decision as a rule and block option A for no benefit. The
contingency path (D6) has its own unit tests.

### D5 — The comment

In `src/Identity/Application/KeycloakAdmin/KeycloakScopeBundles.cs`, directly after `GroupsScope`, two lines and no more. For example:

```csharp
// No identity scope is appended: a client_credentials token takes `sub` from the client's service-account user, mapper or not.
// RuntimeClientSubjectIntegrationTests holds that.
```

Exact wording is the engineer's choice within FR-005: at most two lines, names the test, and no spec, task or issue number.

### D6 — Contingency: tests observed red (FR-007)

If any `…names_its_own_service_account…`, `…admitted_by_the_whep_gate…` or `…attributed_rather_than_refused…` assertion is **red** on the
unchanged tree, P4 is false on this Keycloak. Then:

1. Phase 4a stops and the red output is kept verbatim. That red becomes the ADR-0139 evidence.
2. The slice becomes **behaviour-changing**, and option A (with B's factory) is taken. Three red unit tests are added in
   `tests/Identity.Application.Tests/KeycloakAdmin/RuntimeClientAudienceTests.cs`, mirroring its audience facts:
   `An_enrolled_kiosk_carries_the_identity_scope`, `A_registered_device_carries_the_identity_scope`,
   `A_rotated_webhook_client_carries_the_identity_scope`. Each is red because `DefaultClientScopes` lacks `"sse-identity"`.
3. The three exact-list assertions named in D4 are re-baselined in a separate, declared commit. On this path the change is
   behaviour-changing, so that is a red-path expectation update and not a characterisation edit.
4. Existing clients would then also lack `sub`, so a reconciliation becomes real and must be **filed as a follow-up issue**, not folded
   in: it touches every enrolled device in the field and wants its own spec.

The orchestrator is told at once, because the colour changes.

## Project Structure

```
specs/508-runtime-clients-name-their-holder/   spec.md, plan.md, tasks.md
tests/Integration.Tests/Identity/RuntimeClientSubjectIntegrationTests.cs   new
tests/Integration.Tests/ci-shards/shard-1.filter                           one clause appended
src/Identity/Application/KeycloakAdmin/KeycloakScopeBundles.cs             two comment lines
```

**As built, shard 1**: by the time the test was written, shard 1 held the fewest classes (52, against shard 3's 53). The original reasoning: shard 3 was chosen because it ran the fewest tests in run 43733380335 (263; the shards are balanced by count, per `ci-shards/README.md`),
and because it already holds `RevokedTokenRefusedIntegrationTests`. `integration-shard-coverage` fails CI if the class is in no shard, so
the filter line ships in the same commit as the class.

**Must pass unmodified**: `RevokedTokenRefusedIntegrationTests`, `RuntimeClientAudienceTests`, `ClientRegistrationOrderCharacterisationTests`,
`RotateWebhookClientOrderCharacterisationTests`, `KioskScopeParityTests`, `RealmIdentityTests`, `TokenAttributionIntegrationTests`,
`EnrollKioskCommandHandlerTests`.

## Risks

- **R1, shared machine stack.** A dev Aspire stack was running when this plan was written. `AspireFixture` boots its own, and two
  stacks contend for Docker resources and ports. The test-writer coordinates through the orchestrator and never stops a stack it did
  not start.
- **R2, Keycloak upgrade.** The property depends on Keycloak behaviour, not on our configuration. This plan makes that dependency
  visible and tested. It does not remove it (that would be option A).
- **R3, the reviewer re-files.** Mitigated by D5 and by closing #3308 with the P4 evidence quoted.

## Complexity Tracking

Empty.
