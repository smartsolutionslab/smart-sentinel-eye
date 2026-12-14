# Tasks: A layout draft you can edit

**Spec**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Issue**: #3313. No per-task issues.

**Board**: the lane picked #3313 from Project #13 (Todo, `agent:ready`), and that pick presupposes the issue is on the board. This
agent's `gh` token has the scopes `gist`, `read:org`, `repo` and `workflow`, but not `read:project`, so `projectItems` reads back
empty and could not confirm it. The orchestrator holds the card.

**Roles**:
- **test-writer**: T002, T003, T004, T005, T007.
- **frontend-engineer**: T006. It receives the verbatim output of T002-T004 as its brief.
- **verify** (phase 5): T008, T009.
- **orchestrator**: T001, T010, T011.

**Scope** (no other file changes):
- **Production**: `apps/management-web/src/features/layouts/LayoutsPage.tsx` (plan §Code change, item 1). Comment-only edits in
  `layoutEditor/layoutEditTarget.ts` and `layoutEditor/useLayoutChain.ts` (items 3 and 4).
- **Tests**:
  - one new file, `apps/management-web/src/features/layouts/LayoutsPageEditDraft.test.tsx`;
  - one appended `it` in `LayoutEditorDialogChainRetention.test.tsx`;
  - the shape table in `LayoutsPageArchive.test.tsx` (`:325-345`, `:385`), and nothing else in that file;
  - one appended test in `e2e/layouts.spec.ts`.
