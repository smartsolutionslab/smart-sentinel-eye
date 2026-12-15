# Tasks: A layout draft you can edit

**Spec**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Issue**: #3313. No per-task issues.

**Board**: the lane picked #3313 from Project #13 (Todo, `agent:ready`), and that pick presupposes the issue is on the board. This
agent's `gh` token has the scopes `gist`, `read:org`, `repo` and `workflow`, but not `read:project`, so `projectItems` reads back
empty and could not confirm it. The orchestrator holds the card.

**Revision 2** (phase-6 return, 2026-12-14). T001-T008 and T010 are revision 1's and stay as recorded. Revision 2 adds T012-T024,
re-specifies T009 and T011, and supersedes T007's M2 row (FR2: it ran as a crash, not a wrong seed). Spec *Revision 2* lists the
findings; plan §Code change "Revision 2" and §Tests "Revision 2" are the design these tasks build.

**Revision 3** (second phase-6 return, 2026-12-14). T001-T024 stay as recorded. T024 is ticked here: its delta review returned
D1-D7, and their dispositions are this revision. Revision 3 adds T025-T033 and re-specifies T011. Spec *Revision 3* lists the
findings; plan §Code change "Revision 3" and §Tests "Revision 3" are the design.

**Revision 4** (third phase-6 return, 2026-12-14). T001-T032 stay as recorded. T033 is ticked here: its delta review returned
E3-1 to E3-8, and T032 observed E3-1 in Chromium. Their dispositions are this revision. Revision 4 adds T034-T042 and
re-specifies T011 again. Spec *Revision 4* lists the findings; plan §Code change "Revision 4" and §Tests "Revision 4" are the
design.

**Roles**:
- **test-writer**: T002-T005, T007 (revision 1); T013-T020, T022 (revision 2); T026, T027, T030 (revision 3); T035, T036,
  T039 (revision 4).
- **frontend-engineer**: T006 (revision 1); T021 (revision 2); T028, T029 (revision 3); T037, T038 (revision 4). Each receives
  the verbatim red output as its brief and may not edit a test.
- **verify** (phase 5): T008, T009; T032 (revision 3); T041 (revision 4, recommended).
- **frontend-reviewer** and `/code-review`: T010 (done), T024 (done), T033 (done); **frontend-reviewer** alone: T042.
- **orchestrator**: T001, T011, T012, T023; T025, T031; T034, T040.

**Scope, revision 2** (no other file changes; every path under `apps/management-web/src/features/layouts/` unless it says
otherwise):
- **Production**: `layoutEditor/useDraftSeed.ts` (new); `LayoutEditorDialog.tsx`; `layoutEditor/useLayoutChain.ts`;
  `layoutEditor/useLayoutEditorForm.ts`; `layoutEditor/useSaveGate.ts`; comment only in `LayoutsPage.tsx` and
  `layoutEditor/layoutEditTarget.ts`.
- **Tests**: `LayoutsPageEditDraft.test.tsx`, `LayoutEditorDialogChainRetention.test.tsx`, `LayoutEditorDialogGaps.test.tsx`
  (new tests and declared edits); `LayoutEditorDialog.test.tsx`, `LayoutEditorDialogChainRecovery.test.tsx`,
  `LayoutEditorDialogSaveGate.test.tsx`, `LayoutEditorDialogChainAnnouncement.test.tsx`, `LayoutEditorDialogSubmitGuard.test.tsx`
  (declared fixture edits only); `apps/management-web/e2e/layouts.spec.ts` (E1 only). The edits are exactly plan §Tests
  "Declared test edits".
- **Not touched**:
  - `src/**`, `apps/shared/**`, `apps/kiosk-web/**`;
  - `GridDesigner.tsx`, `TileSpanFields.tsx`, `tileView/**`;
  - `apps/management-web/src/test/**` (including `layoutsPageHarness.tsx`) and every suite not listed above, among them
    `LayoutsPageArchive.test.tsx` and `LayoutEditorDialogChainRead.test.tsx`;
  - `apps/management-web/src/features/overlays/**`;
  - `e2e/support/**`, `playwright.config.ts`, every other e2e spec;
  - `docs/adr/**`, `.specify/**`, and older specs.

**Phase 4a colour, revision 2**:
- **R8-R14: red (behaviour-changing).** Each must be observed failing on `0c125e91`'s code **by assertion**, for the reason plan
  §Tests "Revision 2: red" gives. A mock, import, type or harness error does not count. A red that arrives green is a phase-4
  failure: stop and report it, do not adjust it. The output is quoted verbatim in the PR.
- **C2, C3, C1 (after its wait edit), E1 (after its edits) and every fixture-edited suite: characterisation.** Observed **green**
  on `0c125e91`'s code with the declared edits in place, then passing **unmodified** after the fix. An assertion that has to
  change after commit A1 is evidence the behaviour moved: block, do not adjust.

**§IV**: `N/A — management-web console only; no kiosk, shared render, service or message change` (plan §Constitution check).

**Comments**: a short *why* only. No spec, task or issue numbers in `apps/**` or `e2e/**` (CLAUDE.md comment rule). Test names
are sentences (ADR-0053). No new `eslint-disable` of any kind (a new suppression is a weakened gate, ADR-0144).

**Format**: `[ID] [P?] [Story] Description`. There is one story. Nothing is foundational: no Shared.Kernel, Shared.Contracts,
AppHost or `apps/shared` work.

**Commits, revision 2** (ADR-0030; each one builds on its own, ADR-0087; staged by path, never `git add -p` or `-i`):
- **A1** (T013-T016): `test(management-web): layout dialog fixtures carry the draft they edit, and the row order is pinned`. Green.
- **A2** (T017): `test(e2e): the layout edit e2e reads the PATCH it waited for, and expects no alert`. Green.
- **B** (T018-T020): `test(management-web): the layout designer seeds from its own read and refuses a revision that left draft`.
  Red until C: an accepted red/green pair (CLAUDE.md "Builds is not passes").
- **C** (T021): `fix(management-web): seed the layout designer once from its own read of the draft`.

Because one file (the page suite, ChainRetention, Gaps) receives both green edits and reds, its green part is written, run and
committed in A1 **before** its reds are written. That ordering is what lets commit A1 be observed green without the reds.

No `Co-Authored-By`. Never `--no-verify`.

---

## Revision 1 (recorded; unchanged)

### Phase 1: Baseline (orchestrator)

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

### Phase 2: Tests first (test-writer)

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

### Phase 3: Fix (frontend-engineer)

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
  - **Corrected in revision 2**: M2 was run as a `ReferenceError` crash, not a wrong seed; T022's M2′ replaces that row. M4's
    actual reds were R2, R3, R4 and R7's `{P,D}` and `{P,D,D}`, not R7 alone.

### Phase 4: Verify, the develop half (phase 5, `/verify`)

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

### Phase 6, round 1

- [x] **T010** [US1] (`/code-review high` CR1-CR6 and frontend-reviewer FR1-FR8 against `f542d86b`; one blocker, CR1/FR1, the
  lost update; dispositions decided by the orchestrator in the lane's review record `_lane/review_3313.md`; the slice returned
  to phase 1 as revision 2) Run `frontend-reviewer` and `/code-review` on the diff.

---

## Revision 2

### Phase R2-1: Baseline (orchestrator)

