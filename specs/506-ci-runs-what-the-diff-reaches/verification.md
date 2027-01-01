# Spec 506 PR 1, verification (T018)

Phase 5 of PR 1 (draft #3361, branch `ci/selective-pipeline`, tip dcd494cb at the phase-6 fixes). Measured with `node scripts/ci-run-metrics.mjs`.
Wall-clock includes queueing: the organisation's 20 shared concurrent jobs were saturated for most of 2026-12-10 and 2026-12-13/14, so
wall-clock figures are not comparable between runs. Critical path and runner-minutes are.

## (a) Baseline

Run **48549834323**, the `develop` push run of 2026-12-10 12:50Z (head 5a8ce77e), the latest completed full `develop` push run.
Run 43864801931, the last green one named in the brief, is a docs-only run (2 jobs), so it is not a full-run baseline.

| Run | Jobs | Critical path | Wall-clock | Runner-minutes |
|---|---|---|---|---|
| 48549834323 (`develop` push, baseline) | 16 | 32.3 min | 119.7 min (queue) | 119.4 |
| 48569244327 (PR 1, #3361, success) | 15 | **19.9 min** | 127.1 min (queue) | 130.1 |

## (b) PR 1's own full run

Run 48569244327 concluded success; its `verdict` check (app 15368) is success.
The job count drops from 16 to 15 because the `integration` and `e2e` aggregates are gone; `verdict` replaces them.
The critical path fell from 32.3 to 19.9 min (-38%). Runner-minutes rose 9% (130.1 against 119.4), within the noise of runner speed
and queueing; the change is not claimed to save runner-minutes, only wall-clock critical path.

Nothing waited on `backend` or `frontend`. `changes` finished at 14:43:04Z, after which the other jobs started as runners freed up
(that is queue time, not a dependency):

- `e2e` shard 4/4 started 15:06:46, before `backend` finished (15:18:36);
- `integration` shard 1/4 started 14:59:36;
- `e2e` shard 1/4 started 15:13:42, before `backend` finished.

The `render leg gate` and `verdict` jobs started at 16:40Z, 70 minutes after the shards finished (15:32Z): a needs-only job still takes a
runner, so it queued behind other work (the S3 caveat 2 below).

## (c) SC-012 verdict matrix

Every case is a `workflow_dispatch` run on a throwaway branch `throwaway/506-vm-<class>`, cut from `ci/selective-pipeline` with one seeded
commit. Dispatch runs are `full` mode and do not run the PR-only "cancel the run on a failure" step, so every job runs to its own end.
The `verdict` conclusion is read from `commits/<sha>/check-runs`, app 15368; the summary line is the
`::notice title=verdict::` annotation. The step-summary lines (`- <job>: failure`) are not exposed by the API.

Each seeded commit also cherry-picks 5a8ce77e, the `Microsoft.Bcl.Cryptography` pin (see Findings 1), so that the seeded failure is
the only one.

| Class | Seed | Run | Failed jobs (observed) | Expected verdict | Observed `verdict` |
|---|---|---|---|---|---|
| unit test | failing `[Fact]` in `Shared.Kernel.Tests` | 49095407274 | `backend` only | red | failure; `mode=full not-selected=none` |
| frontend lint | `debugger;` and an unused constant in `management-web/src` | 49152638128 | `frontend` (plus an unrelated e2e flake, Finding 2) | red | failure |
| integration test | `Assert.Fail` in `SystemVariableLifecycleIntegrationTests` | 49133102665 | `integration (1/4)` only | red | failure |
| e2e test | failing spec `e2e/seeded-failure.spec.ts` | 49132745038 | `e2e (4/4)` only | red | failure |
| partition-file gap | first entry removed from `shard-1.filter` | 49095414861 | `integration shard coverage guard` only | red | failure |
| shard-list gap | last line of `shard-2.list` removed in the coverage guard | 49115593891 | `e2e shard coverage guard` (plus an unrelated e2e flake, Finding 2) | red | failure |
| unknown entry in one shard's list | bogus `[chromium] › no-such-seeded.spec.ts` appended to shard 2's list | 49117125869 | `e2e (2/4)` at step `Check the shard list against Playwright`; `Boot the Aspire stack` skipped | red, before the stack boots | failure; the check failed before the boot |
| cancelled | clean branch; run cancelled through the API while e2e and integration jobs ran | 49212424277 | all selected jobs `cancelled` | red | failure (`verdict` ran in the cancelled run, as S3 found) |
| report-only `render-leg-gate` failure | `exit 1` step added to `render-leg-gate` | 49152651602 (failed jobs re-run once) | `render leg gate` failure only | **green** | **success** (check run 151270535951); the run reads failure, the verdict does not |

The unknown-entry row is the one the owner asked for: `check` turned the job red before the stack booted, on the same SHA where the other
three shards ran their lists and passed.

### Runs that did not isolate a class, recorded so they are not read as passes

- 48595949961, 48595975061 and 48595992188 (first attempts at unit, partition and shard-gap) failed on **every** .NET job. The branch lacked
  `develop`'s pin of `Microsoft.Bcl.Cryptography` to 10.0.16, so NuGet audit (`NU1903`, warnings as errors) failed each restore. The
  `verdict` was correctly red in all three, but they prove nothing about isolation. They were replaced by the rows above.
- 49152651602's first attempt: `verdict` was red, because `e2e (1/4)` failed in `playwright install --with-deps` (apt exit 100) and
  `e2e (2/4)` failed on a flaky spec. The failed jobs were re-run (`gh run rerun --failed`), after which `verdict` was success with
  `render leg gate` failure, the row above.
- 49169121149 and 49201555287 were meant to be cancelled runs. The cancel never took effect (the second: `gh run cancel` died on a
  connection reset), so both ran to success. Their `verdict` was success because nothing was cancelled. 49212424277, cancelled through
  `POST .../actions/runs/<id>/cancel`, is the valid case.

### Which seeds went through local hooks

All seeded commits were created locally with the pre-commit hook (SDK from `~/.dotnet`, 10.0.405). The Contents-API route allowed for a
seed that a hook would refuse was **not needed**: the lint seed passed the hook. No seeded commit bypassed a hook, and none used `--no-verify`.

## (d) Throwaway PRs C1 and C1'

A PR against `develop` cannot measure these while PR 1 is unmerged and `develop` has moved: the base is `develop`'s tip, so the diff is
PR 1's 32 changed files and `changes` correctly says `full` (runs 49217145184 and 49217149648 ran 15 jobs, each cancelled after a
failure, and are discarded). C1 and C1' were therefore stacked on a throwaway base `throwaway/506-base` (`ci/selective-pipeline` plus the
5a8ce77e pin), where the diff is the seeded files alone.

