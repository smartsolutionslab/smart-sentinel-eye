# Plan 543: A role decides what an account may do

**Spec**: [spec.md](spec.md) · **Issue**: #2487 · **ADR**: 0217, 0134, 0168, 0181 · **Phase**: 2 · **Status**: approved by the owner on 2027-01-02

## 1. Approach

The realm file decides, Keycloak applies it, and the scopes in the token do the rest. Binding the scopes is a small
change. Everything that silently relied on "everyone may do everything" is the work. So the binding comes last:

1. **The console hides what the session may not do.** Everyone still holds every scope, so nobody sees a difference.
2. **The roles and accounts exist, and the tests use them.** The role `operator`, its assignments, four more admin
   accounts, and every test that does an admin's work signs in as an admin. Nothing is refused yet, so all tests stay
   green.
3. **The scopes are bound to the roles.** From here on the table in the spec is true.

Each slice is one PR, merged before the next one starts. After slices 1 and 2, `develop` behaves as today. The other
order would either break 43 integration test files and 18 browser test files at once, or show users buttons that answer
403.

No endpoint, database, message or service code changes, except comments.

## 2. Where the change lives

**Slice 1: console**

| File | Change |
|---|---|
| `apps/shared/src/hooks/useGrantedScope.ts` | New: whether the session holds one scope. Replaces `useCanEditOverlays` and the check in `HeldEventTypesPage` |
| `apps/management-cameras/…/CamerasPage.tsx`, `CameraDetailPage.tsx` | Register, rename, correct the address, retire: `sse.cameras.write` |
| `apps/management-web/…/LayoutsPage.tsx`, `WallsPage.tsx`, `WallDetailPage.tsx` | All actions, and showing a scene: `sse.layouts.write` |
| `…/OverlaysPage.tsx`, `…/tileView/TileView.tsx` | All actions, and the link to the overlay editor: `sse.overlays.write` |
| `…/RulesPage.tsx`, `…/SystemVariablesPage.tsx` | All actions, the input for a new value, and the empty text that says "Create one": `sse.rules.write`, `sse.variables.write` |
| `apps/management-web/src/app/router.tsx` | `/overlays/new` and the edit address of an overlay need `sse.overlays.write`, or show "Not available to your account" |
| `…/features/ChainRow.tsx` | No empty gap when a row has no action |
| `.claude/rules/frontend.md` | One line: an action that changes something asks for its scope |

*Dry run* stays visible. It is a `POST`, but it needs only `sse.rules.read` and changes nothing.

**Slice 2: roles, accounts, tests**

| File | Change |
|---|---|
| `src/AppHost/Realms/smart-sentinel-eye-realm.json` | Role `operator`; assigned to `operator` and the five `op-*`. Role `admin` for the service accounts of `integration-test-admin` and `scenario-simulator`. Four admins: Dresden, Berlin, Hamburg, Munich with Dresden |
| `tests/Integration.Tests/Fixtures/` | Their credentials; `LayoutRequests` registers cameras as an admin |
| 43 files in `tests/Integration.Tests` | Camera, event-type, event-source, webhook, device and kiosk work signs in as an admin of the same fab |
| `tests/Architecture.Tests/SeededCredentialStrengthTests.cs` | 16 accounts instead of 12 |
| `e2e/support/sign-in.ts`, 14 specs, 3 setups, 1 teardown | `signInAsAdmin` where a camera is registered, changed or retired. All other tests stay on `operator` |

**Slice 3: the binding**

| File | Change |
|---|---|
| `src/AppHost/Realms/smart-sentinel-eye-realm.json` | `scopeMappings`: 7 scopes for `operator` and `admin`, 8 for `admin` only |
| `tests/Architecture.Tests/RealmScopeRoleTests.cs` | New: FR-003, FR-005, FR-007, FR-012, FR-013 |
| `tests/Integration.Tests/Identity/RoleScopeIntegrationTests.cs` and one `ci-shards/*.filter` | New: SC-001, SC-002, FR-002, FR-004, FR-008 |
| `e2e/console-roles.spec.ts` | New: SC-003 and the wall session of US2 |
| `ConsoleScopeGrantIntegrationTests`, `EventTypeRegistryAuthorizationIntegrationTests` | One fact each says that an operator holds every console scope. They now say what an operator holds |
| `src/ServiceDefaults/Authorization/Scope.cs`, `src/AppHost/DeveloperLanePersistence.cs` | Comments: a new scope also needs a role; an old Keycloak volume keeps "everyone may do everything" |
| ADR-0217, ADR-0000 row 023, `security-reviewer.md`, `infra-reviewer.md`, `README.md` | "Not built yet" goes; a new scope is also bound to a role in the realm file; the note on the Keycloak volume |

**Contention files (ADR-0109):** `apps/shared` in slice 1, `e2e/support` in slice 2. The realm file is not on that list,
but is treated the same: no other open PR may touch it during slices 2 and 3.

## 3. Decisions