- [x] **T012** [US1] **Baseline on `0c125e91`.**
  - **Role**: orchestrator. **Files**: none. **Colour**: n/a.
  - On the branch at `0c125e91` with a clean tree, run:
    ```sh
    pnpm install --frozen-lockfile
    pnpm --filter management-web typecheck
    pnpm --filter management-web lint
    pnpm --filter management-web test
    pnpm --filter management-web build
    pnpm typecheck:e2e && pnpm lint:e2e
    ```
  - **Gate**: all green. Record the management-web test-file and test counts: **N₀**. Every later count is stated against N₀. If
    anything is red, stop and report it.
  - **Depends on**: nothing.

### Phase R2-2: Declared edits and characterisation, commit A1 and A2 (test-writer)

T013-T017 own disjoint files and are `[P]` (ADR-0109). None needs a stack.

- [x] **T013** [P] [US1] **The page suite's green part: fixture, renames, C2, C3.**
  - **Role**: test-writer. **Files**: `LayoutsPageEditDraft.test.tsx`. **Colour**: characterisation.
  - Make the `useGetLayoutQuery` mock a subscribable state set by `showing(...)` (list at v4, read at v7, the same revisions), and
    replaceable inside `act` by a test, as plan §Tests "Declared test edits" says. R1-R6's bodies and assertions are unchanged;
    rename R3 and R6 to the names in that table.
  - Add **C2** and **C3** with the names and assertions in plan §Tests "Revision 2: characterisation".
  - Run the file on `0c125e91`'s code.
  - **Gate**: all eight existing and new tests green; `git diff` shows, for R1-R6, only the mock, `showing` and the two names;
    C2 and C3 green. Do **not** write R8, R11 or R12 yet.
  - **Depends on**: T012.
- [x] **T014** [P] [US1] **ChainRetention's green part: `chainOf`, C1's wait.**
  - **Role**: test-writer. **Files**: `LayoutEditorDialogChainRetention.test.tsx`. **Colour**: characterisation.
  - `chainOf` carries the target's draft (revision 1, `Draft`, 1×1, `CAMERA_ID`) by default and takes an optional grid and
    tiles. C1's `act`/microtask wait becomes `await waitFor(() => expect(layoutACalls).toBe(2))`; every assertion stays.
  - **Gate**: the file's four tests green on `0c125e91`'s code; the diff is the `chainOf` change and C1's wait, nothing else. Do
    **not** write R9, R10 or R14 yet.
  - **Depends on**: T012.
- [x] **T015** [P] [US1] **Gaps' fixture.**
  - **Role**: test-writer. **Files**: `LayoutEditorDialogGaps.test.tsx`. **Colour**: characterisation.
  - The `useGetLayoutQuery` mock's `currentData` gains `revisions` with `EDIT_TARGET`'s draft (revision 2, `Draft`, 1×1,
    `CAMERA`).
  - **Gate**: the file green on `0c125e91`'s code; the diff is that fixture only. Do **not** write R13 yet.
  - **Depends on**: T012.
- [x] **T016** [P] [US1] **Fixture-only edits in five dialog suites.**
  - **Role**: test-writer. **Files**: `LayoutEditorDialog.test.tsx`, `LayoutEditorDialogChainRecovery.test.tsx`,
    `LayoutEditorDialogSaveGate.test.tsx`, `LayoutEditorDialogChainAnnouncement.test.tsx`,
    `LayoutEditorDialogSubmitGuard.test.tsx`. **Colour**: characterisation.
  - Exactly the rows for these files in plan §Tests "Declared test edits": `revisions` added to the static read; the factory
    mapping in the three `useSyncExternalStore` suites, with `ChainQueryState`, the data literals and ChainRecovery's
    `toStrictEqual` left as they are; `draftReady: true` in SubmitGuard's `open`.
  - **Gate**: all five files green on `0c125e91`'s code; `pnpm --filter management-web typecheck` clean (SubmitGuard's new
    property must compile before the fix); the diff is the declared fixture lines only.
  - **Depends on**: T012.
- [x] **T017** [P] [US1] **E1's edits.**
  - **Role**: test-writer. **Files**: `apps/management-web/e2e/layouts.spec.ts`, inside E1 only. **Colour**: characterisation
    (run in T009, before and after the fix).
  - The four E1 rows of plan §Tests "Declared test edits": a synchronous push of the `PATCH` request object, then
    `await patches[0]!.allHeaders()`; `if-match` matched against `/^"\d+"$/`; zero alerts after the save and after the reload;
    the two comments removed. The `aria-disabled` *why* comment and the other three tests stay as they are.
  - **Gate**: `pnpm typecheck:e2e` and `pnpm lint:e2e` clean; `git diff` touches E1's body only. Commit **A2**.
  - **Depends on**: T012.
- **Commit A1** = T013-T016, after all four gates. Then, on A1, the full `pnpm --filter management-web test`: zero failures,
  N₀ + 2 tests (C2, C3). Quote the output; it is the "observed green before the change" evidence for every edited suite.

### Phase R2-3: Reds, commit B (test-writer)

T018-T020 own disjoint files and are `[P]`. Each appends to a file its A1 task already edited, so each waits for commit A1.

- [x] **T018** [P] [US1] **R8, R11, R12, red.**
  - **Role**: test-writer. **Files**: `LayoutsPageEditDraft.test.tsx` (append). **Colour**: red.
  - Names, fixtures, steps and assertions as plan §Tests "Revision 2: red". Wait on conditions only (ADR-0150).
  - **Gate**: R8, R11 and R12 red on `0c125e91`'s code by assertion: R8 at the first picker's value (A where B is expected); R11
    and R12 at the missing notice. Every other test in the file green.
  - **Depends on**: commit A1.
- [x] **T019** [P] [US1] **R9, R10, R14, red.**
  - **Role**: test-writer. **Files**: `LayoutEditorDialogChainRetention.test.tsx` (append). **Colour**: red.
  - Real RTK Query, as the file's existing tests. Hold and release GETs through the `fetch` stub; read PATCH headers and body from
    the stub's `Request` (`request.clone().json()`).
  - **Gate**: R9 and R10 red by the tile-picker count (one where two are expected); R14 red at `toBeDisabled()`. The file's
    existing four green.
  - **Depends on**: commit A1.
- [x] **T020** [P] [US1] **R13, red.**
  - **Role**: test-writer. **Files**: `LayoutEditorDialogGaps.test.tsx` (append). **Colour**: red.
  - **Gate**: R13 red by assertion, the alert reading `Could not save the layout. Try again.`. The file's existing tests green.
  - **Depends on**: commit A1.
- **Commit B** = T018-T020. On B: `pnpm --filter management-web typecheck` and `lint` clean (the reds use no production symbol
  that does not exist yet); the full test run has N₀ + 9 tests with **exactly seven failures**, R8-R14, each for its stated
  reason. Quote the output verbatim: it is the engineer's brief.

### Phase R2-4: Fix, commit C (frontend-engineer)

- [x] **T021** [US1] **Seed once from the dialog's own read; block Save on a revision that left draft.**
  - **Role**: frontend-engineer. **Colour**: n/a (turns the reds green; characterisation must hold).
  - **Files**: `layoutEditor/useDraftSeed.ts` (new), `LayoutEditorDialog.tsx`, `layoutEditor/useLayoutChain.ts`,
    `layoutEditor/useLayoutEditorForm.ts`, `layoutEditor/useSaveGate.ts`; comment only in `LayoutsPage.tsx` and
    `layoutEditor/layoutEditTarget.ts`.
  - Implement plan §Code change items 5-11, and nothing else. Brief: commit B's verbatim output. No test may be edited.
  - **Gate**:
    - R8-R14 green.
    - Every other test green and **unmodified**: `git diff <B> -- '*.test.ts' '*.test.tsx' apps/management-web/e2e` is empty.
    - `pnpm --filter management-web test`: N₀ + 9, zero failures. `typecheck`, `lint` and `build` clean.
    - `pnpm exec prettier --check` on the touched files passes.
    - `git diff <B> --stat` lists only the seven files above; `git diff <B> | grep -c "eslint-disable"` is `0`.
    - No spec, task or issue number in an added line (CLAUDE.md comment rule).
  - Commit **C**. **Depends on**: commit B (reds observed).

