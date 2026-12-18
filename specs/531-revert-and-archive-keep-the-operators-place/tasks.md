# Tasks 531: Overlays: a confirmed Revert or Archive keeps the operator's place

**Spec**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Issue**: #3471 (feature-level; no per-task issues).

**Board**: the lane picked #3471 from Project #13 (Todo, `agent:ready`), and that pick presupposes the card. This session's `gh`
token lacks `read:project`, so it could not confirm the card (spec A3). The orchestrator holds the scope.

**Engineer**: frontend.
- **Production change**: `apps/management-web/src/features/overlays/OverlaysPage.tsx` only.
- **New test file**: `apps/management-web/src/features/overlays/OverlaysPageFocusAfterAction.test.tsx` only.
- **No change** to `apps/shared` (ADR-0109 contention: nil), `ArchiveConfirmation.tsx`, `useConfirmTarget.ts`,
  `useHeadingFocus.ts`, `PageHeading.tsx`, `chainView.ts`, any harness, `LayoutsPage.tsx`, any API slice, any e2e file,
  `apps/kiosk-web`, any backend or any contract.
- There is no infra task.

**Phase 4a colour: red (behaviour-changing).**
- **Red evidence**: FR1-FR3 must each be observed failing on unfixed code, on `toHaveFocus` with `Received element with focus:
  <body …>`, with their precondition (focus back on the row button) passing. Quote the output verbatim in the PR.
  - A red test that arrives green is a phase-4 failure: stop and report it, and do not adjust it.
  - The planning probe (plan, *Measured while planning*) is **not** this evidence.
- **Guard**: FG1 is green before and after.
- **Characterisation**: every existing test, including spec 523's `OverlaysPageRevert.test.tsx` and e2e O5, passes
  **unmodified** (plan, *Declared test edits*: none).

**Never edited by the engineer**: `OverlaysPageFocusAfterAction.test.tsx`, `src/test/overlaysPageHarness.tsx`, every existing test
under `features/overlays` and `features/layouts`, and `e2e/**`.

**Forbidden in every task**:
- an ADR or constitution change;
- a suppression or `eslint-disable`, a threshold, an analyzer change, or `--no-verify`;
- touching the Discard draft or Publish handlers (F1);
- extracting a hook for one caller (F1).

**§IV**: N/A. The console is not on the event-to-overlay path.

**Security review**: skipped. No auth, scope, token or trust boundary changes, and the server's scope check is untouched.

Format: `[ID] [P?] [Story] (role) Description`. `[P]` means the task owns files that no other open task touches (ADR-0109). There
is **no foundational task**: no `Shared.Kernel`, `Shared.Contracts`, AppHost or Aspire resource work.

## Phase 1: Baseline

- [x] **T001** [US1] (test-writer)
  1. On the branch with a clean tree, rebase onto `origin/develop` if it has moved past `773982fb`.
  2. Run `pnpm install --frozen-lockfile`.
  3. Run the management-web `test`, `lint` and `typecheck`, and the root `pnpm format:check`.
  4. Record the test-file and test counts.

  **Gate**: everything is green. If anything is already red, stop and report it. **Touches**: nothing tracked.

## Phase 2: Red first (test-writer; production code untouched)

- [x] **T002** [P] [US1] (test-writer) **New** `apps/management-web/src/features/overlays/OverlaysPageFocusAfterAction.test.tsx`
  with FR1, FR2, FR3 and FG1, exactly as plan §Tests specifies:
  - the harness imported first, and the harness itself not edited;
  - the `useSyncExternalStore` list and `land(...)` inside `act`;
  - the `{P}` → `{D}` / `{A}` chains;
  - the "confirm from the row" helper, whose last step waits for focus to return to the row button;
  - one `waitFor` per final assertion, covering both "the button is gone" and "the target has focus";
  - the `beforeEach` resets;
  - sentence-style names (ADR-0053);
  - no fixed-count settle (ADR-0150).

  **Touches**: that one new file. **Depends on**: T001.
- [x] **T003** [US1] (test-writer)
  1. Run plan §Runs and capture the output **verbatim** to the lane's `red_3471.txt`. Expected:
     - **FR1, FR2**: red. `expect(element).toHaveFocus()`, expected `<h2 …>`, received `<body …>`.
     - **FR3**: red. Expected `<h1 …>`, received `<body …>`.
     - **FG1**: green.
     - **Every pre-existing test**: green, with the counts matching T001 plus four.
     - **Lint, typecheck and format**: clean.

     A red for any other reason is not the red asked for (plan §Tests, *What counts as the red*). Fix the test and re-run.
  2. Commit T002 alone as `test(management-web): a confirmed overlay revert or archive leaves focus in the row (red)`. It must
     build and lint. Never `--no-verify`.

  **Depends on**: T002.

## Phase 3: Fix (frontend-engineer)

The engineer receives T003's output as its brief. It may not edit, skip or relax any test.

