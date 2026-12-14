# Tasks: A spent session is not a revoked screen, the retry ladder backs off, and expiry never sends a screen away

**Spec**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Issue**: #3304. There are no per-task issues.

**Revision 2** (2026-12-14) adds the following, after the adversarial pass:
- T013 to T015: the harness corrections, R10 and the red re-run;
- T016: the `auth.ts` settings;
- FR-010 inside T009.

T001 to T005 are done; their SHAs are from after the rebase onto `83590b35`.

**Revision 3** (2026-12-14) adds T017 and T018, after the fix (`d29a1fcd`, `ac9fd6fb`) failed one adversarial case:
- T017 (test-writer): R11, and the re-observed red;
- T018 (frontend-engineer): single flight, FR-012.

T010 now depends on T018, and names the formatting command correctly.

**Board**: `gh issue view 3304` lists no project from this session, probably because the token lacks `read:project`. The lane's
pick found the issue eligible. Confirm the card on Project #13 before claiming the phase-3 gate.

**Engineer**: frontend (`apps/kiosk-web` only). The production change is:
- `apps/kiosk-web/src/app/useSessionExpiry.ts`;
- `apps/kiosk-web/src/app/identityFailure.ts`;
- two settings in `apps/kiosk-web/src/app/auth.ts`.

**No** change to `App.tsx`, the screens, `apps/shared`, `apps/management-web`, the realm, the AppHost or any backend. No client,
scope, lifetime or storage change in `oidcConfig`. **No infra-engineer task.**

**Phase 4a colour: red (behaviour-changing).** The following must be observed failing on unfixed production code (`7e4e93ad`)
for the reason plan §Tests gives, and be quoted verbatim in the PR:
- R1 to R9, after T013's corrections;
- R10;
- the adversarial file's in-slice reds;
- *(revision 3)* for FR-012, on `ac9fd6fb`:
  - the adversarial case *A wall whose token expires while discovery hangs ends the renewal its expiry starts within the bound*;
  - R11.

An R-test that arrives green is a phase-4 failure: stop and report, and do not adjust it. The rest are guards, green before and
after: G1 to G4, the adversarial file's guards (the `f01` guard included), and every existing test.

**Never touched by the engineer**: `App.sessionExpiry.test.tsx`, `App.sessionExpiry.adversarial.test.tsx`, `App.test.tsx`,
`App.boundary.test.tsx`, `app/useSessionExpiry.test.ts`, `app/identityFailure.test.ts`, `app/retrySchedule.test.ts`,
`app/auth.test.ts`, `app/authBase.test.ts` and `app/wallMode.test.ts`.

**§IV**: no leg changes. This is availability only (spec header).

Format: `[ID] [P?] [Story] (role) Description`. `[P]` means the task owns files that no other open task touches (ADR-0109).

## Phase 1: Baseline

- [x] **T001** (test-writer) Baseline on `427a19de` (now `ddade046`): 50 files and 481 tests passed; lint and typecheck clean.

## Phase 2: Red first (test-writer)

- [x] **T002** (test-writer) Harness completion, characterisation: `114f235f`. 31/31 before and after, on unfixed code.
- [x] **T003** [US1, US2, US3] (test-writer) The new `App.sessionExpiry.test.tsx` with R1 to R9 and G1 to G4: `08a34cde`.
- [x] **T004** [US1, US2, US3] (test-writer) Its reds were observed and recorded (`08a34cde`). R2 and R3 are re-observed in T015,
      after T013's corrections.

## Phase 2b: Adversarial pass (test-adversary)

- [x] **T005** [US1, US2, US3] (test-adversary) `App.sessionExpiry.adversarial.test.tsx`: `7e4e93ad`. 57 cases. On unfixed code, 23
      are red and 34 green, stable over five runs. Under revision 1's design, 5 are red. Under the reference fix plus `f01` plus
      `requestTimeoutInSeconds: 10`, all 57 are green. Its findings are settled in spec §Revision 2.

## Phase 2c: Revision 2 tests (test-writer)

- [x] **T013** [P] [US1] (test-writer) **Harness corrections to the frozen red file** (plan §Revision 2; spec premise 4c). In
      `apps/kiosk-web/src/App.sessionExpiry.test.tsx`:
      1. The settle helper (`:183-184`) also settles on the *Session expired* heading, by role and name. Rename it to say so.
      2. The `signinRedirect` spy (`:162`) returns a promise that never settles, in place of `mockResolvedValue()`.

      **Change no assertion, test name or other setup.** Commit as `test(kiosk-web): …`. The body declares both edits as harness
      corrections, and gives each reason: R3's correct outcome is neither of the two conditions; a real redirect never returns.
      **Touches**: that one file. Depends on T005.
