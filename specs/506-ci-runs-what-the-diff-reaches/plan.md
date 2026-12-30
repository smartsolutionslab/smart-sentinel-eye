# Plan 506: A pull request runs what its diff reaches; develop runs everything

Spec: [spec.md](./spec.md). Tasks: [tasks.md](./tasks.md). Decision: ADR-0194 (Accepted 2026-12-10).

**Plan gate passed 2026-12-10.** The owner accepted every §17 default as written and ADR-0194; §17 records the answers. Owner: `infra-engineer`, with `test-writer` first on every commit that
adds behaviour. Reviewers: `infra-reviewer` on every PR, and `security-reviewer` on PR 1 and PR 4, because both change token permissions
or feed diff-derived strings into job steps.

**Phase 4a colour: behaviour-changing → red**, except for two refactors that are **characterisation, observed green**: moving the hook's
pure helpers out of `pre-commit.mjs` (§12, commit 3.1) and moving the coverage thresholds and gate evaluation out of
`coverage-check.ps1` (commit 3.2). Each is its own commit, and its covering tests pass unmodified before and after.

**Latency budget (§IV)**: N/A. CI only. The report-only render-leg figure keeps running on every full run and every run that runs e2e.

---

## 1. Technical context

Everything in the spec's §0 (F1–F11) still holds. Planning added these facts. Each was checked on 2026-12-10.

| # | Fact | Consequence for the plan | Source |
|---|---|---|---|
| F12 | Four unit-test projects read repository files outside their own reference graph. `ServiceDefaults.Tests` reads `src/AppHost/Resources/rabbitmq/dead-letter-policies.json`. `ScenarioSimulator.Tests` reads `src/AppHost/Resources/clips`. `StreamDistribution.Infrastructure.Tests` reads `src/StreamDistribution/Api` and `src/ServiceDefaults` sources. `OverlayDesigner.Domain.Tests` reads its own vector file. Project references alone would not select them for a change to what they read. | §4.4, rule R-READERS: they run on every run. | grep over `tests/*/` for the slnx marker, `.Parent` and `GetParent` |
| F13 | The repository's default workflow token is **write** (`default_workflow_permissions: write`), Actions **may approve PRs**, `ci.yml` has no `permissions:` block, and `actions/checkout` persists the token into `.git/config`. So today every CI job hands a write token to every dependency it installs. | §5.4: least privilege lands in PR 1. The approval setting was switched off on 2026-12-10 (gate 2 item 7; read back `can_approve_pull_request_reviews: false`). | `gh api …/actions/permissions/workflow` |
| F14 | `develop` and `main` are both protected the same way: 1 review, linear history, no required checks, `enforce_admins: false`. `--admin` therefore bypasses everything. | §10.2 | `gh api …/branches/{develop,main}/protection` |
| F15 | `dotnet restore` and `dotnet format --verify-no-changes` accept a solution filter (`.slnf`) over the `.slnx` on the 10.0.4xx band. A seeded whitespace violation in a filtered project exits 2. | §5.2: format and build are scoped by generated filters. **Confirmed on Linux by spike S2 (go)**: see §16. | Local probe, SDK 10.0.405, probe file removed; S2 on `mcr.microsoft.com/dotnet/sdk:10.0.401` |
| F16 | Playwright 1.64 has `--test-list <file>`. Spike S1 (1.64.1) found that it adds the `[seed]` and `[cleanup]` dependency projects by itself, and accepts file-level entries (`[kiosk] › kiosk-identity.spec.ts`). It also found that **an entry naming a test or file that does not exist is dropped silently, with exit 0**. Anchored positional patterns behave the same once more than one is given. | §9.2: the test-list stays, with file-level entries, and a required step compares Playwright's own `--list` with the plan before the stack boots. | playwright.dev `test-cli`, `test-projects`; spike S1 |
| F17 | The node guard suite needs `node_modules` (it imports `eslint`, `prettier` and `@smart-sentinel-eye/shared`) and takes 17 s. A cached `pnpm install` took 7 s in F1. | §5.2: the guards move into `backend`, which runs on every run, for about 30 s. | F1 `frontend` job log |
| F18 | No e2e source imports a workspace package. | §8: a change to an app package triggers e2e but not the e2e lint leg. | grep over `e2e/` and `playwright.config.ts` |
| F19 | `coverage-check.ps1` throws at the first failing test project, so it reports nothing about the projects that come after that one. | No change. A failure is red either way. | `scripts/coverage-check.ps1:113` |

---

## 2. Constitution and ADR check (the gate 2 criterion)

| Rule | How this plan meets it |
|---|---|
| Constitution §Testing: "A failing arch test blocks merge" | Architecture.Tests runs on every run in both modes (§4.4, R-ALWAYS). Once the verdict is the required check, its failure blocks a human merge in GitHub itself (FR-031). |
| §Testing: new behaviour starts red, refactors stay green | Every commit that adds behaviour starts with `test-writer`'s red run, which the PR quotes. The two refactors are characterisation commits (§12). Each commit carries its tests with it, so each one is green on its own. |
| §III: boundaries enforced by NetArchTest; a violating PR cannot merge | Same as the first row. The selector never scopes Architecture.Tests down. |
| §IV latency, §VII dashboards | N/A. The render-leg report keeps running on every full run (FR-033). |
| §V spec-driven; ADR-0037 gates | This plan stops at gate 2. `tasks.md` is not written. |
| ADR-0028: the `pull_request` trigger stays unfiltered | Kept. Stacked PRs are selected against their merge-base with `develop` (§4.2). |
| ADR-0029: required status checks | Restored with one check, `verdict`, which a human applies (§10.2). |
| ADR-0033 / ADR-0065 / ADR-0144 | Amended by ADR-0194, accepted 2026-12-10 with its amend lines. This plan implements the amended text. |
| ADR-0036: no speculative generality | No configuration knobs and no repository variables. The rollback lever is a one-line `--mode full` edit that goes through review (§14). The one transitional output (`legacy_full`) is removed in the commit after the one that adds it (§12, PR 5). |
| ADR-0084: advisory code metrics | No C# is planned. The new `.mjs` scripts keep functions under 30 lines, in the style of `pre-commit.mjs`. |
| ADR-0086: no `Co-Authored-By` | Applies to every commit. |
| ADR-0087: each commit stands alone; rebase-merge | §12 orders the commits so that each one passes `pnpm test:guards` and `dotnet test tests/Architecture.Tests` on its own. |
| ADR-0103: the Aspire fixture, no Testcontainers | Unchanged. A slice job boots the same fixture. |
| ADR-0105: `Ensure.That` | No C# guards are added. |
| ADR-0108: Playwright | Unchanged. Only the shard assignment changes. |
| ADR-0109: `ci.yml` is a contention file | Every PR that touches `ci.yml` is serial. `[P]` applies only to new scripts and their tests, which are disjoint files (§15). |
| ADR-0139 / ADR-0144: phase 4a, autonomous-lane limits | This feature runs in the supervised lane. The lane's own briefs change in the same commits as the behaviour they describe. |
| ADR-0150: failures that appear only under CI load | One re-run before a red `develop` counts (FR-038, §10.1). |
| Spec 218: no build outputs passed between jobs | Kept. Every job builds what it runs (FR-023). |
| Spec 216: `--workspace-concurrency=1` | Kept on full runs and on selective frontend runs (§8). |

