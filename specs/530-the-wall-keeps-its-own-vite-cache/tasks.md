# Tasks 530: The wall's dev server keeps its own Vite cache

**Spec**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Issue**: #3483 (feature-level, with no per-task issues).

**Board**: the lane took #3483 from Project #13 (Todo, `agent:ready`). This agent's `gh` token has no `read:project`, so it could not
confirm the card. The orchestrator holds the gate (spec §8).

**Phase 4a colour: RED** (behaviour-changing: the wall's dev server moves to its own cache directory).
- **Red evidence**: R1 (3 cases) and R2 must each be observed failing **on their assertion**
  (`expected undefined to be 'node_modules/.vite-wall'`) on unchanged `vite.config.ts`, and quoted verbatim in the PR.
  - A red caused by an import error, a type error or an unstubbed `VITEST` is the wrong red: fix the harness, not the assertion.
  - A red test that arrives green is a phase-4 failure: stop and report it.
- **Characterisation**: C1-C9 are new and **green on arrival by nature**, and declared so (plan §5.3). C10 is
  `src/app/kioskBase.test.ts`, which exists. All of them pass before and after, **unmodified**.

**Engineer**: frontend (kiosk-web only). **Security-sensitive**: no. Phase 6 is `/code-review` plus a frontend review.

**Roles**:
- **test-writer**: T002.
- **frontend-engineer**: T003-T005. Its brief is T002's verbatim output, and it may not edit T002's file.
- **orchestrator**: T001, T006, T007.

**Owns (ADR-0109)**:
- `apps/kiosk-web/vite.config.ts`;
- `apps/kiosk-web/src/app/viteConfig.test.ts` (new);
- `specs/530-the-wall-keeps-its-own-vite-cache/verification.md` (new, T006).

**Forbidden in every task**:
- `apps/shared/**`, `src/AppHost/**`, `.github/**` and `e2e/**`;
- `apps/kiosk-web/src/app/kioskBase.ts` and every existing test file;
- `docs/adr/**`, `.specify/**` and `CLAUDE.md`;
- a suppression, an `eslint-disable`, `--no-verify`, or booting the Aspire stack;
- spec, task or issue numbers in source comments (CLAUDE.md).

**Parallelism**: none, and none is needed. One config file, one test file, and one writer each. No task is `[P]`, and nothing is
foundational beyond T001.

Format: `[ID] [P?] [Story] Description`.

## Phase 1: Baseline (orchestrator)

- [x] **T001** [US1] On the branch with a clean tree, rebased on `origin/develop`, run:
  ```sh
  pnpm install --frozen-lockfile
  pnpm --filter @smart-sentinel-eye/kiosk-web typecheck && pnpm --filter @smart-sentinel-eye/kiosk-web lint && pnpm --filter @smart-sentinel-eye/kiosk-web test
  ```
  Record kiosk-web's test-file and test counts.
  - **Gate**: all green, with the counts recorded. If anything is already red, stop and report it.
  - **Recorded (phase 6):** not run as a separate step before T002. Derived instead: the branch's full
    kiosk-web suite is 55 files / 631 tests green, and this branch adds one file of 23 tests, so develop's
    baseline is 54 files / 608 tests. The reviewer re-ran the full suite at the branch head: 55 / 631 green.

## Phase 2: Red first (test-writer; `vite.config.ts` untouched)

- [x] **T002** [US1] Create `apps/kiosk-web/src/app/viteConfig.test.ts` with R1, R2 and C1-C9, exactly as plan §5.3 tabulates them,
  using plan §5.2's harness:
  - `// @vitest-environment node`;
  - the default export, imported from `'../../vite.config'` and called with `{ command, mode }`;
  - unset means deleted, never `''`;
  - `VITEST` is unset for every non-Vitest case;
  - `process.cwd` is spied to a temp env directory for every case, holding `.env.wall` for R2, C4 and C5.

  First confirm that `vi.stubEnv(name, undefined)` deletes the variable in Vitest 5.1.0. If it does not, use plan §5.2's fallback.
  Run the file, then the whole kiosk-web suite. Capture the **verbatim output**:
  - R1 (3 cases) and R2 red on their assertion;
  - C1-C9 green;
  - `kioskBase.test.ts` green.

  Commit as `test(kiosk): …`. Depends on T001.

## Phase 3: Fix (frontend-engineer; receives T002's output, and may not edit T002's file)

- [x] **T003** [US1] In `apps/kiosk-web/vite.config.ts`, apply plan §3:
  - destructure `command`;
  - move the `base` expression unchanged into a local;
  - add `cacheDir: command === 'serve' && base === kioskBase('wall') ? 'node_modules/.vite-wall' : undefined`, with its one-line why
    comment.

  `plugins`, `server` and `test` are unchanged. Depends on T002.
- [x] **T004** [US1] Run `viteConfig.test.ts`, then the whole kiosk-web suite. Everything should be green, with every pre-existing
  test file unmodified and the counts at T001's plus T002's.
  - Then run plan §5.4's counterfactuals, each alone: K1 (R1's `WALL`/`Wall` cases, R2 and C7 red), K2 (C6 red) and K3 (R2 and C4 red).
  - Revert each one and re-run green.
  - Record every output for the PR.

  Depends on T003.
- [x] **T005** [US1] For kiosk-web, run `prettier --check`, `eslint --max-warnings 0` (`pnpm … lint`) and `tsc --noEmit`
  (`pnpm … typecheck`). All must be clean. Commit as `fix(kiosk): …`. The `test(kiosk)` commit before it must build on its own
  (CLAUDE.md, per-commit). Depends on T004.

## Phase 4: Verify (orchestrator; phase 5, spec SC-002)

- [x] **T006** [US1] Run plan §6, steps 1-7, from `apps/kiosk-web` with **no Aspire stack**:
  - cold caches;
  - `PORT=5199` and `PORT=5198 VITE_KIOSK_MODE=wall`, both via `pnpm run dev`, started together;
  - four `200`s (`/kiosk/` and `/kiosk/src/main.tsx` on 5199, `/wall/` and `/wall/src/main.tsx` on 5198);
  - both `deps/_metadata.json` files present, under `.vite` and `.vite-wall`;
  - both processes alive, and no `ENOTEMPTY`;
  - stop only those two processes.

  Write the commands and outputs to `specs/530-the-wall-keeps-its-own-vite-cache/verification.md`, including plan §6's
  "what it does not prove" line. Depends on T005.

## Post-merge follow-up (orchestrator; **not a gate of this PR**)

- [ ] **T007** [US1] After the fix lands on `develop`, have #3402 rebased onto it (a `@dependabot rebase` comment on #3402) and let
  its CI run.
  - Record the e2e `verdict` on #3402 and on #3483 (spec SC-003).
  - If the run is red, follow plan §7: link #3481 and do not reopen this fix.

  Depends on the merge.

## Dependencies

T001 → T002 → T003 → T004 → T005 → T006, and later T007 (after merge).
