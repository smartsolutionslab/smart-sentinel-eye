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

**Revision 4** (2026-12-14) adds T019 to T028, after the phase-6 review of `2d86eb9f` (`_lane/review_3304.md`):
- T019 and T020 (test-writer): R12 to R16, red; G5, characterisation;
- T021 (test-writer): the classifier's unit cases, characterisation;
- T022 and T023 (frontend-engineer): the fixes for FR-010 and FR-009;
- T024 to T026 (frontend-engineer): the refactor and the comments, characterisation;
- T027: the gate;
- T028: an optional phase-5 re-check.

T012 stays open until its reviewers have seen the revision-4 delta.

**Revision 5** (2026-12-14) adds T029 to T033, after the security re-review of `ba8835b5` (`_lane/review_3304.md`, section
*Revision 4 security re-review*):
- T029 (test-writer): the stall harness change, characterisation;
- T030 (test-writer): R17 to R19, red;
- T031 (frontend-engineer): the fallback waits for the commit, not the clock (FR-013);
- T032 (frontend-engineer): `describeCause` returns a string by construction (F-B), characterisation;
- T033: the gate, with a stability check and a counterfactual.

It also ticks T019 to T021, which landed in revision 4 (`253af18d` holds T019 and T020; `16cdc2d0` is T021). T012 now waits
for the revision-5 delta as well.

**Revision 6** (2026-12-14) adds T034 to T048, after the phase-6 `/code-review high` and the T012 delta review of `c46db92a`
(`_lane/review_3304.md`, section *Combined dispositions → revision 6*):
- T034 and T035 (test-writer): the declared rename-only and comment-only test edits (N-1, CR-f, I-1), characterisation;
- T036 (test-writer): R20, red, and G6 ×2, characterisation (CR-a);
- T037 (test-writer): R21 ×2, red (CR-b);
- T038 (test-writer): **withdrawn** `[-]`. It would have amended R12 and R13 into FR-016's reds;
- T039 (frontend-engineer): the ladder's rejection is classified with the grant (FR-014);
- T040 (frontend-engineer): each error object is classified once (FR-015);
- T041 (frontend-engineer): **withdrawn** `[-]`. It would have stopped a refused screen's renewer (FR-016);
- T042 (frontend-engineer): `describeCause` logs `typeof` for a non-object cause (N-7), characterisation;
- T043 to T045 (frontend-engineer): comment-only commits in `useSessionExpiry.ts`, `identityFailure.ts` and `auth.ts`
  (I-1, N-2, N-9, CR-e);
- T046: the gate, with stability, the per-commit check and a counterfactual per fix;
- T047 (frontend-reviewer): a delta review of revision 6 only;
- T048 (security-reviewer): one security pass over the revision-5 and revision-6 deltas together.

**N-8 is decided: option (b)** (the coordinator, 2026-12-14). Revision 4's decision stands: R12 and R13 already encode a late
401 after refused running one bounded renewal, logged and ignored, which the gateway's single flight joins. FR-016 and SC-026
are withdrawn, T038 and T041 are `[-]`, and N-8 is follow-up F17. T012 now waits for T047 and T048.

**Revision 7** (2026-12-14) adds T049 to T060, after the three phase-6 reviews of `fb41877a` (`_lane/review_3304.md`, section
*Dispositions after the three phase-6 reviews at fb41877a → revision 7*):
- T049 (test-writer): R22 ×2, red (CR7-1);
- T050 (test-writer): R15 ×2 amended, red, a declared amendment (CR7-4);
- T051 (test-writer): T047-6's declared edit, characterisation;
- T052 (test-writer): G7, characterisation (T047-7);
- T053 (test-writer): R23 ×2, red (CR7-3);
- T054 to T056 (frontend-engineer): the three fixes (FR-017, FR-018, FR-010 as amended);
- T057 (frontend-engineer): one comment-only commit (T047-2, T047-3, T047-9b, CR7-6);
- T058: the gate;
- T059 (frontend-reviewer): a delta review of revision 7 only;
- T060 (security-reviewer): one narrow item. T055 gates the ladder's hand-off to classification, which can redirect. No other
  fix touches a classification or redirect path (plan §Phase 6 reviewers, *(revision 7)*).

It also ticks T047 and T048, which ran at `fb41877a`. Their findings are dispositioned in revision 7. T012 now waits for T059
and T060.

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
  - R11;
- *(revision 4)* for FR-010 and FR-009, on `2d86eb9f`: R12 to R16;
- *(revision 5)* for FR-013, on `ba8835b5`, three times each: R17 to R19.
- *(revision 6)* against `c46db92a`'s production code, three times each, failing on an assertion and not a timeout:
  - R20, for FR-014;
  - R21 ×2, for FR-015.
- *(revision 7)* against `54c9639c`'s production code, three times each, failing on an assertion and not a timeout:
  - R22 ×2, for FR-017;
  - R15 ×2 as amended, for FR-010 as amended;
  - R23 ×2, for FR-018.

An R-test that arrives green is a phase-4 failure: stop and report, and do not adjust it. The rest are guards, green before and
after: G1 to G4, the adversarial file's guards (the `f01` guard included), and every existing test.

**Revision 4's characterisation work** is observed green on `2d86eb9f`, and must pass unmodified after the change:
- G5;
- the classifier's unit cases (T021);
- the existing tests that cover T024 to T026.

A characterisation case that arrives red is a finding: stop and report.

**Revision 5's characterisation work** must be green before its change and pass unmodified after it:
- the adversarial file's 70 existing cases, across T029's harness change;
- the five cause-less-`null` cases of spec SC-022, across T031;
- G5 and R16, across T032.

**Revision 6's characterisation work** must be green before its change and pass unmodified after it:
- the adversarial file's 75 cases, across T034's rename and comments;
- `app/useSessionExpiry.test.ts`'s 15 cases, across T035's comments;
- G6 ×2, across T039;
- SC-022's five cause-less-`null` cases, R16, R17 to R19 and the `f01` guard, across T039 and T040;
- the block *The resilience log names the cause* (R16 ×4, G5 ×2), across T042;
- the whole suite, across T043 to T045, whose built bundle is also byte-identical.

**Revision 7's characterisation work** must be green before its change and pass unmodified after it:
- the three cases of *A ladder attempt's rejection is classified like any other answer*, across T051's edit;
- G7, across T055;
- across T054 to T056:
  - R12 to R14 and R16 to R21;
  - SC-022's five cases;
  - the *Expiry* block, Probe 2's three rows included;
  - the ladder block;
- the whole suite, across T057, whose built bundle is also byte-identical.

**Declared test edits that are not assertion edits** (spec SC-010):
- T034, in the adversarial file: the rename of `CAUSE_SETTLING_MS` and `outlastTheSettlingFallback`, and comments only;
- T035, in `app/useSessionExpiry.test.ts`: comments only;
- *(revision 7)* T051, in `app/useSessionExpiry.test.ts`: one argument removed, `{ timeout: 8_000 }`.

R12 and R13 are not touched (option (b)).

**A declared amendment of a committed case** *(revision 7)*: T050 amends R15's two rows in the adversarial file. It is
behaviour-changing, and the CR7-4 disposition decided it.
- Their settle on `renewal→recovered` becomes a settle on the grant having arrived.
- One assertion is added, and the name says so.
- Every existing assertion is kept.

No other committed case changes.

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