### Phase R2-5: Counterfactuals and the branch gate

- [x] **T022** [P] [US1] **Counterfactuals M1-M17 and M2′.**
  - **Role**: test-writer. **Files**: none committed. **Colour**: n/a.
  - Apply each mutant in plan §Tests "Counterfactuals (revision 2)" to commit C, one at a time. Run `LayoutsPageEditDraft`,
    `LayoutsPageArchive` and the 13 `LayoutEditorDialog*` suites. Record the **actual** red set, extras included, as one row per
    mutant. Revert with `git checkout -- <file>`.
  - **M2′** runs in a throwaway worktree at `f542d86b` (`git worktree add <scratch>/3313-m2 f542d86b --detach`), on revision 1's
    tests, and is removed afterwards.
  - **Gate**:
    - Every predicted red is red by assertion. A predicted test that stays green: stop and report it; do not strengthen a test
      after the fact without saying so in the PR.
    - M2 on C turns nothing red (equivalent by design, spec [J10]). A red there means the row's tiles still reach a save: stop
      and report.
    - M2′ turns R2 and R4 red by assertion, and R5 stays green.
    - `git status` is clean afterwards, and the throwaway worktree is gone.
  - **Depends on**: T021.
- [x] **T023** [P] [US1] **Branch gate.**
  - **Role**: orchestrator. **Files**: none. **Colour**: n/a.
  - **Per commit**: in a throwaway worktree, check out A1, A2, B and C in turn. On each, run `pnpm --filter management-web
    typecheck` and `lint`; on A2 also `pnpm typecheck:e2e` and `lint:e2e`; and the test suite. Expected colours: A1, A2 and C
    green; B with exactly the seven declared reds.
  - **Frozen paths**: `git diff 0c125e91..HEAD -- src apps/shared apps/kiosk-web apps/management-web/src/features/overlays
    apps/management-web/src/test apps/management-web/src/features/layouts/GridDesigner.tsx apps/management-web/e2e/support
    apps/management-web/playwright.config.ts docs/adr .specify` is empty.
  - **Declared edits**: commit A1's and A2's diffs are checked hunk by hunk against plan §Tests "Declared test edits". Any hunk
    not in the table is a finding.
  - **Comments**: `git diff 0c125e91..HEAD -- apps | grep '^+' | grep -E "(spec [0-9]{3}|\bT[0-9]{3}\b|#[0-9]{4})"` is empty.
  - **Gate**: all four checks hold.
  - **Depends on**: T021.

### Phase R2-6: Verify, the fix half (phase 5, `/verify`)

- [x] **T009** [P] [US1] (E1 green on B and on C, each on its second run, both stacks' first runs failing at sign-in on a cold
  console; whole `layouts.spec.ts` 7 passed on C; steps 1-9 as written; step 8 one `PATCH …/revisions/1` 200 and no
  `POST …/draft`; conflict `_STALE` + Reload, reapply 200; probe on B loses B's edit with no 409, on C keeps it; left-draft notice
  blocks Save; see verification.md) **The fix half, re-specified for revision 2.**
  - **Role**: verify. **Files**: `specs/524-a-layout-draft-you-can-edit/verification.md` (appended below the T008 record; the T008
    record is not edited). **Colour**: n/a.
  - **Two stacks, one at a time, under the lane's stack lock.**
    - **Before**: a throwaway worktree at commit **B** (tests present, fix absent). Its `apps/` and `src/` equal `f542d86b`'s apart
      from test files; confirm with `git diff --stat f542d86b <B> -- apps src`.
    - **After**: commit **C**.
  - **Scripts**: the throwaway specs in `/private/tmp/claude-502/s/913320375710/scratchpad/verify3313/scripts/` were written for
    revision 1 and never run. Check each against revision 2 before use:
    - `zz-verify3313-dev.spec.ts`: not needed; T008 is recorded.
    - `zz-verify3313-fix-walk.spec.ts` (steps 1-9): read the radio and the tile pickers **after** Save becomes available, at step 4
      and at step 9's reopen. Before that the designer shows the row's provisional tiles.
    - `zz-verify3313-fix-conflict.spec.ts` (two contexts editing one draft): add plan §Verification step 3's second half, Reload,
      then Save, accepted.
    - **New** `zz-verify3313-lost-update.spec.ts` (spec procedure step 10): two contexts, A and B.
      1. A creates a 1×1 draft and opens Layouts. A `page.route` on the **list** URL only replays A's first list response for
         every later list GET. The dialog's `GET …/layouts/{id}` is not routed.
      2. B opens Edit draft, makes the layout 1×2, and saves.
      3. Assert that A's row still reads `1 tile, 1×1`. A clicks Edit draft, waits for Save, and logs the checked radio and the
         pickers. A saves without changing anything. Log the `PATCH`'s `If-Match` and its status.
      4. Read the outcome **from B's context after a reload**, because A's list is replayed.
  - **On the before stack**: run E1 (expected green, the edits are characterisation); then run the lost-update probe. Expected:
    A sees 1×1, A's save is accepted, and B reads `1 tile, 1×1`, so B's edit is lost with no 409.
  - **On the after stack**:
    - run E1 and the whole of `e2e/layouts.spec.ts` (all green);
    - run the walk, steps 1-9, and read step 8's trace in the Aspire dashboard: one `PATCH …/revisions/1` with `If-Match` `"N"`,
      answered 200, and no `POST …/draft`;
    - run the conflict script;
    - run the lost-update probe. Expected: A sees 1×2, and B reads `2 tiles, 1×2`.
  - **Gate**:
    - E1 green on both stacks.
    - Steps 1-9 behave as written.
    - The conflict script shows `LAYOUT_REVISION_STALE` with Reload, the grid kept, and the reapply accepted.
    - The probe loses B's edit before the fix and keeps it after.
  - Write the verification note (`.claude/commands/verify.md`), quoting both halves and both probe runs side by side.
    - §IV: `N/A — console only`.
    - Not covered: the reapply after Reload is the designed outcome, not a lost update (spec *Residual R1*).
  - Stop each stack afterwards.
  - **Depends on**: T021. Owns no source file, so it runs `[P]` with T022 and T023.

### Phase R2-7: Review and PR

- [x] **T024** [US1] (`/code-review high` CR2-1 to CR2-4 against `8b2ac3eb`, and the frontend-reviewer's delta review D1-D7; no
  blocker; dispositions decided by the orchestrator in `_lane/review_3313.md`, "Dispositions for revision 2 (orchestrator)"; D1
  and D6 resolved by evidence; the rest returned as revision 3) **Phase 6, the delta review.**
  - **Role**: `frontend-reviewer` and `/code-review`, on `0c125e91..HEAD` (the revision-2 delta), with `_lane/review_3313.md`'s
    dispositions as the checklist. **Files**: none. **Colour**: n/a.
  - `/security-review` is not required: no trust-boundary code changes. The endpoint, scope and server validation are the same,
    and there is no new input path.
  - **Gate**:
    - Every finding is fixed, or refused in writing in the PR body.
    - A fix that edits an assertion of a C test, or of an A1-edited suite, is not allowed: block instead.
    - Each disposition (CR1-CR6, FR1-FR8) is closed or recorded as a follow-up.
  - **Depends on**: T022, T023, T009.
