# Tasks: A republish keeps the kiosk on its layout

**Spec**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Issue**: #3306. This is a feature-level issue; there are no
per-task issues. Board membership on Project #13 could not be read, because this agent's token lacks `read:project` (spec A5). The lane's
`agent:ready` selection is the gate's evidence.

**Revision 2 (2026-12-14)** adds the following:
- T002, the shared frame-fixture module, which blocks the other test tasks;
- R12 and R13 in T003;
- the `refetchResult` helper in every frame-firing test;
- M4's restored leave;
- counterfactuals (f) and (g) in T010.

Everything after T002 is renumbered by one.

**Engineer**: frontend only, in `apps/kiosk-web`. No `apps/shared`, contract, AppHost, migration or e2e change, so there is **no
foundational task** for the fix and nothing blocks a fan-out. The test phase has one small prerequisite of its own, T002's fixture module,
and the three test tasks after it run `[P]` on disjoint files. The three production files depend on each other in a chain (hook option,
then data hook, then component), so one frontend-engineer takes T007-T009 in order.

**Phase 4a colour: RED** (behaviour-changing).

- R1-R13 and M1-M4 must be observed failing **on an assertion** against unfixed code (`332d22ff`), for the reasons plan *Tests* gives. A
  failure on import, on a type error or on a harness error does not count. Their verbatim output is quoted in the PR.
- G1 and G2, plus everything under plan *Must pass unmodified*, are guards, expected green both before and after the fix.
- A red test that arrives green is a phase-4 failure: stop and report it, do not adjust it.
- M1-M4 are **declared rewrites** (spec A6, accepted by the coordinator), not a weakened gate. Each keeps its subject, and its original
  intent wherever that intent is still true. None is deleted.

**Keep the load light.** Run vitest on the named files or on the feature folders in T001, never on the whole workspace, and never with
`--watch`. No Aspire stack is needed before T012.

**Forbidden in every task**

- Production files you may not touch: everything except `useRetryUntilLoaded.ts`, `useLayoutData.ts` and `LayoutGrid.tsx`. That
  includes `WallPage.tsx`, `CellPage.tsx`, `PickerPage.tsx`, `useLayoutLifecycle.ts`, `useOverlayHubHandlers.ts`, `apps/shared/**`,
  `apps/management-web/**`, `src/**`, `e2e/**`, `docs/adr/**` and `.specify/memory/constitution.md`.
- `layoutGridGapFixtures.ts` is not edited.
- The engineer (T007-T011) edits **no test file and no test-support file**. The files of T002-T005 are fixed once committed.
- No spec, task or issue numbers in source comments (CLAUDE.md, *Comments*).

Format: `[ID] [P?] [Story] (role) Description. Files. Depends on.`

## Phase 1: Baseline

- [x] **T001** [Setup] (test-writer) On the branch with a clean tree, run `pnpm install --frozen-lockfile` if `node_modules` is absent (it
      was absent at `332d22ff`), then run
      `pnpm --filter @smart-sentinel-eye/kiosk-web exec vitest run src/features/cell src/features/wall src/features/recovery src/features/revocation src/features/picker`
      and record the pass counts per file. If anything is already red, stop and report it. Files: none. Depends on nothing.

## Phase 2: Red first (test-writer)

- [x] **T002** [US1] [US2] (test-writer) Create `apps/kiosk-web/src/features/cell/layoutFrameFixtures.ts` with `archivedFrame`,
      `publishedFrame`, `refetchResult` and `deferredRefetchResult`, exactly as plan *Tests* specifies. Use typed messages from
      `@smart-sentinel-eye/shared/realtime/layoutHub`, plain builders only, no `vi.mock`, and a hand-rolled deferred. Commit as
      `test(kiosk-web): …`. Files: that one file. Depends on T001. Blocks T003, T004 and T005.
- [x] **T003** [P] [US1] (test-writer) Create `apps/kiosk-web/src/features/cell/LayoutGridRepublish.test.tsx` with the harness, the inline
      layout fixtures and the default never-folding `refetchResult` from plan *Tests*. Add tests **R1-R7**, **R12**, **R13** and **G1**.
      Run the file and capture the verbatim output. R1-R7, R12 and R13 must be red on an assertion for the stated reasons, and G1 green.
      Commit as `test(kiosk-web): … (red)`. Files: that one file. Depends on T002.
- [x] **T004** [P] [US2] (test-writer) Create `apps/kiosk-web/src/features/cell/LayoutGridRereadRetry.test.tsx` with the fake-timer
      harness, the never-folding `refetchResult` and the `fulfilledTimeStamp`-aware `serve()` from plan *Tests*. Add tests **R8-R11**. Run
      the file and capture the verbatim output. All four must be red on an assertion. Commit as `test(kiosk-web): … (red)`. Files: that
      one file. Depends on T002.
- [x] **T005** [P] [US1] (test-writer) Rewrite **M1-M3** in `apps/kiosk-web/src/features/cell/LayoutGridUnavailable.test.tsx` and **M4**
      in `apps/kiosk-web/src/features/cell/LayoutGridLive.test.tsx`, exactly as plan *Rewritten tests* specifies. Use typed frames from
      `layoutFrameFixtures.ts`, no `as never`, and `refetch.mockReturnValueOnce(refetchResult('q1'))` in each block. M4 keeps its name and
      ends with the leave. Change no other test in either file: `git diff` must show only those four `it` blocks and the fixture import.
      Run both files and capture the output: M1-M4 red on an assertion, every other test in the two files green. Commit as
      `test(kiosk-web): … (red)`, with a body that names spec A6. Files: those two files. Depends on T002.
