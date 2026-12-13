# Tasks: A spent session is not a revoked screen, the retry ladder backs off, and expiry never sends a screen away

**Spec**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Issue**: #3304. There are no per-task issues.

**Board**: `gh issue view 3304` lists no project from this session, probably because the token lacks `read:project`. The lane's
pick found the issue eligible. Confirm the card on Project #13 before claiming the phase-3 gate.

**Engineer**: frontend (`apps/kiosk-web` only). The production change is `apps/kiosk-web/src/app/useSessionExpiry.ts` and
`apps/kiosk-web/src/app/identityFailure.ts`. **No** change to `App.tsx`, the screens, `apps/shared`, `apps/management-web`, the realm,
`oidcConfig`, the AppHost or any backend. **No infra-engineer task.**

**Phase 4a colour: red (behaviour-changing).** R1 to R9 must be observed failing on `71118f14` for the reason plan §Tests gives, and be
quoted verbatim in the PR. An R-test that arrives green is a phase-4 failure: stop and report, and do not adjust it. G1 to G4 and every
existing test are guards, green before and after.

**Never touched by the engineer**: `App.sessionExpiry.test.tsx`, `App.sessionExpiry.adversarial.test.tsx`, `App.test.tsx`,
`App.boundary.test.tsx`, `app/useSessionExpiry.test.ts`, `app/identityFailure.test.ts` and `app/retrySchedule.test.ts`.

**§IV**: no leg changes. This is availability only (spec header).

Format: `[ID] [P?] [Story] (role) Description`. `[P]` means the task owns files that no other open task touches (ADR-0109).

## Phase 1: Baseline

- [ ] **T001** (test-writer) On the branch with a clean tree (`node_modules` is already installed; if it is not, run
      `pnpm install --frozen-lockfile` at the root), run `pnpm --filter @smart-sentinel-eye/kiosk-web test`, `… lint` and `… typecheck`,
      and record the pass counts. If anything is already red, stop and report it. **Touches**: nothing tracked.

## Phase 2: Red first (test-writer)

- [ ] **T002** (test-writer) **Harness completion, characterisation.** Add
      `settings: { scope: 'openid', silentRequestTimeoutInSeconds: 10 }` to every hand-built `useAuth` / `AuthContextProps` double in
      `apps/kiosk-web/src/App.test.tsx`, `apps/kiosk-web/src/App.boundary.test.tsx` and `apps/kiosk-web/src/app/useSessionExpiry.test.ts`
      (plan §Tests, *Harness completion*). Change no assertion, name or setup otherwise. Run the three files on unfixed code: they must
      be green, with the same counts as T001. Commit as `test(kiosk-web): …`, with the reason (the real context always carries
      `settings`) in the body. **Touches**: those three files. Depends on T001.
- [ ] **T003** [US1, US2, US3] (test-writer) **New** `apps/kiosk-web/src/App.sessionExpiry.test.tsx` with **R1 to R9** and **G1 to G4**,
      exactly as plan §Tests specifies:
      - the real `react-oidc-context` and `oidc-client-ts`, and a real `UserManager` injected by mocking `./app/auth`;
      - the router replaced by the counting `WallStandIn`;
      - `fetch` routed by URL, with a hang that honours `init.signal`;
      - `silentRequestTimeoutInSeconds: 2`;
      - jitter pinned where timing is asserted, and `automaticSilentRenew: false` for the restart cases;
      - `afterEach` settles every pending token request first;
      - settling on conditions only (ADR-0150), with sentence-style names (ADR-0053).

      **Touches**: that one new file. Depends on T002.
- [ ] **T004** [US1, US2, US3] (test-writer) Run the new file, then the whole app suite, lint and typecheck. Capture the output
      **verbatim**. The expected reds:

      | Test | Expected red |
      |---|---|
      | R1, R2, R3 | the not-authorized screen, and no redirect |
      | R4, R5 | `signinRedirect` called at expiry |
      | R6 | `renewSession()` never settles |
      | R7 | `Attempt 3` never appears |
      | R8 | two attempts in flight |
      | R9 | no request is ever aborted |

      G1 to G4 and every pre-existing test must be green, and lint and typecheck clean. A red for any other reason is not the red asked
      for: a harness error, a discovery request, a test leaking into the next through the gateway, or a timeout where a redirect was
      expected. Fix the harness and re-run. Commit as `test(kiosk-web): …`. The commit must build. Depends on T003.

## Phase 2b: Adversarial pass (test-adversary)

- [ ] **T005** [US1, US2, US3] (test-adversary) **New** `apps/kiosk-web/src/App.sessionExpiry.adversarial.test.tsx`, with the same
      harness in its own file, carrying probes 1 to 5 of plan §Adversarial pass:
      1. expiry together with the gateway renewer;
      2. the stale-grant race on a slow first render;
      3. interactive after recoverable stops the ladder;
      4. `retryNow` at the ceiling;
      5. refused is never overwritten by recoverable.

      Run it on unfixed code and report each probe's colour **verbatim**, with a reading of whether it exposes this slice's rules
      (FR-001 to FR-009) or something outside them. In-slice reds are committed as `test(kiosk-web): …` and join the engineer's brief.
      Out-of-scope findings go to the lead as follow-ups, and are left out of the commit or marked `it.skip` with the issue number, as
      the lead decides. **Touches**: that one new file. Depends on T004.

## Phase 3: Fix (frontend-engineer)

