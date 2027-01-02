# Tasks 543: A role decides what an account may do

**Spec**: [spec.md](spec.md) · **Plan**: [plan.md](plan.md) · **Issue**: #2487 (feature-level, no per-task issues) ·
**Status**: approved by the owner on 2027-01-02

**Rules for every task**
- The test task comes first, and its output is kept verbatim: failing for new behaviour, passing for a refactor
  (ADR-0139, ADR-0144). The task that follows may not edit those tests.
- One commit per task, and each commit builds on its own.
- Every test is seen red or green locally, the integration and browser tests against the whole stack in a throwaway
  worktree (plan, section 5). Three MQTT access tests run only in CI.
- No test is deleted, skipped or loosened (FR-014). The number of tests is noted before and after each slice (SC-004).
- Each slice is one PR, and it is merged before the next slice starts.
- Not touched: endpoints, databases, messages, client scopes, the kiosk app.

## Slice 1: the console shows only what the session may do (US4)

- [x] **T001 (refactor, green before and after)** FR-014: every page test of the console mounts its page with a session
  that holds the scopes. One helper for it in `apps/management-web/src/test/`, used by both page harnesses; the remotes
  add `scope` to their existing mocks. No assertion changes.
- [x] **T002 (tests, red)** FR-009, FR-011: `apps/shared/src/hooks/useGrantedScope.test.tsx`. No provider, no session
  and a missing scope answer no; a granted scope answers yes; a scope that is gone after a renewal answers no. A role
  name in the profile changes nothing.
- [x] **T003 (feat)** `useGrantedScope.ts` and its export. `HeldEventTypesPage` and the tile view use it. The cases of
  `useCanEditOverlays.test.tsx` move to the new test, and the old hook goes.
- [x] **T004 (tests, red)** FR-009, FR-010, cameras: with `sse.cameras.read` only, the list and the camera's page show
  their content and none of register, rename, correct the address, retire. With `sse.cameras.write` all are there.
- [x] **T005 (feat)** `CamerasPage.tsx`, `CameraDetailPage.tsx`.
- [x] **T006 (tests, red)** FR-009, FR-010, layouts and walls:
  - With `sse.layouts.read` only, no row has an action or an empty gap, and "New layout" and "New wall" are absent.
  - A wall's page shows its scenes without *Next* and *Show*, and its text does not ask to switch the scene.
- [x] **T007 (feat)** `LayoutsPage.tsx`, `WallsPage.tsx`, `WallDetailPage.tsx`, `ChainRow.tsx`.
- [x] **T008 (tests, red)** FR-009, overlays: with `sse.overlays.read` only, no row has an action, the tile view has no
  link to the editor, and `/overlays/new` and an overlay's edit address answer "Not available to your account".
- [x] **T009 (feat)** `OverlaysPage.tsx`, `TileView.tsx`, `router.tsx`.
- [x] **T010 (tests, red)** FR-009, FR-010, rules and system variables:
  - With `sse.rules.read` only, *Dry run* stays, all else is absent, and the empty text does not say "Create one".
  - With `sse.variables.read` only, the values show without the input, *Set value*, *Archive* and "New variable".
- [x] **T011 (feat)** `RulesPage.tsx`, `SystemVariablesPage.tsx`.
- [x] **T012 (docs)** `.claude/rules/frontend.md`: an action that changes something asks for its scope. The comment in
  `WallForm.tsx` that says every operator holds the scope.
- [x] **T013** Typecheck, lint, format, all frontend tests, guards, `Architecture.Tests`, `playwright test --list`.
- [x] **T014 (phase 5)** The real console with a token whose scopes are cut down. `verification.md`, section slice 1.
- [x] **T015 (phase 6)** Code review. Every finding is fixed or refused in writing.
- [x] **T016 (phase 7)** PR to `develop` with the output of the test tasks.

## Slice 2: roles and accounts exist, and the tests use them (after slice 1)

- [x] **T017 (refactor, green before and after)** FR-014: seven fab refusals also require `RESOURCE_FAB_NOT_AUTHORIZED`:
  `CameraFabResolution`, `EventSourceMode`, `EventTypeRegistry`, `WebhookRegistryFabScoping`, `CrossFabDisable` (which
  today ignores the answer), `IdempotencyKeyFabBinding`, `WebhookRegistrationAudit`. Green with today's accounts.
- [x] **T018 (tests, red)** FR-002, FR-007:
  - `SeededCredentialStrengthTests` counts 16 human accounts with 16 different passwords.
  - New `SeededAccountRoleTests` in `Architecture.Tests`: the role of every seeded account, and that a new account gets
    `user` only. The two service accounts have `admin`. Effective roles count: also those that come from a group, a
    parent group, a composite or the default role, as `RealmGrantGraph` follows them. A realm with `operator` on a fab
    group, as a composite of `user` and as a default role is reported each time, because a wall account would get it.
  - `KioskInheritedPrivilegeIntegrationTests`: `operator` holds `operator` and `user`.
- [x] **T019 (feat)** The realm file: role `operator`, its assignments, `admin` for the two service accounts, and the
  admins `admin@dresden.test`, `admin@berlin.test`, `admin@hamburg.test` and `admin-multi@smart-sentinel-eye.test`
  (Munich and Dresden). `SeededCredentials.cs`.
