# Feature Specification: A client created at runtime names its holder, and a test says so

**Feature Branch**: `fix/3308-runtime-clients-get-identity-scope`

**Created**: 2026-12-10

**Status**: Draft for the Plan gate; no `[NEEDS CLARIFICATION]` markers. The issue's central premise was refuted (P4 below), and that changes
what this spec delivers. The autonomous lane cannot ask, so the choice is recorded under Assumptions (A1–A3) rather than left open.

**Issue**: #3308. **Governing decisions**: ADR-0080 (device-bound `client_credentials` kiosk credentials), as amended by ADR-0131 (the
kiosk *app* signs in by authorization code instead); ADR-0159 (one realm per deployment, fabs as groups under `/fabs`); ADR-0172
(fab-qualified device and kiosk clientIds); ADR-0174 (the webhook registry is fab-owned); ADR-0160 (revocation at request time, whose
integration test is the counter-evidence below); ADR-0142 (the idempotency scope includes the authenticated caller). **Builds on**:
spec 042 (`sse-identity`, and the measurement that service accounts do not need it), spec 069 (`sse-audience` at the call sites), issue
#2619 (`sse-groups` at the call sites). **Test discipline**: ADR-0103 (Aspire fixture), ADR-0139/ADR-0144 (colours). **Lane**: autonomous.

**Latency budget (§IV): legs touched: none.** No production code changes. The tests exercise `/streams/authorize`, a WHEP *admission*
hook, not media or overlay delivery. No camera→SFU, decode, presentation-buffer, event→overlay or composite leg moves.

## Premises checked against the tree (2026-12-10, `origin/develop` at `397f8ad2`)

The issue says that Keycloak omitting `sub` "is inferred from the realm definition, not observed". These premises were checked against
the code, an earlier measurement and CI.

| #  | Claim | Verdict | Evidence |
| -- | ----- | ------- | -------- |
| P1 | The three runtime representations omit `sse-identity` | **True** (the line numbers in the issue are two off for the kiosk) | `EnrollKioskCommandHandler.cs:86-87`, `RegisterDeviceCommandHandler.cs:102-103`, `RotateWebhookClientCommandHandler.cs:370-375`: each is a bundle plus `AudienceScope` plus `GroupsScope`. `sse-identity` appears in no `src/**/*.cs`. `HttpKeycloakAdminClient.CreateClientAsync` (`:52-108`) posts the representation as given and adds no scope. |
| P2 | WHEP admission needs `sub` | **True** | `WhepAuthValidator.cs:222-226`: no `sub` returns `TokenRejected`. `AuthorizeWhepCommandHandler` maps that to 401. |
| P3 | An `Idempotency-Key` write needs `sub` | **True, and runtime clients can reach one** | `ClaimsPrincipalExtensions.cs:28-29` throws `UnattributableOperatorException` (401) on a missing or non-Guid `sub`. `POST /events/manual` requires `sse.events.write`, which the kiosk and webhook bundles hold. With a key, it calls `ToOperatorIdentifier` (`EventsEndpoints.Writes.cs:140`). The *management* endpoints that also call it need write scopes no runtime client holds. |
| P4 | Without `sse-identity`, Keycloak mints no `sub` for these clients | **False** | **Measured in spec 042** (`specs/042-client-identity-claim/research.md` R2, R3): every `client_credentials` token carries `sub`, taken from the client's service-account user, with no mapper and no `basic` scope. The measurement included a client created with exactly `EnrollKioskCommandHandler`'s representation. Spec 042 then *decided* not to add the scope to runtime clients ("it would be inert for every holder"). **Re-confirmed on Keycloak 26.6.4 by CI**: `RevokedTokenRefusedIntegrationTests.cs:50-65` enrols two kiosks through `POST /kiosks/enroll`, mints `client_credentials` tokens and asserts **200** from `/streams/authorize`, which needs `WhepAuthValidator` to find `sub`. That test sits in `ci-shards/shard-3.filter` and carries no excluded category. Shard 3 of run 43733380335 (`develop` at `46af2b65`, 2026-11-15) passed 263, failed 0, skipped 0. |
| P5 | "An enrolled kiosk can never open a stream" | **False** (follows from P4) | See P4: the scenario is asserted green on every full CI run. |
| P6 | "Any runtime client sending an `Idempotency-Key` gets 401" | **False** (follows from P4) | The service-account user's id is a UUID, so `ToOperatorIdentifier` parses it. No test exercises this path for a runtime client today (see the gap below). |
| P7 | "Same omission as #2619" | **Different mechanism** | `groups` reaches a token *only* through a mapper, so #2619 was a real outage. `sub` reaches a service-account token from the grant itself. |
| P8 | The e2e kiosk passes because it is not a runtime client | **True** | The kiosk app signs in through the realm's public `kiosk-web` or `kiosk-wall` client by authorization code (`apps/kiosk-web/src/app/auth.ts:52-53`, ADR-0131, constitution §VIII "the kiosk app does not use them"). Both clients carry `sse-identity` (`smart-sentinel-eye-realm.json:190`, `:220`). No e2e spec enrols a kiosk. **The only test that enrols a kiosk at runtime and then opens a stream is `RevokedTokenRefusedIntegrationTests`**, and there the property is an unnamed precondition (lines 62-65) of a revocation test. |

