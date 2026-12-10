# Tasks: A kiosk keeps its wall through a failed refetch, and retries a load that left it nothing

**Spec**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Issue**: #3297. Feature-level issue only; no per-task issues. Board
membership could not be read at phase 3 (the token lacks `read:project`); before phase 4 the orchestrator verifies #3297 is on Project #13
with `--limit 2000` and adds it if not.

**Lane**: autonomous (ADR-0144). **Engineer**: frontend (kiosk-web, plus one union member in `apps/shared`). test-writer for T002-T004.

**Phase 4a colour: red (behaviour-changing).** R1-R6 and W1 must be observed failing on the unfixed code, output quoted verbatim in the PR.
One that arrives green is a phase-4 failure: stop and report, do not adjust it. G1 is a guard expected green before and after.

**Never touched**: every existing test file (characterisation: pass **unmodified**), `apps/shared/src/realtime/layoutHub.ts`,
`apps/shared/package.json`, `LayoutGrid`'s `onArchived`/`onPublished` handling (#3306), the fallback copy, the backend, the e2e suite.
Prettier and eslint are separate checks; run both.

**§IV: N/A** (layout/wall `GET` failure and recovery; not on the event-to-overlay path).

Format: `[ID] [P?] [Story] Description`. `[P]` = disjoint files from every other `[P]` task in the same phase. US1 = render through a
refetch error; US2 = retry a failed load with no data.

## Phase 1 — Baseline

- [ ] **T001** [Setup] On the branch, clean tree: run the kiosk-web suite and `apps/shared`'s suite; record the pass counts, in particular
      for `LayoutGridUnavailable`, `LayoutGridPage`, the `CellPage*` files and `WallPage.test.tsx`. If anything is already red, stop and
      report it.

## Phase 2 — Red first (test-writer)

- [ ] **T002** [P] [US1] Create `apps/kiosk-web/src/features/cell/LayoutGridRefetchFailure.test.tsx` with the plan's harness and **R1**.
      Run it; capture the verbatim red output. Depends on T001.
- [ ] **T003** [US2] Same file: add **R2-R6** and **G1** (plan "Tests"). Run; R2-R6 red, G1 green; capture both outputs verbatim.
      Depends on T002 (same file).
- [ ] **T004** [P] [US2] Create `apps/kiosk-web/src/features/wall/WallPageRetry.test.tsx` with the plan's harness and **W1**. Run; capture
      the red output. Depends on T001; disjoint from T002/T003.

## Phase 3 — Fix (frontend-engineer; receives T002-T004's output as its brief, may not edit those tests)

- [ ] **T005** [P] [US1] `apps/kiosk-web/src/features/cell/LayoutGrid.tsx:124`: remove `error !== undefined ||`. Leave the leave-effect's
      guard as is. R1 green. Depends on T003 and T004.
- [ ] **T006** [P] [US2] `apps/shared/src/observability/resilienceLog.ts`: add `'query'` to `ResilienceSubsystem`. Depends on T003 and T004.
- [ ] **T007** [US2] Create `apps/kiosk-web/src/features/recovery/useRetryUntilLoaded.ts` per plan "The hook" (ladder values, position in
      a ref reset only on data, one effect keyed on `failing`/`query`/`identifier`, settle-then-schedule, cleanup, two log transitions).
      Depends on T006.
- [ ] **T008** [P] [US2] `apps/kiosk-web/src/features/cell/layoutGrid/useLayoutData.ts`: call the hook with `query: 'layout'`. R2-R6 green,
      G1 still green. Depends on T007.
- [ ] **T009** [P] [US2] `apps/kiosk-web/src/features/wall/WallPage.tsx`: destructure `error` from `useGetWallQuery`, call the hook with
      `query: 'wall'`. W1 green. Depends on T007; disjoint from T008.
- [ ] **T010** [US1] [US2] Run both suites: every new test green, every existing test green and unmodified, pass counts against T001. Then
      the three counterfactuals in plan "Tests" (a, b, c): each turns its named test red; revert; re-run green. Record all outputs for the
      PR. Depends on T005, T008, T009.
- [ ] **T011** [US1] [US2] `prettier --check`, `eslint --max-warnings 0`, `tsc --noEmit` for kiosk-web and `apps/shared`; all clean.
      Depends on T010.

## Phase 4 — Verify (phase 5)

- [ ] **T012** [US1] [US2] Run spec "End-to-end procedure" against the Aspire stack (both stories) and write the verification note with the
      console's `[resilience]` lines and what was seen on screen. If it is not run, the note says so in those words. Depends on T011.
- [ ] **T013** [Follow-up] After merge: open an issue to move the hub's ladder and this hook's ladder into one `apps/shared` module
      (behaviour-preserving; `layoutHub.test.ts` and R2 as characterisation). Not part of this PR.

## Dependencies

T001 → {T002 → T003, T004} → {T005, T006 → T007 → {T008, T009}} → T010 → T011 → (PR) → T012. No foundational blocker beyond T006 → T007.
One engineer can take the fix tasks in order; the `[P]` marks show which may be split.