- [x] **T014** [P] [US2, US3] (test-writer) **R10, and the production pass-through** (plan §Revision 2). In
      `apps/kiosk-web/src/App.sessionExpiry.adversarial.test.tsx`:
      - `asConfiguredForProduction` also reads `maxSilentRenewTimeoutRetries` from production's `oidcConfig`. This is a declared
        harness change.
      - Add R10, *A wall whose automatic renewal meets a hanging discovery hands the timeout to the ladder instead of retrying every
        five seconds*, to the block *A renewal that has to ask for discovery first*. Use the setup, settle and assertions in the plan.

      Change no other case. Commit as `test(kiosk-web): …`. **Touches**: that one file. Depends on T005.
- [x] **T015** [US1, US2, US3] (test-writer) Run both files on unfixed production code. Capture the output **verbatim**, three runs
      each, so a timing red is not mistaken for a reason. Expected:

      | File / test | Expected on unfixed code |
      |---|---|
      | `App.sessionExpiry.test.tsx` | 10 red, 4 green |
      | R2 | red: `signinRedirect` called 0 times |
      | R3 | red: the *Session expired* heading is absent |
      | R1, R4 to R9 | red, with the reasons T004 recorded |
      | `App.sessionExpiry.adversarial.test.tsx` | 24 red (T005's 23, plus R10), 34 green |
      | R10 | red: no `silentRenewError` within the bound |

      Then run the whole app suite, lint and typecheck: every pre-existing test is green, and both are clean. **A red for any other
      reason is not the red asked for.** That includes a harness error, a stray request, or a leak into the next test. Fix the
      harness, declare it, and re-run. This task records output; it changes no tracked file unless a harness fix is needed.
      Depends on T013 and T014.

## Phase 3: Fix (frontend-engineer)

The engineer receives T004's, T005's and T015's output as its brief, and may not edit, skip or relax any test above. Each task
below is one commit that builds on its own. Tests owned by a later task stay red until that task lands; this is expected
(CLAUDE.md, "Builds is not passes").

- [x] **T006** [US2, US3] (frontend-engineer) **The bounded renewal** (plan §2a, §2f; FR-004).
      - In `useSessionExpiry.ts`, add one stable `useCallback` that calls `auth.signinSilent` with
        `silentRequestTimeoutInSeconds: auth.settings.silentRequestTimeoutInSeconds`.
      - Use it from the registered renewer, the restart attempt and the ladder.
      - Add a one-line *why* comment: the library drops its own timeout when none is passed.

      Expected green: R6, R9. Commit as `fix(kiosk-web): …`. **Touches**: `apps/kiosk-web/src/app/useSessionExpiry.ts`. Depends on
      T015.
- [x] **T007** [US2] (frontend-engineer) **Expiry renews instead of redirecting** (plan §2d; FR-005).
      - The `addAccessTokenExpired` subscription runs one bounded renewal through T006's function. It is guarded by three
        conditions: no redirect started, no verdict, and no renewal of the hook's own in flight.
      - On `null`, it waits `CAUSE_SETTLING_MS` and falls back to the cause-less path, as the restart attempt does.
      - If the two share a function, the restart attempt's behaviour stays identical.

      Expected green: R4, R5; G4 still green. Commit as `fix(kiosk-web): …`. **Touches**:
      `apps/kiosk-web/src/app/useSessionExpiry.ts`. Depends on T006.
- [x] **T008** [US3] (frontend-engineer) **The ladder backs off and never forks** (plan §2c recoverable branch, §2e; FR-006, FR-007).
      - Call `setAttempt(1)` only when the previous verdict was not recoverable, reading it before it is overwritten.
      - The ladder effect's dependencies become `[identityFailure, attempt, <the bounded renewal>]`.

      Expected green: R7, R8, and the adversarial StrictMode probe (the guard for the dependency rule that R8 cannot see; plan
      §Revision 2). Commit as `fix(kiosk-web): …`. **Touches**: `apps/kiosk-web/src/app/useSessionExpiry.ts`. Depends on T007.
- [x] **T009** [US1] (frontend-engineer) **A spent session is interactive on a session-bound screen, and never overrides a refusal**
      (plan §1, §2b, §2c; FR-001 to FR-003, FR-009, FR-010).
      - In `identityFailure.ts`, add the description reader and the new grant-aware function. Leave `classifyIdentityFailure`
        untouched, and correct the `interactive` doc comment.
      - In `useSessionExpiry.ts`, classify with the new function, using the grant kind from `auth.settings.scope`.
      - **An interactive classification while the verdict is refused is logged and goes no further** (FR-010; the adversary's
        `f01`).
      - Otherwise the interactive branch sets the verdict ref to `interactive`, widening its type, and clears `identityFailure`. It
        then asks for sign-in through the guard-then-redirect tail, factored into a local function. It must not pass through the
        cause-less branch's `renewalInFlight || verdict` early return.

      Expected green: R1, R2, R3, and the adversarial interactive cases. These stay green: G1 to G3, and the `f01` guard, *A screen
      already shut out is not sent to sign in by a late answer that its session ended*. Commit as `fix(kiosk-web): …`. **Touches**:
      `apps/kiosk-web/src/app/identityFailure.ts` and `apps/kiosk-web/src/app/useSessionExpiry.ts`. Depends on T008.
- [x] **T016** [P] [US2, US3] (frontend-engineer) **The provider's timeout, once, and one retry ladder** (plan §3; FR-004, FR-011).
      In `oidcConfig` in `apps/kiosk-web/src/app/auth.ts`, add `requestTimeoutInSeconds: 10` and `maxSilentRenewTimeoutRetries: 0`,
      each with its one-line *why* from plan §3. **Leave `silentRequestTimeoutInSeconds` unset.** Change nothing else in the file.
      - Expected green: R10 and the four discovery probes. If a probe also needs T006, it goes green when the second of the two lands.
      - Must stay green and unmodified: `auth.test.ts`, `authBase.test.ts`, `wallMode.test.ts` and `App.test.tsx`.

      Commit as `fix(kiosk-web): …`. **Touches**: `apps/kiosk-web/src/app/auth.ts` only, a file T006 to T009 do not touch. Depends on
      T015.
## Phase 3b: Revision 3, one renewal at a time

- [x] **T017** [US3] (test-writer) **R11, and FR-012's red on the fix as it stands** (plan §Revision 3).
      1. On `ac9fd6fb`, re-run the adversarial case *A wall whose token expires while discovery hangs ends the renewal its expiry
         starts within the bound* alone, three times. Capture the output verbatim. Expected every time: `requests the expiry started
         still out after the bound: expected 1 to be +0`.
      2. Add **R11** to `apps/kiosk-web/src/App.sessionExpiry.test.tsx`, exactly as plan §Revision 3 specifies: a spy on
         `manager.signinSilent`, the held ladder attempt, `renewSession()` read synchronously, and release-then-await as the settle.
         Use no fixed sleep.
      3. Run R11 on `ac9fd6fb` three times, verbatim. Expected red: the spy's count moves by one across `renewSession()`, and two
         token requests are made.

      A red for any other reason is not the red asked for: fix the setup and re-run. Change no other case in either file. Commit as
      `test(kiosk-web): …`, with the output in the body or recorded in the lane log. **Touches**:
      `apps/kiosk-web/src/App.sessionExpiry.test.tsx`. Depends on T009 and T016.
- [x] **T018** [US2, US3] (frontend-engineer) **The hook's renewals are single-flight** (plan §2g; FR-012). In `useSessionExpiry.ts`
      only:
      - the bounded renewal keeps the promise of the request it started, and returns that promise to any caller while it is
        unsettled;
      - it clears the promise in a `.finally` chained before the promise is handed out;
      - it stays a stable `useCallback`, and no call site changes;
      - `renewalInFlight` and FR-005's guard stay as they are;
      - the library's automatic renewal is not joined;
      - one line of *why*.

      **Do not** filter, delay or drop `silentRenewError` or `auth.error` (spec §Revision 3, rejected alternatives).

      Expected green: the adversarial discovery case, and R11. These must stay green and **unmodified**: R10, the `f01` guard, the
      StrictMode probe, R8, and every other case. A scratch version of exactly this passed both files at 72 of 72 (spec §Revision 3);
      with R11 it is 73. Commit as `fix(kiosk-web): …`. **Touches**: `apps/kiosk-web/src/app/useSessionExpiry.ts`. Depends on
      T017.
- [x] **T010** (frontend-engineer) Re-run everything in plan §Runs:
      - every case in `App.sessionExpiry.test.tsx` (15, R11 included) and `App.sessionExpiry.adversarial.test.tsx` (58) is green.
        Under heavy load, a case that stalls far past its own timeout is a stall artefact. Re-run that file alone before reading it
        as a failure, and quote both runs;
      - every pre-existing test is green, and **unmodified** since T002, T004, T005, T013, T014 and T017;
      - lint and typecheck are clean;
      - formatting is clean, by `pnpm exec prettier --check` on the changed files, or by `pnpm format:check` run **from the
        repository root**. `apps/kiosk-web` has no `format:check` script of its own.

      Verify that each commit from T006 to T018 builds on its own, for example
      `git rebase --exec 'pnpm --filter @smart-sentinel-eye/kiosk-web typecheck' origin/develop`. Never `--no-verify`. Depends on
      T018.

T006 to T009 all touch `useSessionExpiry.ts`, so they are serial, and none of them is `[P]`. Their order is fixed: T007 uses T006's
function, and T009's interactive branch relies on T008's transition-aware recoverable branch sitting beside it. T016 owns
`auth.ts` alone and can land at any point after T015. If two engineers work at once, the lead orders the commits.

## Phase 4: Verify (phase 5)

- [x] **T011** [US1, US2, US3] (lead, `/verify`) Run the spec's *Independent end-to-end test procedure* (steps 1 to 4) on the dev stack
      as an ad-hoc Playwright script (not committed). Observe SC-011:
      - US1: a refused refresh sends a non-wall screen to sign in and back to the same layout;
      - US3: the gaps grow 2, 4, 8, 16, 30 s;
      - US2: a wall whose token expires against a hanging provider stays on its own origin and recovers after unrouting;
      - US2, discovery: a hanging discovery is aborted at about 10 s, handed to the ladder, and never retried at a flat 5 s.

      If practical, observe the unfixed build too. Write the verification note on the PR. No latency figure is needed, since no §IV leg
      changes. Depends on T010.

      Done on `2d86eb9f` (2026-12-14): PASS on every step, with US2 on the wall for both the token hang and the discovery hang,
      and FR-012's single flight after a gateway 401.
      - The ladder's gaps were 1.6, 4.0, 9.2, 15.4 and 33.0 s, with at most 1 request in flight.
      - Every hung discovery was aborted at 10.0 s.
      - The counterfactual on develop `332d22ff` showed "no longer authorized", and a flat 2 s ladder with up to 3 requests in
        flight.
      - Outside this slice: the interactive return shows the picker under the layout's URL, because the router misses
        `onSigninCallback`'s `replaceState`. That is pre-existing.

      The note is in the lane log, `verify_3304.md`.

## Phase 5: QA (phase 6)

- [ ] **T012** [US1, US2, US3] (frontend-reviewer, security-reviewer) Review the diff, the two test files, T002's harness completion
      and T013's and T014's harness changes, against plan §Phase 6 reviewers, including A7, A8 and §2g's single flight. Resolve every finding, or accept it
      in writing. Depends on T010. Can run alongside T011.

## Dependencies and parallelism

```
T001 → T002 → T003/T004 → T005 → {T013 [P], T014 [P]} → T015 → T006 → T007 → T008 → T009 ─┐
                                                              └──→ T016 [P] ───────────────┴→ T017 → T018 → T010 → {T011, T012}
```

- **T013 and T014 own disjoint files and can run in parallel.** T015 needs both.
- **T016 owns `auth.ts` alone**, so it is parallel to T006 to T009.
- **T006 to T009 share one production file**, and so does T018.
- **T017 needs the fix as it stands** (`ac9fd6fb`) to observe FR-012's red. T018 needs T017's output as its brief.
- **T011 and T012 can run in parallel.**
- There is no foundational task beyond the baseline and the test commits.

## Follow-ups (for the orchestrator to file; not tasks of this slice)

Plan §Follow-ups, F1 to F12:
- F1: comment on #3391 (the kiosk is affected hourly).
- F2: human; `oidc-client-ts` drops its own refresh timeout. This also corrects #3396's premise.
- F3: human; `Session not active`.
- F4: human, the wall's posture; the gateway's cause-less path can still redirect a wall.
- F5: a provider-contract guard on the descriptions.
- F6: a refactor; the unreachable `.catch` branches and the rejecting double.
- F7: human; correct the constitution's "twice a day".
- F8: human; comment on #3391. A disabled operator past the refresh token reaches the sign-in form (A7). The realm's lifetimes are
  the remedy. If a human rules against the form, #3304 takes `agent:blocked`.
- F9: pre-existing spec 051 FR-014; *recoverable* overwrites *refused*. The probes are in `_lane/adversary_3304_oos_block.tsx`.
- F10: UX; "Signing in…" covers each bounded attempt, and hides *Try now*.
- F11: test hygiene; the `afterEach` spy-restore leak (relayed from T005).
- F12: comment on #3396; the kiosk's `maxSilentRenewTimeoutRetries: 0`, and why it does not decide the console's question.
