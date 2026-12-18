# Tasks 532: Layouts and Overlays: the fault notice speaks for the operator's latest change

**Spec**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Issue**: #3472 (feature-level; no per-task issues).

**Board**: the lane picked #3472 from Project #13 (Todo, `agent:ready`), and that pick presupposes the card. This session's `gh`
token returns no `projectItems`, so it could not confirm the card (spec A1). The orchestrator holds the scope.

**Engineer**: frontend.
- **Production change**: `apps/management-web/src/features/latestRefusal.ts` (new), `features/layouts/LayoutsPage.tsx` and
  `features/overlays/OverlaysPage.tsx`, each at the `mutationError` line, its import, and the comment above it only.
- **Test files**: the harnesses `src/test/layoutsPageHarness.tsx` (H1) and `src/test/overlaysPageHarness.tsx` (H2); the new
  `features/layouts/LayoutsPageLatestRefusal.test.tsx` and `features/overlays/OverlaysPageLatestRefusal.test.tsx`.
- **No change** to:
  - `apps/shared` (ADR-0109 contention: nil), `FaultNotice`, `problemDetail`, any API slice;
  - `RulesPage.tsx`, `SystemVariablesPage.tsx` (F1);
  - any existing test file, any e2e file, `apps/kiosk-web`, any backend or any contract.
- There is no infra task.

**Phase 4a colour: red (behaviour-changing).**
- **Red evidence**: LN1-LN5 and ON1-ON5 must each be observed failing with H1 and H2 applied and the pages unfixed, for the
  reasons in plan §Tests. Quote the output verbatim in the PR.
  - A red test that arrives green is a phase-4 failure: stop and report it, and do not adjust it.
  - The planning probe (plan, *Measured while planning*) is **not** this evidence.
- **Guards**: LG1, LG2 and OG1 are green before and after the fix.
- **Characterisation**: H1 and H2 keep every existing test's colour. Every existing test, including spec 523's `*Revert` files,
  both `*Refusals` files and, once #3486 has merged, spec 531's `OverlaysPageFocusAfterAction.test.tsx`, passes **unmodified**.

**Never edited by the engineer**: the two new test files, both harnesses, every existing test under `features/layouts` and
`features/overlays`, and `e2e/**`.

**Forbidden in every task**:
- an ADR or constitution change;
- a suppression or `eslint-disable`, a threshold, an analyzer change, or `--no-verify`;
- a `reset()` or any other change at a trigger or `onConfirm` call site (plan, *Rejected alternatives*);
- `git stash` for scratch edits (it is shared across worktrees): copy the file and restore from the copy.

**§IV**: N/A. The console is not on the event-to-overlay path.

**Security review**: skipped. No auth, scope, token or trust boundary changes, and the server's scope check is untouched.

Format: `[ID] [P?] [Story] (role) Description`. `[P]` means the task owns files that no other open task touches (ADR-0109). There
is **no foundational task**: no `Shared.Kernel`, `Shared.Contracts`, AppHost or Aspire resource work. H1 and H2 (T002) are this
slice's only shared prerequisite, and they block the red files.

## Phase 1: Baseline

- [x] **T001** [US1] (test-writer)
  1. On the branch with a clean tree, `git fetch origin`. If #3486 has merged, rebase onto `origin/develop`. If it has not,
     proceed on `origin/develop` (spec A2).
  2. Run `pnpm install --frozen-lockfile`.
  3. Run the management-web `test`, `lint` and `typecheck`, and the root `pnpm format:check`.
  4. Record the test-file and test counts.

  **Gate**: everything is green. If anything is already red, stop and report it. **Touches**: nothing tracked.

## Phase 2: Red first (test-writer; production code untouched)