The engineer receives T004's and T005's output as its brief and may not edit, skip or relax any test above. Each task below is one
commit that builds on its own. Tests owned by a later task stay red until that task lands; this is expected (CLAUDE.md, "Builds is not
passes").

- [ ] **T006** [US2, US3] (frontend-engineer) **The bounded renewal** (plan §2a, §2f; FR-004). In `useSessionExpiry.ts`, add one stable
      `useCallback` that calls `auth.signinSilent` with `silentRequestTimeoutInSeconds: auth.settings.silentRequestTimeoutInSeconds`,
      and use it from the registered renewer, the restart attempt and the ladder. Add a one-line *why* comment: the library drops its
      own timeout when none is passed. Expected green after this task: R6, R9. Commit as `fix(kiosk-web): …`.
      **Touches**: `apps/kiosk-web/src/app/useSessionExpiry.ts`. Depends on T004 and T005.
- [ ] **T007** [US2] (frontend-engineer) **Expiry renews instead of redirecting** (plan §2d; FR-005). The `addAccessTokenExpired`
      subscription runs one bounded renewal through T006's function, guarded by: no redirect started, no verdict, and no renewal of the
      hook's own in flight. On `null` it waits `CAUSE_SETTLING_MS` and falls back to the cause-less path, as the restart attempt does. If
      the two share a function, the restart attempt's behaviour stays identical. Expected green: R4, R5, and G4 still green. Commit as
      `fix(kiosk-web): …`. **Touches**: `apps/kiosk-web/src/app/useSessionExpiry.ts`. Depends on T006.
- [ ] **T008** [US3] (frontend-engineer) **The ladder backs off and never forks** (plan §2c recoverable branch, §2e; FR-006, FR-007).
      `setAttempt(1)` only when the previous verdict was not recoverable, read before it is overwritten. The ladder effect's dependencies
      become `[identityFailure, attempt, <the bounded renewal>]`. Expected green: R7, R8. Commit as `fix(kiosk-web): …`.
      **Touches**: `apps/kiosk-web/src/app/useSessionExpiry.ts`. Depends on T007.
- [ ] **T009** [US1] (frontend-engineer) **A spent session is interactive on a session-bound screen** (plan §1, §2b, §2c; FR-001 to
      FR-003, FR-009). Make these changes:
      - In `identityFailure.ts`, add the description reader and the new grant-aware function. Leave `classifyIdentityFailure` untouched,
        and correct the `interactive` doc comment.
      - In `useSessionExpiry.ts`, classify with the new function, using the grant kind from `auth.settings.scope`.
      - The interactive branch sets the verdict ref to `interactive`, widening its type, and clears `identityFailure`. It then asks for
        sign-in through the guard-then-redirect tail, factored into a local function. It must not pass through the cause-less branch's
        `renewalInFlight || verdict` early return.

      Expected green: R1, R2, R3, with G1 to G3 still green. Commit as `fix(kiosk-web): …`. **Touches**:
      `apps/kiosk-web/src/app/identityFailure.ts` and `apps/kiosk-web/src/app/useSessionExpiry.ts`. Depends on T008.
- [ ] **T010** (frontend-engineer) Re-run everything in plan §Runs:
      - R1 to R9 and any in-slice adversarial reds are now green;
      - G1 to G4 and every pre-existing test are green and **unmodified** since T002/T004/T005;
      - lint, typecheck and `pnpm format:check` are clean.

      Verify that each commit from T006 to T009 builds on its own, for example
      `git rebase --exec 'pnpm --filter @smart-sentinel-eye/kiosk-web typecheck' origin/develop`. Never `--no-verify`.
      Depends on T009.

T006 to T009 all touch `useSessionExpiry.ts`, so they are serial and none is `[P]`. The order is fixed: T007 uses T006's function, and
T009's interactive branch relies on T008's transition-aware recoverable branch sitting beside it.

## Phase 4: Verify (phase 5)

- [ ] **T011** [US1, US2, US3] (lead, `/verify`) Run the spec's *Independent end-to-end test procedure* (steps 1 to 3) on the dev stack
      as an ad-hoc Playwright script (not committed). Observe SC-011:
      - US1: a refused refresh sends a non-wall screen to sign in and back to the same layout;
      - US3: the gaps grow 2, 4, 8, 16, 30 s;
      - US2: a wall whose token expires against a hanging provider stays on its own origin and recovers after unrouting.

      If practical, observe the unfixed build too. Write the verification note on the PR. No latency figure is needed, since no §IV leg
      changes. Depends on T010.

## Phase 5: QA (phase 6)

- [ ] **T012** [US1, US2, US3] (frontend-reviewer, security-reviewer) Review the diff, the two new test files and T002's harness
      completion, against plan §Phase 6 reviewers. Resolve every finding, or accept it in writing. Depends on T010. Can run alongside
      T011.

## Dependencies and parallelism

```
T001 → T002 → T003 → T004 → T005 → T006 → T007 → T008 → T009 → T010 → {T011, T012}
```

There is no foundational task beyond the T001 baseline and T002's harness completion. The slice is deliberately serial:
- T002, T003 and T005 own disjoint files, but each depends on the previous one's output (the harness, then the red evidence).
- T006 to T009 share one production file.
- T011 and T012 can run in parallel.

## Follow-ups (for the orchestrator to file; not tasks of this slice)

Plan §Follow-ups, F1 to F7:
- F1: comment on #3391 (the kiosk is affected hourly).
- F2: human; `oidc-client-ts` drops its own refresh timeout. This also corrects #3396's premise.
- F3: human; `Session not active`.
- F4: human, the wall's posture; the gateway's cause-less path can still redirect a wall.
- F5: a provider-contract guard on the descriptions.
- F6: a refactor; the unreachable `.catch` branches and the rejecting double.
- F7: human; correct the constitution's "twice a day".
