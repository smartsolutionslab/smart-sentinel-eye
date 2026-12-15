# Tasks 529: An operator in two fabs can create layouts and walls, and correct, rename and retire cameras

**Spec**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Issue**: #3310 (feature-level; no per-task issues).

**Board**: the lane picked #3310 from Project #13 (Todo, `agent:ready`), and that pick presupposes the issue is on the board. This
agent's `gh` token has no `read:project`, so it could not confirm the card. The orchestrator holds it (spec A1).

**Phase 4a colour: RED** (behaviour-changing: a multi-fab operator's write now names a fab).
- **Red evidence**: R1-R14 must each be observed failing **by assertion** on unchanged production code (for R1, by the `TypeError`
  the plan names), and quoted verbatim in the PR. T1 and T2 are the same under Vitest. Their `tsc` error is quoted too, and they are
  committed with their fix (plan, *Type-red*). A red test that arrives green is a phase-4 failure: stop and report it, do not
  adjust it.
- **Characterisation**: C1-C8 and I1-I4 are green on arrival by nature, and declared as such. Their counterfactuals run after green.
- **Every existing test file passes unmodified** (plan, *Declared test edits*: none).

**PD-1 is open** (spec). These tasks implement the recommended option (a). If a human chooses (b) or (c), it is added as a
follow-up issue, or as a US4 here before T015. No task below changes under either choice.

**Adversarial pass**: optional. If run, its seams are a stale ID token against the access token (R-token), a camera whose fab is
revoked mid-session (R-revoked), the layout dialog reopened after a failed save, and a choice made, cleared to "Choose a fab…" and
saved.

**Security-sensitive**: no. The fab guard is server-side and unchanged (`FabResolution.cs:60-64`). The console only names a fab
the server then checks. `/code-review` and a frontend review at phase 6.

**Roles**:
- **test-writer**: T002, T004, T009, T013.
- **frontend-engineer** (one, on one branch): T003, T005, T006, T007, T014, T015. Its brief is the verbatim output of T002, T004
  and T013, and it may edit no test.
- **orchestrator**: T001, T008, T010, T011, T012, T016, T017, T018.

**Forbidden in every task**:
- any file under `src/`, `docs/adr/**`, `.specify/**` or `CLAUDE.md`. No ADR, and no constitution amendment;
- `cameras.api.ts`, `RegisterCameraDialog.tsx`, `RuleDialog.tsx`, `SystemVariableDialog.tsx` and their pages;
- `LayoutsPage.tsx`, `useSaveGate.ts`, `useLayoutChain.ts`, `layoutEditTarget.ts`, `useDraftSeed.ts`, `useCameraPicker.ts`,
  `GridDesigner.tsx`, `WallsPage.tsx` and `e2e/**`;
- any edit to an existing test file, apart from the four new methods in two integration classes (I1-I4);
- a shard-filter edit, a suppression, an `eslint-disable`, a threshold, an analyzer change, or `--no-verify`;
- narrowing camera or scene choices to a fab (PD-1 (b)/(c)).

Legend: `[P]` = owns files disjoint from the other `[P]` tasks of its phase (ADR-0109). **Foundational**: T003 (the hook) and
T005 (the two create clients) block T007 and T015. T006 (cameras, management-cameras) and T007 (walls, management-web) own
disjoint files. One engineer writes them in sequence: the marker is file-disjointness, not a licence for two writers on one index.
**US3 (T013-T015) is gated on PR #3465 having merged** (T012).

## Phase 1: Baseline (orchestrator)

- [x] **T001** [US1-US3] On the branch with a clean tree, rebase onto `origin/develop` (it has moved past `d5c956aa`), then run:
  ```sh
  pnpm install --frozen-lockfile
  pnpm --filter @smart-sentinel-eye/shared typecheck && pnpm --filter @smart-sentinel-eye/shared lint && pnpm --filter @smart-sentinel-eye/shared test
  pnpm --filter @smart-sentinel-eye/management-cameras typecheck && pnpm --filter @smart-sentinel-eye/management-cameras lint && pnpm --filter @smart-sentinel-eye/management-cameras test
  pnpm --filter @smart-sentinel-eye/management-web typecheck && pnpm --filter @smart-sentinel-eye/management-web lint && pnpm --filter @smart-sentinel-eye/management-web test
  pnpm typecheck:e2e && pnpm lint:e2e
  ```
  Record each app's test-file and test counts.
  - **Gate**: all green, with the counts recorded. If anything is already red, stop and report it.

## Phase 2: Red first, US1 + US2 + shared (test-writer; production code untouched)

- [x] **T002** [P] [US1] [US2] Create six files with the names, harnesses and assertions in plan §Tests:
  - `apps/shared/src/hooks/useAssignedFabs.test.tsx`: **R1**, **C1**.
  - `apps/shared/src/api/layouts.fab.test.ts`: **C2** only. T1 comes in T004.
  - `apps/shared/src/api/walls.fab.test.ts`: **C3** only. T2 comes in T004.
  - `apps/shared/src/api/cameras.fab.test.ts`: **C4**.
  - `apps/management-cameras/src/features/cameras/CameraDetailPageFab.test.tsx`: **R2-R5**, **C5**.
  - `apps/management-web/src/features/walls/WallFormFab.test.tsx`: **R6-R9**, **C6**.

  Run each file with `pnpm --filter <app> exec vitest run <file>` on the **unfixed** code, and capture the verbatim output.
  - **Gate**:
    - R1 fails with `TypeError … reading 'user'`.
    - R2-R5 fail by assertion on a missing `fabId`.
    - R6-R9 fail because no element is labelled `/^fab$/i`, or, for R7, because `createWall` was called.
    - C1-C6 are green.
    - Any other failure (an import error, an unmocked hook reaching the network, a fixture type error) is a stop-and-fix of the
      test, not a pass.
    - `typecheck` and `lint` are clean for all three apps: the red commit must build.
    - `git diff --stat` lists only the new files.
  - Commit 1: `test(shared,management-cameras,management-web): an operator in two fabs names the fab on each write (red)`. Depends
    on T001.

## Phase 3: Fix, foundational (frontend-engineer; may not edit any test)

- [x] **T003** [US1-US3] **Foundational.** In `apps/shared/src/hooks/useAssignedFabs.ts`, `auth?.user?.profile?.['groups']` (plan §0),
  plus a one-line why. Nothing else.
  - **Gate**: R1 and C1 are green. The full `shared`, `management-cameras` and `management-web` suites are at T001's counts plus
    commit 1's tests, with only R2-R9 still red.
  - Commit 2: `fix(shared): useAssignedFabs answers no fabs outside an AuthProvider`. Depends on T002.
- [x] **T004** [US2] [US3] (test-writer) **T1** into `layouts.fab.test.ts`, and **T2** into `walls.fab.test.ts` (plan, *Type-red*). *(done: T1 and T2 red by assertion ×3, and tsc gives exactly the two excess-`fabId` errors; committed with T005, unmodified; `_lane/red_3310.txt` § T004)*
  Run both files under Vitest on unchanged API code, and run `pnpm --filter @smart-sentinel-eye/shared typecheck`. Do **not**
  commit.
  - **Gate**: T1 and T2 red by assertion (`fabId` is `null`), and C2 and C3 green. `tsc` reports the excess `fabId` property at
    the two call sites, and nothing else. Quote both outputs, and hand them to the engineer. Depends on T003.
- [x] **T005** [US2] [US3] **Foundational.** `layouts.api.ts:88-99` and `walls.api.ts:100-107`, per plan §1: `CreateLayoutDraftArgs`
  and `CreateWallArgs`, `fabId` destructured into `params` only when non-empty, and the body built from named fields as now.
  - **Gate**: T1, T2, C2 and C3 green. The `shared` typecheck and lint are clean.
  - Commit 3, **with T1 and T2**: `feat(shared): layout and wall creates name a chosen fab on the query string`. Depends on T004.

## Phase 4: Fix, US1 and US2 (frontend-engineer)

- [x] **T006** [P] [US1] `CameraDetailPage.tsx`, `EditCameraAddressDialog.tsx`, `RenameCameraDialog.tsx` and
  `RetireCameraDialog.tsx`, per plan §2. Comments are a short why only.
  - **Gate**:
    - R2-R5 and C5 are green.
    - Every existing `management-cameras` test is green and unmodified, including `RetireCameraDialog.test.tsx:100`,
      `RenameCameraDialog.test.tsx:73` and `EditCameraAddressDialog.test.tsx:91, 274`.
    - `typecheck` and `lint` are clean.
    - The diff touches only those four files.
  - Commit 4: `fix(management-cameras): camera corrections and retirement name the camera's fab for an operator in two fabs`.
    Depends on T003.
- [x] **T007** [P] [US2] `WallForm.tsx`, per plan §3. It mirrors `RegisterCameraDialog.tsx:21-28, 66-82, 102-121`.
  - **Gate**:
    - R6-R9 and C6 are green.
    - `WallForm.test.tsx`, `WallsPage*.test.tsx` and `WallDetailPage.test.tsx` are green and unmodified.
    - `typecheck` and `lint` are clean.
    - The diff touches only `WallForm.tsx`.
  - Commit 5: `fix(management-web): an operator in two fabs chooses the fab of a new wall`. Depends on T003 and T005.
- [x] **T008** [US1] [US2] (orchestrator) **Counterfactuals M1-M5 and M7** (plan). Apply each to the fixed code, run the named *(done: M1, M2, M3, M4 (non-layout half), M5 and M7, each red as predicted; M4's layout half is re-checked with T015; `_lane/green_3310.txt`)*
  files, quote the red, and revert with `git checkout -- <file>`. M4 also runs `WallForm.test.tsx` and `LayoutEditorDialog.test.tsx`,
  to show the crash [J3] prevents.
  - **Gate**: each mutant turns exactly its named tests red (M3: R4 red and R5 green), and `git status` is clean afterwards. A
    mutant that turns nothing red means a guard is too weak: stop and report it. Depends on T006 and T007.

## Phase 5: Integration characterisation (test-writer)

- [x] **T009** [P] [US1] [US2] Add **I1** and **I2** to `tests/Integration.Tests/CameraCatalog/CameraFabResolutionIntegrationTests.cs`,
  and **I3** and **I4** to `tests/Integration.Tests/LayoutComposition/WallEndpointsTests.cs`, per plan §Tests. Reuse each class's
  clients and helpers, and edit no shard filter.
  - **Gate**: `dotnet build tests/Integration.Tests -c Release` is clean, and `dotnet format tests/Integration.Tests
    --verify-no-changes` passes. **Running** them is T016's, on the stack. CI shard-1 and shard-2 run them too.
  - Commit 6: `test(integration): an operator in two fabs names the fab on camera corrections and wall creation`. Depends on T001
    and is independent of T002-T008.
- [x] **T010** [US1] [US2] Release-mode check: stop any running AppHost first, or MSB3027 masquerades as a broken build. Then run *(done: Release build of tests/Integration.Tests 0 errors, 70 advisory warnings (S107/S138/S104 only); commits 1-5 and 7 pass typecheck and lint for the three apps)*
  `dotnet build -c Release` on `tests/Integration.Tests`. Also check each of commits 1-6 in turn: `typecheck` and `lint` for the
  three apps (commits 1-5), and the integration build (commit 6). Never use `--no-verify`. Depends on T008 and T009.
- [x] **T011** [US1] [US2] *(optional; for when #3465 stalls)* If #3465 has not merged when T010 is done, the orchestrator may *(skipped: #3465 merged at 2026-12-15T03:45Z, so no split PR is needed)*
  open a PR for commits 1-6 alone ("Part of #3310: cameras and walls"). US3 then follows as its own PR. Otherwise skip, and continue
  on one branch.

## Phase 6: US3, after #3465 (gate, then red, then fix)

- [x] **T012** [US3] (orchestrator) **Gate: PR #3465 has merged.** Check with `gh pr view 3465 --json state`. *(met: #3465 MERGED 2026-12-15T03:45Z; the branch was rebased onto develop after #3458, clean)*
  - Run `git fetch origin && git rebase origin/develop`.
  - Re-run T001's three app suites. They must be at the new develop's counts plus this branch's tests, all green.
  - Read the merged `LayoutEditorDialog.tsx`, `useLayoutEditorForm.ts` and `LayoutEditorDialog.test.tsx`. Confirm the Name block
    and the create branch are where plan §4 expects them, and record any move in the PR.
  - Depends on T010.
- [x] **T013** [US3] (test-writer) Create `apps/management-web/src/features/layouts/LayoutEditorDialogFab.test.tsx`: **R10-R14**,
  **C7**, **C8**, modelled on the **merged** `LayoutEditorDialog.test.tsx` harness (plan, *Harness rules*). Run it on the unfixed
  dialog.
  - **Gate**:
    - R10-R14 fail because no element is labelled `/^fab$/i`, or, for R11, because `createLayoutDraft` was called.
    - C7 and C8 are green.
    - `typecheck` and `lint` are clean.
  - Commit 7: `test(management-web): an operator in two fabs names the fab of a new layout (red)`. Depends on T012.
- [x] **T014** [US3] Create `layoutEditor/useNewLayoutFab.ts` and `layoutEditor/NewLayoutFabField.tsx`. Make the three edits to *(done: 031f1f35)*
  `LayoutEditorDialog.tsx`, and the create-branch edit to `useLayoutEditorForm.ts`, per plan §4.
  - **Gate**:
    - R10-R14, C7 and C8 are green.
    - Every `LayoutEditorDialog*.test.tsx` and `LayoutsPage*.test.tsx` is green and unmodified.
    - The full `management-web` suite is green, and `typecheck` and `lint` are clean.
    - The diff outside the four named files is empty.
  - Commit 8: `fix(management-web): an operator in two fabs chooses the fab of a new layout`. Depends on T013.
- [x] **T015** [US3] (frontend-engineer) **Counterfactuals M6, M8 and M9** (plan), quoted and reverted. M6 was already observed as *(done: M4, M6, M8, M9 red as predicted; `_lane/green_3310.txt`)*
  T1 in T004, so re-running it is optional.
  - **Gate**: as in T008. Then confirm that each of commits 7 and 8 passes `typecheck` and `lint` on its own. Depends on T014.

## Phase 7: Verify, review, PR (orchestrator)

- [x] **T016** [US1-US3] Phase 5, per plan, *Verification*, steps 1-7, into *(done: PASS at bcd1bc1e; I1-I4 green 10/10; operator 0 of 34 requests carry fabId; op-multi every in-scope call ?fabId=dresden, read back in dresden; refusal before a choice sends nothing; before stack f669e72c refuses LAYOUT_/CAMERA_FAB_REQUIRED; lock 05:39:57Z-06:30:22Z; `verification.md`)*
  `specs/529-an-operator-in-two-fabs-can-write/verification.md`:
  - I1-I4 green on the fixture;
  - `operator`: no `fabId` on any request;
  - `op-multi`: each in-scope call carries `?fabId=dresden`, succeeds, and reads back in dresden;
  - the refusal before a fab is chosen;
  - the §IV line.

  Take the lane stack lock. If Yumney's fixture removes the containers (plan, *Verification*), follow the re-boot-once rule and
  record any step not observed as such. Depends on T015, or on T010 if T011 split the PR.
- [x] **T017** [US1-US3] Phase 6: `/code-review`, plus a frontend review (frontend-reviewer) of commits 2-5, 7 and 8. Address the
  findings, or accept them in writing. Depends on T016.
  *(done. Both reviews approve, with no blockers. Dispositions:*
  - *`/code-review`'s one finding: camera writes name the fab only when the **ID token** lists more than one fab, while the server
    counts the **access token**. A2 was observed in T016 (`op-multi` ID-token groups `["/fabs/dresden","/fabs/munich"]`), so
    the design stands, for plan §Mechanism's reasons. A stale ID token after a group change (R-token) is accepted in writing:
    a fresh sign-in corrects it, as it does for the existing register, rule and variable pickers. The PR discloses it.*
  - *Frontend review:*
    - *FR-1, New wall gives no way to tell which fab a scene is in: carried into PD-1.*
    - *FR-2 and FR-3: counterfactuals M10a, M10b and M11 observed red at the intended assertion.*
    - *FR-10: the integration call was reflowed (`753cb72f`).*
    - *FR-11: this status line.*
    - *FR-13, a pre-existing gap: `FormField` errors are not tied to their control. Filed as #3466.*
    - *The remaining nits are accepted in writing in the PR.)*
- [x] **T018** [US1-US3] Phase 7: `gh pr create --base develop` with the template. The body must carry:
  - the verbatim reds (T002, T004, T013) and the counterfactuals (T008, T015);
  - the list of files shared with #3465;
  - **PD-1 as an open decision**, and the ADR-0114 record question (spec, *Out of scope*, item 3);
  - `Phase 5:` pointing at `verification.md`.

  Then tick these tasks: commit 9, `docs(spec): 529 …`. Depends on T017.

## Dependencies

- T001 → T002 → T003. T003 is foundational: the hook.
- T003 → T004 → T005. T005 is foundational for the creates: the two API clients.
- T003 → **T006** (US1). T003 and T005 → **T007** (US2). **T006 and T007 can run in parallel**: their files are disjoint
  (management-cameras vs. management-web walls).
- T006 and T007 → T008.
- T001 → **T009**. It is C# only, independent of every frontend task, and can be written at any point. It is committed as
  commit 6, so the numbering holds, and its position does not affect any build.
- T008 and T009 → T010 → T011 (optional split) → **T012, which also needs #3465 merged** → T013 → T014 → T015.
- T015 (or T010, if T011 split the PR) → T016 → T017 → T018.
- **T012 blocks all of US3**: nothing under `features/layouts/` is written before #3465 has merged.
