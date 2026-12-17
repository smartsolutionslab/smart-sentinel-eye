# Tasks: Revert asks before it takes a live layout or overlay off the walls

**Spec**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Issue**: #3322. There are no per-task issues.

**Board**: the phase-3 gate is that #3322 is on Project #13. `gh issue view 3322` lists no project from this session, probably
because the token lacks the `read:project` scope. Confirm the card before claiming the gate.

> **Q1 answered 2026-12-17: A.** *Before the answer:* **Blocked on spec Q1.** T000 blocks every other task. These tasks are drafted for answer A. Under answer B they are void.

**Engineer**: frontend. Production changes go to `LayoutsPage.tsx` and `OverlaysPage.tsx` only. No change to `apps/shared`,
`ArchiveConfirmation.tsx`, `useConfirmTarget.ts`, `chainView.ts`, any API slice, `apps/kiosk-web`, any backend or any contract.
There is no infra task.

**Phase 4a colour: red (behaviour-changing).**
- LR1-LR5 and OR1-OR5 must be observed failing on unfixed code, for the reason plan §Tests gives each, and quoted verbatim in the
  PR. A red test that arrives green is a phase-4 failure: stop and report it, and do not adjust it.
- H1 is characterisation: every existing overlay test keeps its colour.
- LG1, OG1 and every existing test are guards. They are green before and after, and the engineer leaves them unmodified.
- E1 is the one existing test that is amended. The test-writer amends it, never the engineer.

**Never edited by the engineer**: `LayoutsPageRevert.test.tsx`, `OverlaysPageRevert.test.tsx`, `src/test/overlaysPageHarness.tsx`,
`e2e/in-flight-focus.spec.ts`, and every existing test under `features/layouts` and `features/overlays`.

**§IV**: N/A. The console is not on the event-to-overlay path.

Format: `[ID] [P?] [Story] (role) Description`. `[P]` means the task owns files that no other open task touches (ADR-0109).

## Phase 0: Decision

- [x] **T000** [US1] (human) Answer spec Q1 on #3322. *(answered 2026-12-17: **A**, wording unchanged; recorded on #3322)*
      - **A**: replace the Q1 heading's `[NEEDS CLARIFICATION]` with the answer and its date. If the wording changes, amend plan
        §Copy and the LR4 and OR4 assertions now, before T003 and T004 are written.
      - **B**: close #3322 as by design. Record the criterion beside spec 038 `contracts/row-actions.md:35` (docs only): irreversible
        operations ask, and a wall consequence alone does not. T001-T011 are void.

      **Blocks**: everything.

## Phase 1: Baseline

- [x] **T001** [US1] (test-writer)
      1. On the branch with a clean tree, run `pnpm install --frozen-lockfile`. The worktree has no `node_modules`.
      2. Run the management-web `test`, `lint` and `typecheck`, then the root `lint:e2e`, `typecheck:e2e` and `format:check`.
      3. Record the pass counts. If anything is already red, stop and report it.

      **Touches**: nothing tracked. **Depends on**: T000 (A).

## Phase 2: Red first (test-writer)

- [x] **T002** [US1] (test-writer) **H1**: in `apps/management-web/src/test/overlaysPageHarness.tsx`, export a hoisted `revertMock`
      and return it from `useRevertOverlayRevisionMutation` (plan §Tests, H1).
      - Run every `features/overlays` test before and after the change. Each keeps its colour. Quote both counts.
      - Commit as `test(management-web): …`. The commit must build.

      **Touches**: that one file. **Depends on**: T001.
- [x] **T003** [P] [US1] (test-writer) **New** `apps/management-web/src/features/layouts/LayoutsPageRevert.test.tsx`:
      - LR1-LR5 and LG1, exactly as plan §Tests specifies;
      - the `{P, D}` fixture;
      - `mockClear` in `beforeEach`;
      - the order of assertions given in the plan;
      - `getByRole`, not `findByRole`, for the dialog;
      - sentence-style names (ADR-0053).

      **Touches**: that one new file. **Depends on**: T001.
- [x] **T004** [P] [US1] (test-writer) **New** `apps/management-web/src/features/overlays/OverlaysPageRevert.test.tsx`: OR1-OR5 and
      OG1, on the same terms as T003. **Touches**: that one new file. **Depends on**: T002, for the hoisted `revertMock`.
- [x] **T005** [P] [US1] (test-writer) **E1**: in `e2e/in-flight-focus.spec.ts`, insert the three lines from plan §Tests E1 after the
      Revert `menuitem` click in L3 (`:594`). Change nothing else in the file. **Touches**: that one file. **Depends on**: T001.