- **T011**: re-specified in revision 3, and again in revision 4, below. It now depends on T042.

## Dependencies

```
T012 ─┬─► T013 [P] ─┐
      ├─► T014 [P] ─┤
      ├─► T015 [P] ─┼─► A1 ─┬─► T018 [P] ─┐
      ├─► T016 [P] ─┘       ├─► T019 [P] ─┼─► B ─► T021 (C) ─┬─► T022 [P] ─┐
      └─► T017 [P] ─► A2    └─► T020 [P] ─┘                  ├─► T023 [P] ─┼─► T024 ─► revision 3
                                                             └─► T009 [P] ─┘
                                                                 (stack, before at B then after at C)
```

- **Parallel**: T013-T017 each own different files and run together. So do T018-T020, and T022, T023 and T009, which commit no
  source.
- **Sequenced by file**:
  - The page suite is edited by T013, then T018; ChainRetention by T014, then T019; Gaps by T015, then T020.
  - A1 must exist before any red is written, so A1 can be observed green on its own.
- **Blocking**:
  - T021 needs commit B's seven reds observed.
  - T009's before stack needs commit B, and its after stack needs commit C. It runs one stack at a time.
  - T024 needs all three of T022, T023 and T009.

---

## Revision 3

**Scope, revision 3**: no other file changes. Every path is under `apps/management-web/src/features/layouts/` unless it says
otherwise.
- **Production**: `LayoutEditorDialog.tsx` (behaviour, commit C3). Comment only, commit D3: `layoutEditor/useDraftSeed.ts`,
  `layoutEditor/useSaveGate.ts`, `LayoutsPage.tsx`.
- **Tests**: `LayoutEditorDialogNotDraft.test.tsx` (new), and nothing else. **No existing test file and no `e2e/**` file
  changes.** There are no declared edits (plan §Tests "Declared test edits (revision 3)").
- **Not touched**: everything revision 2's scope lists as not touched, plus every test file other than the new one.
  `apps/shared/**` stays closed: O7 is not fixable locally (spec [J15]).

**Phase 4a colour, revision 3**:
- **R15-R19: red (behaviour-changing).** Each must be observed failing on `0bc8624c`'s code **by assertion**, for the reason
  plan §Tests "Revision 3: red" gives. Every stated red is an `expect` failing, never a throwing query. An import, mock or type
  error does not count. A red that arrives green is a phase-4 failure: stop and report it, do not adjust it.
- **C4: characterisation.** It is observed green on `0bc8624c`, before any red exists, and passes **unmodified** after the fix.
  It must also go red under M28 and M29 before it is committed: a characterisation that no mutant can turn red pins nothing.

**Expected counts.** Every count is stated against **N₀′**, the T025 baseline. It is expected to be **106 files, 791 tests**,
because `8b2ac3eb` recorded that (`_lane/green_3313_rev2.txt`) and `0bc8624c` changes only spec documents. The layout suites
(`src/features/layouts`) go from 35 files and 229 tests to **36 and 235**.

| After | management-web files / tests | Failures |
|---|---|---|
| T025 (`0bc8624c`) | N₀′ (106 / 791) | 0 |
| A3 (C4) | N₀′ + 1 file / + 1 test (107 / 792) | 0 |
| B3 (R15-R19) | 107 / 797 | **exactly 5**: R15-R19 |
| C3 (fix) | 107 / 797 | 0 |
| D3 (comments) | 107 / 797 | 0 |

**Commits, revision 3** (ADR-0030; each builds on its own, ADR-0087; staged by path, never `git add -p` or `-i`):
- **A3** (T026): `test(management-web): a read without the revision keeps the layout designer's Save blocked for the open`.
  Green.
- **B3** (T027): `test(management-web): the layout designer announces a revision that left draft, says why Save is blocked, and is busy while it waits`.
  Red until C3: an accepted red/green pair (CLAUDE.md "Builds is not passes").
- **C3** (T028): `fix(management-web): the layout designer announces a revision that left draft and keeps focus off a Save it blocks`.
- **D3** (T029): `docs(management-web): the layout seed and save gate comments say what a later read changes`.

No `Co-Authored-By`. Never `--no-verify`. No spec, task or issue numbers in `apps/**`. No new `eslint-disable`.

### Phase R3-1: Baseline (orchestrator)

- [x] **T025** [US1] **Baseline on `0bc8624c`.**
  - **Role**: orchestrator. **Files**: none. **Colour**: n/a.
  - With a clean tree, run the same commands as T012:
    - `pnpm install --frozen-lockfile`;
    - `pnpm --filter management-web typecheck`, `lint`, `test` and `build`;
    - `pnpm typecheck:e2e && pnpm lint:e2e`.

    The machine rebooted at about 16:37Z, so check that `node_modules` is intact before trusting a green.
  - **Gate**: all green, and the counts are recorded as **N₀′**. If they differ from 106 / 791, say why before continuing. If
    anything is red, stop and report it.
  - **Depends on**: nothing.

### Phase R3-2: Characterisation, commit A3 (test-writer)

- [x] **T026** [US1] **The new file's fixture, and C4.**
  - **Role**: test-writer. **Files**: `LayoutEditorDialogNotDraft.test.tsx` (new). **Colour**: characterisation.
  - Build the fixture exactly as plan §Tests "Revision 3: one new file". Write **C4** with the name, steps and assertions in plan
    §Tests "Revision 3: characterisation". Use only queries that exist on `0bc8624c`: no `layout-not-draft-notice` handle.
  - Run `pnpm --filter management-web exec vitest run src/features/layouts/LayoutEditorDialogNotDraft.test.tsx` on `0bc8624c`'s
    code, and capture the output.
  - Then apply **M28**, run, quote C4's red, and revert. Do the same with **M29**. Both mutants are in
    `layoutEditor/useDraftSeed.ts`.
  - **Gate**:
    - C4 is green on `0bc8624c`.
    - C4 is red by assertion under M28 (its second half) and under M29 (its first half).
    - `git status` shows only the new file.
    - Do **not** write R15-R19 yet.
  - Commit **A3**. Then run the full `pnpm --filter management-web test`, quote it, and expect N₀′ + 1 test with zero failures.
  - **Depends on**: T025.

### Phase R3-3: Reds, commit B3 (test-writer)

- [x] **T027** [US1] **R15-R19, red.**
  - **Role**: test-writer. **Files**: `LayoutEditorDialogNotDraft.test.tsx` (append only). **Colour**: red.
  - Write R15-R19 with the names, steps and assertions in plan §Tests "Revision 3: red", in the assertion order the plan gives,
    because R17's first assertion is the discriminating one. Wait on conditions only (ADR-0150).
  - Run the file on `0bc8624c`'s code.
  - **Gate**:
    - R15 is red at `expect(region).not.toBeNull()`.
    - R16 is red at `toHaveAttribute('aria-describedby', 'layout-not-draft-notice')`.
    - R17 is red at Save `not.toHaveFocus()`, with the output naming the Save button.
    - R18 and R19 are red at `closest('[aria-busy="true"]')` not null.
    - C4 is still green and its lines are unchanged: `git diff <A3> -- <file>` shows added lines only.
  - Commit **B3**. On B3:
    - `pnpm --filter management-web typecheck` and `lint` are clean. The reds use no production symbol: they query the id
      string.
    - The full test run is N₀′ + 6 tests with **exactly five failures**, R15-R19, each for its stated reason. Quote it verbatim:
      it is the engineer's brief.
  - **Depends on**: commit A3.