- [x] **T002** [US1] (test-writer) **H1 and H2**, exactly as plan *Declared test edits*:
  - H1: the layouts harness's `mutationState` gets all four keys, and the archive, branch and revert hooks return them;
  - H2: the overlays harness's state type gains `startedTimeStamp?` and `fulfilledTimeStamp?`.

  Run every `features/layouts` and `features/overlays` test before and after. Each keeps its colour. Quote both counts. Commit as
  `test(management-web): the layouts harness drives every mutation state`. It must build, lint and typecheck.

  **Touches**: the two harness files. **Depends on**: T001.
- [x] **T003** [P] [US1] (test-writer) **New** `apps/management-web/src/features/layouts/LayoutsPageLatestRefusal.test.tsx` with
  LN1-LN5, LG1 and LG2, exactly as plan §Tests specifies:
  - the harness imported first;
  - the `beforeEach` resets of all four states and the list mock;
  - the states set the way RTK leaves them (a refusal has a `startedTimeStamp` and no `fulfilledTimeStamp`);
  - LG2 with no timestamp at all;
  - assertions on the rendered `alert` only;
  - sentence-style names (ADR-0053).

  **Touches**: that one new file. **Depends on**: T002.
- [x] **T004** [P] [US1] (test-writer) **New** `apps/management-web/src/features/overlays/OverlaysPageLatestRefusal.test.tsx` with
  ON1-ON5 and OG1, on the same terms as T003. **Touches**: that one new file. **Depends on**: T002.
- [x] **T005** [US1] (test-writer)
  1. Check `ps -axo command | grep "node.*vitest"` first. Then run plan §Runs, and capture the output **verbatim** to the lane's
     `red_3472.txt`. Expected:
     - **LN1, LN2, ON1, ON2**: red. `toHaveTextContent` expected `revert refused`, and received the older refusal's text, e.g.
       `publish refused Reload`.
     - **LN3, LN4, ON3, ON4**: red. `not.toBeInTheDocument()` found the alert with `publish refused`.
     - **LN5, ON5**: red. Expected `not allowed`, and received `publish refused Reload`.
     - **LG1, LG2, OG1**: green.
     - **Every pre-existing test**: green, with the counts matching T002 plus thirteen.
     - **Lint, typecheck and format**: clean.

     A red for any other reason is not the red asked for (plan §Tests, *What counts as the red*). Fix the test and re-run.
  2. Commit T003 and T004 as one commit: `test(management-web): the fault notice speaks for the latest change (red)`. It must
     build and lint. Never `--no-verify`.

  **Depends on**: T003, T004.

## Phase 3: Fix (frontend-engineer)

The engineer receives T005's output as its brief. It may not edit, skip or relax any test.

