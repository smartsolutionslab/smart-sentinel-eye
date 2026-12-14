# Tasks: A layout draft you can edit

**Spec**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Issue**: #3313. No per-task issues.

**Board**: the lane picked #3313 from Project #13 (Todo, `agent:ready`), and that pick presupposes the issue is on the board. This
agent's `gh` token has the scopes `gist`, `read:org`, `repo` and `workflow`, but not `read:project`, so `projectItems` reads back
empty and could not confirm it. The orchestrator holds the card.

**Revision 2** (phase-6 return, 2026-12-14). T001-T008 and T010 are revision 1's and stay as recorded. Revision 2 adds T012-T024,
re-specifies T009 and T011, and supersedes T007's M2 row (FR2: it ran as a crash, not a wrong seed). Spec *Revision 2* lists the
findings; plan §Code change "Revision 2" and §Tests "Revision 2" are the design these tasks build.

**Roles**:
- **test-writer**: T002-T005, T007 (revision 1); T013-T020, T022 (revision 2).
- **frontend-engineer**: T006 (revision 1); T021 (revision 2). Each receives the verbatim red output as its brief and may not edit
  a test.
- **verify** (phase 5): T008, T009.
- **frontend-reviewer** and `/code-review`: T010 (done), T024.
- **orchestrator**: T001, T011, T012, T023.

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

- [ ] **T024** [US1] **Phase 6, the delta review.**
  - **Role**: `frontend-reviewer` and `/code-review`, on `0c125e91..HEAD` (the revision-2 delta), with `_lane/review_3313.md`'s
    dispositions as the checklist. **Files**: none. **Colour**: n/a.
  - `/security-review` is not required: no trust-boundary code changes. The endpoint, scope and server validation are the same,
    and there is no new input path.
  - **Gate**:
    - Every finding is fixed, or refused in writing in the PR body.
    - A fix that edits an assertion of a C test, or of an A1-edited suite, is not allowed: block instead.
    - Each disposition (CR1-CR6, FR1-FR8) is closed or recorded as a follow-up.
  - **Depends on**: T022, T023, T009.
- [ ] **T011** [US1] **Open the PR** with `gh pr create --base develop`. The body carries:
  - `Closes #3313`;
  - revision 1's evidence: T002 green and its M6 red; the T003, T004 and T008 reds; T007's table with M2 marked superseded;
  - revision 2's evidence:
    - commit A1's full green run;
    - commit B's seven reds, verbatim;
    - T022's table, with predicted and actual reds per mutant;
    - T023's per-commit colours;
  - the declared test edits table (plan §Tests), so a reader can check "unmodified" against it;
  - the T009 verification note, both stacks;
  - `§IV: N/A — management-web console only`;
  - follow-ups:
    - **file** the FR8 issue (spec O6) and link it;
    - list O1 (a product decision, spec 038 FR-003), O3, O4, O7 and O8 as candidates for a human to file or decline.

  Park the PR per the lane rules (ADR-0144). **Depends on**: T024.

## Dependencies

```
T012 ─┬─► T013 [P] ─┐
      ├─► T014 [P] ─┤
      ├─► T015 [P] ─┼─► A1 ─┬─► T018 [P] ─┐
      ├─► T016 [P] ─┘       ├─► T019 [P] ─┼─► B ─► T021 (C) ─┬─► T022 [P] ─┐
      └─► T017 [P] ─► A2    └─► T020 [P] ─┘                  ├─► T023 [P] ─┼─► T024 ─► T011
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
