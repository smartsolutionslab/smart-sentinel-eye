# Tasks 506: A pull request runs what its diff reaches; develop runs everything

Spec: [spec.md](./spec.md) · Plan: [plan.md](./plan.md) · ADR-0194 (Accepted 2026-12-10). Supervised lane (ADR-0037): every phase gate
below is a stop for the owner. Feature-level issue: #3353.

**Format:** `T### [P?] [Story] (role)`. `[P]` means disjoint files, so the task can be built alongside the others marked `[P]` in the
same block. No task that touches `.github/workflows/ci.yml` is ever `[P]` (ADR-0109).

**Agents:** phase 4a is `test-writer`, phase 4b is `infra-engineer`, phase 6 is `infra-reviewer` (with `security-reviewer` on PR 1 and
PR 4). The orchestrator opens the PRs and performs the one task that changes repository settings (T022).

## Conventions every task follows

- **Red/green pair (ADR-0139, ADR-0087).** `test-writer` writes the tests, runs them, and returns the **verbatim** output, which must
  fail for the reason the task names. It leaves the files **uncommitted**. `infra-engineer` then makes them pass **without editing
  them**, and commits tests and implementation **as one commit**. The red is observed and quoted in the PR body, and no commit on
  `develop` is red. The pairs are listed in the table at the end.
- **Characterisation pair.** `test-writer` runs the covering tests before the change and returns the verbatim green output. The
  refactor commit must leave those tests unmodified and still green.
- **Per-commit check.** Every commit runs, from its own tree: `pnpm test:guards` and
  `dotnet test tests/Architecture.Tests -c Release`. A commit that touches a workflow also runs `actionlint .github/workflows/ci.yml`.
  The task's **Verify** line names anything further.
- **Throwaway branches and PRs** are named `throwaway/506-*`. They are never merged, are closed after measuring, and their branches are
  deleted. The orchestrator pushes them.
- Commits follow Conventional Commits, with no `Co-Authored-By` footer, and never use `--no-verify`.

---

## Phase 0: Spikes (before PR 1, no commit reaches `develop`)

Each spike ends in **go** or **no-go**. A no-go takes the named fallback, and the result is quoted in PR 1's body and in
`verification.md` (T018). The three spikes are independent. All three are done; each is a go.

- [x] **T001 [P] S1: Playwright `--test-list` keeps dependencies** (`infra-engineer`, local, no stack needed). Get the IDs with
  `pnpm test:e2e --list`. Write list A, holding every test of one `kiosk-*.spec.ts`, and list B, holding every test of one console
  spec. List each one with `pnpm test:e2e --test-list <file> --list`.
  - **Go** if all of these hold:
    - (a) A lists exactly A's tests, plus the `[seed]` setup tests and the `[cleanup]` teardown tests;
    - (b) B lists B's tests plus `[cleanup]`, and no `[seed]`;
    - (c) it is recorded whether a file-level entry (no test title) is accepted, which fixes the entry form T008 must write;
    - (d) a list naming a test that does not exist exits non-zero.
  - **No-go, fallback 1:** anchored positional patterns (`e2e/<file>\.spec\.ts$`), checked against the same (a), (b) and (d).
  - **No-go on both, fallback 2:** keep `--shard=N/4`, take FR-027 back to the owner, and run PR 1 without T014 and T015.
  - **Blocks** T008 and T015.
  - **Result (Playwright 1.64.1, 2026-12-10): no-go on (d).**
    - (a) passes: the list adds `[seed]` and `[cleanup]` by itself.
    - (b) passes.
    - (c) file-level entries work, e.g. `[kiosk] › kiosk-identity.spec.ts`.
    - (d) fails: a list naming a test or file that does not exist exits 0, and the entry is dropped silently.
    - Fallback 1 behaves the same once more than one pattern is given; it fails only when no pattern matches.

    **The owner decided:** keep `--test-list` with file-level entries `[project] › file`, add a required step that compares
    Playwright's `--list` output with the plan and fails loudly on any missing or unknown entry (plan §9.2), and keep duration balancing.
    Fallbacks 1 and 2 are not taken.
- [x] **T002 [P] S2: `.slnf` on Linux** (`infra-engineer`, local Docker, `mcr.microsoft.com/dotnet/sdk` on the `global.json` band).
  Write a filter holding `src/CameraCatalog/Application/SmartSentinelEye.CameraCatalog.Application.csproj` and its test project. Write
  it twice: once in a temporary directory, with an absolute solution path, and once at the repository root. On each, run `restore`,
  `build -c Release`, and `dotnet format <slnf> --verify-no-changes --no-restore --exclude-diagnostics IDE1006`.
  - **Go** if all of these hold:
    - the build also builds the referenced projects (`CameraCatalog.Domain`, `Shared.Kernel`);
    - a whitespace violation seeded in `CameraCatalog.Application` exits 2 and names the file;
    - one seeded in `Automation.Domain`, which is outside the filter, exits 0;
    - the restore-and-build time of an Architecture.Tests-only filter is recorded.

    Record which location works, because T036 emits it.
  - **No-go fallback:** one `dotnet format <csproj>` and one `dotnet build <csproj>` per project, which is the hook's pattern. The
    selector then emits project lists, not filters.
  - **Blocks** T036 and T050.
  - **Result (`mcr.microsoft.com/dotnet/sdk:10.0.401`, 2026-12-10): go.**
    - Both locations work: a temporary directory with an absolute solution path, and the repository root.
    - Referenced projects are built.
    - A seeded violation inside the filter exits 2; one outside it exits 0.
    - An Architecture.Tests-only filter takes about 105 s (restore 34.7 s, build 70.1 s), which is the floor of every PR's `backend`.

    **Chosen location: `$RUNNER_TEMP`** (the OS temporary directory when the selector runs locally), with an absolute solution path. It
    keeps the working tree exactly the commit under test, lets no local run leave a filter behind to be committed, and puts no second
    solution-shaped file beside the `.slnx` (plan §16).
