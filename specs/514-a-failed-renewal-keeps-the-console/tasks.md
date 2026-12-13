# Tasks: A failed renewal keeps the console

**Spec**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Issue**: #3303. There are no per-task issues. **Board**: the
orchestrator's pick (ADR-0144 step 0) found the issue on Project #13. From this session, `gh issue view 3303 --json projectItems`
returned `[]` (probably the token's missing `read:project` scope). Confirm the card before claiming the phase-3 gate.

**Engineer**: frontend (`apps/management-web` only). **No** change to `apps/shared`, `apps/kiosk-web`, the realm, the AppHost, any
backend or any contract. **No infra-engineer task**: the realm half is split to a human (spec §Out of scope).

**Phase 4a colour: red (behaviour-changing).** R1 and R2 must be observed failing on unfixed code and quoted verbatim in the PR. An
R-test that arrives green is a phase-4 failure: stop and report, and do not adjust it. G1, G2 and every existing test are guards,
green before and after, and the engineer leaves them unmodified.

**Never touched by the engineer**: `App.renewalKeepsConsole.test.tsx`, `App.renewalKeepsConsole.adversarial.test.tsx`,
`App.test.tsx`, `App.affordance.test.tsx`, `app/staleBearerRetry.test.tsx` and `app/subjectChangeResetsCache.test.tsx`.

**§IV**: N/A. The console is not on the event-to-overlay path.

Format: `[ID] [P?] [Story] (role) Description`. `[P]` means the task owns files that no other open task touches (ADR-0109).

## Phase 1: Baseline

- [ ] **T001** [US1] (test-writer) On the branch with a clean tree: run `pnpm install --frozen-lockfile` at the root (the worktree
      has no `node_modules`), then `pnpm --filter @smart-sentinel-eye/management-web test`, `… lint` and `… typecheck`. Record the
      pass counts. If anything is already red, stop and report it. **Touches**: nothing tracked.

## Phase 2: Red first (test-writer)

- [ ] **T002** [US1] (test-writer) **New** `apps/management-web/src/App.renewalKeepsConsole.test.tsx` with **R1**, **R2**, **G1**
      and **G2**, exactly as plan §Tests specifies: the real `react-oidc-context` and `oidc-client-ts`, a real `UserManager` injected
      by mocking `./app/auth`, `App.test.tsx`'s remote and API-hook mocks copied rather than imported, `fetch` routed by URL, timers
      cleaned up, and settling on conditions (ADR-0150). Sentence-style names (ADR-0053). **Touches**: that one new file. Depends on
      T001.
- [ ] **T003** [US1] (test-writer) Run the new file, then the whole app suite, lint and typecheck. Capture the output **verbatim**.
      Expected: R1 red because "Sign-in failed" (with "Token is not active") replaces the console; R2 red because "Signing in…"
      replaces it while the renewal is pending; G1, G2 and every pre-existing test green. Lint and typecheck must be clean. A red for
      any other reason (a harness error, a missing link because the scopes are absent, a timeout) is not the red asked for: fix the
      harness and re-run. Commit as `test(management-web): …`. The commit must build. Depends on T002.

## Phase 2b: Adversarial pass (test-adversary)

- [ ] **T004** [US1] (test-adversary) **New** `apps/management-web/src/App.renewalKeepsConsole.adversarial.test.tsx`, with the same
      harness in its own file: probes 1 to 3 of plan §Adversarial pass (unsaved editor input survives both renewal paths; a burst of
      five 401s gives one token request and one *Session expired*; recovery, then failure, still escalates). Run it on unfixed code
      and report each probe's colour **verbatim**, with its reading of whether it exposes this slice's rule or something outside it.
      In-slice reds are committed as `test(management-web): …` and join the engineer's brief. Out-of-scope findings go to the lead
      as follow-ups and are left out of the commit, or marked `it.skip` with the issue number, as the lead decides. **Touches**: that
      one new file. Depends on T003.

## Phase 3: Fix (frontend-engineer; receives T003's and T004's output as its brief; may not edit, skip or relax any test above)

- [ ] **T005** [US1] (frontend-engineer) `apps/management-web/src/App.tsx`, `AuthGate`: `if (auth.isLoading)` becomes
      `if (auth.isLoading && !auth.isAuthenticated)`, and `if (auth.error !== undefined)` becomes
      `if (auth.error !== undefined && !auth.isAuthenticated)`. Add one *why* comment of one or two lines above them (plan §Design),
      with no spec or issue number. Change nothing else: not the order, not the screens' text, not *Try again*, not the renewer. Commit
      as `fix(management-web): …`. **Touches**: `apps/management-web/src/App.tsx` only. Depends on T003 and T004.
- [ ] **T006** [US1] (frontend-engineer) Re-run everything in plan §Runs. R1, R2 and any in-slice adversarial reds are now green;
      G1, G2 and every pre-existing test green and **unmodified**; lint, typecheck and `pnpm format:check` clean. Each commit builds
      on its own. Never `--no-verify`. Depends on T005.

## Phase 4: Verify (phase 5)

- [ ] **T007** [US1] (lead, `/verify`) Run the spec's *Independent end-to-end test procedure* on the dev stack with an ad-hoc
      Playwright script (not committed). Observe SC-005: typed input survives the refused renewal; a later 401 ends on *Session
      expired*; *Sign in* lands back on `/layouts`. If practical, observe the unfixed build too, so the before and after are both on
      record. Write the verification note on the PR. No latency figure (§IV N/A). Depends on T006.

## Phase 5: QA (phase 6)

- [ ] **T008** [US1] (frontend-reviewer, security-reviewer) Review the diff and the two test files. `security-reviewer`
      specifically reviews spec §Edge Cases (an unattended console keeps already-loaded data on screen past expiry until its next
      request) and confirms that no lifetime, scope, client or `oidcConfig` changed. Resolve every finding, or accept it in writing.
      Depends on T006.

## Dependencies and parallelism

```
T001 → T002 → T003 → T004 → T005 → T006 → {T007, T008}
```

The slice is deliberately serial and small. There is no foundational task beyond the T001 baseline. T002, T004 and T005 own
disjoint files, but each later task needs the earlier one's output: the harness, the red evidence, and the adversary's findings for
the engineer's brief. T007 and T008 can run in parallel.

## Follow-ups (for the orchestrator to file; not tasks of this slice)

- **F1 (human decision, not `agent:ready`)**: the console's access token (3600 s) outlives the realm's SSO idle window (1800 s,
  a Keycloak default this repository does not set), so the console's automatic renewal can never succeed and every console session
  ends at about one hour. Choose option (A), a realm `ssoSessionIdleTimeout` above 3600 s, or option (B), a `management-web`
  `access.token.lifespan` at or under about 1500 s. Spec §Out of scope sets out the costs of each, including the effect on #3304, on
  constitution §Availability's text, and on ADR-0160's recorded product-owner position. Whichever is chosen should land with a guard
  on the *effective* values read from the running provider.