- **Four more seeded admins, not accounts planted by each test.** 20 test files need an admin of Dresden alone, 15 of
  Munich and Dresden, 6 of Berlin, 2 of Hamburg. *Rejected:* giving the existing `op-*` accounts both roles. Then no
  test would ever run as a plain operator of those fabs, and a missing binding would stay unnoticed. *Rejected:* using
  the harness client, because it belongs to Munich only and these tests are about fabs. **Cost:** four more accounts
  with a published password that the production realm must leave out (#2878).
- **A test that expects a fab refusal also checks its code.** Five tests would stay green after slice 3 and prove the
  wrong thing: they check only the status 403, or nothing, and a missing scope answers 403 too. They are
  `CameraFabResolution`, `EventSourceMode`, `EventTypeRegistry`, `WebhookRegistryFabScoping` and `CrossFabDisable`.
  They, and two more that check only the status, now require `RESOURCE_FAB_NOT_AUTHORIZED`. This happens in slice 2,
  where it is seen green before any scope is bound.
- **Actions are hidden on the page, not inside dialogs and forms.** A dialog that is already open stays open when a role
  is removed. Its submit is refused, and the existing 403 text names the missing scope. That is what US4 asks for.
  *Rejected:* closing it, because what the user typed would be lost without a word.
- **Without a session the hook answers no.** A missing scope never shows an action by accident. About 32 page tests
  mount a page without scopes; their setup gets a session that holds them. Their assertions do not change.
- **`signInAsOperator` stays an operator.** *Rejected:* making it an admin and leaving all browser tests alone. Then the
  suite would no longer show that an operator can run a wall.
- **The camera clean-up moves to the admin in slice 2.** As an operator it would not fail in slice 3. It would find no
  button, log "skipped" and let the cameras pile up.
- **The binding is written into the realm file,** as ADR-0217 says. Measured there: Keycloak 26.6.4 imports it and
  applies it to browser sign-ins, silent sign-ins, renewals and service accounts.

## 4. Tests

| Slice | Phase 4a | What is proved |
|---|---|---|
| 1 | **red** | Per page: with the read scope only, no action is there and the content is. With the write scope, the actions are there. The two overlay addresses answer "Not available". The hook: no session, no scope, scope granted, scope gone after a renewal |
| 2 | **green** | The moved tests pass before and after the change. The seven stricter fab checks are seen green with the current accounts first |
| 2 | **red** | Architecture: the realm has 16 human accounts, and each has the roles of FR-007 |
| 3 | **red** | Architecture: the realm binds every scope or names it as an exception. Integration: the table of the spec, one request per row for `admin`, `operator` and a wall account, with the refusal's code. A device, a kiosk and a webhook client enrolled at run time hold their old scopes, and a webhook delivery is accepted. A new account reads only. A removed role is gone after a renewal |
| 3 | **red** | Browser: the three accounts see the pages and actions of US4. The wall's session opens the console without a new sign-in and gets no write scope except `sse.events.write` |

The architecture tests work on a realm passed in, like `RealmGrantGraph`. Each gets a deliberately wrong one: a scope
without a role, a role that does not exist, a service account without its role, and an account that gets a role through
a group, a composite or the default role (SC-005).

Two existing assertions change because the behaviour they pin changes: `operator` no longer holds `sse.cameras.write`,
and its roles are `operator` and `user` instead of `user` alone. The second belongs to slice 2. Both are named in their
PR.

CI picks the jobs by the changed files. A change of the realm file runs every integration and browser test, a change in
`apps/shared` every frontend package and every browser test. That is what each slice needs.

## 5. Verification (phase 5)

- **Slice 1:** the real console with a token whose scopes are cut down in the browser, as
  `operator-shell-federation.spec.ts` does.
- **Slice 2:** the whole integration and browser suites in CI, with the same number of tests or more.
- **Slice 3:** on a fresh stack, `admin`, `operator` and `wall-munich` in the real console. The scope counts of SC-001
  are read from the tokens. A wall runs as before. A role is removed while the console is open.

The whole stack runs on the development machine in a throwaway worktree, with a stock MQTT broker in place of our own
image, which cannot be built there. Three MQTT access tests need our image, so only CI covers them.

Latency: N/A, no leg is touched.

## 6. Risks

- **A test is missed in slice 2 and turns red in slice 3.** That is the harmless case, because it is loud. Slice 3 then
  moves that test first, in a commit of its own before the binding.
- **A test stays green and proves less.** The five known cases are handled. Every other changed file is checked for a
  refusal without a code during review.
- **A persistent development stack keeps the old realm.** It looks healthy and lets everyone do everything. The comment
  and the README say to drop the Keycloak volume; CI always starts fresh.
- **Another PR adds an action to the console without asking for its scope.** The rule file says so, and the browser test
  of slice 3 covers the pages of today. A test that finds any future button does not exist.
- **Reading accounts lose the tile view.** It opens only from the layout editor, which needs `sse.layouts.write`.
  Accepted: it is a tool for editing, and the wall itself shows the result.

## 7. Constitution and ADR check

- §II value objects: no domain model changes.
- §III context boundaries: no reference between contexts. `Shared.Contracts` and `Shared.Kernel` stay untouched.
- §IV latency: N/A, sign-in and console pages are off every leg.
- §VIII: authorization stays a scope check at every endpoint plus the fab group.
- ADR-0168: navigation and actions go by scopes, never by role. ADR-0166: refusals stay inline.
- ADR-0134, ADR-0181: the wall client's scopes and the offline privilege do not change.
- No new ADR is needed; ADR-0217 decided the table, the mechanism and the exceptions.
- Agent briefs: `security-reviewer.md` and `infra-reviewer.md` say that the PR names the role of a new scope. Slice 3
  adds that the realm file binds it and a test checks that.
