# Tasks: A crash inside a kiosk route must reach the kiosk's own recovery

**Spec**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Issue**: #3296. **Not on Project #13** when checked on 2026-12-10
(`gh issue view 3296 --json projectItems` → `[]`), and it now carries the `agent:ready` label. Adding it to the board is the phase-3 gate
(`gh project item-add 13 --owner smartsolutionslab --url <issue-url>`). No per-task issues.

**Engineer**: frontend (kiosk-web; one comment line in management-web). **No** .NET, contract, AppHost, realm or e2e-spec change.

**Phase 4a colour: red (behaviour-changing).** R1-R4 in T002 must be observed failing on the unfixed code, **on their assertions**: the
"Recovering…" heading is absent because React Router's default screen (R1, R4) or the picker stub (R3) rendered, or zero `render-error`
events were logged (R2). A red caused by an import error, a type error or a missing mock is the wrong red: fix the harness, not the
assertion. A test arriving green is a phase-4 failure: stop and report. G1 is a guard, expected green before and after.

**Never touched**: `KioskCrashRecovery.tsx` and its test, `DevCrashTrigger.tsx`'s body, `apps/kiosk-web/src/App.test.tsx` (all must pass
**unmodified**), the backend, any e2e spec. No spec, task or issue numbers in source comments (CLAUDE.md). Prettier and eslint are
separate checks; run both.

**§IV: N/A** (failure path only).

Format: `[ID] [P?] [Story] Description`. One story. Nothing foundational blocks a fan-out because there is no fan-out: one engineer, a
handful of files. T005 is `[P]` with T003-T004 because it owns a different app's file.

## Phase 1: Baseline

- [ ] **T001** [US1] On the branch, clean tree: install workspace dependencies (`pnpm install --frozen-lockfile`) and run the kiosk-web
      Vitest suite. Record the pass count. If anything is already red, stop and report it.

## Phase 2: Red first (test-writer)

- [ ] **T002** [US1] Create `apps/kiosk-web/src/app/router.test.tsx` with tests R1, R2, R3, R4 and G1 exactly as tabulated in
      plan.md §Tests, using that section's harness: render `<RouterProvider router={router} />` alone (no `App`, no outer boundary), mock
      `CellPage` to throw `cell page exploded` and `PickerPage` to a stub, position the singleton with `await router.navigate(path)` before
      each `render`, clear `sessionStorage`, mock `console.error`, spy `console.info`. Sentence-style names (ADR-0053). Run the file;
      capture the **verbatim output**: R1-R4 red on their assertions, G1 green. Commit as `test(kiosk): …`. Depends on T001.

## Phase 3: Fix (frontend-engineer; receives T002's output as its brief, may not edit T002)

- [ ] **T003** [US1] Create `apps/kiosk-web/src/features/recovery/RouteCrashRecovery.tsx` as in plan.md §1: `useRouteError()`, one
      `logResilienceEvent('crash', 'render-error', { message })` in an effect keyed on the error, `message` from `isRouteErrorResponse` /
      `Error` / `String`, renders `<KioskCrashRecovery />`. Depends on T002.
- [ ] **T004** [US1] In `apps/kiosk-web/src/app/router.tsx`, wrap the four existing route objects unchanged as `children` of one pathless
      root route with `element` `<><DevCrashTrigger /><Outlet /></>` and `errorElement` `<RouteCrashRecovery />` (plan.md §2). In
      `apps/kiosk-web/src/App.tsx`, delete `<DevCrashTrigger />` and its import; keep the `ErrorBoundary` exactly as it is (plan.md §3).
      Depends on T003.
- [ ] **T005** [P] [US1] In `apps/management-web/src/app/ShellLayout.tsx:18-19`, delete the clause "which is what kiosk-web does" from the
      `ShellLayout` doc comment; change nothing else (plan.md §4). Depends on T002 only.
- [ ] **T006** [US1] Run the kiosk-web suite: R1-R4 and G1 green; `KioskCrashRecovery.test.tsx`, `App.test.tsx` and every other
      pre-existing test green and unmodified. Run management-web's suite once (T005 is comment-only; confirms nothing moved). Then the
      counterfactuals in plan.md §Tests: drop the root `errorElement` (R1, R2, R4 red), move the trigger back to `App.tsx` (R3 red); revert;
      re-run green. Record all outputs for the PR. Depends on T004, T005.
- [ ] **T007** [US1] `prettier --check`, `eslint --max-warnings 0` and `tsc --noEmit` for kiosk-web and management-web: all clean. Commit
      the fix as `fix(kiosk): …`, with the test commit before it building on its own (CLAUDE.md, stacked commits). Depends on T006.

## Phase 4: Verify (spec.md SC-002)

- [ ] **T008** [US1] On the dev stack, run plan.md §Verification: `<kiosk base>layouts/<id>?crash=render` shows "Recovering…", the console
      shows `[resilience]` `crash` / `render-error` (message `Dev crash trigger: ?crash=render`) then `reload-scheduled`, and the same layout
      returns without `?crash` within 30 s. Record what was observed, with timings, in the PR's verification note. Depends on T007.

## Dependencies

T001 → T002 → T003 → T004 → T006 → T007 → T008, with T005 alongside T003-T004 and joining at T006.