### What is actually wrong

1. **Nothing names the property.** If a Keycloak upgrade ever moved the service-account `sub` behind a mapper, as Keycloak 25 did for
   user flows, the first red would read "the revocation test broke at line 64". No test says "a runtime client's token names its holder".
   Device and webhook clients have no coverage of it at all, and neither does the idempotent-write path (P6).
2. **The reason is invisible where the reviewer looked.** `KeycloakScopeBundles` documents why `sse-audience` and `sse-groups` are
   appended at the call sites. It says nothing about `sse-identity`, so its absence reads as the third instance of the same omission. A
   whole-system reviewer and the lead reviewer both read it that way. Spec 042 wrote the reason down only in its own `research.md`.

## User Scenarios & Testing _(mandatory)_

### User Story 1 - An enrolled kiosk's token names its holder, and it can open a stream and make an attributed write (Priority: P1)

An operator enrols a physical kiosk through `POST /kiosks/enroll` and hands the device its secret. The device takes a
`client_credentials` token. That token names the kiosk's own service account as `sub`, is admitted by the WHEP gate, and can make an
`Idempotency-Key` event write that is attributed rather than refused. This is true today. The story makes it a named, guarded
property.

**Why this priority**: the issue's headline scenario. It is the one runtime-client path with a live consumer of `sub` on both the
media side (WHEP) and the write side (attribution).

**Independent Test**: on the Aspire stack, enrol a kiosk in `munich` as the integration admin and mint a `client_credentials` token
for it. Decode `sub` and compare it with the client's service-account user id from the Keycloak Admin API. Post the token to
`/streams/authorize` for a read on an unknown path and expect 200. Post a manual event to `munich` with an `Idempotency-Key` and expect
201.

**Acceptance Scenarios**:

1. **Given** a kiosk enrolled at runtime, **When** its `client_credentials` token is decoded, **Then** `sub` is a non-empty GUID equal
   to the id of that client's service-account user, and `azp` is the kiosk's clientId.
2. **Given** that token, **When** MediaMTX's hook posts it to `/streams/authorize` for `read` on a path with no stream, **Then** the
   answer is 200 and not 401.
3. **Given** that token, **When** it posts a manual event to its own fab with an `Idempotency-Key`, **Then** the answer is 201 and not
   401 `UnattributableOperator`.
4. **Given** the same kiosk's token with its signature segment altered (bad request at the trust boundary), **When** it is posted to
   `/streams/authorize`, **Then** the answer is 401. This control sits in the same test and is green today. Without it, a 200 from an
   open gate would pass for the property.

### User Story 2 - Device and webhook clients' tokens name their holder too (Priority: P2)

A registered device (`POST /devices/register`) and a rotated webhook client (`POST /webhook-integrations/{name}/rotate`) also get
tokens whose `sub` is their own service account. The webhook client can make an attributed `Idempotency-Key` write. The device has no
consumer of `sub` today (MQTT binds `azp`; `GET /cameras` attributes nothing), so it is asserted at the token only.

**Why this priority**: the issue names all three handlers. Webhook clients hold `sse.events.write`, so P6 applies to them as much as
to kiosks.

**Independent Test**: as US1 scenario 1 for a registered device and for a rotated webhook client, plus US1 scenario 3 for the webhook
client.

**Acceptance Scenarios**:

1. **Given** a device registered at runtime, **When** its token is decoded, **Then** `sub` equals its service-account user's id.
2. **Given** a webhook client created by a first rotation, **When** its token is decoded, **Then** `sub` equals its service-account
   user's id.
3. **Given** that webhook client's token, **When** it posts a manual event to its fab with an `Idempotency-Key`, **Then** the answer
   is 201 and not 401.

### Edge cases

- **Conflict**: enrolling the same kiosk name twice still answers 409 `KIOSK_ALREADY_ENROLLED` (covered today by
  `EnrollKioskCommandHandlerTests` and `CrossFabDisableIntegrationTests`). Each new test uses a unique name (`Guid.CreateVersion7`), so
  re-runs never collide.