- [x] **T003 [P] S3: the verdict in a cancelled run** (`infra-engineer`, throwaway branch `throwaway/506-verdict-spike`). The branch
  carries a temporary `.github/workflows/spike-verdict.yml` with `on: push` to that branch, and three jobs:
  - `slow`, which sleeps 120 s;
  - `fails`, which exits 1 and then runs `gh run cancel "$GITHUB_RUN_ID"` with `actions: write`;
  - `verdict`, with `name: verdict`, `needs: [slow, fails]`, `if: always()`, which exits 1 when any need is not success.

  - **Case A:** one push.
  - **Case B:** two pushes 10 s apart, under `concurrency` with `cancel-in-progress`.
  - **Go** if, in both cases, the cancelled run's `verdict` job runs and posts a check run named `verdict`, from app 15368, with
    conclusion failure. Read it with `gh api repos/{owner}/{repo}/commits/<sha>/check-runs`.
  - **No-go fallback:** a cancelled run posts no verdict. That is still fail-closed under FR-031 and the lane's read. Reword
    Scenario 1.4 from "reads no verdict" to "posts none" at PR 1's gate, and continue.
  - **Blocks** T017. Delete the branch afterwards.
  - **Result: go.** In both cases the cancelled run's `verdict` job ran and posted check run `verdict` (app 15368) with
    conclusion failure.
    - **Case A:** run 48540305700, sha ba5ec407. Jobs: `slow` success, `fails` cancelled, `verdict` failure.
    - **Case B:** B1 was run 48550872310, sha 75b78999, cancelled by B2's concurrency group. Its `verdict` job still ran and
      failed.
    - **Caveat 1, carried into T017:** a job that cancels itself reports `cancelled`, not `failure`. `verdict` must therefore
      fail on any need that is not `success`, not only on `failure`.
    - **Caveat 2, recorded for T022 and the lane:** a cancelled run's `verdict` job still needs a runner. With the org's 20 jobs
      saturated, it sat queued for about 28 min, so the required check can read `queued` for tens of minutes before it reads
      `failure`.
    - The branch is deleted, and B2 (run 48550908964) is cancelled.

---

## PR 1, US1 (P1): full runs without serialisation, one verdict, a nightly run

**Goal:** Story 1. **Independent test:** spec US1. **Order:** T004 to T009 as three `[P]` pairs, then T010 to T017 in sequence (they
share `ci.yml`), then T018 to T022.

- [x] **T004 [P] [US1] (test-writer)** `scripts/ci-run-metrics.test.mjs`. Fixtures in `scripts/fixtures/`: run 43754486129's
  `gh run view --json jobs,createdAt,updatedAt,headSha`, and its `ci.yml` at `headSha`. Assert:
  - 16 jobs, critical path 35.9 min, wall-clock 37.6 min and 120.3 runner-minutes (each ±0.05);
  - skipped jobs are not counted;
  - matrix jobs map to their job key;
  - a job cancelled before it started contributes 0.

  **Expected red:** the module is missing.
- [x] **T005 [P] [US1] (infra-engineer)** `scripts/ci-run-metrics.mjs`. The CLI is `node scripts/ci-run-metrics.mjs <run-id>… [--json]`.
  It fetches through `gh`, and reads `needs` from `git show <headSha>:.github/workflows/ci.yml`. **Pair R1.**
- [x] **T006 [P] [US1] (test-writer)** `scripts/ci-verdict.test.mjs`, the full outcome table (SC-012):
  - each of `backend`, `frontend`, `integration-shards`, `integration-shard-coverage`, `e2e-shards` and `e2e-shard-coverage`, crossed
    with {success, failure, cancelled, skipped} and with expected or not;
  - `changes` not succeeding is red: "selection not computed";
  - bucket `backend` expects only `backend`, and bucket `full` expects everything;
  - a job that was not expected but failed is red;
  - the summary reads "not selected: bucket backend" and "no verdict: cancelled", and names each failing job;
  - the line `::notice title=verdict::mode=… not-selected=…`;
  - exit codes;
  - input comes through the `NEEDS_JSON` and `BUCKET` environment variables.

  **Expected red:** the module is missing.