- [x] **T012** [US1, US2, US3] (frontend-reviewer, security-reviewer) Review the diff, the two test files, T002's harness completion
      and T013's and T014's harness changes, against plan §Phase 6 reviewers, including A7, A8 and §2g's single flight. Resolve every finding, or accept it
      in writing. Depends on T010. Can run alongside T011.
      - **Ran at `2d86eb9f`** (`.claude/worktrees/_lane/review_3304.md`): no blocker. Its dispositions are revision 4, T019 to T028.
      - **Before ticking**: the same reviewers see the revision-4 delta, against plan §Phase 6 reviewers' revision-4 items. Depends on
        T027.
      - **Revision-4 delta, security re-review at `ba8835b5`**: S1 and S2 closed. Its dispositions are revision 5, T029 to T033.
        The review file records no frontend re-review of that delta.
      - **Before ticking**: `security-reviewer` sees the revision-5 delta (T029 to T032), and `frontend-reviewer` sees the
        revision-4 and revision-5 deltas together (T019 to T032). Both review against plan §Phase 6 reviewers' items for those
        revisions. Depends on T033.
      - **Revision-4 and revision-5 delta, frontend review at `c46db92a`**, with `/code-review high` on the same commit: no
        blocker. Its dispositions are revision 6, T034 to T048. That meets the frontend half of the bullet above.
        - The security half is met by T048, one `security-reviewer` pass over the revision-5 and revision-6 deltas together
          (the coordinator, 2026-12-14).
      - **Before ticking**: **both** T047 (frontend, revision-6 delta) and T048 (security, revision-5 and revision-6 deltas),
        with every finding from either resolved or accepted in writing. Depends on T047 and T048.
      - **T047 and T048 ran at `fb41877a`**, with the `/code-review high` on the same commit: no blocker. Their dispositions are
        revision 7, T049 to T060. Some findings are accepted in writing; the rest are resolved only once revision 7 lands.
      - **Before ticking**: T059 (frontend, revision-7 delta) and T060 (security, T055 alone), with every finding resolved or
        accepted in writing. Depends on T059 and T060.
      - **T059 and T060 ran at `d29d41a8`.** Neither found a blocker. T059's I-1 is resolved by T058's recorded result, and its
        nits are accepted in writing or carried to F19 and F20. T060 passed; its SEC7-N1 is carried to F20. The dispositions are
        in `_lane/review_3304.md`.

## Phase 6 return: revision 4

Each task is one commit that builds on its own. The engineer receives the verbatim output of T019, T020 and T021 as its brief.
It may not edit, skip or relax any test in them, or any earlier test.

- [x] **T019** [US1, US3] (test-writer) **Red: a refusal is final** (plan §Revision 4; FR-010). **Colour: red.** Done with T020
      as one commit, `253af18d`. The three runs are in `.claude/worktrees/_lane/red_3304.txt`, section *rev 4*, not in a separate
      file: 10 red and 2 green each time.
      - In `apps/kiosk-web/src/App.sessionExpiry.adversarial.test.tsx`, add the block *A refusal is final for the life of the
        page*, inside the top-level `describe`. It holds R12, R13 (two rows), R14 and R15 (two rows), as the plan's table specifies.
      - New file-scope helpers only (for example `revokedClient`), declared in the commit body. Edit no existing case or helper.
      - Run the block on `2d86eb9f` three times and capture the output verbatim to `.claude/worktrees/_lane/red_3304_rev4.txt`.
        Expected every time: 6 red, each for the reason in the plan's table:
        - R12: `signinRedirect` called once;
        - R13: a new mount and one further token request;
        - R14: `identity-not-authorized` absent;
        - R15: a new mount.
      - A red for any other reason is not the red asked for: a settle timing out, a stray request, or a leak from the test before.
        Fix the setup, declare it, and re-run. A case that arrives green: stop and report.
      - Then run the whole file once: the 58 existing cases stay green.

      Commit as `test(kiosk-web): …`, with the reds quoted in the body. **Touches**: that one file. **Gate**: 6 red, three times, for
      the stated reasons; 58 existing cases green. Starts from `2d86eb9f`.
- [x] **T020** [US1] (test-writer) **Red: the logged cause names the code, and its guard** (plan §Revision 4; FR-009). **Colour:
      red for R16, characterisation for G5.** Done in `253af18d`, with T019.
      - In the same file, add the block *The resilience log names the cause*: R16 (four rows) and G5 (two rows).
      - A file-scope reader for the logged entries' `cause` is allowed. Edit nothing that exists.
      - Run the block on `2d86eb9f` three times, verbatim, appended to the same lane file. Expected every time:
        - R16 (a) to (c): red, `ErrorResponse`;
        - R16 (d): red, `invalid_client` then `ErrorResponse`;
        - G5: green, `TypeError` and `ErrorTimeout`.

      Commit as `test(kiosk-web): …`. **Touches**: that one file. **Gate**: 4 red and 2 green, three times. Depends on T019 (same
      file).
- [x] **T021** [P] [US1] (test-writer) **Characterisation: `classifyRenewalFailure`'s own cases** (plan §Revision 4; review F8).
      **Colour: characterisation.** Done in `16cdc2d0`.
      - In `apps/kiosk-web/src/app/identityFailure.test.ts`, add the `describe` *A spent session is told apart by its code, its
        description and the grant*, with the plan's eleven cases. Use real `ErrorResponse`s, and a local copy of the binding-shape
        wrapper. Edit no existing case.
      - Run the file on `2d86eb9f` and quote the output: every case green.

      Commit as `test(kiosk-web): …`. **Touches**: that one file. **Gate**: eleven new cases and every existing one green at
      `2d86eb9f`. It has no dependency, and can run alongside T019 and T020.
- [x] **T022** [US1, US3] (frontend-engineer) **A refusal is final** (plan §2c, §2e; FR-010). **Colour: red, made green** (T019's
      fix). In `apps/kiosk-web/src/app/useSessionExpiry.ts` only:
      - in `beginReauthentication`, after the log line and ahead of both classified branches, return while `verdict.current` is
        `'refused'`. This replaces the interactive-only guard;
      - in the ladder's success branch, after `renewal→recovered` is logged, return while refused. Leave the verdict, the state and
        the attempt number as they are;
      - one line of *why*.

      Change nothing else: not the cause-less branch, `renewOnExpiry`, the ladder's `null` branch or its `.catch`, and no log
      transition name.
      - Expected green: R12, R13 ×2, R14, R15 ×2. R16 stays red; it belongs to T023.
      - Must stay green and unmodified: the `f01` guard, R1 to R11, every other adversarial case, `useSessionExpiry.test.ts` and
        `App.test.tsx`.

      Commit as `fix(kiosk-web): …`. **Touches**: that one file. **Gate**: the cases above; typecheck and lint clean on the
      commit. Depends on T019, T020 and T021.