No violation needs a Complexity Tracking entry.

---

## 3. Shape

New files. Each script uses Node built-ins only unless stated otherwise, and each has a `node --test` file beside it, which
`test:guards` picks up.

| File | Purpose | Run by |
|---|---|---|
| `scripts/ci-select.mjs` (+ `.test.mjs`) | The selector: graph, ownership, fail-safe, composition and the CLI. Replaces `classify-ci-diff.sh`. | `changes`, plus anyone locally |
| `scripts/ci-select-dotnet.mjs`, `ci-select-integration.mjs`, `ci-select-frontend.mjs` (+ tests) | The rule groups of §4.4 as pure modules, so that they can be built in parallel. The selector imports them, which makes them workflow scripts by derivation (R-GLOBAL). | The selector |
| `scripts/repository-scope.mjs` | The hook's pure helpers (`owningProject`, `inFormatScope`, `FORMAT_CHECK_SCOPE`), moved out so that a job without `node_modules` can use them. `pre-commit.mjs` imports and re-exports them. | Selector, hook |
| `scripts/ci-verdict.mjs` (+ test) | The pure verdict decision plus the summary. | `verdict` |
| `scripts/e2e-shard-plan.mjs` (+ test) | Duration-balanced test lists for the 4 e2e shards. | `e2e-shards`, `e2e-shard-coverage` |
| `e2e/ci-shards/durations.json` | Seconds per spec file and per dependency project, measured from one named full run. | Planner |
| `scripts/e2e-durations-refresh.mjs` (+ test) | Rewrites `durations.json` from a run's `e2e-report.json` artifacts. Run by hand. | A human or the lane, by PR |
| `scripts/coverage-thresholds.json` | The 20 ADR-0065 thresholds, moved out of the `.ps1`, so that one list feeds both the gate and the selector. | Gate, selector |
| `scripts/coverage-gate.mjs` (+ test) | Gate evaluation over the merged Cobertura file: in-scope, absent, lost (0.0%) and not measured. | `coverage-check.ps1` |
| `scripts/ci-develop-status.mjs` (+ test) | FR-039's one command. Also performs FR-038's one re-run. | The lane, humans |
| `scripts/ci-run-metrics.mjs` (+ test) | Jobs, critical path, wall-clock and runner-minutes for one run, as the spec's §Success Criteria defines them. | Measurement (§13) |