- [x] **T007 [P] [US1] (infra-engineer)** `scripts/ci-verdict.mjs`: a pure `decide()` plus the summary writer. **Pair R2.**
- [x] **T008 [P] [US1] (test-writer)** `scripts/e2e-shard-plan.test.mjs` and `scripts/e2e-durations-refresh.test.mjs`. **Depends on
  T001**: entries are file-level, `[<project>] › <file>`.

  The planner tests:
  - the plan is deterministic, and assigns whole files;
  - every primary test lands in exactly one shard, and each shard is strictly smaller than the full set;
  - on a synthetic set where it is achievable, balance is within 1.15;
  - `seed` is charged once to each shard that holds a `kiosk` or `wall` test, and `cleanup` to every shard;
  - a file with no data is charged the median, and data for a deleted file is ignored;
  - with empty data the result is still a partition;
  - `seed` and `cleanup` are never written to a list;
  - every list line has the form `[<project>] › <file>`.

  The `check` subcommand compares one shard's `pnpm test:e2e --test-list <file> --list` output with that shard's plan. This closes S1's
  silent drop. It must:
  - fail on a **missing** entry (a planned file Playwright did not list), naming it;
  - fail on an **unknown** entry (a primary file Playwright listed that the plan does not hold, or a project other than the planned ones
    plus `seed` and `cleanup`), naming it;
  - fail on an empty listing;
  - pass the good case, with `[seed]` and `[cleanup]` present.

  The `verify` subcommand reports a gap, an overlap, a shard that is not smaller, and a listing that differs from the plan, each as a
  failure, and passes the good case (plan §9.3, items 2 to 5).

  The refresh tests: attempts are summed per `<project> › <file>` across four reports, and the output has sorted keys, two-space JSON,
  a trailing newline, and `source.run` and `source.date`.

  **Expected red:** the modules are missing.
- [x] **T009 [P] [US1] (infra-engineer)** `scripts/e2e-shard-plan.mjs`, `scripts/e2e-durations-refresh.mjs`, and
  `e2e/ci-shards/durations.json`. The data comes from the latest green `develop` full run whose `playwright-report-*-of-4` artifacts are
  still within retention, and its run ID goes into `source.run`. **Verify:** `pnpm exec prettier --check e2e/ci-shards/durations.json`.
  **Pair R3.**
  - **Deviation (1c828be1):** no green `develop` push run still had its `playwright-report-*-of-4` artifacts. The latest,
    43864801931 from 2026-11-16, was past retention. `source.run` is therefore 47693775371, a green PR run from 2026-12-06.
    Until PR 5, every run executes all four shards, so its durations are a full run's. T021's first `develop` push run
    replaces it through `e2e-durations-refresh`.
- [x] **T010 [US1] (test-writer)** `scripts/classify-ci-diff.test.mjs` changes:
  - specs-only gives `bucket=backend`;
  - the wiring cases expect two buckets, with no `none` arm left;
  - a new case asserts that the `backend` job runs `pnpm test:guards` with `if: success() || failure()`.

  **Expected red:** specs-only still gives `none`, and `backend` has no guards step.
- [x] **T011 [US1] (infra-engineer)** Makes T010 pass. D3, F7, FR-004, FR-005.
  - `scripts/classify-ci-diff.sh`: `specs/` joins the backend roots.
  - `ci.yml`, `backend` job: pnpm setup, `setup-node` with `node-version: 22`, and `pnpm install --frozen-lockfile`. Add a `Node guards`
    step after the coverage step. Drop the `none` arms.
  - `.claude/agents/infra-engineer.md` and `infra-reviewer.md`: `changes` now has two buckets, and `backend` runs the guards.
  - `.claude/commands/next-issue.md`: the `bucket=none` exception is removed.

  **Verify:** `AgentBriefClaimTests` and `node-types-alignment`. **Pair R4.**
- [x] **T012 [US1] (test-writer)** A new guard, `scripts/ci-workflow-shape.test.mjs`. It reads `ci.yml` as text, as
  `classify-ci-diff.test.mjs` does, with no new dependency. FR-030a, FR-001, D12, ADR-0028. It asserts:
  - the top-level `permissions:` is exactly `contents: read`;
  - no job grants any write permission except `actions: write`;
  - every `actions/checkout` sets `persist-credentials: false`;
  - there is exactly one `schedule` cron;
  - `workflow_dispatch` is present;
  - `pull_request` has no `branches` or `paths` filter;
  - the concurrency group separates `schedule` runs.

  Each assertion is also run against a mutated copy of the file, to show it can fail. **Expected red:** there is no permissions block, no
  schedule, and credentials are persisted.
- [x] **T013 [US1] (infra-engineer)** `ci.yml`: the permissions block; `persist-credentials: false` on every checkout (`changes` keeps
  `fetch-depth: 0`); `cron: '17 2 * * *'`; the concurrency expression from plan §5.4. **Verify:** no step references the token (F13).
  **Pair R5.**
- [x] **T014 [US1] (test-writer)** Extends `ci-workflow-shape.test.mjs`. This moves plan §9.3 item 1 into the guard suite that always
  runs. It asserts:
  - the step `Run the Playwright e2e suite` runs `pnpm test:e2e --test-list "…"`, with no standalone ` -- `;
  - a step before it runs `node scripts/e2e-shard-plan.mjs` for `matrix.shard`;
  - a step named `Check the shard list against Playwright` runs `node scripts/e2e-shard-plan.mjs check`, sits after the plan step and
    **before** `Boot the Aspire stack (run mode) in the background`, and carries no `if:` and no `continue-on-error` (S1, owner's
    decision);
  - `e2e-shard-coverage` runs `node scripts/e2e-shard-plan.mjs verify`.

  **Expected red:** `ci.yml` still has today's `--shard=` shape.