| PR | Diff | Run | Jobs | Critical path | Runner-min | Verdict | Target |
|---|---|---|---|---|---|---|---|
| C1 #3416 | `docs/adr/` and `.claude/agents/` (2 files) | 49229285695 | 3 (`changes`, `backend`, `verdict`) | **12.4 min** | 12.4 | success (green) | <= 3 jobs: met. <= 8 min: **not met** |
| C1' #3417 | quickstart with a retired seeded password (1 file) | 49229284457 | 3 | 7.5 min | 7.5 | failure (red) | <= 3 jobs and <= 8 min: met; red: met |

C1' failed at the step `Unit + architecture tests + coverage gate`, the step that holds `RetiredSeededPasswordTests`; the run stopped
there and the PR-only cancel step fired. The job log could not be fetched (connection reset), so the failing test is inferred from the
step and the seed, not read.

**SC-003 and SC-004 belong to PR 1's checkpoint only for the job count.** The 8-minute bound cannot hold in PR 1: the `backend` job
builds and tests the whole solution, 12.2 min on C1. The plan (§ verification table) expects 5-6 min only after the `.slnf` selection of
PR 3 to 5 (spike S2: an Architecture.Tests-only filter takes about 105 s), and says "PR 1 (3 jobs already), re-measured after PR 4".
C1' met 8 min only because it failed early. The SC-003 time bound is therefore recorded as **not yet met, due at PR 4**, not as passed.

