# Tasks 542: A late revocation ends the integration it was meant for, and no other

**Spec**: [spec.md](spec.md) · **Plan**: [plan.md](plan.md) · **Issue**: #3816 (feature-level, no per-task issues) ·
**Status**: approved by the owner on 2027-01-01

**Rules for every task**
- The test task comes first, and its output is kept verbatim: failing for new behaviour, passing for a refactor
  (ADR-0139, ADR-0144). The task that follows may not edit those tests.
- One commit per task, and each commit builds on its own. Where a red test needs a field or type that does not exist
  yet, its commit adds that member **without behaviour**: nobody fills it and nobody reads it.
- After each fix the comparison is removed once by hand, and its test must fail. The output goes into the PR.
- Not touched: HTTP contracts, realm, AppHost, retry ladders, kiosks and devices.

## Slice 1: the revocation names the registration it ends (US1, US2)

- [x] **T001 (tests, red)** FR-002: `Integration` as an optional last field on `WebhookIntegrationRevokedV1`.
  `EventIngestion.Application.Tests`: revoking publishes the identifier of the revoked registration.
  `Shared.Contracts.Tests`: a message without the field is still read, and the field is then empty (green at once; it
  guards the update).
- [x] **T002 (fix)** `WebhookIntegrationRevokedDomainEvent`, `WebhookIntegration.Revoke`,
  `WebhookIntegrationRevokedDomainEventHandler`.

## Slice 2: Identity knows whose client it is (needs nothing from slice 1)

- [x] **T003 (refactor, green before and after)** The status lookup returns one record that holds the status. Covering
  tests: `EventIngestionWebhookIntegrationStatusLookupTests` and all `RotateWebhookClient*Tests`. Only the way they
  read or build the answer changes, no expected value.
- [x] **T004 (tests, red)** FR-001: value object `WebhookIntegrationIdentifier`, property `WebhookIntegration` on
  `RegisteredClient`, and two more fields on the lookup's record.
  - The adapter returns the identifier of the live registration, and whether a revoked one stands beside it.
  - A created client is recorded.
  - An existing client without a record is recorded on rotation when its name was registered once, and **not** when it
    was registered before.
  - A recorded identifier cannot be replaced by another one.
- [x] **T005 (fix)** Aggregate, adapter, `RotateWebhookClientCommandHandler`, `RegisteredClientConfiguration` and the
  migration `AddRegisteredClientWebhookIntegration` (one nullable column).

## Slice 3: a rotation does not hand on an old client (needs slice 2)

- [x] **T006 (tests, red)** FR-004, sequences A and B, `Identity.Application.Tests`:
  - First rotation with a leftover client: it is disabled in Keycloak, its row is saved, then a new client is created.
  - The same with `If-Match`: refused as not found, nothing is changed.
  - Keycloak does not answer while the leftover is ended: refused as unavailable, nothing is created.
  - The late revocation saves first: the conflict reaches the caller, nothing is created.
  - A client without a record is not treated as a leftover.
  - A client of a **later** registration is not either: the name moved on while the rotation was starting.
- [x] **T007 (fix)** `RotateWebhookClientCommandHandler`.
- [x] **T008 (tests, red)** FR-005: the integration is revoked and its name registered again while a rotation runs. The
  client is disabled and no rotation is announced. One test for a new client, one for an existing one.
- [x] **T009 (fix)** `WebhookClientRaceCheck`, `WebhookClientRaceCompensation`.

## Slice 4: a disable acts only on its own registration (needs slices 1 and 3)

- [x] **T010 (tests, red)** FR-002, FR-003, FR-007, sequence C: `Integration` as an optional field on
  `WebhookClientRaceDisableFailed`.
  - A revocation of an earlier registration leaves the client enabled, in Keycloak and in the row.
  - The same for the retry message of a rotation.
  - The skip is logged with name and fab, and no error is thrown.
  - The retry message that a rotation publishes carries the identifier.
- [x] **T011 (tests, green)** FR-006: no identifier in the message, none on the client, or none on either: the client is
  disabled, for both messages. These pass before and after T012, and must fail when an unknown case is skipped.
- [x] **T012 (fix)** `DisableWebhookClientCommand` and its handler, `WebhookClientDisabling`, both event handlers,
  `WebhookClientRaceCompensation`, `Log.cs`.

## Slice 5: a rotation binds only the registration that was rotated (needs slice 2)

- [x] **T013 (tests, red)** FR-005, FR-008: `Integration` as an optional last field on `WebhookIntegrationRotatedV1`.
  - Identity publishes the identifier of the rotated registration.
  - EventIngestion ignores a rotation of an earlier registration, even when its time is later than the new
    registration.
  - Without an identifier the existing check by time stays.
- [x] **T014 (fix)** `RotateWebhookClientCommandHandler`, `WebhookIntegrationRotatedV1Handler`.

## Slice 6: seen on the real stack (needs slices 1 to 5)

- [x] **T015 (tests)** SC-002, `Integration.Tests`, assigned to a CI shard: register, rotate, revoke, register and
  rotate again, then deliver the old revocation once more under a new message id. The new client still gets a token.
  Run once against `develop` to see it fail, and keep that output.
- [x] **T016 (docs)** ADR-0215: its residual names spec 542 as the fix.

## Slice 6 — found in the reviews

- [x] **T021 (tests, red)** FR-002: the client id passes from one registration to the next, so a disable that is
  overtaken on its way to Keycloak must not hit the next client. Two cases: a revocation, and the repeated disable after
  a secret roll. The adapter leaves a client alone that is stamped with another registration.
- [x] **T022 (fix)** `RuntimeKeycloakClient` stamps the registration on the Keycloak client,
  `IKeycloakAdminClient.DisableWebhookClientAsync` compares it, and both callers use it.
- [x] **T023 (tests, red)** FR-004: the version of an ended client does not match the next client of the name.
- [x] **T024 (fix)** The new client continues the versions of the one before (`ContinueAfter`).
- [x] **T025 (tests, red)** FR-004: a rotation that is overtaken on its way to Keycloak does not roll the secret of the
  next client (found in the security review).
- [ ] **T026 (fix)** `IKeycloakAdminClient.RotateWebhookClientSecretAsync` compares the stamped registration.

## Checks before the PR

- [ ] **T017** Release build, format, `Architecture.Tests`, `Shared.Contracts.Tests`, and the unit tests of Identity,
  EventIngestion, AuditObservability and MigrationRunner. SC-003: the diff of the existing race tests shows no changed
  expected value.
- [ ] **T018 (phase 5)** On a running stack, written down in `verification.md`:
  - Sequence A with Keycloak paused during the revocation: the new client gets a token, and no message is on the
    dead-letter queue.
  - US2, a token of the old sender: it is refused after the new integration was rotated.
  - `RotateRevokeRaceIntegrationTests` in a loop: no dead letter and no client left enabled.
  - The migration on a database that already holds clients.
- [ ] **T019 (phase 6)** `/code-review` and `/security-review`. The security review looks at every path that skips a
  disable. Every finding is fixed or refused in writing.
- [ ] **T020 (phase 7)** PR to `develop` with the output of the test tasks.

## Dependencies

Slice 1 is independent of slice 2. Slice 3 needs 2. **Slice 4 must come after 3**: before that, skipping a disable would
leave the old sender's tokens valid. Slice 5 needs 2. Slices 3, 4 and 5 share `RotateWebhookClientCommandHandler` and
`WebhookClientRaceCompensation`, so they run one after the other. Nothing is marked `[P]`.