- [x] **T015 [US1] (infra-engineer)** `ci.yml`, two jobs:
  - `e2e-shards`: a plan step that writes `$RUNNER_TEMP/shard.list`; the required `Check the shard list against Playwright` step before
    the stack boots; and the new run step;
  - `e2e-shard-coverage`: the shell checks are replaced by `verify`.

  The artifact names `playwright-report-N-of-4` are kept. **Depends on** T001 and T009.

  **Verify:** `node scripts/e2e-shard-plan.mjs verify` and `check` are green against the real suite, locally. Three counterfactuals,
  each quoted:
  - remove one file from shard 2's list, and `verify` reports the gap;
  - add a nonexistent `[chromium] › no-such.spec.ts` to shard 2's list. Playwright exits 0 and drops it, and `check` fails naming it as
    missing;
  - drop a planned file from Playwright's view (rename it in a scratch copy), and `check` fails.

  **Pair R6.**
- [x] **T016 [US1] (test-writer)** Extends `ci-workflow-shape.test.mjs`. FR-022, FR-024, FR-028 to FR-030, FR-033, P-R7. It asserts:
  - the four integration and e2e jobs have `needs: [changes]` and nothing else;
  - there is no job named `integration` or `e2e`;
  - the job `verdict` has `name: verdict`, an `if:` that is exactly `always()`, needs exactly `changes` plus the six test jobs and not
    `render-leg-gate`, and receives `toJSON(needs)` through `env:`;
  - every test job has a `cancel-<key>` job, whose `if:` is
    `failure() && needs.<key>.result == 'failure' && github.event_name == 'pull_request' && github.base_ref != 'main'`;
  - the test jobs hold `contents: read` alone, each cancel job holds `actions: write` alone, and the token appears only in the cancel jobs and the verdict's lookups;
  - `render-leg-gate` has `needs: [e2e-shards, changes]`, and its `if:` is `always() && needs.changes.outputs.bucket == 'full'`;
  - no `run:` body contains a `${{ needs.… }}`, `${{ github.event.… }}` or `${{ steps.… }}` expression.

  **Expected red:** today's `needs`, the aggregates, and no verdict job.
- [x] **T017 [US1] (infra-engineer)** Makes T016 pass.
  - **`ci.yml`:**
    - the `verdict` job, with a sparse checkout of `scripts/`, `setup-node` 22, and `node scripts/ci-verdict.mjs`;
    - `GH_TOKEN` with `actions: read`, used only for the commit-range lookup on `push` and `schedule` runs;
    - delete the `integration` and `e2e` aggregate jobs.
  - **Briefs, in the same commit:**
    - `infra-engineer.md` and `infra-reviewer.md`: the job enumeration and the `needs`.
    - `next-issue.md`, the merge read: the `verdict` check must be `SUCCESS` on the head SHA, read with `gh pr checks`. `--admin` is
      never used past a red, missing or pending verdict, and the lane never changes branch protection.
    - `deliver-board.md`: the "full check set" wording.
    - `verify.md`, line 53.

  **Depends on** T003, T007 and T015. **Verify:** `AgentBriefClaimTests`, assertions 4 and 5. **Pair R7.**
- [x] **T018 [US1] (infra-engineer)** Phase 5. Write the results into `specs/506-ci-runs-what-the-diff-reaches/verification.md`.
  **Accepted by the owner on 2026-12-17:** phase 5 counts as passed with the C1 bound provisionally at 12.4 min instead of 8 min, to be re-measured after PR 4 (T051). The 8 min bound stands as the target.
  - (a) Before merging, take the baseline with `ci-run-metrics.mjs` on the latest `develop` push run.
  - (b) The PR's own full run: its metrics, and confirmation that no integration or e2e job starts later than `changes` plus queue time.
  - (c) SC-012 on `throwaway/506-verdict-matrix`. Seed one failure per job class in turn: a unit test, a frontend lint, an integration
    test, an e2e test, a partition-file gap, a shard-list gap, and an unknown entry in one shard's list, which `check` must turn red
    before the stack boots. Add one cancelled run, and one report-only `render-leg-gate` failure, which must leave the verdict green.
  - (e) The spike evidence: T001's and T002's results as recorded above, and T003's.
  - (d) Throwaway PRs C1 and C1′. C1′ must be red. Both must use 3 jobs or fewer, in 8 min or less (SC-003, SC-004). For PR 1 the C1 bound is provisionally 12.4 min (owner, 2026-12-17); re-measure after PR 4.
- [x] **T019 [US1] (infra-reviewer, security-reviewer)** Phase 6.
  - Check the §11 rows that PR 1 touches.
  - Check FR-030a and the cancel token's exposure.
  - Check that no diff-derived `${{ }}` reaches a `run:` body.

  Every finding is resolved or accepted in writing.
- [x] **T019a [US1] (infra-engineer)** The T019 security-review fixes, against the red tests of the previous commit.
  - SR-1: the cancel token moved out of the six test jobs into six `cancel-<key>` jobs that run no repository code; matrix jobs fail fast
    on a selective pull request; the briefs enumerate the new jobs.
  - SR-3: the rule that a PR into `main` merges only on a `verdict` from a full run, recorded in plan.md §18 (no runbook exists).
  - SR-4: the changed-file listing is printed inside a `::stop-commands::` window with a random token.
  - SR-6: the commit-range lookup reads one branch (`--branch "$GITHUB_REF_NAME"`) and prints `unknown` without it.