### Phase R3-4: Fix, commit C3 (frontend-engineer)

- [x] **T028** [US1] **The notice is announced and describes a blocked Save; a recovered Retry lands on it; the designer is
  busy while it waits.**
  - **Role**: frontend-engineer. **Colour**: n/a (it turns the reds green; characterisation must hold).
  - **Files**: `LayoutEditorDialog.tsx` only.
  - Implement plan §Code change items 12-15, and nothing else. The brief is commit B3's verbatim output. No test may be edited.
  - **Gate**:
    - R15-R19 green; C4 and every other test green and **unmodified**: `git diff <B3> -- '*.test.ts' '*.test.tsx' e2e` is
      empty.
    - `pnpm --filter management-web test`: N₀′ + 6, zero failures. `typecheck`, `lint` and `build` clean.
    - `pnpm exec prettier --check apps/management-web/src/features/layouts/LayoutEditorDialog.tsx` passes.
    - `git diff <B3> --name-only` is exactly that one file; `git diff <B3> | grep -c "eslint-disable"` is `0`.
    - No spec, task or issue number in an added line.
  - Commit **C3**. **Depends on**: commit B3 (reds observed).

### Phase R3-5: Comments, commit D3 (frontend-engineer)

- [x] **T029** [US1] **D2 and D7: comments that say what a later read changes, and what blocks Save.**
  - **Role**: frontend-engineer. **Colour**: n/a (comment only).
  - **Files**: `layoutEditor/useDraftSeed.ts`, `layoutEditor/useSaveGate.ts`, `LayoutsPage.tsx`.
  - Make exactly the four edits in plan §Code change item 16. Every changed line is a comment line, and no code line moves.
  - **Gate**:
    - `git diff <C3> --name-only` lists those three files.
    - Every `+`/`-` line of `git diff <C3>` is a comment line (`//`, `/**`, ` *`, ` */`).
    - `typecheck`, `lint` and `test` give the same result as C3 (N₀′ + 6, zero failures).
    - `prettier --check` passes on the three files.
    - No spec, task or issue number in an added line.
  - Commit **D3**. **Depends on**: T028. It runs after C3 so the `useSaveGate` comment can describe the focus behaviour C3
    built, and before T030 so a mutant's `git checkout` cannot wipe an uncommitted comment.

### Phase R3-6: Counterfactuals and the branch gate

- [x] **T030** [P] [US1] **Counterfactuals M18-M30.**
  - **Role**: test-writer. **Files**: none committed. **Colour**: n/a.
  - Apply each mutant in plan §Tests "Counterfactuals (revision 3)" to D3, one at a time. Run
    `pnpm --filter management-web exec vitest run src/features/layouts` (36 files). Record the **actual** red set, extras
    included, as one row per mutant. Revert with `git checkout -- <file>`.
  - **Gate**:
    - Every predicted red is red by assertion. A predicted test that stays green: stop and report it. Do not strengthen a test
      after the fact without saying so in the PR.
    - M30 turns nothing red (equivalent at unit level by construction). A red there means the suite reads the stylesheet
      after all: report it.
    - `git status` is clean afterwards.
  - **Depends on**: T029.
- [x] **T031** [P] [US1] **Branch gate.**
  - **Role**: orchestrator. **Files**: none. **Colour**: n/a.
  - **Per commit**, in a throwaway worktree: check out A3, B3, C3 and D3 in turn. On each, run `pnpm --filter management-web
    typecheck`, `lint` and `test`. The expected colours and counts are the table above: A3, C3 and D3 green; B3 with exactly
    R15-R19 red.
  - **Frozen paths**, using the real paths (spec *Revision 3*, "Corrections"):
    `git diff 0bc8624c..HEAD -- src apps/shared apps/kiosk-web apps/management-web/src/features/overlays apps/management-web/src/test apps/management-web/src/features/layouts/GridDesigner.tsx e2e playwright.config.ts docs/adr .specify`
    is empty.
  - **Test files**: `git diff --name-status 0bc8624c..HEAD -- '*.test.ts' '*.test.tsx' e2e` prints exactly
    `A	apps/management-web/src/features/layouts/LayoutEditorDialogNotDraft.test.tsx`, and
    `git diff <B3>..HEAD -- apps/management-web/src/features/layouts/LayoutEditorDialogNotDraft.test.tsx` is empty.
  - **Production files**: `git diff --name-only 0bc8624c..HEAD -- apps` lists exactly the new test file,
    `LayoutEditorDialog.tsx`, `layoutEditor/useDraftSeed.ts`, `layoutEditor/useSaveGate.ts` and `LayoutsPage.tsx`.
  - **Comments**: `git diff 0bc8624c..HEAD -- apps | grep '^+' | grep -E "(spec [0-9]{3}|\bT[0-9]{3}\b|#[0-9]{4})"` is empty.
  - **Gate**: all five checks hold.
  - **Depends on**: T029.

### Phase R3-7: Verify, the accessibility delta (phase 5, `/verify`), recommended

- [x] **T032** [P] [US1] **What a screen reader is given, in Chromium.**
  - **Role**: verify. **Files**: `specs/524-a-layout-draft-you-can-edit/verification.md`, appended as a new section "Fix half,
    revision 3 (accessibility delta)". Earlier sections are not edited. **Colour**: n/a.
  - Run plan §Verification "Revision 3": one stack at D3 under the lane's stack lock, with the console warmed first.
    - Boot from a **throwaway worktree** at D3:
      ```sh
      git worktree add .claude/worktrees/3313-a11y <D3> --detach
      pnpm install --frozen-lockfile
      ```
      Never boot from the branch worktree: T030's mutants are applied there in parallel, and Vite would serve them. Remove the
      throwaway worktree afterwards.
    - Write `zz-verify3313-a11y.spec.ts` afresh, for spec procedure step 11 (a)-(c). Read Chromium's tree through CDP
      `Accessibility.getFullAXTree`. Never commit the script.
    - Then run E1 once, and stop the stack.
  - **Gate**:
    - (a) a `status` node, live `polite`, holds the sentence; Save's description is the sentence; the designer group is not
      `busy`.
    - (b) after Retry, the focused node is the notice.
    - (c) a normal open shows no `busy` once Save is available and an empty `status` node in the tree, and the screenshot shows
      no extra gap above the buttons.
    - E1 is green.
    - The note quotes the AX-node excerpts verbatim and records §IV `N/A — console only`. Under *Not covered* it records:
      - no real screen reader was run;
      - O7's "Save is available." still sounds on path (b).
  - If the orchestrator declines this task, record `Phase 5 delta: skipped — <reason>` in the PR, and SC-006's Chromium
    observation as not covered.
  - **Depends on**: T029. It owns no source file, so it runs `[P]` with T030 and T031.

### Phase R3-8: Review and PR