- [x] **T020 (refactor, green before and after)** FR-014: the 13 files of `CameraCatalog/` do an admin's work as an
  admin of the same fab. Reads stay with the operator.
- [x] **T021 (refactor, green before and after)** FR-014: the 13 files of `EventIngestion/` and their two API helpers.
  The probes that plant a client without a scope sign in an admin, so that the client stays the only reason for the 403.
  The one in `CameraAddressRead` belongs to T020.
- [x] **T022 (refactor, green before and after)** FR-014: the other 17 files, and `Fixtures/LayoutRequests.cs`.
  One of them is `FabGroupClaimIntegrationTests`, which registers its camera as an operator.
- [x] **T023 (refactor, green before and after)** FR-014: `signInAsAdmin` in `e2e/support/sign-in.ts`, used by the 14
  specs, three setups and the camera clean-up that the plan counts. In a spec with both kinds of test, only those that
  do an admin's work change. The clean-up fails loudly when the action is missing.
- [x] **T024** Release build, format, `Architecture.Tests`, guards, frontend lint, `playwright test --list`.
- [ ] **T025 (phase 5)** The realm is imported into the real Keycloak: 16 accounts sign in, and every token holds the
  same scopes as before. The CI runs of both suites. `verification.md`, section slice 2.
- [x] **T026 (phase 6)** Code review, with one question for every changed file: does a refusal name its reason? Security
  review of the realm file.
- [ ] **T027 (phase 7)** PR to `develop` with the test counts before and after.

## Slice 3: the scopes are bound to the roles (US1, US2, US3, US5; needs slices 1 and 2)

- [ ] **T028 (tests, red)**
  - FR-001, FR-003, FR-012: new `RealmScopeRoleTests` in `Architecture.Tests`. The bindings are the table of the spec.
    Every scope of `Scope.cs` is bound or is one of the eight exceptions. Each binding names a scope and a role that
    exist.
  - FR-004, FR-006: every scope of `kiosk-web`, `kiosk-wall` and the clients enrolled at run time is one of the
    exceptions.
  - FR-005, FR-013: each service account has the role for every scope its client lists, optional ones included. The check goes
    through the clients, not the accounts: two clients have a service account that the realm file does not list. Such an
    account has no role. Only the roles the file names for the account count: `RealmGrantGraph` also adds the default
    role, which Keycloak does not give to an account of the realm file.
  - SC-005: each check is also run on a realm that is wrong on purpose, and reports it. These cases are green at once.
  - SC-001, SC-002, FR-008: new `RoleScopeIntegrationTests`, entered in one `ci-shards/*.filter`. The scopes in the
    tokens of the three levels. One request per row and level, and a refusal names `SCOPE_NOT_GRANTED`. Asking for a
    scope by name does not grant it. A new account only reads. A role that is removed is gone after the renewal.
  - FR-004: a device, a kiosk and a webhook client enrolled in the test keep their scopes, and a delivery is accepted.
    The scenario simulator's account is covered by `FabGroupClaimIntegrationTests`.
  - `ConsoleScopeGrantIntegrationTests` and `EventTypeRegistryAuthorizationIntegrationTests` say what an operator holds.
  - SC-003: new `e2e/console-roles.spec.ts`. `admin`, `operator` and `wall-munich` see the pages and actions of US4. The
    wall's session opens the console without a new sign-in and holds no write scope except `sse.events.write`. `operator`
    creates a wall and a rule that switches it. Since slice 2 the browser tests for that sign in as an admin, because
    they also register cameras.
- [ ] **T029 (feat)** The realm file: `scopeMappings`, 7 scopes for `operator` and `admin`, 8 for `admin` only. The
  comment in `Scope.cs`: a new scope also needs a role.
- [ ] **T030 (docs)** ADR-0217 and row 023 of ADR-0000 lose "not built yet". `security-reviewer.md` and
  `infra-reviewer.md`. `README.md` and `DeveloperLanePersistence.cs`: a Keycloak volume from before keeps the old rights
  until it is dropped.
- [ ] **T031** Release build, format, `Architecture.Tests`, guards, frontend lint, `playwright test --list`.
- [ ] **T032 (phase 5)** The real console against the real Keycloak with the three accounts. The scope counts of SC-001.
  A role is removed while a dialog is open: the actions disappear after the renewal, the dialog stays, and its submit is
  refused and says so. `verification.md`, section slice 3.
- [ ] **T033 (phase 6)** Code review and security review. Every finding is fixed or refused in writing.
- [ ] **T034 (phase 7)** PR to `develop` with the output of T028. After the merge #2487 is closed, and #2878 gets a
  comment that the production realm needs the role, the bindings and none of the 16 accounts.

## Dependencies

- The slices run one after the other. Slice 3 needs both earlier ones. Slice 2 needs no code of slice 1 and waits only so
  that one PR is open at a time.
- **Slice 1:** T001 to T003 first. Then T004/T005, T006/T007, T008/T009 and T010/T011 can run in parallel, because they
  share no file. Their commits are put in order afterwards.
- **Slice 2:** T017 to T019 first. Then T020, T021, T022 and T023 can run in parallel.
- **Slice 3:** in order.
- **Contention files (ADR-0109):** `apps/shared` in slice 1, `e2e/support` in slice 2. The realm file is treated as one
  in slices 2 and 3.