**Owner decision, 2026-12-17:** phase 5 counts as passed, with the C1 bound provisionally at **12.4 min instead of 8 min**. The 8 min bound
is re-measured after PR 4 (T051) and stays the target until then.

## (f) A cancel job fires on a selective failure (SR-1, 2026-12-18)

The run-cancel token now lives in six `cancel-<job>` jobs (T019a), so this was observed on a real run, not inferred from the shape tests.

**Setup:** throwaway draft PR #3476, based on `ci/selective-pipeline` at `81211a7c`. It changed one `.claude/agents/` brief. The PR was closed and its branch deleted afterwards.

**Run 50260673998** (head `5894b99b`, run conclusion `cancelled`):

| Job | Conclusion | Time (UTC) |
|---|---|---|
| `changes` | success: `bucket=backend: only backend-readable paths changed … running backend only.` | 08:52:19–08:52:31 |
| `backend` | failure: `AgentBriefClaimTests.Every_brief_that_enumerates_the_CI_jobs_names_exactly_the_jobs_that_exist`, `Failed: 1, Passed: 3315` | 08:52:37–09:00:23 |
| `cancel the run after backend failed` | cancelled. It printed `##[error]backend failed`, then `gh run cancel` cancelled the run, itself included | 09:00:30–09:00:33 |
| `verdict` | failure: `FAILED_JOBS: backend`, `mode=selective not-selected=frontend,integration-shards,integration-shard-coverage,e2e-shards,e2e-shard-coverage` | 09:00:37–09:00:49 |
| the other five cancel jobs, and the jobs outside the bucket | skipped | — |

**What this shows:**
- The cancel job starts about 7 s after its job fails.
- It needs no checkout.
- `verdict` still runs after the cancel, and names the failed job.

**On a green run** (run 50103384725 at `df6216d0`, `mode=full`), all six cancel jobs read `skipped`.

**Not covered here:** a matrix shard failing with `fail-fast` on a PR. That path cancels the sibling shards before the cancel job runs. It is pinned by `theMatrixJobsFailFastOnlyOnASelectivePullRequest`, but has not been observed on a run.

## (g) After the merge: the first `develop` push run (T021, part 1)