- [x] **T006** [US1] (test-writer) Run plan §Runs. Capture the output **verbatim** to the lane's `red_3322.txt`. Expected:
      - **LR1 and OR1**: red, on the spy-not-called assertion (called once).
      - **LR2-LR5 and OR2-OR5**: red, on `Unable to find an accessible element with the role "alertdialog"`.
      - **LG1 and OG1**: green.
      - **Every pre-existing test**: green.
      - **Lint, typecheck, `lint:e2e`, `typecheck:e2e` and format**: clean.

      A red for any other reason is not the red asked for (plan §Tests, *What counts as the red*). Fix the harness and re-run.

      If a stack is already up, also run E1 against it and quote its red: `toBeVisible` times out on the absent dialog. Do not start a
      stack for this.

      Commit T003-T005 as one `test(management-web): …` commit. It must build. Never `--no-verify`.

      **Depends on**: T002, T003, T004, T005.

## Phase 3: Fix (frontend-engineer)

The engineer receives T006's output as its brief. It may not edit, skip or relax any test above.

- [x] **T007** [P] [US1] (frontend-engineer) `apps/management-web/src/features/layouts/LayoutsPage.tsx`, per plan §Design:
      - `revertFor`;
      - the Revert entry's `onSelect` calls `revertFor.ask(...)`;
      - the clause at `:174-177` that the change makes false is removed *(already removed on develop by `d29e52aa`, via #3465, after this plan was read; nothing left to remove)*;
      - the third `ArchiveConfirmation`, with `verb="Revert"`, `pending={reverting}` and plan §Copy's layout wording.

      At most one short *why* comment, with no spec or issue number. **Touches**: that file only. **Depends on**: T006.
- [x] **T008** [P] [US1] (frontend-engineer) `apps/management-web/src/features/overlays/OverlaysPage.tsx`, per plan §Design:
      - `revertFor`;
      - the Revert button keeps `if (disabled) return;` first, then calls `revertFor.ask(...)`;
      - the third `ArchiveConfirmation`, with the overlay wording.

      **Touches**: that file only. **Depends on**: T006.
- [x] **T009** [US1] (frontend-engineer)
      1. Run plan §Runs. LR1-LR5 and OR1-OR5 now pass. LG1, OG1 and every pre-existing test pass **unmodified**. Lint, typecheck
         and format are clean.
      2. Run counterfactuals M1-M5 (plan §Tests) one at a time, as scratch edits. Record which tests go red, and check that
         `git diff` is clean after each revert. A mutant that leaves its named tests green is a finding: report it verbatim.
      3. Commit T007 and T008 as one `fix(management-web): …` commit. It must build. Never `--no-verify`.

      **Depends on**: T007, T008.

## Phase 4: Verify (phase 5)

- [x] **T010** [US1] (lead, `/verify`) Run plan §Phase 5 on the Aspire stack: E1 with `-g "Revert"`, then the ad-hoc script on both
      pages. Write the verification note on the PR, with: *(PASS: [verification.md](./verification.md))*
      - the counts after each step;
      - the row's badge before and after;
      - the E1 result line;
      - the two screenshots of the dialog.

      No latency figure (§IV N/A). Never stop a stack you did not start. If no stack can be run, the note says so in those words.

      **Depends on**: T009.

## Phase 5: QA (phase 6)

- [x] **T011** [US1] (frontend-reviewer) Review the diff, the two new test files, H1 and E1. *(done 2026-12-17. No blockers. Fixed: FR-1, E1 asserts that no dialog opens in flight (`884eb7c1`); FR-2, the overlays comment (`525a9521`); FR-4, the close and focus companions to LR3/OR3, with M6 red (`884eb7c1`); FR-6 to FR-8, records (`723ea378`). Accepted: FR-3, FR-5, FR-9. Filed: P1 #3471, P3 #3472. `/code-review`: no important findings. Record: `_lane/review_3322.md`.)* In particular check:
      - that the guard runs before `ask` on both pages;
      - that the targets are the ones sent today;
      - that the wording states only what plan §Copy checked;
      - that no shared file changed.

      **Security review: skipped.** The slice changes no auth, scope, token or trust boundary; the server's scope check is
      untouched. Resolve every finding, or accept it in writing. **Depends on**: T009. It can run in parallel with T010.

## Dependencies and parallelism

```
T000 → T001 → T002 → T004 ┐
            ├→ T003 ──────┼→ T006 → {T007 ∥ T008} → T009 → {T010 ∥ T011}
            └→ T005 ──────┘
```

- **T000** is the only blocker the lane cannot clear.
- There is **no foundational code task**: no `Shared.Kernel`, `Shared.Contracts` or AppHost work.
- **T003, T004 and T005** own disjoint files and run in parallel. T004 waits for T002's harness export.
- **T007 and T008** own disjoint files and run in parallel. They land as one commit in T009.
- **T010 and T011** run in parallel.

## Follow-ups (for the orchestrator to file after merge; not tasks of this slice)

- **F1**: rename `ArchiveConfirmation` to a name that fits all three verbs, and trim its `verb` doc comment (spec *Out of scope*,
  row 1). This is a refactor, so it gets characterisation tests only.
- **F2**: after `{P, D}` → Revert, the reverted revision cannot be republished from the row (spec *Out of scope*, row 3). Search
  for an existing issue before filing one.
