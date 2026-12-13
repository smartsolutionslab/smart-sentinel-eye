# Tasks: A failed renewal keeps the console

**Spec**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Issue**: #3303. There are no per-task issues. **Board**: the
orchestrator's pick (ADR-0144 step 0) found the issue on Project #13. From this session, `gh issue view 3303 --json projectItems`
returned `[]` (probably the token's missing `read:project` scope). Confirm the card before claiming the phase-3 gate.

**Engineer**: frontend. The production change is `AuthGate` in `apps/management-web/src/App.tsx` and nothing else. **No** change to
`apps/shared` (gateway, `useWhepSession`, `CameraViewer`, `FrameGrabber`), `apps/management-cameras`, `apps/kiosk-web`, the realm,
the AppHost, any backend or any contract. **No infra-engineer task**: the realm half is split to a human (F1).

**Revision 2 (2026-12-13).** The adversarial pass (`83994764`) found that revision 1 let an unattended camera page stream past its
token's expiry indefinitely (spec premise 12, FR-006). T009 and T010 are the second red pass. T005, T006, T007 and T008 change their
briefs. IDs stay stable for resumption, so the new tasks are not in numeric order.

**Revision 3 (2026-12-13).** Phase 6 of `44be23da` found three defects in revision 2's fix (`_lane/review_3303.md`): CR1/B1, CR2
and security S1. They become spec FR-007 to FR-009. T011 to T014 are phase 4a and phase 4 again. T007 and T008 get revision-3
briefs and run once T014 is done.

**Phase 4a colour: red (behaviour-changing).** R1 to R4, plus the rewritten adversarial expiry test, must be observed failing on
unfixed code and quoted verbatim in the PR. R3, R4 and the rewritten adversarial test must **also** be observed failing against
revision 1's two conditions alone (a scratch worktree, never committed). **Revision 3**: R5, R6a, R6b and R7 must be observed failing
on revision 2's code (`13ca0dc9`, after T011 drops `44be23da`), and quoted verbatim. The revision-3 harness changes (H1 to H6) are
characterisation: every test keeps its colour. An R-test that arrives green is a phase-4 failure: stop and report, and do not
adjust it. G1 to G3 and every existing test are guards, green before and after, and the engineer leaves them unmodified.

**Never touched by the engineer**: `App.renewalKeepsConsole.test.tsx`, `App.renewalKeepsConsole.adversarial.test.tsx`,
`App.test.tsx`, `App.affordance.test.tsx`, `app/staleBearerRetry.test.tsx`, `app/subjectChangeResetsCache.test.tsx`, and
`apps/shared/src/ui/composites/CameraViewer.test.tsx` (its unmount test is the WHEP-close guard).

**§IV**: N/A. The console is not on the event-to-overlay path.

Format: `[ID] [P?] [Story] (role) Description`. `[P]` means the task owns files that no other open task touches (ADR-0109).

## Phase 1: Baseline

- [x] **T001** (8dbff61b (baseline)) [US1] (test-writer) On the branch with a clean tree: run `pnpm install --frozen-lockfile` at the root (the worktree
      has no `node_modules`), then `pnpm --filter @smart-sentinel-eye/management-web test`, `… lint` and `… typecheck`. Record the
      pass counts. If anything is already red, stop and report it. **Touches**: nothing tracked.

## Phase 2: Red first (test-writer)

- [x] **T002** (8dbff61b) [US1] (test-writer) **New** `apps/management-web/src/App.renewalKeepsConsole.test.tsx` with **R1**, **R2**, **G1**
      and **G2**, exactly as plan §Tests specifies: the real `react-oidc-context` and `oidc-client-ts`, a real `UserManager` injected
      by mocking `./app/auth`, `App.test.tsx`'s remote and API-hook mocks copied rather than imported, `fetch` routed by URL, timers
      cleaned up, and settling on conditions (ADR-0150). Sentence-style names (ADR-0053). **Touches**: that one new file. Depends on
      T001.
- [x] **T003** (8dbff61b, 12cfdd5c) [US1] (test-writer) Run the new file, then the whole app suite, lint and typecheck. Capture the output **verbatim**.
      Expected: R1 red because "Sign-in failed" (with "Token is not active") replaces the console; R2 red because "Signing in…"
      replaces it while the renewal is pending; G1, G2 and every pre-existing test green. Lint and typecheck must be clean. A red for
      any other reason (a harness error, a missing link because the scopes are absent, a timeout) is not the red asked for: fix the
      harness and re-run. Commit as `test(management-web): …`. The commit must build. Depends on T002.

**Delivered**: T002 and T003 in `8dbff61b`, with the harness race fixed in `12cfdd5c`. The red is in the lane's `red_3303.txt`.

## Phase 2b: Adversarial pass (test-adversary)

- [x] **T004** (83994764) [US1] (test-adversary) **New** `apps/management-web/src/App.renewalKeepsConsole.adversarial.test.tsx`, with the same
      harness in its own file: probes 1 to 3 of plan §Adversarial pass (unsaved editor input survives both renewal paths; a burst of
      five 401s gives one token request and one *Session expired*; recovery, then failure, still escalates). Run it on unfixed code
      and report each probe's colour **verbatim**, with its reading of whether it exposes this slice's rule or something outside it.
      In-slice reds are committed as `test(management-web): …` and join the engineer's brief. Out-of-scope findings go to the lead
      as follow-ups and are left out of the commit, or marked `it.skip` with the issue number, as the lead decides. **Touches**: that
      one new file. Depends on T003.

**Delivered**: T004 in `83994764`; the output is in the lane's `adversary_3303.txt`. Its finding O1 is what revision 2 answers.

## Phase 2c: Red first, second pass (revision 2)

T009 and T010 own disjoint files and can run in parallel. For each, the second red is taken against revision 1's two conditions,
applied in a scratch worktree (the adversary's `verify-3303` pattern) and never committed.

- [x] **T009** (ccc98c13, de7c97b4 (useAuth mocks)) [P] [US1] (test-writer) `apps/management-web/src/App.renewalKeepsConsole.test.tsx`: add **R3**, **R4** and **G3**
      exactly as plan §Tests specifies, on the harness as it stands at `12cfdd5c`. R3 needs a stream stand-in: the mocked cameras
      remote's component records `mounted`/`unmounted` from an effect. R3 also needs a test-owned `addAccessTokenExpired` listener
      and a spied `manager.signinRedirect`. Run: (a) on unfixed code, where R3 and R4 should be red ("Sign-in failed") and G3 green;
      (b) against revision 1's two conditions, where R3 and R4 should be red (console and stand-in still mounted after expiry; no
      *Session expired*) and G3 green. Capture both **verbatim**. A red for another reason (a harness error, a timeout before expiry
      could fire) is not the red asked for. R1, R2, G1 and G2 stay unmodified. Commit as `test(management-web): …`. The commit must
      build. **Touches**: that one file. Depends on T004.
- [x] **T010** (a9c3167d) [P] [US1] (test-adversary) `apps/management-web/src/App.renewalKeepsConsole.adversarial.test.tsx`: rewrite **only**
      `An idle console past its token expiry keeps what it loaded, and its return refetches into Session expired` into
      `An idle console whose automatic renewal was refused ends on Session expired at its token's expiry, without waiting for a
      request`, as plan §Adversarial pass (revision 2) specifies. No focus event and no new gateway request; it asserts *Session
      expired*, that the audit row is gone, and no *Sign-in failed*. Every other test in the file is unchanged. Run it on unfixed code
      and against revision 1 alone, where it should be red on both, and capture both **verbatim**. Probe one more edge while you are
      there and report it, without committing a test unless it is in-slice red: the refused renewal arrives **after** expiry, R4's
      order, on a page with an open editor. Commit as `test(management-web): …`. **Touches**: that one file. Depends on T004.

## Phase 3: Fix (frontend-engineer; receives T003's, T004's, T009's and T010's output as its brief; may not edit, skip or relax any test above)

- [x] **T005** (c68e5f18) [US1] (frontend-engineer) `apps/management-web/src/App.tsx`, `AuthGate`, per plan §Design:
      - checks 2 and 3 gain `&& !auth.isAuthenticated` (revision 1);
      - a `tokenExpired` state, set by `auth.events.addAccessTokenExpired` and cleared by `auth.events.addUserLoaded`, subscribed in
        one `useEffect` that removes both handlers on cleanup;
      - check 1 becomes `sessionExpired || (tokenExpired && auth.error?.source === 'renewSilent')`.

      At most two short *why* comments, with no spec or issue number. Change nothing else: not the screens' text, not *Try again*,
      not the renewer, not the gateway registration. There is no renewal call in the expiry path. Commit as `fix(management-web): …`.
      **Touches**: `apps/management-web/src/App.tsx` only. Depends on T009 and T010.
- [x] **T006** (c68e5f18 (checks)) [US1] (frontend-engineer) Re-run everything in plan §Runs, plus
      `pnpm --filter @smart-sentinel-eye/shared exec vitest run src/ui/composites/CameraViewer.test.tsx` (the WHEP-close guard). R1 to
      R4, the rewritten adversarial test and any in-slice adversarial reds are now green. G1 to G3 and every pre-existing test are
      green and **unmodified**. Lint, typecheck and `pnpm format:check` are clean. Run the two new test files five times and report
      any flake verbatim: R3 and R4 depend on real library timers. Each commit builds on its own. Never `--no-verify`. Depends on
      T005.

## Phase 2d: Red first, third pass (revision 3)

- [x] **T011** (c0632a22, 13edb048) [US1] (test-writer) The harness changes and the four new red tests, exactly as plan §Tests, *Revision 3*, specifies.
      1. **Drop `44be23da`** (unpushed; its message is false, per frontend S2): `git rebase --onto 13ca0dc9 44be23da`. This replays
         the revision-3 docs commit onto `13ca0dc9`. Confirm with `git log --oneline -3` that `44be23da` is gone. Nothing is pushed.
      2. **Harness commit**, `test(management-web): …`, with H1 to H6 declared in its body:
         - H1: no `SETTLE` or `EXPIRY_WAIT_MS`; R4 and G3 at `expiresInSeconds: 5`.
         - H2: G3 on `/cameras`, with the stand-in mounted before the expiry.
         - H3: non-removing event probes in the main file, and in the adversarial file's `nextSilentRenewError`.
         - H4: the stale "Unlike the red file's helper" comment trimmed.
         - H5: `startManager`'s optional `silentRequestTimeoutInSeconds`, and `routedFetch` passing `init` to `answers.token`.
         - H6: `settings: { silentRequestTimeoutInSeconds: 10 }` on the `useAuth` doubles in `App.test.tsx` and
           `App.affordance.test.tsx`.

         Run both renewal files, and the whole app suite, before and after this commit. Every test keeps its colour (all green on
         `13ca0dc9`). No assertion changes, except G3's optional `mounted` check (H2). Quote both runs.
      3. **Red commit**, `test(management-web): …`, adding **R5**, **R6a**, **R6b** and **R7** to `App.renewalKeepsConsole.test.tsx`.
         Run on the branch, which carries revision 2's `App.tsx`. Expected:
         - **R5** red: the *Session expired* heading is gone after the failed *Sign in*, and the stand-in mounted twice.
         - **R6a** and **R6b** red: *Session expired* while the console's own renewal is still held.
         - **R7** red: no *Session expired* within the 6 s bound, and no aborted token request.
         - Everything else green. Lint and typecheck clean.

         Capture the output **verbatim**. A red for another reason is not the red asked for (plan §Tests, the paragraph under the
         table).

      Each commit must build. Never `--no-verify`.
      **Touches**:
      - `App.renewalKeepsConsole.test.tsx`;
      - `App.renewalKeepsConsole.adversarial.test.tsx` (H3's second half and H4 only);
      - `App.test.tsx` and `App.affordance.test.tsx` (H6 only).

      Depends on T006.
- [x] **T012** (6f56dfaf) [US1] (test-adversary, **optional**) Probes P4 to P6 of plan §Adversarial pass, *Revision 3*, in
      `App.renewalKeepsConsole.adversarial.test.tsx`.
      - Run each probe on revision 2's code and report its colour **verbatim**, with your reading of whether it violates FR-007,
        FR-008 or FR-009.
      - An in-slice red is committed as `test(management-web): …` and joins T013's brief.
      - P6 is open: commit it only if the console ends while it holds a valid token.

      If the lead skips this task, T013 depends on T011 alone. **Touches**: that one file. Depends on T011, which edits the same
      file, so the two do not run in parallel.

## Phase 3b: Fix, revision 3 (frontend-engineer; receives T011's and T012's output as its brief; may not edit, skip or relax any test)

- [x] **T013** (cd630c19) [US1] (frontend-engineer) `apps/management-web/src/App.tsx`, `AuthGate`, per plan §Design, *Revision 3*:
      - **FR-008**: the derived value gains `&& auth.activeNavigator !== 'signinSilent'`.
      - **FR-007**: the first render in which it holds sets `sessionExpired`, guarded by `!sessionExpired`, during render. Check 1
        reads `sessionExpired || expiredUnrenewed`. Do not use an effect or a ref for this: `react-hooks/set-state-in-effect` and
        `react-hooks/refs` are errors in this app, and a suppression is a weakened gate (ADR-0144).
      - **FR-009**: the renewer calls
        `auth.signinSilent({ silentRequestTimeoutInSeconds: auth.settings.silentRequestTimeoutInSeconds })`, with at most one line
        of *why*: the library drops its own timeout when none is passed.
      - **N4**: give the existing expiry comment the wording that the review's N4 gives. The orchestrator passes it with this brief;
        `review_3303.md` records only that the finding exists. Without the wording, the comment must at least stop saying "has no
        verdict left to wait for", which revision 3 makes untrue.

      Change nothing else: not the screens' text, not *Try again*, not the gateway registration. No spec or issue number goes in the
      source. Commit as `fix(management-web): …`. **Touches**: `apps/management-web/src/App.tsx` only. Depends on T011, and on T012
      if it ran.
- [x] **T014** (cd630c19 (checks)) [US1] (frontend-engineer) Re-run everything in plan §Runs, plus
      `pnpm --filter @smart-sentinel-eye/shared exec vitest run src/ui/composites/CameraViewer.test.tsx`.
      - R5, R6a, R6b and R7, and any in-slice adversarial reds, are now green.
      - R1 to R4, G1 to G3 and every pre-existing test are green and **unmodified** since T011.
      - Lint, typecheck and `pnpm format:check` are clean.
      - Run the two renewal files five times and report any flake verbatim. R4, R6a, R6b and G3 ride real library timers of up to
        about 10 s.

      Each commit builds on its own. Never `--no-verify`. Depends on T013.

## Phase 2e/3c: Revision 4 (the whole renewal is bounded, discovery included)

- [x] **T015** (8a88853e) [US1] (test-writer) A red test, **R8**, in `App.renewalKeepsConsole.test.tsx`.
      - Setup: no `metadata` is seeded. Discovery hangs while honouring its abort signal; if it is never aborted, that is the defect.
        `silentRequestTimeoutInSeconds: 2`.
      - Sequence: the automatic refusal (at the token endpoint or at discovery), then a 401 before expiry starts the console's own
        renewal, whose discovery hangs.
      - Pass: *Session expired* appears within the bound plus 2 s of slack, and the stand-in is unmounted.
      - The reviewers' probes are in `scratchpad/review3303/variants/discovery.probe.test.tsx`.
      - In the same commit, as harness changes, declared:
        - **D2:** `expiresInSeconds: 4` for R4, G3, R6a and R6b.
        - **D3:** in G3, flush after `await expired` and assert the same Layouts link.
- [x] **T016** (ece46d25) [US1] (frontend-engineer) `App.tsx` renewer only.
      - Race `auth.signinSilent({ silentRequestTimeoutInSeconds })` against a timer of the same value that resolves `undefined`.
      - Clear the timer when the renewal settles first.
      - No new constant. Lint must be clean with no suppression.
      - The why-comment says the library's argument covers the refresh-token POST only.
      - Re-run everything as in T014.

## Phase 4: Verify (phase 5)

- [x] **T007** (f0bc62a4 (dev stack)) [US1] (lead, `/verify`) Run the spec's *Independent end-to-end test procedure* on the dev stack with an ad-hoc
      Playwright script (not committed):
      - **SC-005**: typed input survives the refused renewal; a later 401 ends on *Session expired*; *Sign in* lands back on
        `/layouts`.
      - **SC-008**: a live camera detail page ends on *Session expired* within about 6 s of the stored expiry, the network log
        shows its WHEP `DELETE`, and *Sign in* lands back on that camera.
      - **SC-012, run 3 (FR-007)**: on that *Session expired* screen, with `localStorage` writes made to throw, *Sign in* fails,
        the screen stays, and no WHEP `POST` or gateway request follows.
      - **SC-012, run 4 (FR-009)**: with the token endpoint unanswered, a 401 ends on *Session expired* about 10 s after its token
        request, and the network log shows that request cancelled.
      - **SC-012, run 5 (FR-008)**, if practical: the console's own renewal is held across the rewritten expiry; a grant keeps the
        editor and its input, and a refusal ends on *Session expired*.

      If practical, observe revision 2 too, so that the before and after are both on record. Write the verification note on the PR.
      No latency figure (§IV N/A). Depends on T014.

## Phase 5: QA (phase 6)

- [ ] **T008** [US1] (frontend-reviewer, security-reviewer)
      - `frontend-reviewer` reviews the diff, the expiry subscription's cleanup, and the test files. For revision 3 it also reviews
        the latch and its lint-clean form, the in-flight term, the renewer's timeout, the N4 comment, and harness changes H1 to H6
        (each declared, no colour changed).
      - `security-reviewer` reviews the stream and data bound at expiry (FR-006, spec §Edge Cases) against the behaviour before this
        slice, and the unchanged stalled-renewal case (O4, #3396). It confirms that no lifetime, scope, client or `oidcConfig`
        changed and that nothing under `apps/shared`, `apps/management-cameras` or `apps/kiosk-web` changed. For revision 3 it also
        checks that FR-009 bounds every 401-started renewal, that FR-008's wait cannot outlive that bound, and that the
        [T, T + 300 s] text in spec §Edge Cases is accurate.

      Resolve every finding, or accept it in writing. Depends on T014.

## Dependencies and parallelism

```
T001 → T002 → T003 → T004 → {T009 ∥ T010} → T005 → T006
     → T011 → [T012, optional] → T013 → T014 → {T007 ∥ T008}
```

There is no foundational task beyond the T001 baseline. T009 and T010 own disjoint files and run in parallel. T005 waits for both,
because their reds are its brief. Revision 3 is sequential up to T014: T011 and T012 both edit the adversarial file, and T013's brief
is their output. T007 and T008 can run in parallel.

## Follow-ups (for the orchestrator to file; not tasks of this slice)

- **F1 (human decision, not `agent:ready`)**: the console's access token (3600 s) outlives the realm's SSO idle window (1800 s,
  a Keycloak default this repository does not set), so the console's automatic renewal can never succeed and every console session
  ends at about one hour. Choose option (A), a realm `ssoSessionIdleTimeout` above 3600 s, or option (B), a `management-web`
  `access.token.lifespan` at or under about 1500 s. Spec §Out of scope sets out the costs of each, including the effect on #3304, on
  constitution §Availability's text, and on ADR-0160's recorded product-owner position. Whichever is chosen should land with a guard
  on the *effective* values read from the running provider.
- **O2 (pre-existing)**: a WHEP `POST` answered 401 re-enters the backoff ladder forever and never reaches "Session expired"
  (`apps/shared/src/ui/composites/useWhepSession.ts:407-413`). The code is shared, so the kiosk runs it too; cross-reference #3304.
- **O3 (pre-existing)**: `LayoutLifecycleHub` is mapped without `CloseOnAuthenticationExpiration`
  (`src/LayoutComposition/Api/Program.cs:54`; no occurrence in `src`). An established SignalR connection outlives its token on the
  server.
- **O4 (pre-existing; filed as #3396; corrected in revision 3)**: on the refresh-token path the automatic renewal has no timeout
  (spec premise 13). A stalled identity provider therefore leaves one renewal that never settles and raises no error, so FR-006
  never fires, and an unattended console streams past expiry until its next request, exactly as before this slice.
  - Revision 2's wording ("retried every 5 s"; `maxSilentRenewTimeoutRetries`) was wrong. The correction is on #3396, comment
    7679727482.
  - The lever is a timeout on that call, or a watchdog, not a retry count. Choosing it trades availability during an
    identity-provider outage against the bound, so it remains a human decision.
  - FR-009 bounds only the renewal the console starts after a 401.
- **CR3 (new, revision 3)**: a transient network error on the single automatic renewal counts as a refusal, and `oidc-client-ts` does
  not retry it, so FR-006 ends the console at T although a later attempt might have succeeded. Not a regression: develop ended at
  T − 60 s on the same error. The options are to tell `invalid_grant` from a transport failure, or to make one bounded retry at T.
  Decide which on the follow-up.
- **N5 (new, revision 3)**: accessibility. *Session expired* now also appears on a timer, with no focus move to the heading and no
  announcement (no live region), so a screen-reader user is not told the console ended. The gateway's path shares the gap.
- **O5 (new, revision 3)**: the `AuthGate` mirrors in `app/staleBearerRetry.test.tsx` and `app/subjectChangeResetsCache.test.tsx`
  claim "the same expressions the real AuthGate uses today", but lack FR-009's timeout argument. Neither property depends on it, so
  they stay unmodified guards here. Bring the mirrors and their comments back in line.