- [x] **T033** [US1] (frontend-reviewer delta review on `0bc8624c..213ffd97`: E3-1 to E3-8, no blocker. The review record
  holds no `/code-review` pass for revision 3. Dispositions by the orchestrator in `_lane/review_3313.md`, "Dispositions →
  revision 4": E3-2 done in T032; E3-5 accepted; E3-6 and E3-8 folded into O7; E3-1, E3-3, E3-4 and E3-7 returned as revision
  4) **Phase 6, the revision-3 delta review.**
  - **Role**: `frontend-reviewer`, plus `/code-review`, on `0bc8624c..HEAD`, with spec *Revision 3*'s table as the checklist.
    **Files**: none. **Colour**: n/a.
  - The reviewer is asked in particular:
    - whether [J11]'s `role="status"` is the right form here;
    - whether [J12]'s focus target is right;
    - whether [J13]'s `!notDraft` is right;
    - whether plan §Code change 16's reading of D7 at `useSaveGate.ts:79` is the drift D7 meant.
  - `/security-review` is not required: no trust-boundary code changes.
  - **Gate**:
    - Every finding is fixed, or refused in writing in the PR body.
    - A fix that edits an assertion of C4, or of any revision 1 or 2 test, is not allowed: block instead.
    - Each revision-3 disposition (CR2-1, CR2-2, CR2-3, CR2-4, D2-D5, D7) is closed or recorded as a follow-up.
  - **Depends on**: T030, T031, and T032 (or its recorded skip).
- **T011**: re-specified in revision 4, below. It now depends on T042.

## Dependencies, revision 3

```
T025 ─► T026 (A3) ─► T027 (B3) ─► T028 (C3) ─► T029 (D3) ─┬─► T030 [P] ─┐
                                                          ├─► T031 [P] ─┼─► T033 ─► T011
                                                          └─► T032 [P] ─┘
                                                              (one stack, at D3; recommended)
```

- **Sequential by file**: T026 and T027 own the same new file. A3 must exist before any red is written, so it can be observed
  green on its own. T028 and T029 are sequential because a mutant's `git checkout` in T030 must not meet an uncommitted
  comment.
- **Parallel** (ADR-0109): T030, T031 and T032 commit no source, and each has its own checkout:
  - T030 runs in the branch worktree;
  - T031 runs in a throwaway worktree;
  - T032 boots its stack from another throwaway worktree, never the branch worktree, where T030's mutants would be served.
- **Nothing is foundational**: no Shared.Kernel, Shared.Contracts, AppHost or `apps/shared` work. Revision 3 is one story's
  slice, in one file plus comments.
- **Superseded edge**: `T033 ─► T011` is replaced by revision 4's `T042 ─► T011`.

---

## Revision 4

**Scope, revision 4**: no other file changes. Every path is under `apps/management-web/src/features/layouts/` unless it says
otherwise.
- **Production**: `LayoutEditorDialog.tsx`, one attribute and its *why* line (commit C4). Comment only, commit D4:
  `layoutEditor/useSaveGate.ts`, `layoutEditor/useDraftSeed.ts`.
- **Tests**: `LayoutEditorDialogNotDraft.test.tsx` and nothing else: the declared import merge (A4), then R20 appended (B4). No
  other test file and no `e2e/**` file changes.
- **Not touched**: everything revisions 2 and 3 list as not touched, plus `LayoutsPage.tsx` and every test file but the one
  above. `apps/shared/**` stays closed (O7).

**Commit names** follow revision 3's pattern: A for a declared green edit, B for the red, C for the fix, D for comments. `C4`
is also the name of revision 3's characterisation test, in the same file. In this section "commit C4" and `<C4>` mean the
commit, and the test is always "test C4".

**Phase 4a colour, revision 4**:
- **R20: red (behaviour-changing).** It is observed failing on `2dbb7782`'s production code **by assertion**, at
  `toHaveAccessibleName('This revision is no longer a draft.')`, receiving an empty name (plan §Tests "Revision 4: red"). An
  import, mock or type error does not count. A red that arrives green is a phase-4 failure: stop and report it, do not adjust
  it.
- **The declared edit (A4): characterisation.** The file's six tests are observed green with the edit in place, before R20
  exists, and pass unmodified after the fix.
- **Everything else: characterisation**, unmodified. R16 matters most: it shows the new name does not double Save's
  description.

**Expected counts.** Every count is stated against **N₀″**, the T034 baseline, expected to be **107 files, 797 tests**. D3
recorded that count (`_lane/gate_3313_rev3_raw.txt`), and `213ffd97` and `2dbb7782` change only spec documents
(`git diff --stat 1c6ad565..2dbb7782` lists `tasks.md` and `verification.md`). The layout suites (`src/features/layouts`) go
from 36 files and 235 tests to **36 and 236**.