- [x] **T004** [US1] (frontend-engineer) `apps/management-web/src/features/overlays/OverlaysPage.tsx`, per plan §Design, items 1-5:
  - the `react` import;
  - `rowNames`, `focusAfterAction` (**state**), `settledFocus` (**ref**) and the no-deps effect, after `visible`;
  - the row `<h2>` with its ref callback, `tabIndex={-1}` and `focus:outline-none`;
  - `setFocusAfterAction(...)` as the first statement of the **Archive** and **Revert** `onConfirm` callbacks only;
  - `focusIsFree` beside `containsRevisionIn`.

  Mind the two shapes the lint refuses (plan, *Two shapes the lint refuses*): no ref write inside a `confirm(...)` callback, and
  `ComponentRef<'h2'>`, not `HTMLHeadingElement`. Write at most two short *why* comments: one on the effect, one on
  `focusIsFree`'s closing-dialog clause. Neither names a spec or issue number. **Touches**: that file only. **Depends on**: T003.
- [x] **T005** [US1] (frontend-engineer)
  1. Run plan §Runs. FR1-FR3 now pass. FG1 and every pre-existing test pass **unmodified**. Lint, typecheck and format are clean.
  2. Run counterfactuals M1-M5 (plan §Tests), one at a time, as scratch edits.
     - Record which tests go red.
     - Check that `git diff` is clean after reverting each one.
     - A mutant that leaves its named tests green is a finding: report it verbatim.
  3. Commit T004 as `fix(management-web): a confirmed overlay revert or archive keeps the operator's place`. It must build. Never
     `--no-verify`.

  **Depends on**: T004.

## Phase 4: Verify (phase 5)

- [x] **T006** [US1] (verifier, `/verify`) Run plan §Phase 5, steps 1-8, on the Aspire stack, under the lane's stack lock. The
  verifier takes the lock; the architect does not.
  - Write `specs/531-revert-and-archive-keep-the-operators-place/verification.md`, with:
    - each step's final focus and its post-Tab focus;
    - the write counts;
    - the trace excerpts;
    - step 6's `alertdialog` count;
    - the O1/O5 result lines.
  - Step 7 (M-B on the stack) is optional. Record whether it ran.
  - No latency figure (§IV N/A). Never stop a stack you did not start. If no stack can be run, the note says so in those words.

  **Depends on**: T005.

## Phase 5: QA (phase 6)

- [x] **T007** [US1] (frontend-reviewer, then `/code-review`) Review the diff and the new test file. In particular check:
  - that the effect cannot act before the row has lost its live revision (M1);
  - that it never takes focus from an element the operator chose, or from an **open** dialog (FG1; FR-003);
  - that the Discard draft and Publish handlers are untouched;
  - that nothing in `apps/shared`, the harnesses or `e2e/` changed;
  - [J1], the ring, which is the reviewer's call;
  - the comments against CLAUDE.md's rule.

  Resolve every finding, or accept it in writing. **Depends on**: T005. It can run in parallel with T006.

  **Done.** The review found two important findings and four nits; all are resolved or accepted in writing:

  | # | Finding | Outcome |
  |---|---|---|
  | 1 | A refused Revert or Archive left the intent pending, so a later change by another hand could still move focus | **Fixed.** Red FR4 (`44d565b2`), then the fix (`48fbc85d`): a refusal drops its own intent, and never a newer one. Counterfactual M8 turns FR4 red. |
  | 2 | Nothing pinned `settledFocus` (M6 survived) | **Fixed.** Guard FG2, observed green; M6 turns it red. |
  | 3 | A second Revert of the same row was unpinned (M7 survived) | **Fixed.** Guard FG3, observed green; M7 turns it red. |
  | 4 | [J1] the ring | **Accepted**, see spec [J1]. |
  | 5 | FR-003's "inside an open dialog" was not pinned anywhere | **Recorded** in `verification.md`, *Not covered*. |
  | 6 | T001-T003 and T007 were unticked | **Ticked** here. |

## Phase 6: PR (orchestrator)

- [x] **T008** [US1] (orchestrator)
  - `gh pr create --base develop`, with:
    - T003's verbatim red;
    - T005's counterfactual table;
    - the phase-5 note;
    - `Closes #3471`.
  - Tick T001-T007 here in the `docs(spec)` commit.
  - File **F1** after merge (below).

  **Depends on**: T006, T007.

## Dependencies and parallelism

```
T001 → T002 → T003 → T004 → T005 → {T006 ∥ T007} → T008
```

- This is one story, one test file and one production file, so there is nothing to fan out within the slice. `[P]` on T002 marks
  file-disjointness from every other open slice. The test file is new, and the production file is untouched until T004.
- **Against #3472** (queued after this one): both touch `OverlaysPage.tsx` (plan, *Overlap with #3472*), so they are **not** `[P]`
  with each other. This slice lands first, and #3472 rebases onto it.

## Follow-ups (for the orchestrator to file after merge; not tasks of this slice)

- **F1**: "A row action whose success removes its own control drops focus to `<body>`."
  - Cases:
    - Layouts Archive on a chain with no open draft. **Observed** at `773982fb`: More actions is not rendered for `{A}`, and focus
      is on `<body>`.
    - Layouts Discard draft on `{D}`.
    - Any Layouts row action under a filter that drops the row.
    - Overlays Discard draft.
    - Publish on both pages.
  - Also survey the rules, system variables, cameras and walls lists.
  - When a second page adopts this slice's mechanism, lift it into a `features/` hook: a refactor, with FR1-FR3 and FG1 as its
    characterisation.
  - If it becomes a console-wide rule, consider an ADR beside ADR-0151. That decision is a human's, not the lane's.