- [x] **T006** [US1] [US2] (test-writer) On unfixed code, run every guard in plan *Must pass unmodified* and record them green, in
      particular G2 (`LayoutGridRefetchFailure.test.tsx:205`), `useRetryUntilLoaded.test.ts`, `WallPage.test.tsx` and
      `WallPageRetry.test.tsx`. Then run two `grep`s:
      - the consumer check from plan *Risks*:
        `grep -rnE "onArchived|onPublished" apps/kiosk-web/src apps/management-web/src --include='*.ts' --include='*.tsx' | grep -v '\.test\.'`.
        Expect only `LayoutGrid.tsx`, `PickerPage.tsx` and `useLayoutLifecycle.ts`;
      - the frame-firing tests:
        `grep -rlnE "onArchived\?\.\(|onPublished\?\.\(" apps/kiosk-web/src --include='*.test.tsx'`.
        Expect only the four files of T003 and T005; any other must be reported, not edited.

      Hand T002-T006's verbatim outputs to the engineer as the brief. Files: none. Depends on T003, T004 and T005.

## Phase 3: Fix (frontend-engineer; receives T002-T006's output as its brief, may not edit any test or test-support file)

- [x] **T007** [US2] (frontend-engineer) In `apps/kiosk-web/src/features/recovery/useRetryUntilLoaded.ts`, add the optional `owed` option
      (default `false`) and change `failing` and `loaded` exactly as plan *Where the change lives* §1 shows. Write one short why-comment on
      the option. `useRetryUntilLoaded.test.ts`, `WallPageRetry.test.tsx` and `LayoutGridRefetchFailure.test.tsx` stay green. Files: that
      one file. Depends on T006.
- [x] **T008** [US1] [US2] (frontend-engineer) In `apps/kiosk-web/src/features/cell/layoutGrid/useLayoutData.ts`, per plan §2:
      - read `fulfilledTimeStamp`, keep the re-read mark, derive `owed` and pass it to `useRetryUntilLoaded`;
      - add the `mounted` ref and its effect;
      - return `rereadLayout`, which checks for a fold by `requestId` identity, re-arms the mark from the resolved state, and re-issues one
        plain `refetch()` while mounted.

      One why-comment at the fold check. Files: that one file. Depends on T007.
- [x] **T009** [US1] (frontend-engineer) In `apps/kiosk-web/src/features/cell/LayoutGrid.tsx`, take `rereadLayout` from `useLayoutData`,
      replace the `onArchived` body at `:96-100`, and add `onPublished`, both calling `rereadLayout()` for this layout only (plan §3).
      Correct the `onUnavailable` prop doc at `:20-27` and drop the spec references in the lines being rewritten. `onReconnected` and the
      effect at `:108-112` stay as they are. R1-R13 and M1-M4 go green. Files: that one file. Depends on T008.
- [x] **T010** [US1] [US2] (frontend-engineer) Run T001's command. Every new and rewritten test must be green, and every guard green and
      unmodified, with pass counts matching T001's plus the new tests. Then run counterfactuals (a)-(g) from plan *Counterfactuals*: each
      must turn its named test red. Revert each and re-run green. Record every output for the PR. Files: none, and every counterfactual is
      reverted. Depends on T009.
- [x] **T011** [US1] [US2] (frontend-engineer) For `@smart-sentinel-eye/kiosk-web`, run `eslint src --max-warnings 0`, `tsc --noEmit`, and
      `prettier --check` on the three production files, the fixture module and the four test files. All must be clean. Commit each fix as
      its own `fix(kiosk-web): …` commit that builds on its own and touches no test file. Files: none beyond T007-T009. Depends on T010.

## Phase 4: Verify (phase 5)

- [x] **T012** [US1] [US2] (verifier) Run spec *End-to-end procedure*, steps 1-6, on the running Aspire stack, and write the verification
      note with what plan *Verification* lists: GETs per republish (expected 2-3, at most 4), frame-to-picker time, the two `[resilience]`
      lines, and what each tab showed. Never stop a stack you did not start. If no stack can be run, the note says so in those words.
      Files: the PR body only. Depends on T011.

## Follow-ups (not part of this PR; open after merge)

- [ ] **T013** [Follow-up] Open an issue: route `LayoutGrid`'s `onReconnected` re-read through `rereadLayout`, so that a reconnect re-read
      which fails while data is held is retried. This closes spec 502's recorded residual. It changes spec 003 FR-012's path and the scope
      of spec 502 FR-005, so it gets its own red test.
- [ ] **T014** [Follow-up] Open an issue for a human: spec 003 FR-011's kiosk half (archive to cell kiosk on the picker) has never been
      measured end to end, and this spec adds a `GET` to it. Decide whether it belongs in the e2e suite.

## Dependencies

```
T001 → T002 → { T003 [P], T004 [P], T005 [P] } → T006 → T007 → T008 → T009 → T010 → T011 → (PR) → T012
```

T002 is the only blocker in the test phase: it is one small plain-data module that the other three test tasks import. After it, three
test-writer tasks run on disjoint files. The fix is one chain of three small files for one engineer, because each consumes the previous
file's new API.