Changed: `.github/workflows/ci.yml`, `scripts/coverage-check.ps1`, `scripts/pre-commit.mjs`, `scripts/lint-scope.test.mjs`,
`.claude/agents/infra-engineer.md`, `.claude/agents/infra-reviewer.md`, `.claude/commands/next-issue.md`, `deliver-board.md`,
`verify.md`, ADR-0033/0065/0144 (amend lines), CLAUDE.md (ADR-0194's proposed text, applied in the PR that makes it true).
Deleted: `scripts/classify-ci-diff.sh` and its test, once every case of that test has been ported (§11).

---

## 4. The selector (`scripts/ci-select.mjs`)

### 4.1 Language and place

Node `.mjs`, built-ins only, in `scripts/`. The reasons:

- It sits beside the hook whose ownership rule it reuses.
- `test:guards` runs its tests with no new wiring.
- `changes` needs only `setup-node`, with no SDK and no `pnpm install`. That keeps the gate in front of every job at about 20 s.

Bash, the language of today's classifier, cannot reasonably hold a graph walk. C# would put the .NET SDK on the critical path of every
run.

### 4.2 Inputs and modes

```
node scripts/ci-select.mjs --event <event> --base-ref <ref> --base <sha> --head <sha> --mode auto|shadow|full \
    [--github-output <file>] [--summary <file>] [--json <file>]
node scripts/ci-select.mjs --base origin/develop --head HEAD      # local, prints the summary (FR-017)
node scripts/ci-select.mjs --paths-from <file> --json -           # dry run over a path list against HEAD's graph (§13)
```

- **Full** (FR-001): `push` and `schedule` and `workflow_dispatch` events, a PR whose base ref is `main`, a global input (FR-007), an
  unknown path (FR-008), and every fail-safe case (FR-009). `--mode full` forces it (§14).
- **Selective** (FR-002): any other PR. The compare base is `git merge-base <head> origin/develop`. For a PR into `develop` that equals
  the PR's own merge-base. For a stacked PR it also covers the parent (FR-034, D7). The head is
  `github.event.pull_request.head.sha`, not the merge commit, so the selection is exactly the PR's diff.
- **Shadow** (PR 3 only): the selector computes the selective result, but writes full outputs, so that it decides nothing. The would-be
  selection goes into the summary and into a `shadow` field the verdict reads (§12, PR 3).

### 4.3 Reading the project graph

| Option | Verdict |
|---|---|
| `dotnet msbuild <proj> -getItem:ProjectReference` | Authoritative, but it puts the SDK on the gate of every run (+30–60 s), plus 75 evaluations per revision, and both revisions are needed (FR-010). **Used only as a cross-check on full runs**, where it is off the critical path. |
| The `.slnx` | It lists membership, not references. **Used for one thing only**: every project a generated `.slnf` names must be a member, otherwise the run falls back to full. |
| A checked-in map | This is the second hand-kept list that FR-012 forbids. **Rejected.** |
| **Chosen: the `<ProjectReference Include="…">` text of each `.csproj`**, read at both revisions with `git ls-tree -r --name-only <rev>` and `git cat-file --batch`, with no checkout. | It equals MSBuild's evaluation as long as nothing evaluates differently from the text. A guard keeps that true. |

**The guard that keeps the text true** (in `ci-select.test.mjs`, which runs on every run):

- No `.csproj` contains `<Import`.
- No `ProjectReference` carries a `Condition`, or sits in an `ItemGroup` that carries one.
- No `Include` contains `$(`, `*` or `%(`.
- Every `Include` resolves to a `.csproj` that exists.
- No `Directory.Build.props` or `Directory.Build.targets` contains `ProjectReference`. They are global inputs in any case.
- Every `.csproj` under `src/` and `tests/` is in the `.slnx`.

Each of these is checked against the real tree, and against a fixture that breaks it. The fixture proves the check can fail.

**The cross-check with teeth**: on full runs only, `backend` gets the step *Project graph equals MSBuild's*. It runs
`dotnet msbuild <proj> -getItem:ProjectReference` for every project, four in parallel, which takes about 1 min and is off the critical path
(F1: `backend` takes 14 min against e2e's 19). It compares the result with `ci-select.mjs graph --json`. Any difference fails the run.

### 4.4 Ownership and the rules

Each changed path is taken on both sides of a rename or delete, from `git diff --name-status -M -z`, and maps to one owner (FR-010).
`owningProject` from `repository-scope.mjs` (the hook's rule) finds the nearest `.csproj`, using a directory lister built from
`git ls-tree` for each revision.

| Rule | What it selects | Spec |
|---|---|---|
| R-GLOBAL | Full mode, with the path named as the reason. The list is FR-007's, plus the **workflow scripts, derived and not listed**: every `scripts/…` token in `ci.yml` (comments included, so a mention selects more), closed over relative `import`, `source` and `. $PSScriptRoot` edges, at both revisions. A script `ci.yml` runs therefore cannot be missing from the list. A guard asserts that the derivation finds at least today's seven scripts. | FR-007 |
| R-UNKNOWN | Full mode, with the path named. | FR-008 |
| R-GUARD-ONLY | Nothing beyond R-ALWAYS. | FR-011 |
| R-ALWAYS | Architecture.Tests and the node guards, on every run. | FR-004, FR-005 |
| R-READERS | Every test project whose sources contain `SmartSentinelEye.slnx`, `CallerFilePath`, `GetParent(`, a `DirectoryInfo` `.Parent` walk, or a `"src"`, `"apps"`, `"docs"`, `"deploy"` or `".github"` string literal. It runs on every run in which .NET runs, which is every run. This is derived from the sources on every run, so a new reader is picked up with no list to edit. Today it finds the four in F12. A guard asserts that set, so that a matcher that stops matching fails loudly. | F12, and FR-016's "omission selects more" |
| R-DOTNET | The test projects that reach a changed project through `ProjectReference`s in either graph, plus the changed test projects, plus R-COVERAGE's additions. | FR-012 |
| R-COVERAGE | §6. | FR-018 |
| R-FIXTURE | `Category=FixtureLogic` when `Integration.Tests` is reached or changed. | FR-006 |
| R-INTEGRATION | §7. | FR-013, FR-026 |
| R-FRONTEND | §8. | FR-014 |
| R-E2E | §9.1. | FR-015 |

The nine contexts are read, not listed: they are the directories `src/<X>/` that contain `Domain/`, `Application/`, `Infrastructure/`
and `Api/` projects. Frontend packages and their dependents are read from `apps/*/package.json` (`workspace:` dependencies) at both
revisions.

### 4.5 Output contract

The selector writes the full set of outputs first, as the classifier writes `bucket=full` first, and then overwrites them. Outputs:

| Output | Values | Read by |
|---|---|---|
| `mode` | `full` \| `selective` | `verdict`, the cancel jobs |
| `reason` | Text | Summaries |
| `selection` | Compact JSON. It holds the per-path owners, the test projects, the `.slnf` contents, the coverage scope, the integration scope, the frontend packages, the e2e trigger and, in shadow mode, the shadow result. | `backend`, `frontend`, `verdict` |
| `fixture_logic` | `true` \| `false` | `backend` step `if:` |
| `frontend` | `none` \| `selected` \| `all` | `frontend` job `if:` and its step `if:`s |
| `integration` | `none` \| `contexts` \| `all` | `integration-shards` `if:` |
| `integration_matrix` | `{"slice":[…]}` | `integration-shards` matrix |
| `integration_partition_guard` | `true` \| `false` | `integration-shard-coverage` `if:` |
| `e2e` | `true` \| `false` | `e2e-shards`, `e2e-shard-coverage`, `render-leg-gate` |

**Trust boundary.** Paths in a PR are attacker-chosen strings. Every output reaches a `run:` only through `env:`, never through
`${{ }}` inside a script. Context and package names are validated against `^[A-Za-z][A-Za-z0-9.@/_-]*$`; anything else gives full mode,
with the reason. If the `selection` JSON is larger than 900 KB (the job-output limit is 1 MB), the run falls back to full mode and the
path list is dropped from the output, but kept in the summary.

### 4.6 Fail-safe

Inside the selector, every error (a git failure, an unreadable revision, an empty diff, a parse error, a project missing from the
`.slnx`, an oversized output) gives **full mode with the reason, exit 0**. Only an uncaught crash exits non-zero. In that case `changes`
fails, every job that needs it is skipped, and the verdict is red (FR-009). This keeps the classifier's rule that full is written first.

### 4.7 Tests (`scripts/ci-select.test.mjs`, written first by `test-writer`)

The tests build throwaway git repositories, as `classify-ci-diff.test.mjs` does today, and use a miniature tree with three contexts,
two apps and a fake `.slnx`.

- **Every case of `classify-ci-diff.test.mjs` is ported** with an equal or stronger expectation. §11 has the case-by-case mapping.
- **One test per FR-007 to FR-017 bullet.** Each test names its FR.
- **Scenarios 2.1–2.13 and 3.1–3.5 as table tests**, against the miniature tree.
- **The guards that read the real tree**: §4.3's preconditions; R-READERS finding today's set; the derivation finding the workflow
  scripts; every folder under `tests/Integration.Tests/` being a context or on the whole-suite list (FR-016); every `.cs` file under
  `tests/Integration.Tests/<Context>/` declaring `SmartSentinelEye.Integration.Tests.<Context>` or a child namespace, and no file
  outside that folder declaring it (this is what makes §7's filter equal the folder); and `<Assembly>.Tests` existing and referencing
  `<Assembly>` for all twenty gated assemblies (FR-018).
- **Golden selections for the procedure's PRs C1 to C7**, on the real tree. The PR quotes these, and §13 compares them with the real
  runs.

---

## 5. Job layout

### 5.1 Before (today, `ci.yml`; F1)

| Job | needs | Runs when | Matrix |
|---|---|---|---|
| `changes` | — | always | — |
| `backend` | changes | bucket ≠ none | — |
| `frontend` | changes | bucket = full | — |
| `integration-shards` | backend, changes | bucket = full | 4 |
| `integration-shard-coverage` | backend, changes | bucket = full | — |
| `integration` (aggregate) | backend, integration-shards, integration-shard-coverage, changes | `always()` and bucket = full | — |
| `e2e-shards` | backend, frontend, changes | bucket = full | 4 (`--shard=N/4`) |
| `e2e-shard-coverage` | changes | bucket = full | — |
| `e2e` (aggregate) | … | `always()` and bucket = full | — |
| `render-leg-gate` | e2e-shards | `!cancelled()` | — |

That is 16 jobs on a full run, and no e2e shard starts before minute 13 (F9).

### 5.2 After

| Job | needs (inline) | Runs when (`if:`) | Matrix | Does | Does not need |
|---|---|---|---|---|---|
| `changes` | — | always | — | Full-history checkout, `setup-node` 22, the selector, outputs and summary | The SDK, `pnpm install` |
| `backend` | `[changes]` | `needs.changes.result == 'success'` | — | Restore and build of the **build filter** (`.slnf` in `$RUNNER_TEMP`, absolute solution path, S2: Architecture.Tests ∪ selected test projects ∪ `Integration.Tests` if R-FIXTURE; full mode uses the `.slnx`). *Format check* over the **format filter** (the projects that own changed `.cs` files; full mode uses the `.slnx`). FixtureLogic if selected. `coverage-check.ps1 -Selection`. `pnpm install` and `pnpm test:guards`. On full runs only, the graph cross-check. | Docker, the stack |
| `frontend` | `[changes]` | `frontend != 'none'` | — | When `all`: the root `format:check`, `lint`, `typecheck` and `test`, unchanged. When `selected`: per-package `lint`, `typecheck` and `test` at concurrency 1; `lint:e2e` and `typecheck:e2e` if e2e files changed; `prettier --check` on the changed in-scope files. | The SDK, `backend` |
| `integration-shards` | `[changes]` | `integration != 'none'` | Dynamic: 4 shard entries (`all`) or 1 context entry (§7) | As today, plus the slice path | `backend`, `frontend` |
| `integration-shard-coverage` | `[changes]` | `integration_partition_guard == 'true'` | — | As today | `backend` |
| `e2e-shards` | `[changes]` | `e2e == 'true'` | 4 | As today, but runs `pnpm test:e2e --test-list "$SHARD_LIST"` from the planner (§9) | `backend`, `frontend` |
| `e2e-shard-coverage` | `[changes]` | `e2e == 'true'` | — | Planned-list partition proof (§9.3) | The stack |
| `render-leg-gate` | `[e2e-shards, changes]` | `always() && needs.changes.outputs.e2e == 'true'` | — | Report-only, as today | — |
| `verdict` | `[changes, backend, frontend, integration-shards, integration-shard-coverage, e2e-shards, e2e-shard-coverage]` | `always()` | — | `node scripts/ci-verdict.mjs`, the summary and a notice annotation | Repository code beyond `scripts/` (sparse checkout) |

The `integration` and `e2e` aggregates are removed. The verdict says what they said, for every job, in one check, and it is the check
FR-031 makes required. A full run therefore has 15 jobs, against 16 today (FR-032). The six `cancel-*` jobs are skipped on a green run and, under FR-032, do not count.

Every `needs:` stays in the inline `[a, b]` form, which `AgentBriefClaimTests`'s parser reads.

### 5.3 The verdict (`scripts/ci-verdict.mjs`)

The verdict is a pure function `decide({ mode, selection, needs })`, where `needs` is `toJSON(needs)`, plus a summary writer. The
decision does not depend on the API. The verdict concludes red when any of these holds:

- `changes` did not succeed;
- a job the selection expects is not `success` (`skipped`, `failure` and `cancelled` are all red, and `cancelled` reads "no verdict");
- any job that ran concluded `failure` or `cancelled`, selected or not.

A job the selection does not expect, and that was skipped, reads "not selected: <reason>". In full mode every job is expected (FR-003).
`render-leg-gate` is not in `needs` (FR-030).

On `push` and `schedule` runs the summary also names the commit range since the last green full run. That step looks the run up with
`actions: read` on a best-effort basis, and cannot change the conclusion. The verdict ends with
`::notice title=verdict::mode=<m> not-selected=<list>`, which §13 counts for SC-013.

**The verdict is never skipped.** `if: always()`, with no other condition, because GitHub reads a skipped required check as passing
(FR-031). It runs in a cancelled run too, and concludes red.

### 5.4 Cancel on failure, permissions, concurrency, schedule

- **FR-024, in-run cancel.** The run is cancelled by six small jobs, `cancel-<key>`, one per test job (SR-1 of T019). Each has
  `needs: [<key>]` and `if: failure() && needs.<key>.result == 'failure' && github.event_name == 'pull_request' && github.base_ref != 'main'`.
  In PR 1, before the selector exists, that is the condition; later it becomes `needs.changes.outputs.mode == 'selective'`. A cancel job
  holds `actions: write` alone, has no `uses:` step (no checkout, no setup) and one `run:` step that announces the failure and runs
  `/usr/bin/gh run cancel "$GITHUB_RUN_ID"`, with the repository named by `GH_REPO`. The grant is per job and minted at job start, so
  **the boundary is the job, not the step**: the token now lives only in jobs that check out nothing and run nothing from the
  repository, and the test jobs hold `contents: read` and no more. The matrix jobs (`integration-shards`, `e2e-shards`) set
  `strategy.fail-fast` to the same selective-pull-request expression, so a failing shard stops its siblings. A cancel job is skipped
  on every green run, and a cancel job's name starts with none of the verdict's failed-job prefixes. On fork PRs the token is
  downgraded to read, the cancel fails, and the run completes. That spends more, and tests no less.
- **Permissions (FR-030a, F13).** The top level is `permissions: { contents: read }`. The six cancel jobs hold `actions: write` alone, and
  `verdict` adds `actions: read`; no test job holds `actions: write`. Every checkout gets `persist-credentials: false`. Nothing gets `issues`, `pull-requests` or
  `contents: write`.
- **Concurrency.** The group is `ci-${{ github.workflow }}-${{ github.event_name == 'schedule' && 'nightly' || github.ref }}`, still
  with `cancel-in-progress: true`. A push still cancels an older push run (D8), and the nightly run is never cancelled by a push
  (D12).
- **Schedule.** `on: schedule: - cron: '17 2 * * *'`, which is 02:17 UTC, 03:17 CET, outside the owner's hours (A3), and off the top of
  the hour, when GitHub's scheduler is most congested. It goes on `ci.yml`, so the three FixtureLogic tests still find exactly one
  AppHost boot line. `workflow_dispatch` stays. GitHub already limits it to writers (Scenario 1.7).

### 5.5 Jobs per category (estimate; the replay of §13 re-derives them)

| Category | Jobs after | Spec target |
|---|---|---|
| C1 docs/briefs, specs only | `changes`, `backend`, `verdict` = **3** | ≤ 3 (SC-003, SC-004) |
| C2 one context's Domain/Application | + 1 integration slice = **4** | ≤ 5 (SC-001) |
| C3 one context's Api | + 1 slice + 4 e2e + shard guard + render-leg = **10** | ≤ 15 (SC-005) |
| C4 one app | `changes`, `backend`, `frontend`, 4 e2e, shard guard, render-leg, `verdict` = **10** | ≤ 11 (SC-002) |
| Full | **15** | ≤ 16 (SC-006) |

Critical path of a full run (estimate): `changes` 0.3, then the slowest balanced e2e shard (≤ 1.15 × the mean of 16.9 = 19.4), then
`verdict` 0.2, for about 20 min against 35.9. Peak concurrency per run rises from about 10 to 13 jobs at once (§16, P-R4).

---

## 6. Coverage under D4 (FR-018 to FR-021)

1. **Refactor, characterisation (commit 3.2).** The `$thresholds` hashtable moves into `scripts/coverage-thresholds.json`. The gate
   block, from `coverage-check.ps1:176` to the end (absent, per-assembly gate, lost 0.0%), moves into `scripts/coverage-gate.mjs`, which the `.ps1`
   calls after `reportgenerator`. Before the change, `test-writer` captures the gate's output on one real merged `Cobertura.xml` from a
   full local run, and checks that file in as a fixture. The output, exit code included, must be byte-identical afterwards. The node
   test over that fixture, plus a full local `pwsh scripts/coverage-check.ps1`, are the covering tests. They are written before the
   move, because nothing covers the `.ps1` today.
2. **New behaviour, red (commit 3.3).** `coverage-check.ps1 -Selection <file>` runs only `selection.dotnet.testProjects`, and passes
   `selection.dotnet.coverageScope` to the gate. The gate then works as follows:
   - an in-scope assembly is gated at its threshold;
   - an in-scope assembly missing from the report **throws**, as #1142 requires (FR-019);
   - an out-of-scope assembly reads `not measured on this run (not reached by the diff)`, and passes (FR-020);
   - with no `-Selection` the scope is all twenty, as today (FR-021). That is how full runs and local runs keep today's behaviour.

   Tests run on fixture Cobertura files: all twenty present; one in-scope absent; one out-of-scope absent; one in-scope at 0.0%.
3. **The scope rule lives in the selector (R-COVERAGE)**:

   ```
   inScope = gated ∩ ( reverseClosure(changedProductionProjects) ∪ {A | tests/A.Tests changed} )
   added   = ⋃ { testProjects that reach A through references | A ∈ inScope }
   ```

   `reverseClosure` includes the changed project itself. A changed test project does **not** add the other gated assemblies it loads
   (D4, R11). Because only test projects that reference A can load A, `added` is exactly the set of contributors a full run merges for
   A, so the figures are equal (SC-011).
4. **Example (C2: `CameraCatalog.Domain` plus its tests).** In scope: `CameraCatalog.Domain` and `CameraCatalog.Application`. Run:
   their two test projects, `MigrationRunner.Tests`, Architecture.Tests, and the R-READERS four. This is Scenario 2.1's list plus F12.

---

## 7. Integration selection (FR-013, FR-026)

- **Scope.** `none`, or `contexts` (one or two context folders), or `all`. **Three or more contexts become `all`.** FR-026 is silent on
  that case. One job running three contexts would take longer than the slowest of the four shards. This choice selects more, never less
  (plan decision P1).
- **Matrix.** For `all`, the entries are `{"name":"1/4","key":"1-of-4","shard":"1"}` and so on, so the job names and the
  `integration-test-results-N-of-4` artifacts stay what they are today. For `contexts`, there is one entry,
  `{"name":"CameraCatalog","key":"contexts","contexts":"CameraCatalog"}`.
- **The run step keeps today's shape.** `slice_classes` comes from `ci-shards/shard-$SHARD.filter`, or is built from `$CONTEXTS` as
  `FullyQualifiedName~SmartSentinelEye.Integration.Tests.<Context>.` joined by `|`. The step then runs
  `--filter "($slice_classes)&Category!=Measurement&Category!=Disruptive&Category!=Maintenance" … -- RunConfiguration.TreatNoTestsAsError=true`.
  The category clause stays literal, quoted and inline, so `IntegrationTestSelectionTests` reads it as it reads today's shard step.
  The filter equals the folder because of the namespace guard (§4.7).
- **Scenario 2.12 (zero runnable tests).** The slice job first lists the admitted set
  (`--list-tests --filter "Category!=Measurement&Category!=Disruptive&Category!=Maintenance" -- RunConfiguration.TreatNoTestsAsError=true`,
  which is never empty), then counts the entries under the selected namespaces. If the count is zero, it writes "integration: selected
  classes contain no runnable test", skips the run step, and succeeds. No filtered invocation runs without the flag. The difference
  from the letter of 2.12 is that one job starts and builds. The selector cannot know the count without building (gate 2 item 3).
- **Partition guard.** `integration_partition_guard` is true on full runs, and whenever any path under `tests/Integration.Tests/**`
  changed (the test set or the filter files can have changed). Its logic is unchanged.

---

## 8. Frontend selection (FR-014)

- **Packages.** The owner package of each changed `apps/<pkg>/**` path, plus its dependents, read from `workspace:` dependencies at both
  revisions. A change to `apps/shared` therefore gives all five, and all five means `frontend=all`.
- **`all`** is full mode, a global frontend input, or all five packages. It runs today's four root-script steps unchanged:
  `pnpm format:check`, `pnpm lint`, `pnpm typecheck` and `pnpm test`. `lint-scope.test.mjs` asserts these steps and their condition
  (§11). `pnpm test` chains `test:guards`, which `backend` also runs. That is 17 s of duplication on full runs, accepted so that the root
  scripts stay the thing CI runs.
- **`selected`** runs:
  - `pnpm -r --workspace-concurrency=1 $FRONTEND_FILTERS lint`, then the same for `typecheck` and `test`. `$FRONTEND_FILTERS` holds one
    validated `--filter <name>` per package, so the apps glob is never re-spelled.
  - `pnpm lint:e2e` and `pnpm typecheck:e2e` when `e2e/**` or `playwright.config.ts` changed. F18 is why an app change does not trigger
    these.
  - `pnpm exec prettier --check -- $PRETTIER_FILES`, where the file list is filtered by `inFormatScope` from `repository-scope.mjs`,
    the same predicate whose equality with `format:check` `pre-commit.test.mjs` already proves.
- An `e2e/**`-only change runs `frontend=selected` with no packages: e2e lint and typecheck plus Prettier (Scenario 3.3).

---

## 9. E2E: trigger and duration balancing

### 9.1 Trigger (FR-015, D2 confirmed)

E2E runs unless **every** changed path is in the unreachable set: `src/<Context>/Domain/**`, `src/<Context>/Application/**`,
`src/ScenarioSimulator/**`, `tests/**`, or a guard-only root. The trigger is the first path outside that set, and the summary names it.
Context names come from §4.4. A Domain-like folder outside a known context is not unreachable, so it triggers e2e.

### 9.2 Balancing (FR-027)

- **Data.** `e2e/ci-shards/durations.json` records `{ source: { run, date }, files: { "<project> › <file>": seconds },
  dependencies: { seed: s, cleanup: s } }`. The seconds are the sum over attempts, because retries cost CI time. The file is checked in,
  so it is reproducible (FR-017), needs no API token in the job, and works for fork PRs. It is refreshed by hand with
  `node scripts/e2e-durations-refresh.mjs --run <id>`, which reads the four `test-results/e2e-report.json` files that the
  `playwright-report-N-of-4` artifacts already carry (14-day retention). The nightly summary prints the measured slowest/mean ratio, and a
  refresh PR is due when it exceeds 1.15 (SC-007). No CI job writes the file (FR-030a).
- **Plan.** `e2e-shard-plan.mjs` takes the `pnpm test:e2e --list --reporter=json` output and the durations, and assigns **whole spec
  files** to 4 shards by longest-processing-time first. Whole files are used because `fullyParallel: false` makes the file the unit.
  A shard holding any `kiosk` or `wall` test is charged `seed` once, and every shard is charged `cleanup`. A file missing from the data
  is charged the median, so only the balance degrades (Scenario 1.6). The plan is deterministic for the same list and data. Dependency
  projects (`seed`, `cleanup`) are never written into a list; Playwright adds them (F16, spike S1). Entries are **file-level**,
  `[<project>] › <file>`, the form S1 confirmed.
- **Check, then run (owner's decision after S1).** Playwright drops an unknown list entry silently and exits 0 (F16), so a stale or
  wrong list would quietly run less. Each `e2e-shards` job therefore writes `shard-$N.list`, and then runs a **required step**,
  *Check the shard list against Playwright*, before the stack boots. The step runs `pnpm test:e2e --test-list "$SHARD_LIST" --list`,
  which needs no stack, and `node scripts/e2e-shard-plan.mjs check` compares that output with the plan. It fails loudly on either of
  two things:
  - a **missing** entry: a planned file that Playwright does not list, which is the silent drop;
  - an **unknown** entry: a primary file that Playwright lists but the plan does not hold, or any project other than the planned ones
    plus `seed` and `cleanup`.

  The step carries no `if:` and no `continue-on-error`. Only after it passes does the job boot the stack and run
  `pnpm test:e2e --test-list "$SHARD_LIST"`. Anchored positional patterns, S1's fallback 1, are not used, because they drop entries the
  same way.

### 9.3 The shard-coverage guard, rewritten at least as strongly

Today the guard checks that the run step reads `pnpm test:e2e --shard=` with no standalone ` -- `, that the deduplicated union of
`--shard=n/4 --list` equals the full list, and that each shard is strictly smaller. After the change it checks:

1. The run step reads `pnpm test:e2e --test-list "…"` and has no standalone ` -- `. The bug this targets is the same one.
2. For each N, `pnpm test:e2e --test-list shard-N.list --list` (real Playwright) lists exactly the planned files, plus their dependency
   tests. This is the same `check` the shard job runs before its own boot (§9.2), applied to all four lists, and it fails on a missing or
   unknown entry. It is today's "did not partition" check, made exact, and it closes S1's silent drop.
3. The union of the primaries equals the full list's primaries.
4. **New:** no primary test appears in two shards. Today the guard does not check overlap.
5. Each shard is strictly smaller than the full set.

---

## 10. A red develop, the required check, the lane (US4, Q1, Q2)

### 10.1 `scripts/ci-develop-status.mjs` (FR-038, FR-039)

```
node scripts/ci-develop-status.mjs [--json]
```

The command reads `develop`'s **latest completed, not cancelled** run of `ci.yml` (events `push`, `schedule` or `workflow_dispatch`).
It reads the **`verdict` job's conclusion**, not the run's, because a failed report-only `render-leg-gate` fails the run and must not
read as red. It prints one of four states, with the failing jobs and the commit range since the last green full run:

| State | Meaning |
|---|---|
| `green` | The latest verdict succeeded. |
| `rerunning` | The latest verdict failed on attempt 1. The command then starts **the one re-run** (`gh run rerun <id> --failed`), unless one is already running. |
| `red` | The verdict failed on attempt 2 or later. Both attempts are kept by GitHub. |
| `unknown` | API error, or no full run found. |

The re-run is done here, with the caller's credentials, rather than in a second workflow. That keeps the spec's single-workflow
constraint, and keeps `actions: write` out of any job that has no reason for it. The trade-off is that nothing re-runs until someone
(the lane before each merge, or a human) asks (gate 2 item 4). Tests use recorded API responses for each state, plus the
`render-leg-gate`-only failure case.

### 10.2 The required check (FR-031, FR-036, Scenario 1.8)

**Human task H1**, after PR 1 merges and `verdict` has reported on a `develop` push run. On `develop`, then on `main`:

1. Read back the current protection JSON.
2. Add `required_status_checks: { strict: false, checks: [{ context: "verdict", app_id: 15368 }] }`. App 15368 is GitHub Actions, so no
   other source can post a passing `verdict`.
3. Keep the 1 review, linear history and conversation resolution exactly as they are.
4. Read the protection back, and paste it into `verification.md`.

`strict: false` is chosen because the lane already rebases every parked PR after each merge. With `strict: true`, every human PR would
need a further full CI cycle per merge.

The lane never runs any of this. Its briefs say so, in the same commit that teaches it to read the verdict.

### 10.3 The lane (`next-issue.md`, `deliver-board.md`)

- **The merge read** (PR 1). The PR's `verdict` check must be `SUCCESS` on its current head SHA. Read it with
  `gh pr checks <n> --json name,state,link` and filter `verdict`. This replaces the two bucket skip exceptions and the aggregate
  names. A red, missing or pending verdict is not green, and `--admin` is not used to get past one.
- **Stop the line** (PR 2). Before any merge, the lane runs `ci-develop-status.mjs --json`, and merges only on `green`:
  - on `rerunning` or `unknown`, it holds and comes back on its next pass;
  - on `red`, it merges nothing (a fix included), opens or comments on the `ci: develop is red` issue with the state output, takes no
    new issue at three parked PRs, and does not enrol a fix. If a human enrols the fix, the lane delivers it as far as a parked PR, and a
    human merges it (FR-037, Scenarios 4.3 and 4.4).
- `verify.md`'s "blocking CI `e2e` job" becomes "the e2e shards behind the `verdict` check".

---

## 11. Guards that change with the workflow (FR-040, SC-014)

The phase 6 review uses this table as its checklist.

| Guard | Today | After | Why at least as strong |
|---|---|---|---|
| `AgentBriefClaimTests` | Briefs list exactly the jobs, their `needs` and blocking status | Test **unchanged**. `infra-engineer.md` and `infra-reviewer.md` are rewritten in PR 1 commit 1.6 (job set and `needs`) and in PR 4 (`changes`'s description), in the same commit as the jobs. `needs:` stays inline. | Same assertions. Its floors (`SmallestPlausibleJobCount` 5 and the others) are not touched. The new enumeration has 9 jobs. |
| `IntegrationTestSelectionTests` | Every filtered `dotnet test` call is quoted and literal, with `TreatNoTestsAsError` and count parity | Test **unchanged**. The slice run and the admitted-set listing both follow its shape (§7). | Same assertions, over more invocations. |
| `classify-ci-diff.test.mjs` | Every case over 3 buckets | PR 1: the specs-only case flips from `none` to `backend` (D3, F7), and nothing else changes. PR 4: the file is deleted, together with the script, and its cases are ported into `ci-select.test.mjs` as follows. Docs-only, each backend-root file, and specs-only go to guards-only, with Architecture.Tests asserted. Specs plus an ADR go to guards-only. ADR plus `src` goes to selective, with the project selected. The near-misses go to unknown, which is full. Both renames out of `src` select from the base side. Empty diff, all-zero base, empty base on dispatch, unreachable base, unreadable head and a git crash all go to full, with the reason. Non-ASCII paths are kept. The two `ci.yml`-wiring cases become wiring assertions over the new outputs. | Every case is kept. Specs-only now runs more. |
| `lint-scope.test.mjs` | `ci.yml` contains `run: pnpm lint` and `run: pnpm test`, and does not re-spell `./apps/**` | Assertions 1 and 2 are unchanged. Assertion 3 keeps both regexes, **and** asserts that those steps' `if:` admits `frontend == 'all'`, **and** that the selector sets `all` on every full run, **and** that a selective step neither re-spells the apps filter nor runs any package lint without chaining `lint:e2e` when e2e files changed. Lands in PR 5. | The root scripts still run on every full run. The e2e leg can still not be dropped. |
| `pre-commit.test.mjs` | The hook's flags equal *Format check*'s | Test **unchanged**. The step stays `- name: Format check` with the single-line run `dotnet format "$FORMAT_TARGET" --verify-no-changes --no-restore --exclude-diagnostics IDE1006` immediately below it. `env:`, `if:` and `continue-on-error` follow `run:`, because the parser reads the next line. | Identical. |
| `summarise-e2e-retries.test.mjs` | The summariser has `if: always()` | Unchanged. | Identical. |
| e2e shard-coverage (in `ci.yml`) | The `--shard` shape; the union; strictly smaller | §9.3, plus the required per-shard `check` step before each boot (§9.2) | Adds the overlap check, and proves the real Playwright listing per shard. The `check` step also closes S1's silent drop of unknown entries. |
| `integration-shard-coverage` | The partition equals the set; no overlap | Logic unchanged. It no longer waits for `backend`, and runs on full runs plus any `tests/Integration.Tests/**` change (FR-026). | It runs whenever its subject can have changed. |
| FixtureLogic ×3 | Exactly one AppHost boot line in `ci.yml` | Unchanged. The nightly run is a `schedule:`, and there is no second workflow (§10.1). | Identical. |
| `node-types-alignment` | Every `setup-node` is Node 22 | Unchanged. The new `setup-node` steps (`changes`, `backend`, `verdict`) use `node-version: 22`. | Identical, over more steps. |
| `render-leg-gate-report.mjs` | Downloads `playwright-report-*-of-4` | The artifact names are kept. | Identical. |
| `RetiredSeededPasswordTests` (F7) | Skipped on specs-only PRs | Runs on every PR from PR 1. | Closes a gap. |
| **New** | — | The selector's real-tree guards (§4.7), the verdict's outcome table, the planner, the coverage gate, the status command, and the full-run MSBuild graph cross-check. | — |

---

## 12. Migration order

There are five PRs into `develop`, which are serial because of `ci.yml` (ADR-0109). Every commit passes `pnpm test:guards` and
`dotnet test tests/Architecture.Tests` on its own. Every commit that touches a workflow is also checked locally with `actionlint`, a
developer tool that is not added to CI, because a PR run only tests the tip. Each PR changes `.github/workflows/**` or a workflow script, so each PR's own run is full.
`ci.yml` never reaches a state that runs less than the rule requires. Things that add checks land first, the verdict replaces the
aggregates in the same commit that teaches the lane to read it, and selection switches on only after the safety net and the shadow
evidence exist.

**Before PR 1:** done. ADR-0194 was accepted on 2026-12-10, with the amend lines on ADR-0033, ADR-0065 and ADR-0144.

**PR 1, US1: full runs without serialisation, the verdict, the nightly run**

| # | Commit | Green because |
|---|---|---|
| 1.0 | `feat(ci): measure a run's jobs, critical path, wall-clock and runner-minutes` (`ci-run-metrics.mjs`, needed for the baseline in §13) | New file with its tests; not run by any workflow. |
| 1.1 | `feat(ci): verdict decision script` (bucket-aware for now: `backend` expects `backend` only, `full` expects everything) | New file with its tests; nothing wired yet. |
| 1.2 | `feat(ci): duration-balanced e2e shard planner and durations` | New files with their tests. |
| 1.3 | `ci: a specs-only diff runs the backend bucket; the node guards run in backend` (D3, F7, FR-005) | The classifier test changes in the same commit. More runs, more checks. |
| 1.4 | `ci: least-privilege token, nightly schedule, persisted credentials off` | No job uses a token today (F13). |
| 1.5 | `ci: e2e shards run their planned test lists; the shard guard proves the lists` | The guard is rewritten in the same commit (§9.3). Spike S1 is done before it. |
| 1.6 | `ci: nothing waits on backend or frontend; one verdict replaces the integration and e2e aggregates; PR runs cancel on failure` | The briefs, `next-issue.md`, `deliver-board.md` and `verify.md` change in the same commit, so the lane reads the verdict from the moment the aggregates go. |

After PR 1: **H1**, the required check (§10.2).

**PR 2, US4: the red-develop safety net**

| # | Commit | Green because |
|---|---|---|
| 2.1 | `feat(ci): develop status command with the one re-run` | New file with its tests. |
| 2.2 | `docs(lane): a red develop stops the lane's merges` (`next-issue.md`, `deliver-board.md`, and the CLAUDE.md paragraph that ADR-0194 proposes) | Briefs only; `AgentBriefClaimTests` checks them. |

**PR 3, US2 groundwork, in shadow**

| # | Commit | Green because |
|---|---|---|
| 3.1 | `refactor(scripts): the hook's pure scope helpers move to repository-scope.mjs` | Characterisation: `pre-commit.test.mjs` passes unmodified. |
| 3.2 | `refactor(ci): coverage thresholds and gate evaluation move out of coverage-check.ps1` | Characterisation (§6.1). |
| 3.3 | `feat(ci): the coverage gate takes a scope` | Red, then green. No caller passes a scope yet. |
| 3.4–3.7 | `feat(ci): selector`, split into graph and ownership and fail-safe; then .NET and coverage scope; then integration; then frontend and e2e. Each commit carries its own tests. | Unwired. |
| 3.8 | `ci: the selector runs in shadow beside the classifier; full runs cross-check the project graph` | The classifier still decides. The verdict adds a "would-be verdict" line from the `shadow` field, tested in the same commit. |

**Shadow window: at least 20 PR runs.** The switch PR quotes a table of each run's would-be selection against what actually failed,
at the level of job class. Every job class that failed must lie inside the would-be selection. A single exception is a defect, and it
is fixed before PR 4.

**PR 4, US2 on: .NET and integration selection**

| # | Commit | What changes together |
|---|---|---|
| 4.1 | `ci: PRs select .NET test projects and integration contexts` | Scoped format, build and coverage; the dynamic integration matrix; the partition-guard condition; the cancel condition becomes `mode == 'selective'`. `frontend` and `e2e` are gated on a transitional output, `legacy_full`, which is exactly the old classifier's `full` bucket. The classifier and its test are deleted, because their cases are already ported (§11). The briefs and the CLAUDE.md stacked-PR and "passed" text change in the same commit. |

**PR 5, US3 on: frontend and e2e selection**

| # | Commit | What changes together |
|---|---|---|
| 5.1 | `ci: frontend per-package and the e2e trigger set` | `legacy_full` is removed. `lint-scope.test.mjs` is rewritten in the same commit (§11). `render-leg-gate` gets its e2e condition. |

---

## 13. Measuring the success criteria

**Instrument.** `node scripts/ci-run-metrics.mjs <run-id> [...]` takes `gh run view --json jobs,createdAt,updatedAt` and applies the
spec's definitions: jobs not `skipped`; the critical path over the `needs` graph read from that run's `ci.yml`; wall-clock; and
runner-minutes. Its test uses F1's recorded JSON and must reproduce 16 / 35.9 / 37.6 / 120.3.

| SC | Before | After: measured on | Ready after |
|---|---|---|---|
| SC-006, SC-007 (full run, e2e balance) | F1, re-measured once on the latest `develop` push run before PR 1 merges | PR 1's own run, the first `develop` push run, and the first nightly run | PR 1 |
| SC-003, SC-004 (docs, specs) | F1's classifier buckets | Throwaway PRs C1 and C1′ | PR 1 (3 jobs already), re-measured after PR 4 |
| SC-012 (verdict) | — | The verdict's unit table covers every cell. A throwaway branch fails each job class once and cancels one run. | PR 1, re-run after PR 4 for "not selected" |
| SC-001, SC-009, SC-010, SC-011 | F1 | Throwaway PR C2, the seeded faults, and a full dispatch on C2's head | PR 4 |
| SC-002, SC-005 | F1 | Throwaway PRs C4 and C3 | PR 5 |
| SC-008 (typical PR) | The last 20 PR runs before PR 4, by the same command | The first 20 PR runs after PR 4. The medians of jobs and of wall-clock are reported side by side. | PR 4 plus 20 runs |
| SC-013 (safety net) | — | The `verdict` notice annotations on every `develop` push run and nightly run for 14 days (`gh api …/check-runs/<id>/annotations`) | PR 4 plus 14 days |
| SC-014 | — | The phase 6 review with §11 as its checklist | Every PR |

**Dry-run evidence (estimates, labelled as such).** Before PR 4, the selector is run with `--paths-from` over the 200-PR sample (F2), at
`develop`'s graph. That re-derives the job-count distribution and the e2e and integration rates that the spec estimated: median 10,
mean 9.8, e2e on 69%, integration whole suite on 42.5%. The golden selections for C1 to C7 (§4.7) are compared with the real runs.
Everything goes into `verification.md`.

---

## 14. Rollback

| What breaks | Lever | Cost |
|---|---|---|
| Selection under-selects, or misbehaves | A one-line PR changing `--mode auto` to `--mode full` in `changes`. It is a workflow change, so it runs full itself. Or revert PR 5, then PR 4, as single commits. | One reviewed PR. The safety net and the verdict stay. |
| `--test-list` sharding misbehaves | Revert commit 1.5. That brings back `--shard=N/4` and the old guard. | One revert. |
| De-serialisation costs too much (P-R4) | Revert commit 1.6. That brings back the `needs` and the aggregates. Do it together with reverting the lane briefs, because 1.6 changed both. | Lifting H1 first, or the required check waits on a job that no longer exists. |
| The verdict is wrong while required | An admin merges, or lifts the check (human), and the fix goes forward. | R12. |
| The status command is wrong | It fails towards holding: `unknown` holds the lane. A human reads `develop` directly. | The lane stalls rather than merging into red. |

---

## 15. Roles

| Role | Work |
|---|---|
| `test-writer` (first, every behaviour commit) | The tests in §4.7, §5.3, §6, §9, §10.1 and §13. The characterisation captures for 3.1 and 3.2. The guard rewrites in §11. It returns the verbatim red output, and `infra-engineer` may not edit those tests. |
| `infra-engineer` | Spikes S1 to S3, the scripts, `ci.yml`, `coverage-check.ps1`, the briefs and commands, `verification.md`, and the throwaway PRs and measurements. |
| `infra-reviewer` | Phase 6 on every PR, against §11 and FR-040. |
| `security-reviewer` | PR 1 (permissions, the cancel step, persisted credentials) and PR 4 (diff-derived outputs into steps). |
| Human (the owner) | The go-ahead for H1 when PR 1 is green on `develop` (the orchestrator then applies it); merging while `develop` is red. |
| `architect` | `tasks.md` at phase 3, after gate 2. |

`[P]` candidates for phase 3, within one PR and on disjoint files only: 1.0 ‖ 1.1 ‖ 1.2; 3.1 ‖ 3.2; the three rule modules after the selector
core lands. `tasks.md` marks them.
The `ci.yml` commits are never `[P]`.

---

## 16. Risks found while planning, and spikes

- **S1, `--test-list` and dependencies (F16): no-go on (d), resolved by the owner on 2026-12-10.**
  - (a) passes: the list adds `[seed]` and `[cleanup]` by itself.
  - (b) passes.
  - (c) file-level entries work, e.g. `[kiosk] › kiosk-identity.spec.ts`.
  - (d) fails: a list entry naming a test or file that does not exist exits 0, and the entry is dropped silently.
  - Fallback 1 (anchored patterns) does the same once more than one pattern is given; it fails only when no pattern matches.

  **Decision:** keep `--test-list` with file-level entries, plus the required check step of §9.2. Duration balancing stays.
- **S2, `.slnf` on Linux (go, 2026-12-10).** Run on `mcr.microsoft.com/dotnet/sdk:10.0.401`.
  - A filter works in both locations: a temporary directory with an absolute solution path, and the repository root.
  - Referenced projects are built.
  - A seeded whitespace violation inside the filter exits 2; one outside it exits 0.
  - An Architecture.Tests-only filter takes about 105 s (restore 34.7 s, build 70.1 s). That is the floor of every PR's `backend`
    build (R9).

  **Location: the temporary directory (`$RUNNER_TEMP`, or the OS temporary directory when the selector runs locally), with an absolute
  solution path.** Both work, so the choice is about side effects:
  - the working tree stays exactly the commit under test, so no later `git diff` or `git status` in a job can see a generated file;
  - a local run of the selector cannot leave a filter behind to be committed by accident;
  - no second solution-shaped file sits beside the `.slnx` for an argument-less `dotnet` command to trip over.
- **S3, the verdict in a cancelled run.** Show that an `always()` job runs and posts its check after `cancel-in-progress` and after
  `gh run cancel`. GitHub documents this, but does not test our shape. This is a blocker for 1.6.
- **P-R4, peak concurrency.** A full run starts about 13 jobs at once, against about 10 today, out of the 20 slots the organisation
  shares. Job counts fall, but bursts sharpen. This is measured in §13's runs, and D12 is the lever.
- **P-R5, R-READERS is a matcher.** A test that finds the repository root some new way goes unseen. Over-matching is cheap, and the full
  run backstops it. The guard pins today's set, so a matcher that stops matching fails loudly.
- **P-R6, the aggregate names disappear.** People and tools that read `integration` or `e2e` read `verdict` instead. The repository's
  own readers change in commit 1.6.
- **P-R7, a skipped required check reads as passing.** Avoided by design (§5.3). The verdict test asserts that the job's `if:` is
  exactly `always()`.

---

## 17. Decided at gate 2 (owner, 2026-12-10)

Every item was accepted as written.

1. **ADR-0194 is accepted**, with the amend lines on ADR-0033, ADR-0065 and ADR-0144.
2. **R-READERS (F12) stands.** The four unit projects that read repository files run on every PR, in addition to FR-012's list.
3. **Scenario 2.12** is met as "the one slice job runs no test and reports it" (§7).
4. **FR-038's re-run is done by the status command**, not a second workflow (§10.1). A red nightly waits for its re-run until the lane
   or a human asks.
5. **Three or more contexts select the whole integration suite** (P1).
6. **FR-007's script list is derived from `ci.yml`** (R-GLOBAL).
7. **"Allow GitHub Actions to create and approve pull requests" was switched off on 2026-12-10** by the orchestrator at the owner's
   request. It was read back as `can_approve_pull_request_reviews: false`. No task carries it.
8. **The required check uses `strict: false`** (§10.2).
9. **The shadow window is at least 20 PR runs** (§12).

## 18. Residuals from the T019 security review

- **SR-3, merging into `main`.** The repository has no runbook for merging `release/*` or `hotfix/*` into `main`; only ADR-0028 and
  ADR-0032 mention it, and they are not edited here. The rule is recorded here until a runbook exists: **a PR into `main` merges only
  on a `verdict` from a full run.** Retargeting a PR does not re-run CI, so retargeting is not a re-check. The self-cancel is off
  when `github.base_ref == 'main'`, so a full run there is the whole check.
  `main-gate.yml` enforces the rule: its check `main gate` runs on every PR into `main`, retargeted ones
  included, and passes only when the newest full run on the head commit is green. It blocks a merge once `main gate` is a required
  check on `main`; a human adds it there. After retargeting, run CI by hand on the branch, then re-run the check.