- **Auth**: a token without `sse.events.write` cannot reach P3's path at all (403 before attribution), which is why devices are not
  asserted there. A revoked client is refused before attribution (ADR-0160). That is covered by `RevokedTokenRefusedIntegrationTests`
  and is not repeated here.
- **Other fab**: out of scope. Fab refusal is the groups claim's job (#2619, ADR-0159), not the subject's.
- **Clients enrolled before this spec**: unaffected. Nothing about any client changes (A2).

## Requirements _(mandatory)_

### Functional Requirements

- **FR-001**: A test MUST assert that a kiosk enrolled at runtime mints a token whose `sub` is its own service-account user's id.
- **FR-002**: A test MUST assert that that token is admitted by `/streams/authorize` (200), next to a control that a tampered token is
  refused (401).
- **FR-003**: A test MUST assert that that token's `Idempotency-Key` manual event write answers 201 and not 401.
- **FR-004**: FR-001 MUST also hold for a runtime-registered device and a runtime-rotated webhook client. FR-003 MUST also hold for the
  webhook client.
- **FR-005**: `KeycloakScopeBundles` MUST state, in at most two lines beside `AudienceScope` and `GroupsScope`, why no identity scope
  is appended, and MUST name the test that holds it. The comment cites no spec or issue number (CLAUDE.md comment rule).
- **FR-006**: No production behaviour may change. No client representation, realm file entry, bundle, endpoint or mapper is
  modified. The existing tests named in the plan pass **unmodified**.
- **FR-007**: If FR-001–FR-004 are observed **red** on the current tree, the premise holds after all. Delivery MUST stop at phase 4a
  and take the plan's contingency path (plan D6) rather than weaken or reword the tests.

### Key Entities

None new. A **runtime client** is a confidential Keycloak client with a service account, created by one of the three handlers. Its
**service-account user** is the Keycloak user whose id the grant writes into `sub`.

## Success Criteria _(mandatory)_

- **SC-001**: the new integration class passes on the Aspire stack before any non-test change is made, and again after FR-005. The run
  is quoted verbatim in the PR as the characterisation evidence.
- **SC-002**: if a future Keycloak stops putting `sub` into a service-account token, a test named for that property fails, rather
  than a revocation test failing on a precondition.
- **SC-003**: a reader of `KeycloakScopeBundles` learns why `sse-identity` is absent without opening `specs/`.
- **SC-004**: `git diff --stat origin/develop` touches only `tests/Integration.Tests/Identity/` (one new class),
  `tests/Integration.Tests/ci-shards/` (one filter line), `KeycloakScopeBundles.cs` (comment only) and `specs/508-*`.

## Assumptions

- **A1 (decided, not asked): the issue's fix is not applied.** Appending `sse-identity` at the three call sites would make a second
  source write the same `sub` value the grant already writes. Spec 042 rejected exactly that as inert. Applying it would also edit
  three exact-list assertions (`ClientRegistrationOrderCharacterisationTests.cs:197`, `:372`;
  `RotateWebhookClientOrderCharacterisationTests.cs:280`) for no observable change. The uniformity argument (the realm file gives every
  service account `sse-identity` "anyway") is real and recorded in plan D1 as the reversible alternative. A maintainer who prefers
  uniformity can take it as a separate behaviour-preserving issue. It is not a bug fix.
- **A2: no reconciliation or migration.** No client changes, so already-enrolled kiosks, devices and webhook clients need nothing. Had
  the scope been added, existing clients would not have needed it either, by P4.
- **A3: the delivery is a characterisation slice.** The orchestrator's brief proposed red. No behaviour is missing, so a red test
  could only be manufactured, for example by asserting that a representation contains `sse-identity`, which tests configuration chosen
  to fail. The colour is therefore **characterisation (observed green)**. FR-007 keeps the loud path: if green does not arrive, the
  slice turns red by evidence, not by declaration.

## Out of scope

- Making `sse-identity` a realm default (`defaultDefaultClientScopes`). That is a realm-wide policy change that alters the stated
  premise of `MqttAudienceIntegrationTests` ("`defaultDefaultClientScopes` is empty"), and it is the kind of change ADR-0159's
  one-realm model would want recorded.
- Removing `sub` from device tokens on least-privilege grounds: `sub` names the holder and grants nothing. RFC 9068 §2.2 makes it
  REQUIRED in a JWT access token, and Keycloak sets it from the grant regardless of mappers.
- Any change to the browser kiosk's sign-in (ADR-0131).