| After | management-web files / tests | Failures |
|---|---|---|
| T034 (`2dbb7782`'s code) | N₀″ (107 / 797) | 0 |
| A4 (import merge) | 107 / 797 | 0 |
| B4 (R20) | 107 / 798 | **exactly 1**: R20 |
| C4 (fix) | 107 / 798 | 0 |
| D4 (comments) | 107 / 798 | 0 |

**Commits, revision 4** (ADR-0030; each builds on its own, ADR-0087; staged by path, never `git add -p` or `-i`):
- **A4** (T035): `test(management-web): the not-a-draft test file imports testing-library once`. Green.
- **B4** (T036): `test(management-web): the layout designer's not-a-draft notice is named by its own sentence`. It is red
  until C4: an accepted red/green pair (CLAUDE.md "Builds is not passes").
- **C4** (T037): `fix(management-web): the layout designer's not-a-draft notice is named by its own sentence`.
- **D4** (T038): `docs(management-web): the layout seed and save gate comments describe the not-a-draft latch`.

No `Co-Authored-By`. Never `--no-verify`. No spec, task or issue numbers in `apps/**`. No new `eslint-disable`.

### Phase R4-1: Baseline (orchestrator)

- [x] **T034** [US1] **Baseline on `2dbb7782`'s code.**
  - **Role**: orchestrator. **Files**: none. **Colour**: n/a.
  - Run on this revision's spec commit, whose `apps/` and `e2e/` equal `2dbb7782`'s, with a clean tree. Use the same commands
    as T025:
    - `pnpm install --frozen-lockfile`;
    - `pnpm --filter management-web typecheck`, `lint`, `test` and `build`;
    - `pnpm typecheck:e2e && pnpm lint:e2e`.
  - **Gate**: all green, and the counts are recorded as **N₀″**. If they differ from 107 / 797, say why before continuing. If
    anything is red, stop and report it.
  - **Depends on**: nothing.

### Phase R4-2: The declared edit, commit A4 (test-writer)

- [x] **T035** [US1] **E3-7: one import line.**
  - **Role**: test-writer. **Files**: `LayoutEditorDialogNotDraft.test.tsx`. **Colour**: characterisation.
  - Make exactly the edit in plan §Tests "Declared test edit (revision 4)": lines 1-2 become one `import`. Nothing else.
  - Run `pnpm --filter management-web exec vitest run src/features/layouts/LayoutEditorDialogNotDraft.test.tsx`, and quote
    it.
  - **Gate**:
    - The file's six tests are green, with no assertion changed.
    - `git diff` is the one import hunk: two lines out, one line in.
    - `pnpm --filter management-web typecheck` and `lint` are clean, and `pnpm exec prettier --check` passes on the file.
    - Do **not** write R20 yet.
  - Commit **A4**. Then run the full `pnpm --filter management-web test` and quote it: 107 / 797, zero failures.
  - **Depends on**: T034.

### Phase R4-3: The red, commit B4 (test-writer)

- [x] **T036** [US1] **R20, red.**
  - **Role**: test-writer. **Files**: `LayoutEditorDialogNotDraft.test.tsx` (append only). **Colour**: red.
  - Write R20 as the file's last `it`, with the name, steps and assertions in plan §Tests "Revision 4: red", in the order the
    plan gives. Wait on the text only (ADR-0150). The name assertion stays outside the `waitFor`.
  - Run the file on `2dbb7782`'s production code.
  - **Gate**:
    - R20 is red at `toHaveAccessibleName('This revision is no longer a draft.')`, receiving an empty name. Its first
      assertion, `not.toHaveAccessibleName()`, passes.
    - The other six tests are green, and `git diff <A4> -- <file>` shows added lines only.
  - Commit **B4**. On B4:
    - `pnpm --filter management-web typecheck` and `lint` are clean.
    - The full test run is 107 / 798 with **exactly one failure**, R20, for its stated reason. Quote it verbatim: it is the
      engineer's brief.
  - **Depends on**: commit A4.

### Phase R4-4: Fix, commit C4 (frontend-engineer)

- [x] **T037** [US1] **The notice names itself.**
  - **Role**: frontend-engineer. **Colour**: n/a (it turns R20 green; everything else must hold).
  - **Files**: `LayoutEditorDialog.tsx` only.
  - Implement plan §Code change 17 exactly, and nothing else: `aria-labelledby={NOT_DRAFT_NOTICE_ID}` on the notice, with its
    one *why* line. The brief is commit B4's verbatim output. No test may be edited.
  - **Gate**:
    - R20 is green. R15-R19, with R16's description assertion in particular, and every other test are green and
      **unmodified**: `git diff <B4> -- '*.test.ts' '*.test.tsx' e2e` is empty.
    - `pnpm --filter management-web test` gives 107 / 798 with zero failures. `typecheck`, `lint` and `build` are clean.
    - `pnpm exec prettier --check apps/management-web/src/features/layouts/LayoutEditorDialog.tsx` passes.
    - `git diff <B4> --name-only` is exactly that one file, and its `+` lines are the attribute and the comment.
      `git diff <B4> | grep -c "eslint-disable"` is `0`.
    - No spec, task or issue number appears in an added line.
  - Commit **C4**. **Depends on**: commit B4 (red observed).

### Phase R4-5: Comments, commit D4 (frontend-engineer)

- [x] **T038** [US1] **E3-3 and E3-4: comments that describe the latch.**
  - **Role**: frontend-engineer. **Colour**: n/a (comment only).
  - **Files**: `layoutEditor/useSaveGate.ts`, `layoutEditor/useDraftSeed.ts`.
  - Make exactly the three edits in plan §Code change 18, with the text given there. Every changed line is a comment line,
    and no code line moves.
  - **Gate**:
    - `git diff <C4> --name-only` lists those two files.
    - Every `+`/`-` line of `git diff <C4>` is a comment line (`//`, `/**`, ` *`, ` */`).
    - `awk 'length > 120'` over both files prints nothing.
    - `typecheck`, `lint` and `test` give C4's result: 107 / 798, zero failures. `prettier --check` passes on both files.
    - **Bundle hash**: `pnpm --filter management-web build` at C4 and at D4, hashed by plan §Code change 18's method. The hash
      and the per-file listing are identical. Quote both. A difference is a stop, handled as the plan says.
    - No spec, task or issue number appears in an added line.
  - Commit **D4**. **Depends on**: T037. It runs after C4 for two reasons: the bundle hash compares D4 with its parent C4, and
    a mutant's `git checkout` in T039 must not meet an uncommitted comment.

### Phase R4-6: Counterfactuals and the branch gate

- [x] **T039** [P] [US1] **Counterfactuals M31 and M32.**
  - **Role**: test-writer. **Files**: none committed. **Colour**: n/a.
  - Apply each mutant in plan §Tests "Counterfactuals (revision 4)" to D4, one at a time. Run
    `pnpm --filter management-web exec vitest run src/features/layouts` (36 files, 236 tests), and record the **actual** red
    set, extras included. Revert with `git checkout -- apps/management-web/src/features/layouts/LayoutEditorDialog.tsx`.
  - **Gate**:
    - **M31** (the gate's mutant): R20 is red, receiving `""`, and nothing else is.
    - **M32**: R20 is red at `not.toHaveAccessibleName()`, and R16 stays green.
    - If a predicted test stays green, stop and report it. Do not strengthen a test after the fact without saying so in the
      PR.
    - `git status` is clean afterwards.
  - **Depends on**: T038.
- [x] **T040** [P] [US1] **Branch gate.**
  - **Role**: orchestrator. **Files**: none. **Colour**: n/a.
  - **Per commit**, in a throwaway worktree: check out A4, B4, C4 and D4 in turn. On each, run `pnpm --filter management-web
    typecheck`, `lint` and `test`. The expected colours and counts are the table above: A4, C4 and D4 green, and B4 with
    exactly R20 red. At D4, also run `pnpm typecheck:e2e` and `pnpm lint:e2e`.
  - **Frozen paths**:
    `git diff 2dbb7782..HEAD -- src apps/shared apps/kiosk-web apps/management-web/src/features/overlays apps/management-web/src/test apps/management-web/src/features/layouts/GridDesigner.tsx apps/management-web/src/features/layouts/LayoutsPage.tsx e2e playwright.config.ts docs/adr .specify`
    is empty.
  - **Single test file**:
    - `git diff --name-status 2dbb7782..HEAD -- '*.test.ts' '*.test.tsx' e2e` prints exactly
      `M	apps/management-web/src/features/layouts/LayoutEditorDialogNotDraft.test.tsx`.
    - `git diff 2dbb7782..<A4>` on that file is the import hunk alone.
    - `git diff <A4>..<B4>` on it has added lines only.
    - `git diff <B4>..HEAD` on it is empty.
  - **Production files**: `git diff --name-only 2dbb7782..HEAD -- apps` lists exactly the test file, `LayoutEditorDialog.tsx`,
    `layoutEditor/useDraftSeed.ts` and `layoutEditor/useSaveGate.ts`.
  - **Comments and suppressions**: `git diff 2dbb7782..HEAD -- apps | grep '^+' | grep -E "(spec [0-9]{3}|\bT[0-9]{3}\b|#[0-9]{4})"`
    is empty, and so is the same diff's `grep '^+' | grep eslint-disable`.
  - **Gate**: all five checks hold, and T038's two bundle hashes are quoted alongside them.
  - **Depends on**: T038.

### Phase R4-7: Verify, the notice's name (phase 5, `/verify`), recommended

- [x] **T041** [P] [US1] **The focused notice's name, in Chromium.**
  - **Role**: verify. **Files**: `specs/524-a-layout-draft-you-can-edit/verification.md`, appended as a new section "Revision 4
    delta: the notice's name (T041)". Earlier sections are not edited. **Colour**: n/a.
  - Run plan §Verification "Revision 4": one stack at D4 under the lane's stack lock, with the console warmed first.
    - Boot from a **throwaway worktree**, never the branch worktree, where T039's mutants are applied:
      ```sh
      git worktree add .claude/worktrees/3313-after4 <D4> --detach
      pnpm install --frozen-lockfile
      ```
      Remove it afterwards.
    - Reuse T032's probe with the two soft expects the plan adds, and nothing else. Run it once with
      `--project=chromium --no-deps`. Never commit it.
    - No E1 and no before stack.
  - **Gate**:
    - All five probe cases are green.
    - In (b), the focused node's name is "This revision is no longer a draft.", and its quoted `name.sources` show
      `aria-labelledby`.
    - In (c), the empty notice's name is empty, and it is still `ignored: false`.
    - In (a1), (a2) and (b), Save's description is the sentence once.
    - The note quotes the AX excerpts verbatim and records `§IV: N/A — console only`. Under *Not covered* it records:
      - no real screen reader was run, so whether one also speaks the name when the region announces is unknown;
      - only Chromium was checked (E3-5);
      - O7 still sounds on (a1) and (b).
  - **If no stack can be had**, because the lock is held or the stack's containers are removed from outside, as at T032: make
    two boot attempts at most, and never keep retrying while holding the lock. Then record
    `Phase 5 delta (revision 4): not covered — <reason>` in the note and the PR. Quote plan §Code change 17's markup
    observation and R20 as what stands, and label the markup observation as hand-written markup, not the app.
  - If the orchestrator declines this task, record `Phase 5 delta (revision 4): skipped — <reason>` in the PR. SC-006's
    revision-4 Chromium observation is then recorded as not covered.
  - **Depends on**: T038. It owns no source file, so it runs `[P]` with T039 and T040.

### Phase R4-8: Review and PR

- [x] **T042** [US1] **Phase 6, a short frontend delta review of revision 4.**
  - **Ran at `5e2c2bd8`.** No blocker. [J16]'s self-reference was confirmed, with Save's description, focus and `aria-busy`
    unaffected. R20 pins the name without over-specifying it, and M31 and M32 are red for the right reasons. The dispositions
    are in `_lane/review_3313.md`:
    - E4-1: C4 was never observed green. Closed by a fresh run at C4, 107/798 at 01:52Z.
    - E4-2: true per-commit counts, recorded in `green_3313_rev4.txt`.
    - E4-3 and E4-5: docs, `69fd2f93`.
    - E4-4: the comment says "successful read", `4c17fe69`, bundle hash unchanged (`ba5418cb…`).
    - E4-6: pre-existing; no action.
  - **T041 added O12**: an unexplained sideways scroll in the Retry screenshots. It is filed at PR time.
  - **Correction: every bundle hash cited as proof on this branch was vacuous.** This covers T038's two hashes, revision 3's
    C3 = D3, and E4's. Without `VITE_KEYCLOAK_URL`, the production build throws at `auth.ts`'s top-level guard, and Rollup drops
    the application code. All five comment-only commits were re-proved with the URL set, on the post-rebase SHAs, and each was
    identical to its parent. The positive control (C4) differs. The record is `_lane/bundle_reproof.txt`; the lane method is
    #3456.
  - **Role**: `frontend-reviewer`, on `2dbb7782..HEAD` (the revision-4 delta), with spec *Revision 4*'s table as the
    checklist. **Files**: none. **Colour**: n/a.
  - `/code-review` is not required: the delta is one attribute, two comments and one test, with no request, state or wiring
    change. `/security-review` is not required either: no trust-boundary code changes. If the orchestrator runs
    `/code-review` anyway, the PR says which reviews ran (T033's record did not).
  - The reviewer is asked in particular:
    - whether [J16]'s self-reference is the right mechanism, and whether its side-effect reasoning holds;
    - whether [J17]'s wording is accurate, whether departing from the disposition's wording is right, and whether the `:37`
      reflow is in scope;
    - whether R20 together with R17, plus T041 or its recorded fallback, closes E3-1.
  - **Gate**:
    - Every finding is fixed, or refused in writing in the PR body.
    - A fix that edits an assertion of R15-R20, of test C4 or of any revision 1 or 2 test is not allowed: block instead.
    - Each revision-4 disposition is closed: E3-1, E3-3, E3-4, E3-7, and O7's widening. E3-2, E3-5, E3-6 and E3-8 are recorded
      as the dispositions say.
  - **Depends on**: T039, T040, and T041 (or its recorded fallback or skip).
- [ ] **T011** [US1] **Open the PR** (re-specified in revision 4) with `gh pr create --base develop`.
  - **The body carries**:
    - `Closes #3313`;
    - **revision 1's evidence**: T002 green and its M6 red; the T003, T004 and T008 reds; T007's table, with M2 marked
      superseded;
    - **revision 2's evidence**:
      - commit A1's full green run;
      - commit B's seven reds, verbatim;
      - T022's table, with predicted and actual reds (the corrected table from `green_3313_rev2.txt`);
      - T023's per-commit colours;
    - **revision 3's evidence**:
      - T026's test C4 green, and its M28 and M29 reds;
      - commit A3's full green run;
      - commit B3's five reds, verbatim;
      - T030's table;
      - T031's per-commit colours and the test-file check;
    - **revision 4's evidence**:
      - T035's green on A4, and commit A4's full run;
      - commit B4's one red, verbatim;
      - T039's table (M31, M32);
      - T040's per-commit colours and the single-test-file check;
      - T038's two bundle hashes;
      - plan §Code change 17's markup observation, labelled as markup, not the app;
    - the declared test edits table (plan §Tests): revision 3 declares none, and revision 4 declares one, the import merge;
    - the verification note: T009, both stacks; T032; T041, or its recorded fallback or skip;
    - the corrections: revision 2's gate paths (spec *Revision 3*), and revision 3's record (spec *Revision 4*);
    - `§IV: N/A — management-web console only`.
  - **Follow-ups.** File these and link them:
    - **O6** (FR8): focus is lost on closing the designer, because the shared `Dialog` has no Trigger and no
      `onCloseAutoFocus`.
    - **O7** (*widened in revision 4*), `apps/shared`: `ChainRecoveryNotice` says "Save is available." whatever else blocks
      Save. It does so after a Retry's read, an unrequested re-read (such as a refused Save's own) and Reload's read. T032
      observed it on paths (a1) and (b). Folded in: E3-6, the not-a-draft sentence announced twice on the refusal path; and
      E3-8, `onReadRecovered` called without `RetryBanner`'s `focusIsFree` guard.
    - **O9**: the twins' later-read lost update, layouts and overlays (spec 305). It needs a product choice, so it is filed
      **without `agent:ready`**.
    - **O10**: seed timing (CR2-3, CR2-4) and D3's stale-read race, in **one** issue. In that race a later draft read seeds
      the designer, which then unlocks while Save stays blocked (spec [J17]).
    - **O11**: the cold-console E1 failure at sign-in (the e2e harness or the Vite config).

    List these as candidates for a human to file or decline:
    - **O1** (a product decision, spec 038 FR-003);
    - **O3**;
    - **O4** (`CONFLICT_FALLBACK`'s "Reload to see their version");
    - **O8** (the overlay twin's seed).
  - Add each filed issue to Project #13 (`gh project item-add 13 --owner smartsolutionslab --url <url>`; needs the `project`
    scope, which this lane's token lacks, so the orchestrator does it). Park the PR per the lane rules (ADR-0144).
  - **Depends on**: T042.

## Dependencies, revision 4

```
T034 ─► T035 (A4) ─► T036 (B4) ─► T037 (C4) ─► T038 (D4) ─┬─► T039 [P] ─┐
                                                          ├─► T040 [P] ─┼─► T042 ─► T011
                                                          └─► T041 [P] ─┘
                                                              (one stack at D4, or the recorded fallback)
```

- **Sequential by file**:
  - T035 and T036 own the same file. A4 must exist before R20 is written, so the declared edit is observed green on its own.
  - T037 and T038 are sequential because the bundle hash compares D4 with its parent C4, and because a mutant's
    `git checkout` in T039 must not meet an uncommitted comment.
- **Parallel** (ADR-0109): T039, T040 and T041 commit no source, and each has its own checkout:
  - T039 runs in the branch worktree;
  - T040 runs in a throwaway worktree;
  - T041 boots its stack from another throwaway worktree, never the branch worktree, where T039's mutants would be served.
- **Nothing is foundational**: no Shared.Kernel, Shared.Contracts, AppHost or `apps/shared` work. Revision 4 is one story's
  slice: one attribute, two comments and one test.