PR 1 (#3361) merged at 2026-12-18T10:27:19Z as `9d4dce1e`, with the owner's go-ahead.

**Run 50276084371** (push, `9d4dce1e`): conclusion success.
- `changes`: `bucket=full: event=push is not a pull request -- running everything.`
- `verdict`: `mode=full not-selected=none`, success.
- `ci-run-metrics.mjs`: **15 jobs, critical path 21.7 min**, wall-clock 22.1 min, 139.8 runner-minutes.
- The six `cancel-*` jobs read `skipped`.

| Check | Target | Observed | Result |
|---|---|---|---|
| SC-006 jobs | ≤ 16, every job selected | 15, `not-selected=none` | met |
| SC-006 time | ≤ 22 min | critical path 21.7 min (wall-clock 22.1 min, including queue) | met |
| SC-007 | slowest e2e shard ≤ 1.15 × mean | shards 17.7 / 20.8 / 19.7 / 21.4 min; mean 19.9; slowest 1.08 × mean | met |

**Still open in T021:**
- the first nightly run (Scenario 1.2, cron `17 2 * * *`);
- a superseded `develop` run whose `verdict` names the commit range (Scenario 1.4).

## (h) The required check (T022, 2026-12-18)

**The owner gave the go-ahead after (g).**

**What was changed.** `PUT /repos/{owner}/{repo}/branches/{branch}/protection`, for `develop` and then `main`. Every setting except `required_status_checks` was copied from the protection as read back:
- `enforce_admins: false`;
- 1 approving review, with `dismiss_stale_reviews: true`;
- `required_linear_history: true`;
- `required_conversation_resolution: true`;
- force pushes, deletions and branch creation blocking all off;
- `lock_branch: false`, `allow_fork_syncing: false`, no restrictions.

**Before and after.** The full documents were read back before and after, and compared key by key with the `url` fields removed. Exactly one key differs on each branch:

```
develop  required_status_checks: null -> {"strict": false, "contexts": ["verdict"], "checks": [{"context": "verdict", "app_id": 15368}]}
main     required_status_checks: null -> {"strict": false, "contexts": ["verdict"], "checks": [{"context": "verdict", "app_id": 15368}]}
```

App 15368 is `github-actions`. That is the app that posts `verdict` on `9d4dce1e`, where it concluded success.

**Scenario 1.8.** Throwaway draft PR #3477 into `develop`, head `0ce24379`, run 50281047105. It changed one `.claude/agents/` brief, so `backend` failed and `cancel-backend` cancelled the run. Read back afterwards:

```
required: verdict FAILURE                      (statusCheckRollup, isRequired: true)
mergeStateStatus=BLOCKED mergeable=MERGEABLE reviewDecision=REVIEW_REQUIRED rollup=FAILURE
```

The missing review also blocks this PR, so `BLOCKED` alone is overdetermined. The required, failing `verdict` is the part this scenario proves. PR #3477 was closed and its branch deleted.

**Earlier the same day,** with the owner's go-ahead, the repository's default workflow token was changed from `write` to `read` (security review SR-2). It was read back as `read`, and `can_approve_pull_request_reviews` stayed `false`.

## PR 2: `develop`'s verdict and its one re-run (T026, 2026-12-29)

`ci-develop-status.mjs` ran against real runs on GitHub:

| Run | Answer |
|---|---|
| `develop` itself | `green` |
| 49152651602, failed only on the report-only render-leg gate | `green` |
| 52412886212, a throwaway branch whose first attempt fails | `rerunning` (the command started attempt 2), then `green` |
| 52415605783, the same branch failing on every attempt | `rerunning`, then `red` |

Not proven: no lane run has met a red `develop` yet.

## Findings (did not behave as the spec says, or needs a decision)

1. **`ci/selective-pipeline` lacks `develop`'s `Microsoft.Bcl.Cryptography` pin (5a8ce77e).** A `workflow_dispatch` or push run of the
   branch itself failed every .NET restore with `NU1903`. PR runs passed because they build the merge ref with current `develop`.
   Resolved: the branch has since been rebased onto `develop`, so it carries the pin.
2. **A flaky e2e spec**: `rule-switches-a-wall.spec.ts` (shard 2) failed with a strict-mode violation (`getByRole('button', { name: /new wall/i })`
   resolved to 2 elements) in 3 of 8 dispatch runs (49115593891, 49152638128, 49152651602) and passed in the others, including PR run
   48569244327. One shard also failed in `playwright install --with-deps` (apt exit 100). Neither relates to this change, but the first is a
   flake on the new duration-balanced shards that a later reader will meet.
3. **`verdict` posts late, not wrongly.** In a saturated org the `verdict` job queued for up to 70 minutes after the last shard.
   This is spike S3's caveat 2, observed again: until it runs, the required check reads `queued`.
4. **The classifier's diff base is the PR base.** A stacked or long-lived PR whose base has moved is classified over everything between its
   base and head, not over its own change.

## Not proven here

- SC-001, SC-002, SC-005, SC-008 to SC-011, SC-013 and SC-014 need the selection stories (PR 3 to 5) and the first 14 `develop` days.
- SC-006 and SC-007 (first `develop` push and nightly run after merge) are T021.
- The seeded fault classes were run in `full` mode only. "A job the bucket did not select is green" is covered by the golden tests of
  `ci-verdict.mjs`, not by a live run in PR 1, because PR 1 has no selection.
- The `verdict` step summary text was not read from GitHub; the notice annotation was.
- Branch protection is unchanged (T022 is the user's).

## PR 3: the selector, before it decides anything (T046)

**The selector agrees with MSBuild.** `node scripts/ci-select.mjs graph --verify-msbuild` compared 75 projects, 0 differ (24 s on 4 cores).
A selection takes 0.2 s.

**The coverage gate prints what it printed.** `coverage-gate.mjs` on the `Cobertura.xml` of a full run gives the 23 lines the old
`coverage-check.ps1` gave on that run, byte for byte. A run with `-Selection` for a CameraCatalog Domain change ran 9 test projects and
gave the same two figures as the full run: Application 99.8%, Domain 96.8% (SC-011, locally; not yet on PR C2).

**Replay (estimates, from `--paths-from` against today's tree):**

| Sample | Full | E2E runs | Integration: none / contexts / all | Jobs, median | Jobs, mean |
|---|---|---|---|---|---|
| PRs merged as #2943 to #3284 (202) | 11.4% | 69.8% | 34.7% / 21.8% / 43.6% | 10 | 9.9 |
| The 200 PRs merged last (2026-12-29) | 7.5% | 79.0% | 35.5% / 24.0% / 40.5% | 10 | 10.5 |

**What the phase 6 review found, all fixed in PR 3:** frontend tests that read C# files, or the sources of every app, were not selected;
tests of single contexts in `ServiceDefaults/` were left out of a context run; the graph came from the PR head instead of the merge CI
builds; the shadow report counted a failure in a partly selected job as found.

**For the owner to know, not changed:** risk R2 says contexts affect each other only through `Shared.Contracts`. The integration tests are
wider: the Automation folder drives LayoutComposition and SystemVariables, and `EventReachesItsEffectsTests` is not selected by a
SystemVariables Application change, which also skips e2e. A break there shows on `develop`, not on the PR.

**One change to the plan's data flow.** `verdict` puts `toJSON(needs)` into one environment variable, and Linux ends a variable at
128 KiB. `selection` is therefore not an output of `changes`; only `mode` and the small `shadow` are. PR 4 has to hand the selection
to `backend` another way, or compute it there again.

### The shadow window (T048, 2026-12-29)

The first 21 PR runs after PR 3 merged. "Would select" is what `verdict` received as the shadow selection; "(part)" means that
only some of that job's suites would run.

| PR | Run | Mode | Would select | Jobs that failed | Outside the selection |
|---|---|---|---|---|---|
| #3741 | 52434360049 | full | backend, frontend, integration-shards, integration-shard-coverage, e2e-shards, e2e-shard-coverage | none | none |
| #3747 | 52438454326 | selective | backend (part), integration-shards (part), integration-shard-coverage | none | none |
| #3748 | 52440277698 | selective | backend (part), integration-shards (part) | none | none |
| #3749 | 52440284435 | selective | backend (part), integration-shards (part) | none | none |
| #3750 | 52440734175 | selective | backend (part), frontend (part), e2e-shards, e2e-shard-coverage | none | none |
| #3751 | 52441502854 | selective | backend (part), integration-shards (part) | none | none |
| #3752 | 52442188997 | selective | backend (part), frontend (part), e2e-shards, e2e-shard-coverage | none | none |
| #3753 | 52443733538 | selective | backend (part), integration-shards (part), integration-shard-coverage, e2e-shards, e2e-shard-coverage | none | none |
| #3754 | 52443874803 | selective | backend (part), frontend (part), e2e-shards, e2e-shard-coverage | none | none |
| #3755 | 52446524987 | selective | backend (part), frontend, e2e-shards, e2e-shard-coverage | none | none |
| #3756 | 52448563301 | selective | backend (part), integration-shards, integration-shard-coverage, e2e-shards, e2e-shard-coverage | none | none |
| #3757 | 52449736456 | selective | backend (part), frontend, e2e-shards, e2e-shard-coverage | none | none |
| #3741 | 52450714997 | full | backend, frontend, integration-shards, integration-shard-coverage, e2e-shards, e2e-shard-coverage | none | none |
| #3757 | 52452036357 | selective | backend (part), frontend, e2e-shards, e2e-shard-coverage | none | none |
| #3758 | 52453877017 | selective | backend (part), frontend, e2e-shards, e2e-shard-coverage | none | none |
| #3759 | 52454291997 | selective | backend (part), integration-shards, integration-shard-coverage, e2e-shards, e2e-shard-coverage | none | none |
| #3760 | 52455152675 | selective | backend (part), frontend (part), e2e-shards, e2e-shard-coverage | none | none |
| #3761 | 52456204334 | selective | backend (part), frontend (part), e2e-shards, e2e-shard-coverage | none | none |
| #3741 | 52456217722 | full | backend, frontend, integration-shards, integration-shard-coverage, e2e-shards, e2e-shard-coverage | none | none |
| #3762 | 52457255272 | selective | backend (part), frontend (part), e2e-shards, e2e-shard-coverage | none | none |
| #3763 | 52458151383 | selective | backend (part), integration-shards, integration-shard-coverage | none | none |

**Exceptions: none. No job failed in any of the 21 runs**, so the gate is met, but the window never tested it: it cannot show that a
failure would have been caught. That proof has to come from T051's seeded faults (C2). One e2e test needed a retry in run 52449736456;
its job is inside that run's selection.

**SC-008's baseline**, from `ci-run-metrics.mjs` over the same 21 runs: median 15 jobs, median wall-clock 21.3 min (13.1 to 33.3), median
99.4 runner-minutes.

## (e) Spike evidence (T001 to T003)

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


### T015 counterfactuals (plan from the real suite)

```
# T015 counterfactuals (plan from the real suite; plan files in /private/tmp/claude-502/s/913320375710/scratchpad/e2e/rt/plan; scripts from worktree 79400b6e)

## 1. shard 2 loses one file -> verify must report the gap
removed line: [chromium] › audit.spec.ts
$ node scripts/e2e-shard-plan.mjs verify --full /private/tmp/claude-502/s/913320375710/scratchpad/e2e/rt/full.listing --shard /private/tmp/claude-502/s/913320375710/scratchpad/e2e/rt/plan/shard-1.list:/private/tmp/claude-502/s/913320375710/scratchpad/e2e/rt/shard-1.listing --shard /var/folders/47/wljbhvs910nfdqpqrl5p4d340000gp/T/tmp.uvI0ypply5/shard-2.cf1.list:/private/tmp/claude-502/s/913320375710/scratchpad/e2e/rt/shard-2.listing --shard /private/tmp/claude-502/s/913320375710/scratchpad/e2e/rt/plan/shard-3.list:/private/tmp/claude-502/s/913320375710/scratchpad/e2e/rt/shard-3.listing --shard /private/tmp/claude-502/s/913320375710/scratchpad/e2e/rt/plan/shard-4.list:/private/tmp/claude-502/s/913320375710/scratchpad/e2e/rt/shard-4.listing
shard 2: unknown to the plan: [chromium] › audit.spec.ts
gap: [chromium] › audit.spec.ts is in no shard
exit=1

## 2. nonexistent entry in shard 2 -> Playwright exits 0, check fails
$ pnpm exec playwright test --test-list shard-2.cf2.list --list > shard-2.cf2.listing
playwright exit=0
  [cleanup] › support/retire-e2e-cameras.teardown.ts:61:8 › retire the cameras this run registered
Total: 58 tests in 15 files
$ node scripts/e2e-shard-plan.mjs check --plan /var/folders/47/wljbhvs910nfdqpqrl5p4d340000gp/T/tmp.uvI0ypply5/shard-2.cf2.list --listing /var/folders/47/wljbhvs910nfdqpqrl5p4d340000gp/T/tmp.uvI0ypply5/shard-2.cf2.listing
missing from the listing: [chromium] › no-such.spec.ts
exit=1

## 3. a planned file renamed in a scratch copy of the suite -> check fails
renamed e2e/audit.spec.ts -> e2e/renamed-audit.spec.ts (scratch copy /var/folders/47/wljbhvs910nfdqpqrl5p4d340000gp/T/tmp.uvI0ypply5)
$ (cd scratch && pnpm exec playwright test --test-list /private/tmp/claude-502/s/913320375710/scratchpad/e2e/rt/plan/shard-2.list --list > shard-2.cf3.listing)
playwright exit=0
$ node scripts/e2e-shard-plan.mjs check --plan /private/tmp/claude-502/s/913320375710/scratchpad/e2e/rt/plan/shard-2.list --listing /var/folders/47/wljbhvs910nfdqpqrl5p4d340000gp/T/tmp.uvI0ypply5/shard-2.cf3.listing
missing from the listing: [chromium] › audit.spec.ts
exit=1
```

## PR 4: what the two reviews changed (2026-12-29)

- **The base is named in full** (`refs/remotes/origin/develop`), so nothing else with that short name can shorten the diff.
- **Heads of `hotfix/*` and `release/*` are full runs.** Their commits also go to `main`, and the verdict belongs to the commit.
  SR-3 stays for every other branch that is retargeted.
- **A helper in a context's test folder selects the whole suite.** `Identity/RealmProbe.cs` and
  `AuditObservability/AuditQueueProbe.cs` serve tests of other contexts.
- **`ApiGateway`, `Fixtures` and `Messaging` run beside every context**, as `ServiceDefaults` already did. They test endpoints
  and logs of single contexts.
- **A project that takes files from outside its folder, or a solution entry without a project, gives a full run.**
- `fixture_logic` is no output of `changes` any more; only `backend` uses it.

The first selective run on GitHub is the first pull request after this one. T051 follows then.

## The first selective run on GitHub (2026-12-30, #3778)

A pull request that changes `apps/shared` and two documents. Run at head `184596e21`:

| Job | What it did |
|---|---|
| `changes` | `mode=selective` |
| `backend` | 5 min 48 s; six test projects (3494 architecture tests among them), 20 coverage entries "not measured on this run (not reached by the diff)" |
| `integration-shards` and its coverage guard | skipped |
| `frontend`, `e2e-shards` | as on a full run; their selection comes with PR 5 |
| `verdict` | green |

From the push to the verdict it took 22 minutes. The run on `develop` that started beside it shared its runners.

## The first pull requests after PR 5 (2026-12-30)

Start of the run to its end, first attempts, all green. Full runs just before: 41 min 56 s (#3777) and 27 min 5 s (#3779).

| Pull request | Reaches | Not run | Wall clock |
|---|---|---|---|
| #3780 | `apps/shared`, one hook | integration | 15 min 3 s |
| #3781 | three frontend packages | integration | 15 min 38 s |
| #3782 | frontend tests only | integration | 12 min 44 s |
| #3783 | four backend modules and two agent briefs | frontend | 13 min 35 s |
| #3784 | `ServiceDefaults`, so every context | frontend | 18 min 57 s |
| #3785 | one integration test and its fixture | frontend, e2e | 14 min 49 s |

- **SC-005** (15 jobs or fewer, 22 min or less) holds for #3783 and #3784, the two backend changes that reach e2e.
- **The slowest shard now sets the time**, not the backend job: 10 to 15 min for e2e, 11 to 14 min for integration shard 1.
- **`develop` stayed green.** Its full run at `e1bda531c` covers everything up to #3784. The full runs in between were cancelled by
  the next merge.

Six pull requests in one night are not SC-008's sample of 20, and no fault was seeded: T051, T053 and T056 stay open.

## Seeded faults on GitHub (T051 and T056, 2026-12-30)

Twelve throwaway branches from `develop` at `5c6332ba8`, one of them stacked on another. Each had a draft pull
request (#3787 to #3798) that was closed after its run was read. Figures come from `ci-run-metrics.mjs`; on a cancelled run its job
count includes the cancel jobs.

| Pull request | Change | Run | Jobs | Critical path | Runner-min | Verdict |
|---|---|---|---|---|---|---|
| #3787 (C2) | a fault in `CameraName`, seen only by another context and by e2e | 52700838957 | 4 | 9.6 min | 16.7 | green |
| same commit, `workflow_dispatch` | full run | 52700864248 | 15 | 36.3 min | 129.5 | **red** |
| #3788 | failing unit test in `CameraCatalog.Domain.Tests` | 52700845805 | 4 | 7.2 min | 7.2 | **red** |
| #3789 (C1) | one document, one agent brief | 52700853076 | 3 | 7.8 min | 7.8 | green |
| #3790 (C1′) | quickstart with a retired seeded password | 52700859829 | 4 | 4.3 min | 4.4 | **red** |
| #3791 (C6) | unknown root file; run cancelled through the API | 52700866862 | full | cancelled | 7.9 | **red** |
| #3792 | failing integration test in `CameraCatalog` | 52706274419 | 7 | 7.8 min | 17.3 | **red** |
| #3793 | failing `management-web` test | 52706283764 | 13 | 4.9 min | 27.5 | **red** |
| #3794 (3.3) | failing e2e test | 52706292339 | 11 | 12.4 min | 52.9 | **red** |
| #3795 (C4, 3.1) | `management-web` alone | 52706296962 | 10 | 13.8 min | 60.1 | green |
| #3796 (C7) | one document, stacked on #3787 | 52708577087 | 4 | 9.3 min | 17.9 | green |
| #3797 (3.5) | `LayoutLifecycleHub.cs` | 52708583992 | 10 | 12.3 min | 64.8 | green |
| #3798 (C5) | `Directory.Packages.props`; run cancelled through the API | 52708590837 | full | cancelled | 1.7 | **red** |

- **SC-009 holds.** The log of each run with a failing test names the seeded test.
- **SC-010 holds for integration and e2e (3.4).** The full run failed in `ProvisionStreamIntegrationTests` (1 of 379) and in six tests
  of `camera-detail.spec.ts`, three attempts each. Nothing else failed. Those retries are why shard 3 took 36 min.
- **SC-001, SC-002 and SC-003 hold**: 4 jobs in 9.6 min, 10 jobs in 13.8 min, 3 jobs in 7.8 min. SC-003 replaces the provisional
  bound of 12.4 min, and is 0.2 min inside its limit of 8.
- **SC-005** holds again for #3797.
- **SC-011 holds.** Selective and full run agree: `CameraCatalog.Application` 99.8%, `CameraCatalog.Domain` 96.9%.
- **SC-012, "not selected":** the green verdicts above name the frontend, the integration shards or the e2e shards as not selected.
- **C7:** #3796 adds one document and ran the same jobs as #3787, with the same two coverage figures.
- **3.2:** #3780 above is the `apps/shared` change.
- **3.6:** both cancelled runs had their e2e shards cancelled and a red verdict; the render-leg job still ran.

What this does not show:

- **The outside fault is in production code, not in a failing test.** A changed test file selects its own project, so the failing
  `Automation` tests the spec asks for would have been selected. A unit test that fails outside the selection was therefore not seen.
- **Two texts were read locally, not on GitHub**, because the API does not return step summaries: the reason for a full run
  ("Directory.Packages.props is read by every job", "unknown-root-file.txt has no known owner") and the render leg's "unmeasured:
  e2e-shards cancelled, no figure was taken". The runs themselves show `mode=full` and `E2E_RESULT: cancelled`.

T053 stays open: SC-008 needs 20 pull requests and SC-013 needs 14 days.

### The typical pull request (SC-008, T053, 2027-01-01)

`ci-run-metrics.mjs` over the first 20 PR runs that ran to an end after PR 4 had merged. Cancelled runs and the throwaway pull
requests of T051 and T056 are left out.

| Median | Before (T048) | Now | Target |
|---|---|---|---|
| Jobs | 15 | 13.5 | at most 10, **missed** |
| Wall-clock | 21.3 min | 14.4 min | none |
| Runner-minutes | 99.4 | 93.0 | none |

| Jobs | Runs |
|---|---|
| 3 | 52670406041, 52760028661, 52767533476 |
| 8 | 52663906059 |
| 10 | 52641556586, 52652782566, 52655024982, 52657307041 |
| 12 to 14 | 52991487690, 52659084763, 52661162211 |
| 15 | 52648710038, 52809724962, 52856514647, 53002533222, 53008243178, 53015185447, 53047201104, 53052727308, 53070291724 |

Nine runs had all 15 jobs. Six of them belong to two pull requests (#3806, #3807) that changed `Directory.Packages.props` or the
solution, which every job reads. So the sample says as much about those two as about the typical pull request. The target is missed
all the same. Waiting for a runner is not in the critical path but is in the wall-clock: one run took 44.9 min for a path of 14.2 min.

SC-013 stays open until 2027-01-12. The ten nightly runs since 2026-12-22 are all green.