- [x] **T006** [US1] (frontend-engineer) Per plan §Design:
  - add `apps/management-web/src/features/latestRefusal.ts`, with its one *why* comment and strict `>` comparisons;
  - on `LayoutsPage.tsx` and `OverlaysPage.tsx`, import it after `chainView`, replace the `mutationError` line with
    `latestRefusal(publishState, archiveState, branchState, revertState)` in that order, and delete the three-line comment above
    it.

  Nothing else on either page changes. In particular, no trigger, no `onConfirm` (spec 531's lines) and no `FaultNotice` markup
  changes. **Touches**: those three files. **Depends on**: T005.
- [x] **T007** [US1] (frontend-engineer)
  1. Run plan §Runs. LN1-LN5 and ON1-ON5 now pass. LG1, LG2, OG1 and every pre-existing test pass **unmodified**. Lint,
     typecheck and format are clean.
  2. Run counterfactuals M1-M5 (plan §Tests), one at a time, as scratch edits on a saved copy:
     - record which tests go red;
     - check that `git diff` is clean after restoring each one;
     - a mutant that leaves its named tests green is a finding: report it verbatim.
  3. Commit T006 as `fix(management-web): the fault notice speaks for the latest change`. It must build. Never `--no-verify`.

  **Depends on**: T006.

## Phase 4: Verify (phase 5)

- [x] **T008** [US1] (verifier, `/verify`) Run plan §Phase 5 on the Aspire stack, under the lane's stack lock, on both pages. The
  verifier takes the lock; the architect does not.
  - Steps 1-4 on Layouts and on Overlays, with `refuseOnce`'s stale `If-Match`, so the server itself refuses.
  - Step 5, the focus record for spec 531's refused path (Overlays).
  - Step 6 is optional. Record whether it ran.
  - Write `specs/532-the-notice-speaks-for-the-latest-change/verification.md`, with each step's notice text, the write log with
    statuses, the screenshots, the focus record, the PIDs and the lock times.
  - No latency figure (§IV N/A). Never stop a stack you did not start. If no stack can be run, the note says so in those words.

  **Depends on**: T007.

## Phase 5: QA (phase 6)

- [x] **T009** [US1] (frontend-reviewer, then `/code-review`) Review the diff, both harness edits and both new test files. In
  particular check:
  - that the rule is the latest **change**, not merely the latest refusal ([J1]; M2);
  - that the tests set the states as RTK does: no `fulfilledTimeStamp` on a refusal (M4);
  - that a refusal with no timestamp still shows (FR-004; M5);
  - that no call site, no `onConfirm`, and nothing in `apps/shared`, `e2e/` or any existing test file changed;
  - the comments against CLAUDE.md's rule.

  Resolve every finding, or accept it in writing. **Depends on**: T007. It can run in parallel with T008.

  **Done.** One important finding and four nits:

  | # | Finding | Outcome |
  |---|---|---|
  | 1 | On Layouts, the archive and branch arguments were unpinned (three mutants survived) | **Fixed.** LN6 and LG3 (`a7161986`), observed green and red under M1, drop-branch, drop-archive and drop-both. |
  | 2 | `verification.md` claimed RTL pins Layouts did not have | **True now** (finding 1), and the sentence names the tests. |
  | 3 | The plan's tie-break claim was unpinned | **Dropped** from the plan; the spec says ties are deliberately not pinned. |
  | 4 | Wall-clock ordering | **Accepted** as residual R2. |
  | 5 | `LayoutsPageRefusals.test.tsx:16-24`'s comment describes the old chain | **Deferred** to F2, filed after merge; the characterisation file stays unmodified. |

  For F1: residual R3, `reset()`.

## Phase 6: PR (orchestrator)

- [x] **T010** [US1] (orchestrator)
  - `gh pr create --base develop`, with:
    - T005's verbatim red;
    - T007's counterfactual table;
    - the phase-5 note;
    - `Closes #3472`.
  - Tick T001-T009 here in the `docs(spec)` commit.
  - File **F1** after merge (below).

  **Depends on**: T008, T009.

## Dependencies and parallelism

```
T001 → T002 → {T003 ∥ T004} → T005 → T006 → T007 → {T008 ∥ T009} → T010
```

- **T002 blocks the red files.** LN* needs the layouts states that H1 adds, and ON* needs H2's type to typecheck.
- **T003 and T004** own disjoint new files, and can be written in parallel. They land as one commit in T005.
- **T006** is one engineer task over three files. The shared function is the point, so it is not split per page.
- **Against #3471 (#3486)**: no shared line (plan, *Overlap with #3471*). The two slices could be `[P]` with each other on
  files, but both touch `OverlaysPage.tsx`, so the later one rebases. It is clean either way.

## Follow-ups (for the orchestrator to file after merge; not tasks of this slice)

- **F1**: "Rules and System variables: an earlier refusal hides a later one". `RulesPage.tsx:82` (`publishState.error ??
  archiveState.error`) and `SystemVariablesPage.tsx:89` (`setValueState.error ?? archiveState.error`) have the same defect with
  two mutations. Adopt `latestRefusal` there, with red tests in each page's own harness. No existing issue was found.
- **F2**: trim `LayoutsPageRefusals.test.tsx:16-24`, whose sentence about publish being first in the chain stops being true. It is
  docs only, so it can ride with F1.
