# Tasks 533: The New wall button is matched exactly

**Spec**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Issue**: #3482 (feature-level, with no per-task issues).

**Board**: the lane took #3482 from Project #13 (Todo, `agent:ready`). This agent's `gh` token has no `read:project`, so it could not
confirm the card. The orchestrator holds the gate (spec §8).

**Phase 4a colour: RED** (behaviour-changing: the five sites stop depending on which walls earlier specs left behind).
- **Red evidence**:
  - R0 is mandatory and deterministic. With the decoy listed, `/new wall/i` resolves to 2 buttons, its click throws
    `strict mode violation`, and the exact name resolves to 1 button.
  - R1-R6 are the six tests on develop's locators. Each is expected to fail with
    `strict mode violation: getByRole('button', { name: /new wall/i }) resolved to 2 elements`.
  - Everything is quoted verbatim in the PR.
  - A red caused by anything else is the wrong red: a sign-in failure, an unhealthy resource, or a count of 3. Fix the run, not the
    expectation.
  - R1-R6 can pass by racing the list. Plan §5.4 [J2] says what to do: record it, do not re-run for a red, and stop if none is red.
- **Characterisation**:
  - B0 shows five of the six tests green on develop before the decoy;
  - `playwright test --list` is identical before and after;
  - the diff touches only the five `name:` options.

  No assertion and no other line moves.

**Engineer**: frontend (e2e only). **Security-sensitive**: no. Phase 6 is `/code-review` plus a frontend review.

**Roles**:
- **test-writer**: T002 and T003. It writes a throwaway script only, and edits no repository file.
- **frontend-engineer**: T004 and T005. Its brief is T003's verbatim output.
- **orchestrator or verifier**: T001 and T006.

**Owns (ADR-0109)**:
- `e2e/in-flight-focus.spec.ts`;
- `e2e/console-live-scene-switch.spec.ts`;
- `e2e/rule-switches-a-wall.spec.ts`;
- `e2e/wall-changes-its-scene.spec.ts`;
- `specs/533-the-new-wall-button-is-matched-exactly/verification.md` (new, T006).

**Forbidden in every task**:
- `apps/**`, `src/**`, `.github/**` (including `ci.yml`), `playwright.config.ts` and `e2e/support/**`;
- renaming any suite entity, including `in-flight-focus.spec.ts:921`;
- extracting `createWall`;
- `docs/adr/**`, `.specify/**` and `CLAUDE.md`;
- committing the scratch script;
- running against a persistent developer stack;
- a suppression, an `eslint-disable`, or `--no-verify`;
- spec, task or issue numbers in source comments (CLAUDE.md).

**Parallelism**: none, and none is needed. Four files, one five-line edit, and one writer. No task is `[P]`. Each stack session is
serialised by the lane's stack lock, which is the only shared resource.

Format: `[ID] [P?] [Story] Description`.

## Phase 1: Baseline (orchestrator)

- [x] **T001** [US1] On the branch, with a clean tree, rebased on `origin/develop`, run:
  ```sh
  pnpm install --frozen-lockfile
  pnpm lint:e2e && pnpm typecheck:e2e && pnpm format:check
  mkdir -p /private/tmp/claude-502/s/082333641502/scratchpad/v533/scripts
  pnpm exec playwright test --list > /private/tmp/claude-502/s/082333641502/scratchpad/v533/list-before.txt
  ```
  Record the listed test count.
  - **Gate**: all clean. If anything is already red, stop and report it.

## Phase 2: Red first (test-writer; no repository file is edited)

- [x] **T002** [US1] Write `/private/tmp/claude-502/s/082333641502/scratchpad/v533/scripts/zz-seed3482-decoy.spec.ts` exactly as
  plan §5.2 gives it. It uses `signInAsOperator`, `openSection` and `createPublishedLayout`, seeds two layouts, and seeds the decoy
  `Decoy New Wall <stamp>` with the exact locator. It then probes both locators once the decoy's entry is visible.
  - Check that it parses: copy it into the T003 worktree's `e2e/` and run `pnpm exec playwright test --list --project=chromium`. It
    is listed under `chromium`.
  - Depends on T001.
- [x] **T003** [US1] **Session 1, red.** Follow plan §5.1 steps 1-6, with the throwaway worktree detached at the pre-fix branch head.
  - Under the lane's stack lock, on a fresh `PersistentStack=false ScenarioSimulator=false` stack, run plan §5.3's session-1 rows
    **in order**: B0a, B0b, B0c, then R0, then R1-R2, R3-R4 and R5-R6.
  - Stop the AppHost, release the lock, and remove the worktree.
  - Capture the **verbatim output** of every row, with UTC times and exit codes.
  - **Gates**:
    - B0 must be green. Otherwise a pre-existing failure: stop and report.
    - R0 must hold. Otherwise stop and report.
    - Apply [J2] to R1-R6 (plan §5.4).

  Depends on T002.

## Phase 3: Fix (frontend-engineer; receives T003's output)

- [x] **T004** [US1] At the five sites in plan §3.1, replace `{ name: /new wall/i }` with `{ name: 'New wall', exact: true }`.
  Change nothing else.
  - Then run:
    ```sh
    pnpm lint:e2e && pnpm typecheck:e2e && pnpm format:check
    pnpm exec playwright test --list > /private/tmp/claude-502/s/082333641502/scratchpad/v533/list-after.txt
    diff /private/tmp/claude-502/s/082333641502/scratchpad/v533/list-before.txt /private/tmp/claude-502/s/082333641502/scratchpad/v533/list-after.txt
    grep -rn "name: /new wall/i" e2e
    ```
  - **Gates**:
    - all clean;
    - the `diff` is empty;
    - the `grep` finds nothing;
    - `git diff --stat` shows the four owned files with 5 insertions and 5 deletions.

  Depends on T003.
- [x] **T005** [US1] Commit as `test(e2e): open the New wall dialog by its exact name, not a substring a wall can share`, staged by
  path (the four files). The commit builds on its own (CLAUDE.md, per-commit). Depends on T004.

## Phase 4: Verify (orchestrator or verifier; phase 5, spec SC-002)

- [ ] **T006** [US1] **Session 2, green.** **Gate not met:** 4 of 6 passed, plus R0. G5–G6 failed on infrastructure (a Docker crash from a full host disk), after US1-3 had passed the fixed `:50`. Accepted pending the PR's CI e2e run; see `verification.md`. Follow plan §5.1 again, with a fresh throwaway worktree detached at T005's commit and a
  fresh stack.
  - Run plan §5.3's session-2 rows in order: R0, then G1-G2 (in-flight-focus **first**), G3-G4 and G5-G6.
  - **Gate**: 1 passed, then 6 passed.
  - Write `specs/533-the-new-wall-button-is-matched-exactly/verification.md` in spec 531's shape. Include:
    - T003's and T006's commands and outputs;
    - the T004 `--list` diff;
    - plan §6's "what it does not prove" line.
  - Commit as `docs(spec): 533 verification`.

  Depends on T005.

## Dependencies

T001 → T002 → T003 → T004 → T005 → T006. T003 and T006 each hold the stack lock only for their own session.