- [x] **T023** [US1] (frontend-engineer) **The logged cause names the code** (plan §2h, §1; FR-009). **Colour: red, made green**
      (T020's fix).
      - In `apps/kiosk-web/src/app/identityFailure.ts`, export the code reader. Its behaviour does not change.
      - In `apps/kiosk-web/src/app/useSessionExpiry.ts`, `describeCause` returns that reader's code. Without a code it returns the
        outermost error's `name`, as today, and a non-object stays `String(cause)`. It never serialises the object.
      - Expected green: R16 ×4.
      - Must stay green and unmodified: G5 ×2, T021's cases, and every other case.

      Commit as `fix(kiosk-web): …`. **Touches**: those two files. Depends on T022 (same file).
- [x] **T024** [P] (frontend-engineer) **One walk for the code and the description** (plan §1; review F7). **Colour:
      characterisation.** In `apps/kiosk-web/src/app/identityFailure.ts` only:
      - `codeOf` and `descriptionOf` become thin readers over one walk;
      - `MAXIMUM_WRAPPING`, the empty-string and non-string rules and the cycle bound are unchanged;
      - the unwrap's *why* comment stays on the walk.

      Run the guards before and after, and quote both runs: `identityFailure.test.ts` (with T021), R1 to R3, G1 to G3, R16, and the
      adversarial block *The session-ended answer is matched exactly*. All green, unmodified. An assertion that would need editing
      means the behaviour moved: stop. Commit as `refactor(kiosk-web): …`. Depends on T023.
- [x] **T025** [P] (frontend-engineer) **Two whys in the hook** (plan §2h; reviews S6 and F7). **Colour: characterisation
      (comments only).** In `apps/kiosk-web/src/app/useSessionExpiry.ts`:
      - one line at `describeCause`: it is the only place a cause becomes text, and the library's error keeps the posted form,
        refresh token included;
      - one line restored above the cause-less guard: a caller with no cause must not pre-empt one on its way.

      Where `describeCause`'s doc comment is touched, drop its spec references. No code changes. **Gate**: the kiosk-web suite
      green and unmodified; lint and typecheck clean. Commit as `docs(kiosk-web): …`. Depends on T023 (same file).
- [x] **T026** [P] (frontend-engineer) **The timeout's comment says what it bounds** (plan §3; review F6). **Colour:
      characterisation (comment only).** In `apps/kiosk-web/src/app/auth.ts` only:
      - the comment above `requestTimeoutInSeconds` names discovery and the sign-in code exchange;
      - it says that `silentRequestTimeoutInSeconds` is derived from it.

      Keep it to one or two lines, and change no setting. **Gate**: `auth.test.ts`, `authBase.test.ts`, `wallMode.test.ts` and
      `App.test.tsx` green and unmodified. Commit as `docs(kiosk-web): …`. Depends on T023 for order only, since the file is
      disjoint.
- [x] **T027** (frontend-engineer; the lead checks) **The gate** (plan §Runs).
      - Frozen file (`App.sessionExpiry.test.tsx`), three runs: 15/15 each.
      - Adversarial file, three runs: 70/70 each, or the count T019 and T020 produced.
      - `identityFailure.test.ts`: all green.
      - The full kiosk-web suite: 577/577, or the count after T019 to T021.
      - Every pre-existing test is unmodified since T017, and every T019 to T021 case is unmodified since its own commit.
      - `lint`, `typecheck` and `build` (`pnpm --filter @smart-sentinel-eye/kiosk-web …`) are clean. So is prettier on the changed
        files, or `pnpm format:check` from the repository root.
      - **Per commit**: each commit from T019 to T026 typechecks and lints on its own, for example
        `git rebase --exec 'pnpm --filter @smart-sentinel-eye/kiosk-web typecheck && pnpm --filter @smart-sentinel-eye/kiosk-web lint' 2d86eb9f`.
        T019 and T020 leave their own reds failing until T022 and T023 land ("Builds is not passes", CLAUDE.md). The suite must be
        green from T023 on.
      - Under heavy load, a case that stalls far past its own timeout is a stall artefact. Re-run that file alone before reading
        it as a failure, and quote both runs.
      - Never `--no-verify`.
      - For the PR body: any claimed bound is stated as "up to the response headers" (F13). Quote T019's and T020's reds and T021's
        green.

      Depends on T024, T025 and T026.
- [ ] **T028** [US1, US3] (lead, `/verify`; **optional**) **Phase-5 re-check of FR-010 on the stack.** Run the spec's procedure
      step 5. R12 to R15 are what discharge FR-010; this step only adds a browser observation. If it is run, expect:
      - **Wall**: after the held renewal is aborted, the resilience log shows `renewal→recoverable` with cause `TypeError`. The
        screen stays on "This screen is no longer authorized", and over the next 3.6 s there is no token request, no navigation and
        no layout grid. (At `2d86eb9f`: the grid comes back, a ladder attempt about 2 s later is answered `invalid_client`, and the
        screen returns to "no longer authorized".)
      - **Non-wall**: no navigation to the provider. (At `2d86eb9f`: a navigation to the authorization endpoint about 2 s after the
        abort.)
      - The logged causes read `invalid_client` or `invalid_grant`, never `ErrorResponse` (FR-009).

      Write it on the PR as an addition to T011's note. Depends on T027.

## Phase 6 return: revision 5

Each task is one commit that builds on its own, starting from this revision's spec commit on top of `ba8835b5`. The engineer
receives T029's and T030's verbatim output as its brief. It may not edit, skip or relax any test in them, or any earlier test.

- [x] **T029** (test-writer) **The stall, as a declared harness change** (plan §Revision 5). **Colour: characterisation.** In
      `apps/kiosk-web/src/App.sessionExpiry.adversarial.test.tsx` only, make the four changes plan §Revision 5 lists:
      1. a hoisted stall record and busy-wait;
      2. `WallStandIn` reads `useAuth()` and stalls once on a render where `auth.error` is set;
      3. `ReconnectingScreen` is wrapped, through `importOriginal`, so it can stall once while still rendering the real screen;
      4. nothing sets the stall yet.

      Edit no case, no other helper, and neither top-level hook.
      - Run the whole file before the change and after it, against `ba8835b5`'s production code, and quote both runs. Expected:
        70/70 each.
      - *The restart attempt refused for a wall whose grant ended ends not authorized* may fail with a redirect under load. That is
        F-A itself, not the harness. Quote it with the load average (`uptime`), and re-run the file once. Any other failure is a
        finding: stop and report.

      Commit as `test(kiosk-web): …`, declaring the harness change and its reason in the body. **Touches**: that one file. **Gate**:
      70/70 before and after, unmodified. Starts from this revision's spec commit.
- [x] **T030** [US2] (test-writer) **Red: a slow commit cannot let the cause-less fallback pre-empt the cause** (plan §Revision 5;
      FR-013; spec SC-021). **Colour: red.**
      - In the same file, add the block *A slow commit cannot let the cause-less fallback pre-empt the cause*, inside the
        top-level `describe`. It holds R17 (gateway), R18 (restart) and R19 (expiry), exactly as the plan's table specifies.
      - Each case resets the stall record in the block's own `beforeEach` and `afterEach`, asserts `stall.fired` first, and then
        calls `expectNeverRedirectedAndStillRefused()`. No `.catch(() => undefined)` around a settle.
      - Run the block (`-t 'A slow commit'`) against `ba8835b5`'s production code three times. Append the output verbatim to
        `.claude/worktrees/_lane/red_3304.txt`, under *rev 5*. Expected every time: 3 red, each reading `expected
        "signinRedirect" to not be called at all, but actually been called 1 times`.
      - A red for any other reason is not the red asked for: `stall.fired` false, a settle timing out, a stray request, or a leak
        from the test before. Fix the setup, declare it, and re-run. A case that arrives green: stop and report.
      - Then run the whole file once: 70 green and 3 red.

      Commit as `test(kiosk-web): …`, with the reds quoted in the body. **Touches**: that one file. **Gate**: 3 red, three times,
      for the stated reason; the 70 existing cases green. Depends on T029 (same file).
- [x] **T031** [US2] (frontend-engineer) **The cause-less fallback waits for the commit, not the clock** (plan §2i; FR-013).
      **Colour: red, made green** (T030's fix). Spec SC-022's five cases are characterisation across it. In
      `apps/kiosk-web/src/app/useSessionExpiry.ts` only:
      - The three `null` branches each bump a counter held in state, in place of `window.setTimeout(…, CAUSE_SETTLING_MS)`. They
        are the gateway renewer (`:211-214`), `renewOnExpiry` (`:243-246`) and the restart attempt (`:353-356`). Each leaves
        `renewalInFlight` held.
      - One effect, declared **after** the `auth.error` effect, acts once per bump; a ref holds the value it last acted on. It
        queues a microtask that clears `renewalInFlight` and calls `beginReauthentication()` with no cause.
      - Remove `CAUSE_SETTLING_MS` and its comment block. Correct the four comments plan §2i lists. Give the new effect one line
        of *why*. Keep no `REVIEW-FIX` marker, and put no spec or issue number in source.

      Change nothing else: not `beginReauthentication`, not the `auth.error` effect's code (only its comment, one of the four),
      not the ladder or its `null` branch, not single flight, and no log transition name.
      - **Before the change**, run SC-022's five cases (`app/useSessionExpiry.test.ts`, `App.test.tsx`) and quote them green.
      - Expected green: R17, R18 and R19.
      - Must stay green and unmodified:
        - SC-022's five cases;
        - `useSessionExpiry.test.ts`'s *a renewal that resolves null and then reports invalid_grant ends refused and never
          redirects*;
        - R1 to R16, G1 to G5 and the `f01` guard;
        - every adversarial case, and the frozen file.

      Commit as `fix(kiosk-web): …`. **Touches**: that one file. **Gate**: the cases above; typecheck and lint clean on the
      commit. Depends on T030.
- [x] **T032** [US1] (frontend-engineer) **`describeCause` returns a string by construction** (plan §2h; FR-009; review F-B).
      **Colour: characterisation.** In `apps/kiosk-web/src/app/useSessionExpiry.ts` only, the name fallback reads `name` as
      `unknown`. It returns it only when `typeof name === 'string'` and it is not empty, and `'unknown'` otherwise. No `as Error`
      cast is left on that path. Change nothing else in `describeCause`: the non-object rule, the code reader, and the one-line
      *why* all stay.
      - Run the block *The resilience log names the cause* (R16 ×4, G5 ×2) before the change and after it, and quote both runs:
        6/6 each, unmodified.
      - An assertion that would need editing means the behaviour moved: stop.

      Commit as `refactor(kiosk-web): …`. **Touches**: that one file. Depends on T031 (same file).
- [x] **T033** (frontend-engineer; the lead checks) **The gate** (plan §Runs). **Colour: none of its own.** It verifies, and its
      counterfactual re-observes T030's red.
      - Frozen file (`App.sessionExpiry.test.tsx`), three runs: 15/15 each.
      - The full kiosk-web suite: 580/580, or the count after T029 and T030. `identityFailure.test.ts` is 34/34 within it.
      - **Stability**: run the whole adversarial file five times in a row, under the machine's load at the time. Record `uptime`
        before each run. Expected: 73/73 every time, with **zero failures**. These five runs also serve as the file's three gate
        runs.
        - A failure is quoted verbatim, and the gate is not met: stop and report. Do not re-run to collect five clean runs out of
          more.
        - The earlier allowance for a stall artefact ("re-run that file alone") does not apply here. The flake this revision
          removes was read as one.
      - **Counterfactual**: on top of T032, put the 250 ms wait back by reversing T031 in the working tree only:
        `git show <T031> -- apps/kiosk-web/src/app/useSessionExpiry.ts | git apply -R`, or by hand at the three sites if that
        does not apply.
        - Run R17 to R19 once. Expected: all three red, each with `signinRedirect` called once.
        - Restore the file with `git checkout -- apps/kiosk-web/src/app/useSessionExpiry.ts`, and confirm `git status` is clean.
          Nothing from the counterfactual is committed.
      - **Unmodified**: `git diff --stat <T030> HEAD -- 'apps/kiosk-web/*.test.ts' 'apps/kiosk-web/*.test.tsx'` is empty (a
        plain pathspec's `*` also matches `/`). Every other pre-existing test is unmodified since its own commit, and the
        adversarial file changed only in T029 and T030.
      - `lint`, `typecheck` and `build` (`pnpm --filter @smart-sentinel-eye/kiosk-web …`) are clean. So is prettier on the
        changed files, or `pnpm format:check` from the repository root.
      - **Per commit**: this revision's spec commit and T029 to T032 each typecheck and lint on their own, for example
        `git rebase --exec 'pnpm --filter @smart-sentinel-eye/kiosk-web typecheck && pnpm --filter @smart-sentinel-eye/kiosk-web lint' ba8835b5`.
        T030 leaves its three reds failing until T031 lands ("Builds is not passes", CLAUDE.md). The suite must be green from
        T031 on.
      - Never `--no-verify`.
      - For the PR body, quote:
        - T030's reds;
        - T029's and T032's before-and-after greens;
        - the five stability runs, with their load averages;
        - the counterfactual.

      Depends on T032.

## Phase 6 return: revision 6

Spec §Revision 6; plan §2j to §2m and §Tests, *Revision 6*. Line numbers are at `c46db92a`. Find each site by its text, not
its number, once an earlier task in the same file has landed. No comment written in this revision names a spec, requirement,
premise, task or issue number (CLAUDE.md comments rule).

### Tests (test-writer)

- [x] **T034** [P] (test-writer) **The harness names what its margin bounds** (plan §Tests, Revision 6; reviews N-1, CR-f).
      **Colour: characterisation (rename and comments only).** In `apps/kiosk-web/src/App.sessionExpiry.adversarial.test.tsx`
      only:
      - **The rename.** Rename `CAUSE_SETTLING_MS` to `COMMIT_MARGIN_MS`, and `outlastTheSettlingFallback` to
        `outlastTheCommitAndItsEffects`, at every use, including the two bounds at `:1203` and `:1236`.
        - Every value stays: `250`, and the helper's `+ 500`.
        - Other names are fine if they say what is bounded. Record the pair chosen in the commit body.
      - **The comments**, rewritten to say what holds now:
        - the constant's comment (`:82-84`);
        - the `afterEach` comment (`:449-450`). Check what its wait covers today before writing it (plan §Tests). If nothing
          does, leave the wait in place, say so in the commit body, and stop for the lead;
        - `:787`;
        - the header (`:8-10`).
      - **CR-f.** Remove the numbers from the comments at `:474`, `:640-642`, `:796-797` and `:886-887`, and keep their why.
      - **Proof**, quoted in the commit body and the PR:
        - Run the file before and after: 75/75 each.
        - Apply the reverse rename with `sed` to the new file, and diff it against the file at the parent commit. Every
          differing line is a comment line.
      - Commit as `test(kiosk-web): …`. **Touches**: that one file.
- [x] **T035** [P] (test-writer) **The unit test says when the cause arrives** (plan §Tests, Revision 6; review I-1).
      **Colour: characterisation (comments only).** In `apps/kiosk-web/src/app/useSessionExpiry.test.ts` only, in *a renewal
      that resolves null and then reports invalid_grant ends refused and never redirects*:
      - `:309`: the binding commits the cause with the `null`, and `rerender` delivers it in the same commit as the pending
        bump;
      - `:320`: say what the 400 ms outlasts now, or remove the comment. The wait itself stays as it is.
      - **Proof**: `git diff` shows comment lines only, and the file is 15/15 before and after.
      - Commit as `test(kiosk-web): …`. **Touches**: that one file.
- [x] **T036** [US1] (test-writer) **Red: a ladder attempt's rejection is classified with the grant** (plan §Tests, R20 and
      G6; FR-014). **Colour: red (R20); characterisation (G6 ×2).** In `apps/kiosk-web/src/app/useSessionExpiry.test.ts`, a new
      `describe`, *A ladder attempt's rejection is classified like any other answer*, with R20 and G6 as plan §Tests specifies.
      - The hand-built rejecting double is a **declared exception** to the real-binding rule (spec premise 4b). It is the only
        shape that reaches this path. Say so in the commit body.
      - Settle on the either-or condition, so that the red fails on an assertion and not on `waitFor`'s timeout. The timeout
        must outlast the ladder's first wait (2 s with `Math.random` pinned to 0.5).
      - **Run against `c46db92a`'s production code** three times. Quote each run verbatim:
        - R20 red, each time with `… to be called 1 times, but got 0 times` (the mock's printed name is whatever Vitest gives an unnamed `vi.fn()`);
        - G6 ×2 green;
        - the other 15 cases green.

        An R20 that arrives green, or a G6 that arrives red, is a finding: stop and report, and do not adjust it.
      - Commit as `test(kiosk-web): …`. **Touches**: that one file. Depends on T035 (same file).
- [x] **T037** [US1] (test-writer) **Red: an answer is acted on once** (plan §Tests, R21; FR-015). **Colour: red.** In
      `apps/kiosk-web/src/App.sessionExpiry.adversarial.test.tsx`, a new `describe` inside the top-level block, *An answer is
      acted on once*, with R21 ×2 as plan §Tests specifies.
      - The one new file-scope constant is the guard's stale age. Name it, give it a one-line why, and declare it in the commit
        body.
      - Use `hold`, not `hang`. Settle on the held request existing, then outlast T034's margin, before asserting any absence
        (ADR-0150).
      - **Run against `c46db92a`'s production code** three times. Quote each run verbatim:
        - both rows red, each time with `signinRedirect` called once;
        - the other 75 cases green.

        A row that arrives green is a finding: stop and report.
      - Commit as `test(kiosk-web): …`. **Touches**: that one file. Depends on T034 (same file).
- [-] **T038** [US3] (test-writer) ~~Red: a refused screen sends a late 401's renewal nothing (FR-016)~~. **Withdrawn**: the
      coordinator chose option (b) of spec §Revision 6 item 3, so R12 and R13 stay as committed and N-8 is follow-up F17.

### Fixes and comments (frontend-engineer)

The engineer receives T036's and T037's verbatim output as the brief. **No test file is edited** (the list under *Never
touched by the engineer* stands).

- [x] **T039** [US1] (frontend-engineer) **The ladder's rejection is classified with the grant** (plan §2j; FR-014). **Colour:
      red, made green (R20); G6 green, unmodified.** In `apps/kiosk-web/src/app/useSessionExpiry.ts` only:
      - one home for the grant;
      - the ladder's `.catch` classifies with `classifyRenewalFailure`. Recoverable advances the attempt; refused and
        interactive go through `beginReauthentication`, reached through a ref that is written in an effect;
      - the ladder's dependencies gain nothing that changes with `auth`;
      - the unused import goes.

      Run, and quote:
      - R20 green;
      - G6 ×2, SC-022's five cases and R17 to R19 green, unmodified;
      - the StrictMode probe and R8 green.

      Commit as `fix(kiosk-web): …`. Depends on T036 and T037.
- [x] **T040** [US1] (frontend-engineer) **Each error object is classified once** (plan §2k; FR-015). **Colour: red, made
      green (R21 ×2).** In `apps/kiosk-web/src/app/useSessionExpiry.ts` only:
      - the `auth.error` effect's microtask records the object it classifies, and skips one already recorded;
      - the cleanup, the effect order and the fallback effect are unchanged.

      Run, and quote:
      - R21 ×2 green;
      - R16 (its two-line case included), the `f01` guard, SC-022's five cases and R17 to R19 green, unmodified.

      Commit as `fix(kiosk-web): …`. Depends on T039 (same file).
- [-] **T041** [US3] (frontend-engineer) ~~A refused screen's renewer answers `undefined` (plan §2l; FR-016)~~. **Withdrawn**:
      option (b) keeps revision 4's decision, so a late 401 after refused runs one renewal, logged and ignored (follow-up F17).
- [x] **T042** (frontend-engineer) **`describeCause` writes no caller text** (plan §2h; FR-009; review N-7). **Colour:
      characterisation.** In `apps/kiosk-web/src/app/useSessionExpiry.ts` only, the non-object branch returns `typeof cause`.
      Nothing else in `describeCause` changes.
      - Run the block *The resilience log names the cause* (R16 ×4, G5 ×2) before and after, and quote both runs: 6/6 each,
        unmodified.
      - Commit as `refactor(kiosk-web): …`. Depends on T040 (same file).
- [x] **T043** (frontend-engineer) **The hook's comments say what holds now** (plan §2m; reviews I-1, N-2). **Colour:
      characterisation (comments only).** In `apps/kiosk-web/src/app/useSessionExpiry.ts` only:
      - the renewer's `null` comment (`:207`) and the restart attempt's (`:343-351`): the cause is committed with the bump;
      - the verdict ref (`:94-100`): a short why;
      - the refused guard (`:158`): "Refused is terminal for the page; a later answer is logged, not acted on."
      - **Proof**: build at the parent and at the commit. The `.js` assets have the same names and `shasum`, and the suite is
        green and unmodified.
      - Commit as `docs(kiosk-web): …`. Depends on T042 (same file).
- [x] **T044** [P] (frontend-engineer) **The classifier's comments say "a field", and keep no history** (plan §1; reviews N-2,
      N-9). **Colour: characterisation (comments only).** In `apps/kiosk-web/src/app/identityFailure.ts` only: `:60`, `:63`,
      `:65-66` and `:92`.
      - **Proof**: the build's `.js` assets are byte-identical, and `identityFailure.test.ts` is 34/34, unmodified.
      - Commit as `docs(kiosk-web): …`. Independent of T039 to T043.
- [x] **T045** [P] (frontend-engineer) **The timeout's comment says which renewals it reaches** (plan §3; review CR-e).
      **Colour: characterisation (comment only).** In `apps/kiosk-web/src/app/auth.ts` only, the comment at `:120`:
      - the derived silent timeout reaches only the callers that pass it, as the hook's renewals do;
      - the library's automatic renewal's token request stays unbounded.

      Change no setting.
      - **Proof**: the build's `.js` assets are byte-identical. `auth.test.ts`, `authBase.test.ts`, `wallMode.test.ts` and
        `App.test.tsx` are green and unmodified.
      - Commit as `docs(kiosk-web): …`. Independent of T039 to T044.

### Gate and review

- [x] **T046** (frontend-engineer; the lead checks) **The gate** (plan §Runs). **Colour: none of its own.** It verifies, and its
      counterfactuals re-observe the revision's reds.
      **Result: SC-027 not met on attempt 1; met on attempt 2, the lane's one retry (ADR-0144). This retry is an exception to
      "do not re-run" above, stated here and in the PR.** The exception rests on a static argument, not on runs.
      The T047 delta review confirmed independently that revision 6 cannot widen this case's margins or `maxInFlight`: T039
      adds one passive ref write, and T040 removes work.
      - **Attempt 1 (engineer, at `6ea2dc67`): not met.** Stability run 5 of 5, at load 84.67, failed one ladder case: "Try now at the
        ceiling makes one attempt at once and then waits the first wait again", 76/77. The whole suite was 586/587, failing in
        `CellPageLabelAge.test.tsx`, a spec 204 timing test this revision does not touch. The counterfactuals were red as expected.
      - **Diagnosis (lead).** The failing case was run 6 times at head and 6 times with revision 5's production files, alternating, at
        load ~30: 12/12 green. **The A/B did not reproduce the failure, so it does not tell head from base.** Attempt 1's assertion
        message was not kept: the engineer's log filter kept only the title. The adversary run once failed this case's 1 s margin
        (`expected 1450 to be less than 1000`, m22).
      - **Attempt 2 (lead, same head, a fresh run):** every commit `a9cdfc87`..`6ea2dc67` gave tsc 0 and lint 0. R12 and R13 are unchanged
        since `c46db92a`. The full suite was 587/587. Five consecutive stability runs, each ready to stop at its first failure, gave
        77/77 ×5 at loads of 9–29, **lower than attempt 1's 84.67**. The run times are UTC; attempt 1's are CET.
      - **The load-sensitive cases are filed as a follow-up:** this ladder case's 1 s margin, and `CellPageLabelAge.test.tsx`.
      - Frozen file (`App.sessionExpiry.test.tsx`), three runs: 15/15 each.
      - `app/useSessionExpiry.test.ts`: 18/18.
      - The full kiosk-web suite: 587/587, the count after T034 to T037 (582 + R20 + G6 ×2 + R21 ×2). Under option (b) no
        case is amended or added beyond these, and R12 and R13 stay green throughout. `identityFailure.test.ts` is 34/34
        within it.
      - **Stability (SC-027)**: run the whole adversarial file five times in a row, under the machine's load at the time.
        - Record `uptime` before each run. Expected: 77/77 every time (75 + R21 ×2), with **zero failures**. These five runs
          also serve as the file's three gate runs.
        - A failure is quoted verbatim, and the gate is not met: stop and report. Do not re-run to collect five clean runs out
          of more.
      - **Counterfactual per fix**, in the working tree only, never committed:
        - reverse T039 (`git show <T039> -- apps/kiosk-web/src/app/useSessionExpiry.ts | git apply -R`, or by hand), and run
          R20 once: expect red;
        - reverse T040 the same way, and run R21 ×2 once: expect both red.

        After each one, restore with `git checkout -- apps/kiosk-web/src/app/useSessionExpiry.ts`, and confirm `git status` is
        clean.
      - **Unmodified**:
        - `git diff --stat <last test task> HEAD -- 'apps/kiosk-web/*.test.ts' 'apps/kiosk-web/*.test.tsx'` is empty;
        - the adversarial file changed only in T034 and T037, so R12 and R13 are byte-for-byte as at `c46db92a`;
        - `app/useSessionExpiry.test.ts` changed only in T035 and T036.
      - `lint`, `typecheck` and `build` are clean. So is prettier on the changed files, or `pnpm format:check` from the
        repository root.
      - **Per commit**: this revision's two spec commits and every commit from T034 to T045 (T038 and T041 withdrawn)
        typecheck and lint on their own, for example
        `git rebase --exec 'pnpm --filter @smart-sentinel-eye/kiosk-web typecheck && pnpm --filter @smart-sentinel-eye/kiosk-web lint' c46db92a`.
        - T036 and T037 leave their reds failing until T039 and T040 land ("Builds is not passes", CLAUDE.md).
        - The suite must be green from the last fix on.
      - Never `--no-verify`.
      - For the PR body, quote:
        - the reds from T036 and T037;
        - the before-and-after greens from T034, T035, T042 and T043 to T045, with T034's reverse-rename diff and the bundle
          hashes;
        - the five stability runs, with their load averages;
        - the counterfactuals.

      Depends on T045 and on T043.
- [x] **T047** [US1, US3] (frontend-reviewer) **Delta review of revision 6 only** (plan §Phase 6 reviewers, `frontend-reviewer`,
      *(revision 6)* items). Review the diff from `c46db92a` to T046's head, and nothing before it. Resolve every finding, or
      accept it in writing in `_lane/review_3304.md`. Depends on T046. Can run alongside T048.
      **Ran at `fb41877a`: no blocker; T039 and T040 are correct.** T047-1 was reconciled in this file after `fb41877a`. T047-2
      to T047-9 are dispositioned in revision 7: T051, T052, T057 and the spec, or accepted in writing.
- [x] **T048** [US1, US2, US3] (security-reviewer) **Security pass over the revision-5 and revision-6 deltas together** (plan
      §Phase 6 reviewers, `security-reviewer`, *(revision 5)* and *(revision 6)* items). Review the diff from `ba8835b5` to
      T046's head:
      - revision 5: T029 to T032;
      - revision 6: T034 to T045.

      It includes option (b)'s residual: a refused screen's late 401 sends one `refresh_token` request, logged and ignored
      (F17). Resolve every finding, or accept it in writing in `_lane/review_3304.md`. Depends on T046. Can run alongside T047.
      **T012 is ticked only after both T047 and T048.**
      **Ran at `fb41877a`: passes.** There is no blocker and no important finding, and S1, S2 and F-A are not weakened.
      - SEC-1 goes to F4.
      - SEC-2 is PR wording.
      - The correction to CR7-2's mechanism, and the SEC-lead, go to F18.

## Phase 6 return: revision 7

Spec §Revision 7; plan §2n to §2q, §3 and §Tests, *Revision 7*. Line numbers are at `54c9639c`. Find each site by its text,
not its number, once an earlier task in the same file has landed. No comment written in this revision names a spec,
requirement, premise, task or issue number (CLAUDE.md comments rule).

The CR7-1 mechanism and the CR7-3 defect were verified before this revision with throwaway probes, deleted and never
committed (spec §Revision 7 items 1 and 2; plan §Tests, *Revision 7*). The tasks below build the committed cases. A red that
arrives green is still a finding: stop and report.

### Tests (test-writer)

- [x] **T049** [P] [US2] (test-writer) **Red: a restart whose expiry fires first presents its stored grant once** (plan §Tests,
      R22; FR-017). **Colour: red.** In `apps/kiosk-web/src/App.sessionExpiry.adversarial.test.tsx`, a new `it.each` in the
      existing `describe('Expiry')`, after Probe 2 (`:813-835`), as plan §Tests specifies.
      - Use the existing helpers only: `startRestartWhoseExpiryFiresFirst`, `refusal(SESSION_ENDED)`, `settleOnAnOutcome` and
        `outlastTheCommitAndItsEffects`. No new helper, no stall, and no outage row (plan §Tests says why).
      - **Run against `54c9639c`'s production code** three times. Quote each run verbatim:
        - both rows red, each time with `expected 2 to be 1` on `requests()`;
        - the other 77 cases green.

        A row that arrives green is a finding: stop and report.
      - Commit as `test(kiosk-web): …`. **Touches**: that one file.
- [x] **T050** [US3] (test-writer) **Red: a refused screen logs no recovery, by amending R15** (plan §Tests, *R15, amended*; FR-010
      as amended). **Colour: red. A declared, behaviour-changing amendment of a committed case.** In the same file, R15's two
      rows (`:1249-1293`) only:
      - count `userLoaded` before the grants are released, and settle on that count instead of on `renewal→recovered`
        (`:1285`). The joined row still awaits `ladderJoined`, and both still outlast the margin;
      - add `expect(transitions()).not.toContain('renewal→recovered')` after the three existing assertions;
      - extend the name to say what it now asserts.

      Nothing else in the two rows moves.
      - **Proof of scope**: `git diff` on the file shows only those lines. Quote it in the commit body, and say there that the
        CR7-4 disposition decided the behaviour moves.
      - **Run against `54c9639c`'s production code** three times. Quote each run verbatim:
        - both rows red, on the added assertion;
        - R22 ×2 red, as in T049;
        - the other 75 cases green.

        A row that arrives green, or one that fails on its settle, is a finding: stop and report.
      - Commit as `test(kiosk-web): …`. **Touches**: that one file. Depends on T049 (same file).
- [x] **T051** [P] (test-writer) **The ladder's settle uses the workspace's wait** (plan §Tests, *T047-6*). **Colour:
      characterisation (a declared edit, not an assertion edit).** In `apps/kiosk-web/src/app/useSessionExpiry.test.ts` only,
      remove `{ timeout: 8_000 }` from `ladderRejecting`'s settle (`:365-371`).
      - **Proof**: the three cases of *A ladder attempt's rejection is classified like any other answer* are green before
        and after, and `git diff` shows only that argument going. Quote both runs.
      - Commit as `test(kiosk-web): …`. **Touches**: that one file.
- [x] **T052** [US3] (test-writer) **Characterisation: an outage rejection advances the ladder** (plan §Tests, G7; review T047-7).
      **Colour: characterisation.** In the same file, add G7 to the `describe` *A ladder attempt's rejection is classified like
      any other answer*, as plan §Tests specifies.
      - It uses the hand-built rejecting double, a **declared exception** to the real-binding rule (spec premise 4b). Say so in
        the commit body.
      - **Run against `54c9639c`'s production code**, and quote it: G7 green, and the other 18 cases green.

        A G7 that arrives red is a finding: stop and report.
      - Commit as `test(kiosk-web): …`. **Touches**: that one file. Depends on T051 (same file).
- [x] **T053** [US3] (test-writer) **Red: *Try now* during an attempt advances the ladder once** (plan §Tests, R23; FR-018).
      **Colour: red.** In the same file, a new `describe`, *Try now while an attempt is out*, with R23 ×2 as plan §Tests
      specifies.
      - It uses the hand-built double, a **declared exception**. The screen hides *Try now* during an attempt, so `retryNow()`
        is the only way in. Say so in the commit body.
      - Order the settle with a 0 ms timer queued after `retryNow()`, not with a wait of real time (plan §Tests says why).
      - **Run against `54c9639c`'s production code** three times. Quote each run verbatim:
        - both rows red, each time with `expected 2 to be 1`;
        - the other 19 cases green.

        A row that arrives green is a finding: stop and report.
      - Commit as `test(kiosk-web): …`. **Touches**: that one file. Depends on T052 (same file).

### Fixes and comments (frontend-engineer)

The engineer receives the verbatim output of T049, T050 and T053 as the brief. **No test file is edited** (the list under
*Never touched by the engineer* stands).

- [x] **T054** [US2] (frontend-engineer) **The renewal the expiry starts is the restart's one attempt** (plan §2n; FR-017).
      **Colour: red, made green (R22 ×2).** In `apps/kiosk-web/src/app/useSessionExpiry.ts` only. `renewOnExpiry` sets
      `silentAttempted.current = true` after its guard, beside the in-flight mark, with one line of *why*.
      - Move the ref's declaration only if lint objects (plan §2n).

      Run, and quote:
      - R22 ×2 green;
      - Probe 2's three rows and the rest of the *Expiry* block green, unmodified;
      - SC-022's five cases, R17 to R19 and the frozen file green, unmodified.

      Commit as `fix(kiosk-web): …`. Depends on T049 to T053.
- [x] **T055** [US3] (frontend-engineer) **Only the newest ladder attempt acts on an answer** (plan §2o; FR-018). **Colour:
      red, made green (R23 ×2); G7 green, unmodified.** In `apps/kiosk-web/src/app/useSessionExpiry.ts` only:
      - a ref counts the attempts the ladder schedules. The effect moves it after its `recoverable` check, and keeps the value;
      - `.then` and `.catch` each return first if it has moved on;
      - the ladder's dependencies do not change;
      - one line of *why*.

      **Not** a flag set in the cleanup: that was rejected with evidence (plan §Alternatives rejected).

      Run, and quote:
      - R23 ×2 green;
      - G7, R20, G6 ×2 and the ladder block green, unmodified (the StrictMode case and *Try now at the ceiling* included);
      - R15 ×2 as amended **still red**, because the log line has not moved yet. That shows this task did not make it green.

      Commit as `fix(kiosk-web): …`. Depends on T054 (same file).
- [x] **T056** [US3] (frontend-engineer) **A refused screen logs no recovery** (plan §2p; FR-010 as amended). **Colour: red, made
      green (R15 ×2 as amended).** In `apps/kiosk-web/src/app/useSessionExpiry.ts` only. Move the `renewal→recovered` line in
      the ladder's success branch below the refused guard, and move nothing else.

      Run, and quote:
      - R15 ×2 green;
      - R12 to R14 and *A wall whose expiry renewal times out, and whose late grant then arrives, stays mounted and recovers*
        green, unmodified. That case still sees `renewal→recovered` on a screen that is not refused.

      Commit as `fix(kiosk-web): …`. Depends on T055 (same file).
- [x] **T057** (frontend-engineer) **Comments that say what holds now** (plan §2q and §3, *(Revision 7)*; reviews T047-2,
      T047-3, T047-9b, CR7-6). **Colour: characterisation (comment-only).** One commit:
      - in `apps/kiosk-web/src/app/useSessionExpiry.ts`: the renewer's `null` comment (`:202`); `lastClassifiedError`'s
        comment and ref moved above the error effect's docblock (`:270-271` above `:252-269`); and the docblock's last
        paragraph (`:264-268`) and the effect body's comment (`:275-277`), which name the null fallback only;
      - in `apps/kiosk-web/src/app/auth.ts`: `:121` says "token request".

      Change no code.
      - **Proof**: build at the parent and at the commit. The `.js` assets have the same names and `shasum`, and the suite is
        green and unmodified.
      - Commit as `docs(kiosk-web): …`. Depends on T056 (same file).

### Gate and review

- [x] **T058** (frontend-engineer; the lead checks) **The gate** (plan §Runs). **Colour: none of its own.** It verifies, and its
      counterfactuals re-observe the revision's reds.
      **Result: SC-031 met as written.** The five designated stability runs were consecutive, none was chosen from a larger
      set, and all had zero failures. The lane's retry was **not** used.
      - **Gate runs (engineer, head `ab463697`):**
        - per-commit tsc 0 and lint 0, from `37d298f7` to `ab463697`;
        - the whole suite 592/592 at load 6.31 (20:42 CET);
        - the adversarial file 79/79 ×5 at 20:15–20:37 CET, loads (1 min) 72.49, 40.43, 45.49, 106.08, 35.91;
        - unit file 21/21;
        - frozen file 15/15 ×3;
        - the bundle byte-identical across T057 (`1a64894d…`, `index-CSVss8QE.js`);
        - the test files unchanged since `3642bd7e`.
      - **Counterfactuals (working tree only, restored and clean after each):**
        - T054 reversed: R22 ×2 red, `expected 2 to be 1`;
        - T055 reversed: R23 ×2 red, `expected 2 to be 1`, and G7 green;
        - T056 reversed: R15 ×2 red, `expected [ Array(6) ] to not include 'renewal→recovered'` (own attempt) and
          `… [ Array(8) ] …` (joined gateway renewal).
      - **Disclosed: failures under load before the five runs.** These were per-task gate runs on the same production code as the
        gate (T057 changes comments only). They are outside SC-031's run set. **The full failure blocks were not kept:** the
        engineer's log filter kept only titles and some messages, so what follows is all that exists.
        - At T056, the whole suite, load 28–240, 869 s, gave 5 failed / 587 passed, all in the adversarial file:
          - "A non-wall screen whose session ended, heard by the renewal an expiry starts, is sent to sign in once", with no
            assertion line;
          - "A token that expires while the gateway's renewal is out makes no second request and sends nobody away (wall
            display)", with no assertion line;
          - R15 "the ladder's own attempt", `expected 1 to be 2`;
          - "An automatic renewal that was refused by its code, on both lines it logs", `expected 0 to be greater than or
            equal to 2`;
          - "A wall whose expiry renewal is refused stays not authorized when the commit that carries the cause is slow",
            `expected 0 to be greater than 0`.
        - At T056, the adversarial file alone gave 77/79. The failures were the invalid_grant rows "upper case" and "an
          empty description", both `expected false to be true`.
        - **Static ruling (T059 and its follow-up), high confidence on each of the seven: none can come from T054, T055 or
          T056.**
          - Four tests never reach a revision-7 line before their failing wait.
          - Three do reach one, but nothing there changes the outcome: a ref write that nothing reads afterwards, a guard
            return, and a counter that only filters answers. None of the three adds a wait, a render or a loop.
          - The R15 count comes from requests sent. T055 gates only answers, so it cannot hold that count at 1.
          - The two failures without an assertion line match a test or hook time limit. Probe 1's four 10 s waits add up to
            nearly its 45 s limit.
        - Revision 6's attempt 1 (T046) failed the same way, on the base code at load 84.67. The sensitivity to load predates
          this revision.
      - **Follow-ups at the PR:**
        - F19 widened to the settle bounds that failed under load: `:473`, `:703`, `:1376` and `:1506` (10 s each), `:1303`
          (LADDER, 15 s), and the test limits that fall below the sum of a test's own waits (Probe 1 `:767-797`). Proposed
          fix: set `TEST_TIMEOUT` above that sum, so every failure names its wait.
        - F20: a characterisation case for FR-018's "asks again" branch, R23's repeated call count after settling, and the
          `(spec 011 FR-013)` comment trim.
      - The full kiosk-web suite: **592/592** (587 + R22 ×2 + G7 + R23 ×2). `identityFailure.test.ts` is 34/34 within it.
      - `app/useSessionExpiry.test.ts`: 21/21.
      - Frozen file (`App.sessionExpiry.test.tsx`), three runs: 15/15 each.
      - **Stability (SC-031)**: run the whole adversarial file five times in a row, under the machine's load at the time.
        - Record `uptime` before each run. Expected: 79/79 every time, with **zero failures**. These five runs also serve as
          the file's gate runs.
        - A failure is quoted verbatim, **with its assertion message**, and the gate is not met: stop and report. Do not
          re-run to collect five clean runs out of more. If the failure is F19's case, the lead decides whether the lane's
          one retry applies, as at T046, and records it as an exception.
      - **Counterfactual per fix**, in the working tree only, never committed:
        - reverse T054 (`git show <T054> -- apps/kiosk-web/src/app/useSessionExpiry.ts | git apply -R`, or by hand), and run
          R22 ×2 once: expect both red, `expected 2 to be 1`;
        - reverse T055 the same way, and run R23 ×2 and G7 once: expect R23 ×2 red, and G7 green;
        - reverse T056 the same way, and run R15 ×2 once: expect both red, on the added assertion.

        After each one, restore with `git checkout -- apps/kiosk-web/src/app/useSessionExpiry.ts`, and confirm `git status`
        is clean.
      - **Unmodified**:
        - `git diff --stat <T053> HEAD -- 'apps/kiosk-web/*.test.ts' 'apps/kiosk-web/*.test.tsx'` is empty;
        - the adversarial file changed only in T049 and T050. Compared with `54c9639c`, the diff is R22's addition and R15's
          declared lines only;
        - `app/useSessionExpiry.test.ts` changed only in T051 to T053.
      - `lint`, `typecheck` and `build` are clean. So is prettier on the changed files, or `pnpm format:check` from the
        repository root.
      - **Per commit**: this revision's spec commit and every commit from T049 to T057 typecheck and lint on their own, for
        example
        `git rebase --exec 'pnpm --filter @smart-sentinel-eye/kiosk-web typecheck && pnpm --filter @smart-sentinel-eye/kiosk-web lint' 54c9639c`.
        - T049, T050 and T053 leave their reds failing until T054 to T056 land ("Builds is not passes", CLAUDE.md).
        - The suite must be green from T056 on.
      - Never `--no-verify`.
      - For the PR body, quote:
        - the reds from T049, T050 and T053, with T050's diff and its declaration;
        - the greens from T051 and T052;
        - T057's bundle hashes;
        - the five stability runs, with their load averages and timezone;
        - the counterfactuals;
        - the probes recorded in plan §Tests, *Revision 7*, as the evidence for CR7-1's mechanism and §2o's design;
        - the wording of plan §Follow-ups, *PR wording* (CR7-5, SEC-2).

      Depends on T057.
- [x] **T059** [US2, US3] (frontend-reviewer) **Delta review of revision 7 only** (plan §Phase 6 reviewers, `frontend-reviewer`,
      *(revision 7)* items). Review the diff from `54c9639c` to T058's head, and nothing before it. Resolve every finding, or
      accept it in writing in `_lane/review_3304.md`. Depends on T058. Can run alongside T060.
- [x] **T060** [US3] (security-reviewer) **One narrow item: T055** (plan §Phase 6 reviewers, `security-reviewer`, *(revision 7)*).
      T055 gates the ladder's `.catch` hand-off to `beginReauthentication`, and the success branch's verdict clear. Check that:
      - a dropped answer is one the newer attempt also receives, or asks for again;
      - a refusal still reaches FR-010's guard;
      - no route to `signinRedirect`, and no verdict clear, is added.

      T054 is context only: it changes no classification and no redirect condition. T056 and T057 are out of scope. Resolve
      every finding, or accept it in writing in `_lane/review_3304.md`. Depends on T058. Can run alongside T059.
      **T012 is ticked only after both T059 and T060.**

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

Revision 4:

```
{T019 → T020} ─┬→ T022 → T023 → {T024 [P], T025 [P], T026 [P]} → T027 → {T028 (optional), T012's delta review}
T021 [P] ──────┘
```

- **T019 and T020 share the adversarial file**, so they are serial. **T021 owns `identityFailure.test.ts`** and runs alongside
  them.
- **T022 and T023 are serial.** Both touch `useSessionExpiry.ts`, and each is the fix for one red task. T022 needs all three test
  tasks' output as its brief.
- **T024, T025 and T026 own disjoint files** (`identityFailure.ts`, `useSessionExpiry.ts` and `auth.ts`), and all three follow
  T023. T024 must follow T023, because T023 exports the reader that T024 reshapes.
- **Order**: red tests, then characterisation, then the fixes, then the refactor and the comments, then the gate.

Revision 5:

```
T029 → T030 → T031 → T032 → T033 → T012's revision-5 delta review
```

- **Nothing in revision 5 is `[P]`.** T029 and T030 share the adversarial file. T031 and T032 share `useSessionExpiry.ts`.
- **T031 needs T030's output** as its brief. T032 follows T031 because they share a file; its change is independent of T031's.
- **No foundational task.** Every task is inside `apps/kiosk-web`, and nothing touches `Shared.Kernel`, `Shared.Contracts`,
  the AppHost or `apps/shared`.

Revision 6:

```
T034 [P] → T037 ─┐
T035 [P] → T036 ─┴→ T039 → T040 → T042 → T043 ─┐
T044 [P] ──────────────────────────────────────┤
T045 [P] ──────────────────────────────────────┴→ T046 → {T047, T048} → T012
```

- **T034 and T035 own disjoint files** (the adversarial file and the unit file), so they run in parallel. T037 follows T034 in
  the adversarial file; T036 follows T035 in the unit file. The two chains are parallel.
- **T039, T040, T042 and T043 share `useSessionExpiry.ts`**, so they are serial. T039 needs T036's and T037's output as its
  brief.
- **T044 owns `identityFailure.ts` and T045 owns `auth.ts`.** No other open task touches either, so both are `[P]` and can land
  at any point after the baseline. Their bundle-hash proof needs only their own parent commit.
- **Order**: rename and comment test edits, then the red tests, then the fixes, then the characterisation and the comments,
  then the gate, then the review.
- **T038 and T041 are withdrawn** (option (b)), so the chain runs T040 → T042 directly.
- **T047 and T048 are read-only reviews**, so they run in parallel. T012 needs both.
- **No foundational task**, for the same reason as revision 5.

Revision 7:

```
T049 [P] → T050 ────────────────┐
T051 [P] → T052 → T053 ─────────┴→ T054 → T055 → T056 → T057 → T058 → {T059, T060} → T012
```

- **T049 and T051 own disjoint files** (the adversarial file and the unit file), so the two test chains run in parallel. Each
  chain is serial within its file.
- **T051 and T052 come before T053**, so that the declared edit and G7 are observed green against unchanged production code,
  before the file also holds a red.
- **T054 to T057 share `useSessionExpiry.ts`**, so they are serial. T057 also owns `auth.ts`, which no other open task touches.
  T054 needs the output of T049, T050 and T053 as its brief.
- **T055 before T056**: T055's run shows R15 as amended still red, which proves that the counter alone does not make it green.
  That is SC-030's discrimination, seen in the order the commits land.
- **T059 and T060 are read-only reviews**, so they run in parallel. T012 needs both.
- **No foundational task**, for the same reason as revision 5.

## Follow-ups (for the orchestrator to file; not tasks of this slice)

Plan §Follow-ups, F1 to F19:
- F1: comment on #3391 (the kiosk is affected hourly).
- F2: human; `oidc-client-ts` drops its own refresh timeout. This also corrects #3396's premise.
- F3: human; `Session not active`.
- F4: human, the wall's posture; the gateway's cause-less path can still redirect a wall. *(Rev. 4)* Add PROBE-5: a wall answered
  `200` with `expires_in: 0` reaches the same path.
- F5: a provider-contract guard on the descriptions.
- F6: a refactor; the unreachable `.catch` branches and the rejecting double. *(Rev. 4)* Add: the ladder's `.catch` still uses
  `classifyIdentityFailure`, not `classifyRenewalFailure`. *(Rev. 6)* That addition is withdrawn, because T039 fixes it.
- F7: human; correct the constitution's "twice a day".
- F8: human; comment on #3391. A disabled operator past the refresh token reaches the sign-in form (A7). The realm's lifetimes are
  the remedy. If a human rules against the form, #3304 takes `agent:blocked`. *(Rev. 4)* Add the review's Q1 caveats: a disabled
  account with a live sign-in cookie is untested; an administrator's sign-out is not a revocation; non-wall screens prompt hourly.
- F9: **in scope since revision 4** (FR-010; R13, R14). Nothing to file.
- F10: UX; "Signing in…" covers each bounded attempt, and hides *Try now*. *(Rev. 4)* Add: once *Try now* is reachable mid-attempt,
  the ladder advances twice on a joined `null`.
- F11: test hygiene; the `afterEach` spy-restore leak (relayed from T005).
- F12: comment on #3396; the kiosk's `maxSilentRenewTimeoutRetries: 0`, and why it does not decide the console's question.
- F13 *(rev. 4; review F1)*: a body that stalls after its headers is unbounded, and single flight makes every caller wait on it.
  Fix with a body-read bound, or by releasing the slot.
- F14 *(rev. 4; review F3)*: a code exchange slower than 10 s on first boot leads to a ladder that cannot succeed.
- F15 *(rev. 4; review S3; human, realm posture)*: the design depends on the realm not rotating refresh tokens. *(Rev. 6;
  review CR-c)* File it as one issue together with the second `refresh_token` request that the expiry renewal can send while
  the library's unbounded renewal is pending.
- F16 *(rev. 6; review CR-d / N-3)*: add the screen's state to the `renewal→recovered` log line, which a refused screen still
  writes.
- F17 *(rev. 6; review N-8; option (b), decided)*: a refused screen's late 401 sends one `refresh_token` request, logged and
  ignored. **File it.** The withdrawn design is the starting point: plan §2l (FR-016), with R12 and R13 rewritten as its reds.

*Revision 7* (plan §Follow-ups, *Revision 7 changes these*):
- F4 *(extended)*: add SEC-1 and CR7-6, each with its red-test shape. Both are pre-existing and the same at the merge base.
- F10 *(narrowed)*: the double advance is fixed by T055. File the UX finding alone.
- F16: **withdrawn; do not file.** T056 removes the line it would have annotated.
- F18 *(new; review CR7-2, accepted)*: a grant with no refresh token leads to an endless ladder via the `prompt=none` iframe.
  It is unreachable with the shipped realm. Include the SEC-lead's probe. **File it.**
- F19 *(new; review T047-1)*: the load-sensitive cases, *Try now at the ceiling*'s margins and `CellPageLabelAge.test.tsx`.
  **File it.**
- **At PR time, not filed** (reviews CR7-5 and SEC-2): the PR says "each error object is classified once", and that
  `describeCause` logs "`typeof` for non-object causes and names; OAuth codes verbatim and structured".
