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

**Phase 4a colour: red (behaviour-changing).** R1 to R4, plus the rewritten adversarial expiry test, must be observed failing on
unfixed code and quoted verbatim in the PR. R3, R4 and the rewritten adversarial test must **also** be observed failing against
revision 1's two conditions alone (a scratch worktree, never committed). An R-test that arrives green is a phase-4 failure: stop
and report, and do not adjust it. G1 to G3 and every existing test are guards, green before and after, and the engineer leaves them
unmodified.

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

## Phase 4: Verify (phase 5)

- [ ] **T007** [US1] (lead, `/verify`) Run the spec's *Independent end-to-end test procedure*, both runs, on the dev stack with an
      ad-hoc Playwright script (not committed):
      - SC-005: typed input survives the refused renewal; a later 401 ends on *Session expired*; *Sign in* lands back on `/layouts`.
      - SC-008: a live camera detail page ends on *Session expired* within about 6 s of the stored expiry, the network log shows its
        WHEP `DELETE`, and *Sign in* lands back on that camera.

      If practical, observe the unfixed build too, so the before and after are both on record. Write the verification note on the PR.
      No latency figure (§IV N/A). Depends on T006.

## Phase 5: QA (phase 6)

- [ ] **T008** [US1] (frontend-reviewer, security-reviewer)
      - `frontend-reviewer` reviews the diff, the expiry subscription's cleanup, and the test files.
      - `security-reviewer` reviews the stream and data bound at expiry (FR-006, spec §Edge Cases) against the behaviour before this
        slice, and the unchanged timeout case (O4). It confirms that no lifetime, scope, client or `oidcConfig` changed and that
        nothing under `apps/shared`, `apps/management-cameras` or `apps/kiosk-web` changed.

      Resolve every finding, or accept it in writing. Depends on T006.

## Dependencies and parallelism

```
T001 → T002 → T003 → T004 → {T009 ∥ T010} → T005 → T006 → {T007 ∥ T008}
```

There is no foundational task beyond the T001 baseline. T009 and T010 own disjoint files and run in parallel. T005 waits for both,
because their reds are its brief. T007 and T008 can run in parallel.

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
- **O4 (pre-existing)**: `oidcConfig` leaves `maxSilentRenewTimeoutRetries` unset, so a timed-out automatic renewal is retried every
  5 s without limit and raises no error. An identity provider that times out, rather than refusing, never triggers FR-006, and an
  unattended console streams past expiry until its next request, exactly as before this slice. Choosing a retry limit trades
  availability during an identity-provider outage against that bound, so it is a decision for whoever takes the issue, not for
  this lane.