- **Not touched**:
  - `src/**`, `apps/shared/**`, `apps/kiosk-web/**`;
  - `LayoutEditorDialog.tsx`, `GridDesigner.tsx`, `useLayoutEditorForm.ts`, `useSaveGate.ts`;
  - `test/layoutsPageHarness.tsx`;
  - `features/overlays/**`;
  - `e2e/support/**`, `playwright.config.ts`;
  - `docs/adr/**`, the constitution, and older specs (including spec 038's contract).

**Phase 4a colour**:
- **R1-R7 and E1: red (behaviour-changing).** Each must be observed failing on the unfixed code **by assertion or by a locator
  that cannot resolve the new button**. A failure from a mock, import or harness error does not count. The output is quoted
  verbatim in the PR. A red test that arrives green is a phase-4 failure: stop and report it, do not adjust it.
- **C1 and G1-G9: characterisation.** Each must be observed **green** on the unfixed code before the fix, and must pass
  **unmodified** after it. An assertion that has to be edited is evidence the behaviour moved: block, do not adjust.

**Never modified** (assertions must pass unchanged): plan §Tests, G1-G9. In particular, everything in `LayoutsPageArchive.test.tsx`
outside the shape table, all of `LayoutsPage.test.tsx`, `LayoutsPageOneChain.test.tsx`, `LayoutsPageUnavailable.test.tsx`, the 13
`LayoutEditorDialog*.test.tsx` files apart from C1's append, and the existing tests in `e2e/layouts.spec.ts` and
`e2e/in-flight-focus.spec.ts`.

**§IV**: `N/A — management-web console only; no kiosk, shared render, service or message change` (plan §Constitution check).

**Comments**: a short *why* only. No spec, task or issue numbers in `apps/**` or `e2e/**` (CLAUDE.md comment rule). Test names
are sentences (ADR-0053).

**Format**: `[ID] [P?] [Story] Description`. There is one story. Nothing is foundational: no Shared.Kernel, Shared.Contracts,
AppHost or `apps/shared` work.

The four test-writing tasks T002-T005 own **disjoint files** and are `[P]` (ADR-0109). T006 owns the production files and needs
all four outputs. T008 is `[P]` with everything before T009: it owns no file and needs only a stack.

**Commits** (ADR-0030; each one builds on its own, ADR-0087):
1. T002: `test(management-web): a reopened layout designer re-reads the chain before Save` (green).
2. T003-T005: `test(management-web): a layout row offers Edit draft and saves onto that draft` (red until commit 3; an accepted
   red/green pair, CLAUDE.md "Builds is not passes").
3. T006: `fix(management-web): layouts offer Edit draft, opening the designer on the draft without branching`.

No `Co-Authored-By`. Never `--no-verify`.

## Phase 1: Baseline (orchestrator)

- [x] **T001** [US1] (baseline = the 4a full run on unfixed code: 771 passed + the 11 declared reds) On the branch with a clean tree, run:
  ```sh
  pnpm install --frozen-lockfile
  pnpm --filter management-web typecheck
  pnpm --filter management-web lint
  pnpm --filter management-web test
  pnpm typecheck:e2e && pnpm lint:e2e
  ```
  Record the management-web test-file and test counts. If anything is already red, stop and report it.
  - **Gate**: all green, with the counts recorded.

## Phase 2: Tests first (test-writer)

- [x] **T002** [P] [US1] **C1, characterisation.** Append one `it` to
  `apps/management-web/src/features/layouts/LayoutEditorDialogChainRetention.test.tsx`, inside its existing `describe` and using
  its existing helpers (`createStore`, `chainOf`, `targetFor`, `jsonResponse`, the `fetch` stub). Use the name and steps in plan
  §Tests "One new characterisation test":
  - `Re-reads the version when reopened on the same layout with nothing invalidated, and keeps Save unavailable until it answers`.
  - The case that distinguishes it from the existing third test: **no** `invalidateTags` between close and reopen.

  Run `pnpm --filter management-web exec vitest run src/features/layouts/LayoutEditorDialogChainRetention.test.tsx` on the
  **unfixed** code and capture the verbatim output.
  - **Gate**:
    - C1 is green on the unfixed code, and the file's existing tests are green and unedited (`git diff` shows only added lines).
    - Then apply **M6** (remove `refetchOnMountOrArgChange` from `useLayoutChain.ts:37`), run again, quote C1's red, and revert.
      C1 must go red there. If it stays green it does not pin the mechanism: stop and report.
  - Commit 1. Depends on T001.
- [x] **T003** [P] [US1] **R1-R6, red.** Create `apps/management-web/src/features/layouts/LayoutsPageEditDraft.test.tsx`:
  - Use self-contained mocks and fixtures exactly as plan §Tests "Red" describes. It must **not** import
    `test/layoutsPageHarness.tsx`: that harness leaves the dialog with no known camera, so Save can never fire. The list chain is
    at version 4; `useGetLayoutQuery` answers version 7.
  - Write R1-R6 with the names and assertions in the plan's table.
  - R4 waits for a condition (`waitFor`), never for a count of ticks (constitution §Testing, ADR-0150).

  Run `pnpm --filter management-web exec vitest run src/features/layouts/LayoutsPageEditDraft.test.tsx` on the unfixed code and
  capture the **verbatim red output**.
  - **Gate**:
    - All six are red.
    - Each fails because the `/^edit draft$/i` button cannot be found (`TestingLibraryElementError: Unable to find an accessible
      element with the role "button" and name …`), at the first line that looks for it.
    - Any other failure (an import error, an unmocked hook reaching the network, a fixture type error) is a stop-and-fix of the
      test, not a pass.
- [x] **T004** [P] [US1] **R7, red.** In `LayoutsPageArchive.test.tsx`, make the table edit in plan §Tests "Changed file":
  - add `'Edit draft'` to `ACTION_LABELS` (`:385`);
  - add it to the expectations of `{D}`, `{P,D}`, `{A,D}`, `{D,D}` and `{P,D,D}` only.

  Touch nothing else in the file. Run it on the unfixed code and capture the verbatim output.
  - **Gate**: **exactly five** shape rows are red (the five draft-holding ones), each showing `Edit draft` missing from the
    offered set. `{P}`, `{A}` and `{P,A}` are green, and every other test in the file is green. Four or fewer red rows means the
    `ACTION_LABELS` trap was missed: fix the edit, not the expectation.
- [x] **T005** [P] [US1] **E1, red.** Append the Playwright test to `e2e/layouts.spec.ts`:
  - name `operator edits a saved layout draft in place, onto the same revision`, with the steps in plan §Tests "Playwright";
  - reuse `signInAsOperator`, `registerCameraViaList`, `openSection`, `FIRST_WRITE_TEST_TIMEOUT_MS` and `FIRST_WRITE_TIMEOUT_MS`
    from the file's existing imports;
  - use an unserved camera address not already used in `e2e/` (check with `grep -rn "10.0.5." e2e`).

  Append only; the existing three tests are not edited.
  - **Gate**: `pnpm typecheck:e2e` and `pnpm lint:e2e` are clean. E1 is **run** red in T008, because it needs the stack.
  - T003, T004 and T005 together are commit 2. Each depends on T001.

## Phase 3: Fix (frontend-engineer)

- [x] **T006** [US1] Implement plan §Code change, items 1, 3 and 4, and nothing else:
  - `LayoutsPage.tsx`:
    - add `onEditDraft` beside `onEdit` (`onEdit` itself is **not** refactored);
    - add the inline **Edit draft** button between Publish and Edit (new draft), with `disabled={disabled}` and at most one
      short *why* comment;
    - correct the inline-actions comment at `:174-177`.
  - `layoutEditTarget.ts` and `useLayoutChain.ts`: correct the comments the plan names. **No code change** in either.

  The engineer's brief is the verbatim T002-T004 output, and the tests may not be edited.
  - **Gate**:
    - R1-R7 are green.
    - C1 and G1-G8 are green and **unmodified**: `git diff <commit 2> -- '*.test.ts' '*.test.tsx' e2e/` is empty.
    - `pnpm --filter management-web typecheck`, `lint` and `test` (full suite; T001 count + 6 new + C1) are clean.
    - `pnpm exec prettier --check` passes on the touched files.
    - The diff outside the three named files is empty.
  - Commit 3. Depends on T002, T003 and T004 (red observed), and on T005 (written).
- [x] **T007** [US1] **Counterfactuals** M1-M5 and M7 from plan §Tests (M6 was done in T002). Apply each mutant to the fixed
  `LayoutsPage.tsx`, run `LayoutsPageEditDraft.test.tsx` and `LayoutsPageArchive.test.tsx`, quote the red, and revert with `git
  checkout -- apps/management-web/src/features/layouts/LayoutsPage.tsx`.
  - **Gate**: each mutant turns exactly its named tests red, and `git status` is clean afterwards. A mutant that turns nothing red
    means a guard is too weak: stop and report it. Depends on T006.

## Phase 4: Verify (phase 5, `/verify`)

- [x] **T008** [P] [US1] (E1 red at the `Edit draft` click, `layouts.spec.ts:193`; claims 3 and 5 observed; see verification.md) **The develop half.** On commit 2 (tests present, fix absent), take the lane's stack lock, boot the
  AppHost and run:
  ```sh
  pnpm exec playwright test e2e/layouts.spec.ts -g "edits a saved layout draft"
  ```
  Quote E1's red: a timeout on the `Edit draft` locator, not a failure earlier in the test. Then observe by hand:
  - **claim 3**: a new `{D}` row offers Publish and More actions (Discard draft) only;
  - **claim 5**: on a published layout, Edit (new draft) → Cancel leaves `{P, D}` with no route back into the designer.

  Stop the stack afterwards. Can start as soon as T005 is committed.
  - **Expected**: E1 red at the `Edit draft` click, and both claims observed. If a `{D}` row already offers an edit action, stop:
    the premise is wrong.
- [ ] **T009** [US1] **The fix half.** On commit 3, under the stack lock:
  - run E1 (green) and the whole of `e2e/layouts.spec.ts` (the existing three stay green);
  - walk spec *Independent end-to-end test procedure* steps 1-9 by hand;
  - read step 8's trace in the Aspire dashboard (one `PATCH …/revisions/1` with `If-Match`, 200; no `POST …/draft`);
  - run plan §Verification step 4 (the two-context conflict).
  - **Gate**: E1 green. Steps 1-9 behave as written. One `PATCH`, `If-Match` present, no branch. The second context gets
    `LAYOUT_REVISION_STALE` with Reload and keeps its grid.
  - Write the verification note (`.claude/commands/verify.md`), quoting both halves side by side.
    - §IV: `N/A — console only`.
    - Not covered: residual R1 (spec).
  - Depends on T006 and T008 (one stack at a time).

## Phase 5: Review and PR (orchestrator)

- [ ] **T010** [US1] Run `frontend-reviewer` and `/code-review` on the diff.
  - `/security-review` is not required: no trust-boundary code changes. Same endpoint, same scope, same server validation, and
    no new input path.
  - **Gate**: every finding is fixed, or refused in writing in the PR body. A fix that edits a C or G test's assertions is not
    allowed: block instead. Depends on T007 and T009.
- [ ] **T011** [US1] Open the PR with `gh pr create --base develop`. The body carries:
  - `Closes #3313`;
  - the T002 green output and its M6 red;
  - the T003, T004 and T008 red outputs, verbatim;
  - the T007 counterfactual table;
  - the T009 verification note;
  - `§IV: N/A — management-web console only`;
  - spec *Out of scope* O1-O4 and residual R1, as candidate follow-up issues for a human to file or decline. O1 is a product
    decision (spec 038 FR-003). O2 closes R1.

  Park the PR per the lane rules (ADR-0144). Depends on T010.

## Dependencies

```
T001 ─┬─► T002 [P] ───────────────┐
      ├─► T003 [P] ───────────────┤
      ├─► T004 [P] ───────────────┼─► T006 ─► T007 ─┐
      └─► T005 [P] ─┬─────────────┘        │        ├─► T010 ─► T011
                    └─► T008 [P] (stack) ──┴─► T009 ┘
```

- T002, T003, T004 and T005 each own one file and can run at once. T003 and T004 must both show red before T006 starts.
- T006 owns `LayoutsPage.tsx` and the two comment-only files.
- T008 owns no file. It needs the stack, which T002-T007 do not use, so it is the one piece of real parallelism after the tests.
- T009 follows T008: both need the stack, and only one stack may run at a time.