- [x] **T020 [US1] (orchestrator)** *(done 2026-12-18: #3361 merged as `9d4dce1e` on the owner's go-ahead with a green verdict.)* Phase 7: PR 1 into `develop` (`--base develop`). The body quotes the red output of T004, T006, T008,
  T010, T012, T014 and T016, and the results of T001 to T003. It merges on approval and a green verdict.
- [ ] **T021 [US1] (infra-engineer)** After the merge, read the first `develop` push run and the first nightly run *(push run read 2026-12-18: SC-006 and SC-007 met, `verification.md` (g). The nightly run and Scenario 1.4 are still open)*:
  - SC-006: 16 jobs or fewer, 22 min or less, every job selected;
  - SC-007: slowest e2e shard at most 1.15 × the mean;
  - Scenarios 1.2 and 1.4.

  If SC-007 misses, open a refresh PR with `e2e-durations-refresh.mjs`. Record the results in `verification.md`.
- [x] **T022 [US1] (orchestrator) H1, the required check.** *(done 2026-12-18: `verdict` (app 15368, `strict: false`) required on `develop` and `main`. Only `required_status_checks` changed. Scenario 1.8 observed on #3477. See `verification.md` (h).)*
  - **Only** after PR 1 is merged and the `verdict` check of a `develop` push run has concluded success.
  - **Only** with the user's go-ahead, asked for at that point. The lane never runs this task.
  - For `develop`, then `main`:
    1. Read the protection back.
    2. Apply `required_status_checks: { strict: false, checks: [{ context: "verdict", app_id: 15368 }] }`, leaving everything else
       unchanged (1 review, linear history, conversation resolution, `enforce_admins: false`).
    3. Read it back again, and paste both into `verification.md`.
  - Then Scenario 1.8: a throwaway PR with a red verdict shows `mergeStateStatus: BLOCKED`.

**Checkpoint:** every full run is about 20 min, and one verdict is required on `develop` and `main`.

---

## PR 2, US4 (P2): a red `develop` is seen and stops the lane

- [x] **T023 [US4] (test-writer)** `scripts/ci-develop-status.test.mjs`, using recorded API responses in `scripts/fixtures/`:
  - **green**;
  - attempt 1 failed with no re-run running gives **rerunning**, and exactly one `gh run rerun <id> --failed` reaches a fake runner;
  - a re-run already in progress gives **rerunning** and no second re-run;
  - attempt 2 failed gives **red**, with the failing jobs and the commit range since the last green full run;
  - a run that failed only because `render-leg-gate` failed, while `verdict` succeeded, gives **green**;
  - cancelled runs are skipped;
  - an API error gives **unknown**;
  - the `--json` shape;
  - `--branch` defaults to `develop`.

  **Expected red:** the module is missing.
- [x] **T024 [US4] (infra-engineer)** `scripts/ci-develop-status.mjs`. **Pair R8.**
- [x] **T025 [US4] (infra-engineer)** `.claude/commands/next-issue.md` and `deliver-board.md`.
  - Before every merge, the lane runs `node scripts/ci-develop-status.mjs --json`, and merges only on `green`.
  - On `rerunning` or `unknown` it holds.
  - On `red` it:
    - merges nothing, a fix included;
    - opens, or comments on, the `ci: develop is red` issue;
    - takes no new issue once three PRs are parked;
    - never enrols a fix;
    - delivers a fix a human enrols as far as a parked PR, and a human merges it.

  Also add ADR-0194's red-`develop` paragraph to CLAUDE.md. This is prose with no phase 4a test; `AgentBriefClaimTests` checks it.
  Commit `docs(lane): a red develop stops the lane's merges`.
- [x] **T026 [US4] (infra-engineer)** Phase 5, Scenarios 4.1 to 4.4, on `throwaway/506-red-develop`.
  - Dispatch a full run with a unit test that fails only when `GITHUB_RUN_ATTEMPT == 1`. The command reads `rerunning`, then `green`,
    and both attempts are kept (4.2).
  - Then make the test fail always: `rerunning`, then `red`, naming the failing job and the range (4.1).
  - Walk through the lane's merge step against a parked throwaway PR, with `--branch` pointing at that branch. The result must be no
    merge, and the tracking issue's text printed rather than filed (4.3, 4.4).
  - Record the results in `verification.md`.
- [ ] **T027 [US4] (infra-reviewer, then orchestrator)** Phase 6, then Phase 7 for PR 2.

---

## PR 3, US2 groundwork: the selector, in shadow

**Order:** T028 to T031 as two `[P]` characterisation pairs; T032 and T033; T034 and T035; then T036 to T041 as three `[P]` pairs;
T042 to T048 in sequence.

- [x] **T028 [P] [US2] (test-writer)** Capture before: `node --test scripts/pre-commit.test.mjs`, verbatim and green.
- [x] **T029 [P] [US2] (infra-engineer)** Create `scripts/repository-scope.mjs` with `owningProject`, `inFormatScope`,
  `FORMAT_CHECK_SCOPE` and `SOLUTION`, and no third-party imports. `pre-commit.mjs` imports and re-exports them. **Verify:** T028's
  test, unmodified, green. **Characterisation pair C1.** Commit
  `refactor(scripts): the hook's pure scope helpers move into repository-scope.mjs`.
- [x] **T030 [P] [US2] (test-writer)** Capture before: the gate section and exit code of a full local
  `pwsh scripts/coverage-check.ps1 -Configuration Release`, verbatim.
- [x] **T031 [P] [US2] (infra-engineer)**
  - Create `scripts/coverage-thresholds.json`, with the 20 entries.
  - Create `scripts/coverage-gate.mjs`, holding the absent, per-assembly and lost-0.0% checks with today's messages.
  - `coverage-check.ps1` reads the JSON and calls the gate.
  - Add `scripts/coverage-gate.test.mjs`, which pins today's full-mode behaviour on small fixture Cobertura files.

  **Verify:** the same command's gate section is byte-identical to T030's. **Characterisation pair C2.** Commit
  `refactor(ci): coverage thresholds and gate evaluation move out of coverage-check.ps1`.
- [x] **T032 [US2] (test-writer)** Extends `coverage-gate.test.mjs` with scope (FR-018 to FR-021):
  - an in-scope assembly is gated at its threshold;
  - an in-scope assembly that is absent throws (#1142);
  - an out-of-scope assembly, absent or present, reads `not measured on this run (not reached by the diff)` and passes;
  - with no scope, all twenty are gated.

  **Expected red:** the gate has no scope. **Depends on** T031.
- [x] **T033 [US2] (infra-engineer)** Scope in `coverage-gate.mjs`. `coverage-check.ps1 -Selection <file>` runs only
  `dotnet.testProjects`, and passes on `dotnet.coverageScope`. **Verify:** a selection naming two test projects runs exactly those
  (quote the log). **Pair R9.**
- [x] **T034 [US2] (test-writer)** `scripts/ci-select.test.mjs`, the core. It builds throwaway git repositories around a miniature
  tree, and covers:
  - **Modes:** `push`, `schedule`, `workflow_dispatch` and a PR into `main` are full. A PR into `develop` is selective. A stacked PR is
    selected against its merge-base with `develop`.
  - **Diff and ownership:** both sides of a rename or delete; ownership through `owningProject`.
  - **Write order:** the full outputs are written before any computation.
  - **Fail-safe:** every case ported from `classify-ci-diff.test.mjs` (empty diff, all-zero base, empty base on dispatch, unreachable
    base, unreadable head, git crash, non-ASCII path).
  - **R-GLOBAL:** FR-007's list, plus the workflow scripts derived from `ci.yml` and closed over imports. On the real tree it finds
    today's seven.
  - **R-UNKNOWN** names the path. **R-GUARD-ONLY** selects nothing more.
  - **Fallbacks to full:** an invalid name, and an output over 900 KB.
  - **Preconditions:** plan §4.3's on the real tree, plus one mutated fixture per precondition.
  - **`graph --verify-msbuild`**, against a fake runner: equal graphs pass, and one extra reference fails.
  - **CLI:** the local run prints the summary.

  **Expected red:** the module is missing.
- [x] **T035 [US2] (infra-engineer)** `scripts/ci-select.mjs`, the core. **Pair R10.**
- [x] **T036 [P] [US2] (test-writer)** `scripts/ci-select-dotnet.test.mjs`. **Depends on** T002 and T035. It covers:
  - **R-DOTNET** in both graphs. A deleted project's referrers come from the base graph (Scenario 2.8).
  - **R-READERS** finds exactly today's four on the real tree. A fixture reader is caught by each matcher.
  - **R-COVERAGE:** plan §6.3's `inScope` and `added`, including the C2 example, and "a changed test project adds no other assembly".
  - The gated-assembly convention, on the real tree.
  - **R-FIXTURE**, and that Architecture.Tests always runs.
  - The build and format filters, as `.slnf` files written under the temporary directory it is given (`$RUNNER_TEMP` in CI), with an
    absolute path to `SmartSentinelEye.slnx`, and naming only members of the `.slnx` (S2, T002's result).

  **Expected red:** the module is missing.
- [x] **T037 [P] [US2] (infra-engineer)** `scripts/ci-select-dotnet.mjs`. **Pair R11.**
- [x] **T038 [P] [US2] (test-writer)** `scripts/ci-select-integration.test.mjs`. It covers:
  - contexts derived from `src/`;
  - scope `none`, `contexts` or `all`, with three or more contexts giving `all`;
  - folders under `Integration.Tests` that are not contexts give `all`;
  - unit tests, `apps`, `e2e` and the guard-only roots give `none`;
  - the matrix JSON in both shapes (names `1/4` and so on, keys `1-of-4` and so on, or `contexts`);
  - the partition guard on full runs and on any `tests/Integration.Tests/**` change;
  - the FR-016 folder guard, and the namespace guard, on the real tree, plus a misplaced-namespace fixture.

  **Expected red:** the module is missing.
- [x] **T039 [P] [US2] (infra-engineer)** `scripts/ci-select-integration.mjs`. **Pair R12.**
- [x] **T040 [P] [US3] (test-writer)** `scripts/ci-select-frontend.test.mjs`. It covers:
  - each package's owner and dependents, from `workspace:` dependencies at both revisions;
  - `all` on a full run, on a global frontend input, and when all five packages are selected;
  - `selected` filters;
  - the e2e lint leg only on `e2e/**` and `playwright.config.ts` (F18);
  - the Prettier file list, through `inFormatScope`;
  - the e2e trigger, one case per row of FR-015's table, plus the unreachable set and the naming of the trigger, and a Domain-like
    folder outside a known context, which triggers;
  - `legacy_full`, which equals the old classifier's `full` on each of its ported cases.

  **Expected red:** the module is missing.
- [x] **T041 [P] [US3] (infra-engineer)** `scripts/ci-select-frontend.mjs`. **Pair R13.**
- [x] **T042 [US2] (test-writer)** Extends `ci-select.test.mjs`. It covers:
  - the composition and the output contract of plan §4.5: every output, in every mode;
  - golden selections for C1, C1′, C2, C3, C4, C5, C6 and C7, on the real tree;
  - the `--paths-from` dry run;
  - the FR-017 summary.

  **Expected red:** the rules are not composed. **Depends on** T037, T039 and T041.
- [x] **T043 [US2] (infra-engineer)** The composition, in `ci-select.mjs`. **Pair R14.**
- [x] **T044 [US2] (test-writer)** Extends `ci-workflow-shape.test.mjs` and `ci-verdict.test.mjs`:
  - `changes` runs the classifier, which decides, and `ci-select.mjs --mode shadow`;
  - `backend` has the step `Project graph equals MSBuild's`, conditioned on the selector's `mode == 'full'`;
  - the verdict prints a would-be verdict, and names each failed job class that lies outside the would-be selection as "would have
    missed".

  **Expected red:** neither the shadow step nor the would-be verdict exists.
- [x] **T045 [US2] (infra-engineer)** The `ci.yml` wiring, and the shadow output of `ci-verdict.mjs`. **Pair R15.**
- [x] **T046 [US2] (infra-engineer)** Phase 5.
  - PR 3's own run shows the shadow selection and a green cross-check, and the classifier still decides.
  - Replay the 200-PR sample (F2) with `--paths-from`: median and mean jobs, the e2e rate, and the integration rates.
  - Write the results into `verification.md`, labelled as estimates.
- [x] **T047 [US2] (infra-reviewer, then orchestrator)** Phase 6, then Phase 7 for PR 3.
- [x] **T048 [US2] (infra-engineer)** **The shadow window, at least 20 PR runs after PR 3 merges.**
  - For each run, tabulate: the PR, its would-be selection, the job classes that failed, and whether each failure lies inside the
    selection. The gate is **zero exceptions**. Any exception becomes an issue, and is fixed before T049.
  - Also take SC-008's baseline: `ci-run-metrics.mjs` over the last 20 PR runs, giving median jobs and median wall-clock.

**Checkpoint:** the selector is proven on real diffs, and decides nothing yet.

---

## PR 4, US2 (P1) on: .NET and integration selection

- [x] **T049 [US2] (test-writer)** Extends `ci-workflow-shape.test.mjs`:
  - **`changes`:** runs `ci-select.mjs --mode auto`, and `scripts/classify-ci-diff.sh` is gone.
  - **`backend`:**
    - restore and build use `$BUILD_TARGET`, and both `$BUILD_TARGET` and `$FORMAT_TARGET` resolve under `$RUNNER_TEMP` (S2);
    - the `- name: Format check` step is directly followed by the one-line
      `run: dotnet format "$FORMAT_TARGET" --verify-no-changes --no-restore --exclude-diagnostics IDE1006`, and `pre-commit.test.mjs`
      is unchanged;
    - FixtureLogic is conditioned on `fixture_logic`;
    - `coverage-check.ps1` gets `-Selection`.
  - **Integration:**
    - the matrix comes from `fromJSON(needs.changes.outputs.integration_matrix)`, with `if: … integration != 'none'`;
    - the partition guard is conditioned on its output;
    - the slice's listing step and run step keep the literal category clause and `TreatNoTestsAsError`.
  - **Everything else:**
    - the cancel condition is `failure() && needs.changes.outputs.mode == 'selective'`;
    - `frontend` and the e2e jobs are conditioned on `legacy_full`;
    - the verdict reads `selection`, not `bucket`.

  In `ci-verdict.test.mjs`, expectations come from the selection, and the bucket cases are removed. **Expected red:** today's shadow
  `ci.yml`.
- [x] **T050 [US2] (infra-engineer)** Makes T049 pass.
  - `ci.yml`: the switch.
  - `ci-verdict.mjs`: reads the selection.
  - Delete `scripts/classify-ci-diff.sh` and its test. The PR body lists plan §11's case-by-case port.
  - The briefs: `changes`.
  - `next-issue.md`: the bucket wording goes.
  - CLAUDE.md: ADR-0194's stacked-PR and "passed" sentences.

  The `.slnf` files go under `$RUNNER_TEMP`, never the working tree (T002's result).

  **Depends on** T002 and T048. **Verify:** `IntegrationTestSelectionTests` and `pre-commit.test.mjs` are green. **Pair R16.**
- [x] **T051 [US2] (infra-engineer)** Phase 5, through throwaway PRs, each closed afterwards:
  - **C2**, with the spec's seeded faults: inside the selection, red; outside it, green. Then a full `workflow_dispatch` on C2's head,
    which must be red (SC-001, SC-009, SC-010).
  - **SC-011:** C2's selective figures equal the dispatch's, to within 0.1 pp per in-scope assembly.
  - **C1 and C1′:** re-measure.
  - **C5 and C6:** full, with the reason named.
  - **C7:** stacked on C2, it covers C2's changes.
  - **SC-012:** the "not selected" cells.

  Record the results in `verification.md`.
- [x] **T052 [US2] (infra-reviewer, security-reviewer, then orchestrator)** Phase 6.
  - Diff-derived outputs reach a step only through `env:`.
  - Names are validated.
  - The §11 rows hold.

  Then Phase 7 for PR 4.
- [ ] **T053 [US2] (infra-engineer)** *(SC-008 measured 2027-01-01: 13.5 jobs, target missed. SC-013 open until 2027-01-12)* After the merge:
  - **SC-008**, over the first 20 PR runs: a median of 10 jobs or fewer, and the wall-clock median beside T048's baseline.
  - **SC-013**, over 14 days: from the `verdict` notices, every `develop` push run and nightly run is in full mode, with nothing left
    unselected.

  Record the results in `verification.md`.

---

## PR 5, US3 (P2) on: frontend and e2e selection

- [x] **T054 [US3] (test-writer)** Four changes:
  - **`scripts/lint-scope.test.mjs`:** assertion 3 is rewritten as plan §11 describes. The root-script steps' `if:` admits
    `frontend == 'all'`. The selector sets `all` on every full run. No selective step re-spells the apps filter. A selective lint of e2e
    files chains `lint:e2e`.
  - **`ci-workflow-shape.test.mjs`:** `frontend` is conditioned on `frontend != 'none'`, and the e2e jobs on `e2e == 'true'`.
  - **The same file:** `render-leg-gate`'s `if:` is `always() && needs.changes.outputs.e2e == 'true'`, and `legacy_full` is gone from
    `ci.yml`.
  - **`ci-select-frontend.test.mjs`:** the `legacy_full` cases are removed.

  **Expected red:** `ci.yml` is still gated on `legacy_full`.
- [x] **T055 [US3] (infra-engineer)** `ci.yml`: the `frontend` steps for `all` and for `selected`, the e2e gating, and `render-leg-gate`.
  `legacy_full` is removed from `ci-select-frontend.mjs`. **Pair R17.**
- [x] **T056 [US3] (infra-engineer)** Phase 5, through throwaway PRs:
  - **C3** (SC-005);
  - **C4**: `management-web` alone, one package at a time (SC-002, Scenario 3.1);
  - an **`apps/shared` change** (3.2), and an **e2e spec change** (3.3);
  - a **Domain-only change** with a seeded failing e2e test: the PR is green, and a full dispatch is red (3.4, and SC-010 for e2e);
  - a change to **`LayoutLifecycleHub.cs`**, which triggers e2e (3.5);
  - **cancelled e2e shards:** the verdict is red, and `render-leg-gate` reports unmeasured (3.6).

  Record the results in `verification.md`.
- [x] **T057 [US3] (infra-reviewer, then orchestrator)** Phase 6, then Phase 7 for PR 5.
- [ ] **T058 (infra-engineer)** `verification.md` is complete against SC-001 to SC-014, with every figure and run link. The feature
  issue is updated and closed.

---

## Red/green and characterisation pairs

Each pair is **one commit**. The red output is quoted in the PR body.

| Pair | Red (test-writer) | Green (infra-engineer) | Commit | Expected red |
|---|---|---|---|---|
| R1 | T004 | T005 | `feat(ci): measure a run's jobs, critical path, wall-clock and runner-minutes` | Module missing |
| R2 | T006 | T007 | `feat(ci): one verdict over every job's outcome` | Module missing |
| R3 | T008 | T009 | `feat(ci): duration-balanced e2e shard planner and its data` | Modules missing |
| R4 | T010 | T011 | `ci: a specs-only diff runs the guards, and the node guards run in backend` | Specs-only is `none`; no guards step |
| R5 | T012 | T013 | `ci: least-privilege token, a nightly full run, and no persisted credentials` | No permissions, no schedule |
| R6 | T014 | T015 | `ci: e2e shards run duration-planned test lists, and the shard guard proves them` | `--shard=` shape |
| R7 | T016 | T017 | `ci: nothing waits on backend or frontend, one verdict replaces the aggregates, and a PR run cancels on failure` | Old `needs`, aggregates |
| R8 | T023 | T024 | `feat(ci): one command reads develop's verdict and starts its one re-run` | Module missing |
| C1 | T028 | T029 | `refactor(scripts): the hook's pure scope helpers move into repository-scope.mjs` | Green before and after (characterisation) |
| C2 | T030 | T031 | `refactor(ci): coverage thresholds and gate evaluation move out of coverage-check.ps1` | Gate output byte-identical |
| R9 | T032 | T033 | `feat(ci): the coverage gate takes a scope` | No scope |
| R10 | T034 | T035 | `feat(ci): selector core: graph, ownership, modes and fail-safe` | Module missing |
| R11 | T036 | T037 | `feat(ci): selector .NET and coverage-scope rules` | Module missing |
| R12 | T038 | T039 | `feat(ci): selector integration rules` | Module missing |
| R13 | T040 | T041 | `feat(ci): selector frontend and e2e rules` | Module missing |
| R14 | T042 | T043 | `feat(ci): the selector composes its rules into one output contract` | Not composed |
| R15 | T044 | T045 | `ci: the selector runs in shadow beside the classifier, and full runs cross-check the project graph` | No shadow step |
| R16 | T049 | T050 | `ci: pull requests select .NET test projects and integration contexts` | Shadow `ci.yml` |
| R17 | T054 | T055 | `ci: frontend checks per package and e2e by the trigger set` | `legacy_full` gating |

T025 (`docs(lane): …`) is the only commit without a pair. It is prose, and `AgentBriefClaimTests` guards it.

## Dependencies

- T001 blocks T008 and T015. T002 blocks T036 and T050. T003 blocks T017.
- Each PR depends on the one before it, because `ci.yml` is a contention file. Inside PR 1, R1, R2 and R3 run in parallel; R4 to R7 are
  sequential.
- T022 (H1) needs PR 1 merged and green on `develop`, plus the user's go-ahead.
- PR 2 is merged before PR 4, so that the safety net exists before selection does.
- T048, the shadow window, gates PR 4. T053 follows PR 4. T058 closes the feature.
