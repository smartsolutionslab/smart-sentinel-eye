# Feature Specification: A pull request runs what its diff reaches; develop runs everything

**Feature Branch**: `ci/selective-pipeline`

**Created**: 2026-12-10

**Status**: Specify gate passed 2026-12-10 (supervised lane, ADR-0037). The owner answered Q1 with option A (a red `develop` stops the
lane's merges) and Q2 with yes (the verdict becomes the required check on `develop` and `main`). The owner confirmed D2's extended e2e
list and kept D1–D13 as written. Nothing is left open; the answers are recorded under *Questions answered at the Specify gate*.

**Input**: Owner request, 2026-12-10: "The pipeline must get faster. Build and test only the parts that actually changed, and parallelise as
much as possible." The owner also decided three things:

1. **Safety net.** PRs run the affected parts plus Architecture.Tests. Every push to `develop`, and a nightly run, run the full suite. A
   red `develop` is fixed forward.
2. **E2E.** It runs on a PR only when something it exercises changed. A change confined to Domain and Application skips it.
3. **Runners.** Stay on GitHub Free. The organisation has 20 concurrent jobs, shared by four active repositories, so the number of jobs per
   run matters. The typical PR must not run more jobs than it does today.

**Governing decision**: ADR-0194, proposed with this spec. **Amends on acceptance**: ADR-0033, ADR-0065, ADR-0144. **Also cites**:
ADR-0028 (the unfiltered PR trigger), ADR-0029 (required checks), ADR-0037 (phase 7, "CI green"), ADR-0087 (each commit stands alone),
ADR-0103 (an integration run boots the whole AppHost), ADR-0108 (Playwright), ADR-0109 (`ci.yml` is a contention file), ADR-0150 (failures
that appear only under CI load). **Builds on**: spec 218 (sharding; passing build outputs between jobs was measured net-negative), spec 448
(the three-bucket classifier this replaces), spec 225 (the report-only render-leg job).

**Latency budget (§IV)**: N/A. This is CI only and touches no leg. The report-only composite-and-render figure still runs on every full
run (FR-033).

**Not applicable**: DDD, bounded contexts, value objects, persistence, messaging, Shared.Contracts, UI.

**Locked tech choices** (existing constraints, not new decisions):

- GitHub Actions, on GitHub-hosted `ubuntu-latest` runners, under the Free plan.
- One workflow file, `.github/workflows/ci.yml`. Three FixtureLogic tests (`AppHostE2ESwitchTests`, `AppHostStackStatusTests`,
  `AppHostStackPersistenceTests`) require exactly one `dotnet run --project src/AppHost` line in that file.
- Actions are pinned to SHAs, and the SDK is pinned by `global.json`.
- Coverage uses `dotnet test`, coverlet and reportgenerator through `scripts/coverage-check.ps1` (ADR-0065).
- Integration tests use the Aspire fixture (ADR-0103), e2e uses Playwright (ADR-0108), and the frontend is a pnpm workspace.
- The selection logic lives in the repository and is tested by a `node --test` guard, as `scripts/classify-ci-diff.sh` is today. No
  third-party selection action.

---

## 0. Facts this spec stands on (verified 2026-12-10)

| # | Fact | Source |
|---|---|---|
| F1 | Baseline full run: 37.6 min wall-clock and 120.3 runner-minutes over 16 jobs. Its critical path was `changes` 0.1, then `backend` 13.3 (format 2.9, build 2.4, unit, arch and coverage 6.9), then the e2e shards: 11.3, 16.2, 17.4 and 22.5 min. Integration shards took 5.1, 6.5, 8.1 and 12.5. | `gh run view 43754486129 --json jobs` |
| F2 | Of the last 200 PRs merged into `develop` (#2943–#3284), 178 (89%) ran the full set. 20 ran only `backend`, and 2 ran nothing. | `gh pr list --state merged --limit 200 --json files`, put through today's classifier |
| F3 | `AppHost` references all nine Api projects, `ApiGateway`, `MigrationRunner` and `ScenarioSimulator`. `Integration.Tests` references `AppHost`. `Architecture.Tests` references every Domain, Application, Infrastructure and Api project, plus the gateway and `MigrationRunner`. So following references backwards from any `src/` change always reaches both of those test projects. | `*.csproj` `ProjectReference`s |
| F4 | `AspireFixture` waits until every service (from `keycloak` and `camera-catalog` through `system-variables`) is Running before it runs any test. Any integration class that is selected therefore boots the whole stack. | `tests/Integration.Tests/Fixtures/AspireFixture.cs` |
| F5 | About 60 Architecture.Tests classes read repository files, not assemblies. They cover `.claude/` briefs and `CLAUDE.md`; ADRs and the constitution; `ci.yml` and `dependabot.yml`; frontend source under `apps/` (17 classes); the realm JSON (13); Dockerfiles (6); `tests/Integration.Tests` source (12); and `README.md` with `specs/*/quickstart.md` (`RetiredSeededPasswordTests`). | grep over `tests/Architecture.Tests` |
| F6 | The node guard suite (`pnpm test:guards`, today inside `frontend`) covers the whole repository. `e2e-origins` reads `src/`, `apps/` and `ci.yml`. `domain-docs-trace` reads `src/*/Domain` and `docs/domain`. `lint-scope`, `pre-commit`, `summarise-e2e-retries` and `classify-ci-diff` read `ci.yml`. `node-types-alignment` reads every workflow file. | `scripts/*.test.mjs` |
| F7 | **Gap found here.** Today's specs-only `none` bucket skips `RetiredSeededPasswordTests`, which reads `specs/*/quickstart.md`. Spec 448's reader survey (§1) missed it. | `RetiredSeededPasswordTests.cs:105-108` |
| F8 | `develop`'s protection requires 1 approving review, linear history and resolved conversations. It requires **no status checks**. Merges use `--admin`. "Required" is therefore a reading convention (the merge read in `next-issue.md`), not something GitHub enforces. | `gh api …/branches/develop/protection` |
| F9 | The integration shards, the integration shard-coverage guard and the e2e shards all `need` `backend` (e2e also `frontend`), yet each restores and builds its own copy. In F1, no e2e shard started before minute 13. | `ci.yml`; spec 218 verification |
| F10 | When any of the 20 gated assemblies is missing from the report, `coverage-check.ps1` fails the run (#1142). On a partial run, untouched assemblies would be missing and would fail the gate for the wrong reason. | `scripts/coverage-check.ps1:185-192` |
| F11 | There are five frontend workspace packages: `shared`, `management-web`, `management-cameras`, `management-event-ingestion` and `kiosk-web`. The four apps depend on `shared`. | `apps/*/package.json` |

---

## User Scenarios & Testing *(mandatory)*

### User Story 1: Full runs finish in about half the time, and one check states the verdict (Priority: P1)

A maintainer merges to `develop`. The full run that follows has no job waiting on another job it takes nothing from, and its e2e shards are
balanced by duration. It ends in a single verdict check that says what ran and why. Story 1 does not need selection. Until Story 2 ships,
it applies to every PR too.

**Why this priority**: It carries no selection risk, and it roughly halves the critical path of every run (about 37 to about 20 min,
estimate). It also builds the full-run safety net that Story 2 depends on (owner decision 1): the push run, the nightly run and the
verdict.

**Independent Test**: Merge Story 1 alone. Read the next `develop` push run and the first nightly run with
`gh run view <id> --json jobs,createdAt,updatedAt`. Check that no integration or e2e job started later than `changes` plus its own queue
time. Check that the slowest e2e shard is within SC-006. Check that the verdict check exists and is green, and that its summary lists every
job. Then force a red on a throwaway branch (Scenario 1.3) and a cancellation (Scenario 1.4).

**Acceptance Scenarios**:

```gherkin
Scenario 1.1: a develop push runs the full set with nothing waiting on the build-and-unit job
  Given a commit is pushed to develop
  When CI runs
  Then the run's mode is "full" and every test job runs
  And no integration or e2e job waits for the .NET build-and-unit job or the frontend job
  And one verdict check concludes success and lists every job with its result

Scenario 1.2: the nightly run tests develop's tip in full
  Given the nightly schedule fires
  When CI runs on develop's tip
  Then the run's mode is "full", whether or not develop changed since the last full run

Scenario 1.3 (conflict): a selected job fails
  Given a full run in which one integration shard fails
  When the verdict check runs
  Then it concludes failure and names the failing job
  And the other jobs of a full run run to completion

Scenario 1.4 (conflict): a superseded run is cancelled
  Given a full run on develop is in progress
  When a newer push to develop starts a new run
  Then the older run is cancelled, and its verdict reads "no verdict: cancelled", never success
  And the newer run's verdict summary names the commit range since the last green full run

Scenario 1.5: a report-only job does not decide the verdict
  Given every test job succeeds and the report-only render-leg job fails
  Then the verdict concludes success

Scenario 1.6 (bad input): the duration data for e2e balancing is missing or stale
  Given no usable per-spec duration data
  When the e2e shards are assigned
  Then every spec is still assigned to exactly one shard (the shard-coverage guard holds)
  And only the balance degrades

Scenario 1.7 (auth): only a writer can ask for a full run on a branch
  Given a user without write access to the repository
  Then they cannot dispatch a full run
  And no CI job holds a token that can write code, issues or pull requests

Scenario 1.8 (auth): the verdict is the required check
  Given a human has made the verdict the required status check on develop
  When a PR's verdict on its head SHA is red, missing or pending
  Then GitHub blocks a merge without --admin
  And the autonomous lane does not merge it with --admin either (FR-036)
  And no step of the lane changes branch protection
```

---

### User Story 2: A PR runs the .NET tests and integration classes its diff reaches, plus the guards (Priority: P1)

A contributor, human or the autonomous lane, opens a PR into `develop` that changes `src/CameraCatalog/Application`. CI builds what
Architecture.Tests needs. It runs the unit-test projects that reach the change, Architecture.Tests, the node guards, the Docker-free fixture
tests, and the CameraCatalog integration classes, on one integration job. It does not run other contexts' integration classes, the frontend
package checks or e2e. The verdict says so.

**Why this priority**: This is where runner-minutes and job count fall. Those numbers drive the queue that cost PR #3347 two hours.
**Depends on Story 1**: the full-run safety net must exist first.

**Independent Test**: Open the throwaway PRs C1 to C7 from the *End-to-end test procedure* below and check each verdict summary against the
expected selection. In PR C2, seed a failing test into an unselected context's unit tests. The PR run must stay green and must not list that
project. A manual full dispatch on the same branch must go red on it.

**Acceptance Scenarios**:

```gherkin
Scenario 2.1: a change confined to one context's Domain or Application
  Given a PR into develop changes only src/CameraCatalog/Application/** and tests/CameraCatalog.Application.Tests/**
  When CI runs
  Then the selected .NET test projects are CameraCatalog.Application.Tests, MigrationRunner.Tests and Architecture.Tests,
       plus every test project the coverage rule adds for the gated assemblies the diff reaches
  And the Docker-free fixture tests run
  And the integration classes selected are exactly those under tests/Integration.Tests/CameraCatalog/, on one job
  And e2e is not selected, and no frontend package check runs
  And the node guard suite runs
  And the verdict summary lists, for each changed path, its owner and what it selected

Scenario 2.2: a docs-only PR runs only the guards
  Given a PR changes only docs/adr/** and .claude/agents/**
  Then Architecture.Tests and the node guards run, and no other test job runs

Scenario 2.3: a specs-only PR still runs the guards that read specs
  Given a PR changes only specs/123-x/quickstart.md and adds a retired seeded password to it
  Then RetiredSeededPasswordTests runs and the verdict concludes failure

Scenario 2.4: a global input forces a full run
  Given a PR changes Directory.Packages.props
  Then the run's mode is "full", and the summary names Directory.Packages.props as the reason

Scenario 2.5: a path the rule does not recognise forces a full run
  Given a PR adds a new top-level file the rule does not know
  Then the run's mode is "full", and the summary names that path as the reason

Scenario 2.6: a change to the integration infrastructure selects the whole integration suite
  Given a PR changes tests/Integration.Tests/Fixtures/AspireFixture.cs
  Then every integration class is selected, and the integration shards run as in a full run

Scenario 2.7 (bad input): the diff cannot be read
  Given the PR's base commit cannot be reached, or the diff command fails, or the diff is empty
  Then the run's mode is "full", and the summary names the reason

Scenario 2.8 (bad input): a project is deleted or moved
  Given a PR deletes a .csproj that other projects referenced on the base
  Then the owner and its reverse references come from the base graph as well as the head graph
  And everything that referenced it on either side is selected

Scenario 2.9 (conflict): a stacked PR
  Given PR B is based on PR A's branch, which is not yet merged
  When CI runs on B
  Then B's selection is computed against its merge-base with develop, so it covers A's changes as well as B's

Scenario 2.10: a PR into main
  Given a release or hotfix PR into main
  Then the run's mode is "full"

Scenario 2.11: the coverage gate on a selective run
  Given a selective run that reaches CameraCatalog.Domain
  Then CameraCatalog.Domain's figure equals the figure a full run reports on the same commit
  And a gated assembly the diff does not reach is reported as "not measured on this run", not as absent and not as failing
  And a gated assembly the diff does reach but that is missing from the report still fails the run (#1142)

Scenario 2.12 (bad input): the selection matches zero integration tests
  Given the selected context folders contain no test the integration filter admits
  Then no integration job runs, and the summary says "integration: selected classes contain no runnable test"
  And no filtered test invocation runs without TreatNoTestsAsError

Scenario 2.13 (auth): a PR from a fork
  Given a PR opened from a fork with a read-only token
  Then selection and the verdict work exactly as for a branch in the repository
```

---

### User Story 3: Frontend checks and e2e run only when the diff reaches them (Priority: P2)

A PR changes only `apps/management-web`. CI runs that package's lint, typecheck and unit tests, the guards, and e2e. It runs no integration
test. A PR changing only `src/Automation/Domain` runs no e2e at all.

**Why this priority**: E2E is the longest job (F1) and runs on 89% of PRs today (F2). Under Story 3 it runs on about 69% (estimate, D2). The
saving is real but smaller than Story 2's, and its trigger list is the main judgement call in this spec.

**Independent Test**: Use throwaway PRs C3 and C4, and C2 for the case where e2e is not selected, from the procedure below.

**Acceptance Scenarios**:

```gherkin
Scenario 3.1: a change to one frontend app
  Given a PR changes only apps/management-web/src/**
  Then lint, typecheck and unit tests run for management-web alone, one package at a time
  And Prettier's format check covers the changed files that are in its scope
  And e2e runs, and no integration class is selected

Scenario 3.2: a change to the shared package reaches every app
  Given a PR changes apps/shared/src/**
  Then all five packages are checked

Scenario 3.3: an e2e spec changes
  Given a PR changes only e2e/kiosk-shows-a-wall.spec.ts
  Then the e2e lint and typecheck run, and e2e runs

Scenario 3.4: a change that cannot reach the browser skips e2e
  Given a PR changes only src/Automation/Domain/** and tests/Automation.Domain.Tests/**
  Then e2e is not selected, and the verdict summary says so and gives the reason
  And the report-only render-leg job does not run

Scenario 3.5: a change that can reach the browser runs e2e
  Given a PR changes src/LayoutComposition/Infrastructure/Broadcasting/LayoutLifecycleHub.cs
  Then e2e runs, and the summary names that path as the trigger

Scenario 3.6 (conflict): e2e was selected but did not complete
  Given e2e was selected and its shards were cancelled
  Then the verdict concludes failure (no verdict)
  And the render-leg job still reports "unmeasured" (spec 225 FR-023 still holds when e2e was selected)
```

---

### User Story 4: A red full run on develop is seen, and the lane responds (Priority: P2)

The full run on `develop` after a merge goes red, because something outside a PR's selection broke. The owner can see this with one
command, the run names the range of commits that could have caused it, and the autonomous lane stops merging until `develop` is green
again (Q1, option A).

**Why this priority**: Without this story, owner decision 1 ("a red develop is fixed forward") depends on someone happening to look. It is
P2 rather than P1 because Story 1 already makes the red run exist, and this story makes sure someone acts on it.

**Independent Test**: On a throwaway fork of `develop` (a branch that will never be merged), dispatch a full run with a failure seeded
outside any selection. Then run the lane's merge step against a parked throwaway PR whose verdict is green, and check that the lane does
not merge it, keeps it parked, and opens or updates the tracking issue.

**Acceptance Scenarios**:

```gherkin
Scenario 4.1: a red develop is readable with one command
  Given the latest full run on develop concluded failure
  Then one command prints that verdict, the failing jobs and the commit range since the last green full run

Scenario 4.2 (conflict): a red that does not repeat on a re-run
  Given a full run on develop fails
  When its failed jobs are re-run once and pass
  Then the run is recorded as a flake: both attempts are kept, and develop is not treated as red

Scenario 4.3: the lane stops merging while develop is red
  Given develop's latest full run is red, and its one re-run did not clear it
  When the lane has a parked PR whose verdict is green
  Then the lane does not merge it, and the PR stays parked
  And the lane opens the one "ci: develop is red" tracking issue, or comments on it if it is open,
      with the run, the failing jobs and the commit range since the last green full run
  And at three parked PRs the lane takes no new issue
  And the lane merges again only after a full run on develop concludes green

Scenario 4.4 (auth): a human assigns the fix
  Given the "ci: develop is red" tracking issue is open
  Then the lane does not enrol a fix itself (it adds no agent:ready label)
  And if a human enrols the fix with agent:ready, the lane may deliver it as far as a parked PR, and a human merges it
```

---

### Edge Cases

- **A file moves into or out of `specs/` or `docs/`.** Both paths count (`--no-renames`), so moving source out of `src/` still selects its
  owner. This is spec 448's rule, kept.
- **A new project, folder or root appears that the rule has never seen.** It leads to a full run (FR-008), or, for integration, the whole
  suite (FR-013). It never leads to a skip.
- **A change only to a `.csproj`**, for example adding a `ProjectReference`. The changed reference graph is read on both sides, and
  everything downstream on either side is selected.
- **A change only to a test project.** That test project is selected. For coverage, see FR-018.
- **Changes that cancel each other inside one PR.** Selection uses the diff between the base and the head, so a file changed and changed
  back selects nothing. The tip is what CI verifies (D7).
- **A PR whose base moves because a parked PR was rebased after a merge** (ADR-0144). The new run's selection is computed against the new
  base.
- **A context folder whose classes are all in excluded categories** (Measurement, Disruptive, Maintenance). It is treated as empty
  (Scenario 2.12), never run with a filter that matches nothing.
- **A develop push that only touches `specs/`.** It is still a full run. Pushes to `develop` are never selective.
- **`workflow_dispatch` on a PR branch.** It is a full run, and its checks attach to the head SHA next to the PR's selective run. A full
  verdict that is green does not override a selective verdict that is red on the same SHA.

---

## Requirements *(mandatory)*

### Run modes

- **FR-001**: These runs MUST be **full**: every push to `develop` or `main`; one scheduled run per day on `develop`; every manual
  dispatch; every PR whose base is `main`; and every run whose diff changes a global input (FR-007), contains a path the rule cannot
  map (FR-008), or cannot be read (FR-009).
- **FR-002**: Every other PR MUST be **selective**: a PR whose base is `develop`, or a stacked PR (FR-034).
- **FR-003**: A full run MUST run every test job the workflow defines and report "not selected" for none of them.

### What always runs

- **FR-004**: Architecture.Tests MUST run on every run in every mode, including a PR that changes only `specs/`. *Why*: it is both the
  boundary rule that "blocks merge" (constitution §Testing) and a guard over about 60 kinds of repository file (F5). Among them are the five
  classes that read briefs, ADRs, CLAUDE.md and the constitution: `AgentBriefClaimTests`, `OverlayFrameClaimTests`,
  `LatencyLegRecordTests`, `FoundingDecisionRecordTests` and `KioskRecoveryRecordTests`. It also covers frontend source, realm JSON,
  Dockerfiles, `ci.yml`, and `specs/*/quickstart.md` (F7). None of these reads can be found through project references, and the one
  inventory that claimed to list them was already wrong.
- **FR-005**: The node guard suite (`test:guards`) MUST run on every run in every mode, for the same reason (F6).
- **FR-006**: The Docker-free integration-fixture tests (`Category=FixtureLogic`) MUST run whenever `Integration.Tests` is reached through
  references, which means any change under `src/`, and whenever their own files change. Three of them read `ci.yml` (Locked tech choices).

### The selection rule

- **FR-007 (global inputs)**: A change to any of these MUST force a full run:
  - .NET build inputs: `Directory.Build.props`, `Directory.Packages.props`, any `Directory.Build.targets`, `global.json`, `.editorconfig`,
    `.gitattributes`, `NuGet.config`, `SmartSentinelEye.slnx`, `BannedSymbols.txt`, `build/guards/**`, `SonarLint.xml` and
    `.config/dotnet-tools.json`.
  - Frontend build inputs: the root `package.json`, `pnpm-lock.yaml`, `pnpm-workspace.yaml`, `tsconfig.base.json`, `eslint.config.mjs`,
    `eslint.frontend-imports.mjs`, `.prettierrc.json` and `.prettierignore`.
  - Workflows: `.github/workflows/**`, `.github/actions/**`, **and every script a workflow executes**. Today these are the selector and its
    tests, `coverage-check.ps1`, `wait-for-e2e-stack.sh`, `scrub-playwright-artifacts.mjs`, `summarise-e2e-retries.mjs` and the
    `render-leg-*` scripts. A guard MUST fail when `ci.yml` executes a script that is not on this list.
- **FR-008 (unknown paths)**: A changed path that maps to no owner (FR-010 to FR-016) MUST force a full run, and the summary MUST name it.
- **FR-009 (fail-safe)**: The run MUST be full when there is no usable base (an all-zero SHA, or none), when the base or head is
  unreachable, when the diff command fails, when the diff is empty, or when the project or workspace graph cannot be evaluated. If the
  selection job itself fails, the verdict MUST be red. No outcome of the selection step may produce a green verdict that covers less than
  the rule requires.
- **FR-010 (ownership)**: Every changed path MUST be mapped on both sides of a rename or delete. It maps to exactly one owner kind: a global
  input; a .NET project (the nearest enclosing directory with a `.csproj`, looked up in the base and head graphs); a frontend workspace
  package; the e2e suite (`e2e/**`, `playwright.config.ts`); a root only guards read; or unknown.
- **FR-011 (guard-only roots)**: `docs/**`, `specs/**`, `.claude/**`, `.specify/**`, `CLAUDE.md`, `README.md`, `CONTRIBUTING.md`,
  `.devcontainer/**`, `.vscode/**`, `.husky/**` and `deploy/**` select nothing beyond what always runs (FR-004 to FR-005). So does any
  `scripts/**` file that no workflow executes; those are node guards and the code they test.
- **FR-012 (.NET)**: The selected .NET test projects MUST be every test project that references a changed project, directly or
  indirectly, in either graph; every changed test project; the projects FR-018 adds; and Architecture.Tests. Selection MUST be derived from
  the `ProjectReference`s already in the repository, not from a second hand-kept map.
- **FR-013 (integration classes)**: Inside `Integration.Tests`:
  - A change under `src/<Context>/**` or `tests/Integration.Tests/<Context>/**` MUST select that context's folder. The nine contexts are
    `AuditObservability`, `Automation`, `CameraCatalog`, `EventIngestion`, `Identity`, `LayoutComposition`, `OverlayDesigner`,
    `StreamDistribution` and `SystemVariables`.
  - Unit-test projects, `apps/**`, `e2e/**`, `playwright.config.ts` and guard-only roots MUST select no integration class.
  - **Every other path** MUST select the whole suite. That includes `src/AppHost`, `ApiGateway`, `ServiceDefaults`, `MigrationRunner`,
    `ScenarioSimulator` and `Shared.*`, the parts of `tests/Integration.Tests` outside the nine context folders (`Fixtures`, `Messaging`,
    `ApiGateway`, `ServiceDefaults`, `AppHostComposition`, root-level files, the project file, `ci-shards/`), global inputs, and any folder
    or context the rule does not know.
  - Category exclusions are unchanged, and the category clause stays literal in `ci.yml` (IntegrationTestSelectionTests).
- **FR-014 (frontend)**: A change under `apps/<package>/**` MUST select that package and every package that depends on it, read from the
  workspace's dependency declarations. For each selected package, lint, typecheck and unit tests MUST run, and the suites MUST stay one
  package at a time (the `--workspace-concurrency=1` resource decision in `ci.yml`, spec 216). A change under `e2e/**` or to
  `playwright.config.ts` MUST run the e2e lint and typecheck. Prettier's format check MUST cover every changed file in its scope. A global
  frontend input (FR-007) selects all five packages.
- **FR-015 (e2e trigger)**: The whole e2e suite MUST run **unless every** changed path is in the set the browser cannot reach:
  `src/<Context>/Domain/**`, `src/<Context>/Application/**`, `src/ScenarioSimulator/**`, `tests/**`, and the guard-only roots (FR-011). The
  justification for each path that does trigger e2e:

  | Path that triggers e2e | Why e2e exercises it |
  |---|---|
  | `apps/**` (all five packages) | It is the browser code. Nothing else runs it in a browser against the stack. |
  | `e2e/**`, `playwright.config.ts` | It is the suite itself. |
  | `src/*/Api/**` | Routes, `RequireScope` policies and DTO serialisation: the HTTP surface the browser calls. |
  | `src/Shared.Contracts/**` | The versioned HTTP DTOs the browser deserialises. |
  | `src/ApiGateway/**` | The one origin (ADR-0192), the CSP and security headers (spec 499) and the routing. Three e2e specs assert the CSP. |
  | `src/AppHost/**`, including `Realms/` and `mosquitto/` | The run-mode composition that e2e boots. It differs from the integration fixture's test mode (`isRunMode && !isE2ETests`, ADR-0138). It also holds the Keycloak realm the sign-in flows use. |
  | `src/*/Infrastructure/**` | The only push channel to the browser is the SignalR `LayoutLifecycleHub` in `LayoutComposition.Infrastructure/Broadcasting`. Through it runs the §IV event-to-overlay-state leg, which only e2e observes in a browser. Infrastructure also holds the persistence and messaging that UI flows round-trip. |
  | `src/MigrationRunner/**` | It runs before any service in run mode. The e2e seed projects depend on its schema and on the accounts it seeds. |
  | `src/ServiceDefaults/**` | It provides the health endpoints that `wait-for-e2e-stack.sh` waits on, and the resilience handlers (ADR-0143) of every service. |
  | `src/Shared.Kernel/**`, `src/Shared.CQRS/**` | They sit on every request path (`Result` to `ApiError` to HTTP status, and handler dispatch). Their reverse references already reach every context, so such a diff is a full .NET and full integration run anyway. |
  | Global inputs, unknown paths | They mean a full run. |

  A change confined to Domain and Application skips e2e (owner decision 2). Its behaviour is covered by the context's unit tests and by
  its integration tests, which go through its Api.
- **FR-016 (omissions select more)**: Every hand-kept list in the rule MUST be either a list that forces a full or larger run (FR-007,
  FR-013's "every other path") or a list of exclusions (FR-011, FR-015's unreachable set). The context names and the package dependencies
  are read from the repository. If any list is missing an entry, the result MUST be more testing, never less. A guard MUST fail when a
  folder under `tests/Integration.Tests/` is neither one of the nine contexts nor on the list of folders that select the whole suite.
- **FR-017 (reproducible)**: For the same base, head and tree, the selection MUST be the same. It MUST be possible to compute it locally.
  The run summary MUST print it: the mode; each changed path with its owner; the selected test projects; the integration scope; the
  frontend packages; and whether e2e runs, with the path that triggered it.

### Coverage gate under selection (amends ADR-0065)

- **FR-018**: A gated assembly is **in scope** on a selective run in two cases. The first is when a changed production project reaches it
  through references, which includes the assembly changing itself. The second is when the test project whose subject it is changed, where
  `<Assembly>.Tests` tests `<Assembly>`; a guard MUST check that convention for all twenty gated assemblies. For every in-scope assembly,
  every test project that references it MUST run, so that its figure equals the figure a full run would report on the same commit. A
  changed test project does **not** bring into scope the other gated assemblies it happens to load. Every test project loads
  `Shared.Kernel`, so doing so would turn every test edit into a full unit run. The effect such an edit has on those assemblies' figures is
  gated on the next full run (Risks R11).
- **FR-019**: Every in-scope assembly MUST be gated at its ADR-0065 threshold. If one is missing from the report, the run MUST fail, as
  #1142 requires.
- **FR-020**: A gated assembly that is out of scope MUST be reported as "not measured on this run (not reached by the diff)". It MUST NOT be
  reported as absent, and it MUST NOT fail the run.
- **FR-021**: On a full run the gate MUST stay as it is: all twenty assemblies, with a missing one meaning failure.

### Parallelism and placement

- **FR-022**: No job may wait for another job unless it uses that job's output. Integration and e2e jobs MUST NOT wait for the .NET
  build-and-unit job or for the frontend job.
- **FR-023**: Each job MUST build what it runs. Passing build outputs between jobs stays out of scope, because spec 218 measured it as
  net-negative.
- **FR-024**: On a **PR** run, when a selected job fails, the run's in-flight jobs MUST be cancelled. This keeps today's guarantee that a
  branch failing its cheap checks does not spend the Docker budget. A **full** run MUST run to completion, so that it reports every failure.
- **FR-025 (.NET format)**: The format check MUST cover every project that owns a changed `.cs` file, and the whole solution on full runs.
  It MUST use the same flags as the pre-commit hook (`pre-commit.test.mjs` checks this). A format violation MUST make the verdict red, but it
  MUST NOT stop that job's tests from running and reporting.
- **FR-026 (integration jobs)**: The number of integration jobs MUST scale with the selection. A selection of one or two context folders
  runs on one job. A whole-suite selection keeps today's four-way partition. The shard partition guard MUST run whenever the integration
  test set or the partition files can have changed, and on every full run.
- **FR-027 (e2e balance)**: E2E shards MUST be assigned by measured per-spec duration taken from a recent full run. Stale or missing data may
  degrade the balance and MUST NOT create a gap. The e2e shard-coverage guard MUST keep proving that the union of the shards equals the full
  set and that each shard is strictly smaller.

### The verdict and the checks

- **FR-028**: Every run MUST end in exactly one verdict check whose conclusion is the run's verdict. It MUST conclude success only if the
  selection was computed (or fell back to full) and every selected job concluded success.
- **FR-029**: A job that is not selected MUST appear in the verdict summary as "not selected", with the reason. A job that is selected but
  skipped, cancelled or failed MUST make the verdict red. A cancellation MUST read as "no verdict", never as success.
- **FR-030**: Report-only jobs MUST NOT affect the verdict.
- **FR-030a (token)**: Every job MUST hold the least token permission it needs. Repository contents are read-only, and no job may write
  code, issues or pull requests. If FR-024 cancels jobs from inside the run, the job that does it may hold the one permission needed to
  cancel its own run, and no other.
- **FR-031 (required check)**: The verdict check MUST be the one required status check on `develop` and on `main`, pinned to the GitHub
  Actions app so that no other source can satisfy it. This restores ADR-0029's "required passing status checks" (F8). The verdict job
  MUST NOT be skippable by any `if:` outcome, because GitHub reads a skipped required check as passing; it runs on every run, cancelled
  runs included, and a cancellation concludes red ("no verdict"). The branch-protection change is a one-time repository setting: a
  human makes it, or an agent the human explicitly tells to in that session. The autonomous lane MUST NOT change branch protection.
  It is applied only after the verdict job has reported on `develop`, so that no open PR waits on a check that never arrives.
- **FR-032 (job budget)**: No category of PR may run more jobs than it does today. A full run MUST run at most 16 jobs (F1). Skipped jobs
  do not count.
- **FR-033 (render leg)**: The report-only render-leg job MUST run on every full run, and on every run in which e2e was selected, even if
  e2e failed or was cancelled (spec 225 FR-023). It MUST NOT run when e2e was not selected; the verdict summary records "e2e not selected".
  This amends spec 225 FR-023 for that case only.

### Stacked PRs and bisect

- **FR-034**: The `pull_request` trigger MUST stay unfiltered (ADR-0028). For a PR whose base is neither `develop` nor `main`, the
  selection MUST be computed against the merge-base of its head with `develop`.
- **FR-035**: CI verifies the tip of a PR, as it does today. The selection MUST cover the PR's whole diff between base and head. The rule
  that each commit builds on its own (ADR-0087) stays the author's. This spec neither adds nor removes a check for it.

### The autonomous lane (amends ADR-0144)

- **FR-036**: The lane's merge condition MUST become: the verdict check concluded success on the PR's current head SHA. The two named
  skip exceptions in `.claude/commands/next-issue.md` are replaced by this condition. "Nothing merges that CI has not passed" stays.
  "Passed" means the PR run's verdict. The lane merges with `--admin`, which bypasses required checks, so FR-031 does not gate the
  lane's merges; this condition does. `--admin` MUST NOT be used to merge a PR whose verdict on the current head SHA is red, missing or
  still pending.
- **FR-037 (stop the line)**: When `develop`'s latest full run is red and its one re-run (FR-038) does not clear it, the lane MUST stop
  merging. It merges no PR, a fix included, until a full run on `develop` concludes green. Green PRs stay parked, and at the cap of
  three the lane takes no new issue. The lane MUST open one tracking issue titled `ci: develop is red`, or comment on it if it is
  already open, with the run, the failing jobs and the commit range (FR-039). A human assigns the fix. The lane does not enrol one. If
  a human enrols the fix with `agent:ready`, the lane may deliver it as far as a parked PR, and a human merges it. No CI job opens or
  edits the issue (FR-030a); the lane does it with its own credentials.
- **FR-038**: A failing full run on `develop` MUST get one re-run of its failed jobs before it counts as red, and both attempts MUST be kept.
  This is the same as the lane's one-retry rule, and it addresses the failures that appear only under CI load (ADR-0150).
- **FR-039**: One command MUST print `develop`'s latest full-run verdict, its failing jobs, and the commit range since the last green full
  run (Scenario 4.1).

### Existing guards change with the workflow; none is weakened

- **FR-040**: Every guard that reads `ci.yml`, the classifier or the briefs MUST pass after the change. Where a guard's assertion names the
  old shape, it MUST be rewritten to check the new shape **at least as strongly**. Deleting a guard, narrowing what it checks, or making an
  assertion vacuous is a blocked outcome (ADR-0144). The guards affected are listed under *Conflicts*.

### Key Entities

- **Changed path**: a path from the diff between the base, or the merge-base for stacked PRs, and the head. Both sides of a move count.
- **Owner**: one of global input, .NET project, frontend package, e2e suite, guard-only root, or unknown.
- **Selection**: the mode (full or selective) and its reason; the selected .NET test projects; the gated assemblies in scope; the
  integration scope (none, one or more named contexts, or the whole suite); the frontend packages; e2e (yes or no) with its trigger.
- **Verdict**: one check per run, its conclusion, and a summary listing each job as selected-and-succeeded, not selected, or failed,
  cancelled or skipped.

---

## Success Criteria *(mandatory)*

**How everything is measured.** Use `gh run view <id> --json jobs,createdAt,updatedAt`.

- **Jobs**: the jobs whose conclusion is not `skipped`.
- **Critical path**: the longest chain of the job dependency graph, summed over each job's own `completedAt − startedAt`. It excludes
  queue time.
- **Wall-clock**: `updatedAt − createdAt`. It includes queue time and is reported, not gated, because it depends on the other three
  repositories.
- **Runner-minutes**: the sum of the durations of all jobs.

The baseline is F1. Before this change, every PR category below except docs-only and specs-only ran the full set (F2), so F1 is its
baseline.

| PR category | Baseline (measured) | Target (gated) | Expected (estimate) |
|---|---|---|---|
| **SC-001** One context's Domain or Application, with its tests (C2) | 16 jobs, critical path 35.9 min, 120 runner-min | ≤ 5 jobs, ≤ 12 min | about 4 jobs, 8–10 min, about 15–20 runner-min |
| **SC-002** Frontend only (C4) | 16 jobs, 35.9 min | ≤ 11 jobs, ≤ 22 min | 9–10 jobs, 17–20 min (bounded by e2e) |
| **SC-003** Docs and briefs only (C1) | 2 jobs plus render-leg, 13.4 min (`backend` bucket) | ≤ 3 jobs, ≤ 8 min (provisionally ≤ 12.4 min until PR 4, owner-approved 2026-12-17; re-measure after PR 4) | 3 jobs, 5–6 min |
| **SC-004** Specs only | 1 job, about 0.2 min (`none`) | ≤ 3 jobs, ≤ 8 min | 3 jobs, 5–6 min. **A deliberate regression**: D3, F7 |
| **SC-005** Backend change that reaches e2e (C3) | 16 jobs, 35.9 min | ≤ 15 jobs, ≤ 22 min | 9–15 jobs, 17–20 min |
| **SC-006** Full run (develop push, nightly, global input) | 16 jobs, 35.9 min | ≤ 16 jobs, ≤ 22 min, and every job selected | 14–15 jobs, 18–20 min |

- **SC-007 (e2e balance)**: In a full run, the slowest e2e shard is at most 1.15 times the mean shard duration. The baseline is 1.33.
- **SC-008 (typical PR)**: Over the first 20 PR runs after Story 2 ships, the median number of jobs per run is 10 or fewer. The baseline is
  16. Measured with the same command over those runs. Replaying the 200-PR sample gives a median of 10 and a mean of 9.8, against a mean
  of 14.6 today (estimate). The median wall-clock over the same 20 runs is reported next to the median of the 20 PR runs before the change.
- **SC-009 (safety: inside the selection)**: In the seeded-fault matrix (End-to-end procedure, step 3), every fault inside a selection makes
  that PR's verdict red. Zero exceptions.
- **SC-010 (safety: outside the selection)**: Every fault seeded outside a selection leaves the PR's verdict green and fails the full run
  on the same SHA. Zero exceptions.
- **SC-011 (coverage equality)**: On PR C2's head, every in-scope gated figure from the selective run equals the figure from a manual full
  run, to within 0.1 percentage points.
- **SC-012 (verdict correctness)**: For every job class, the verdict is correct when a selected job succeeds, fails, is cancelled or is
  skipped upstream, and when a job is not selected. All cases are checked.
- **SC-013 (safety net)**: Over the first 14 days, every `develop` push run and every nightly run is in full mode and selects nothing out.
  Counted from the verdict summaries.
- **SC-014 (no weakened guard)**: Every guard listed under *Conflicts* still exists and passes. Each one that was rewritten asserts at
  least what it asserted before, as the phase 6 review confirms.

---

## End-to-end test procedure (whole feature)

1. **Baseline.** Keep F1 and the 200-PR replay (F2) as the numbers to compare against. Re-measure the baseline once before Story 1 ships,
   because runner speed drifts.
2. **Throwaway PRs** (never merged, closed after measuring), one per category:
   - C1: a change to `docs/adr/` and `.claude/agents/`.
   - C1′: `specs/…/quickstart.md` with a retired seeded password. The verdict must be red.
   - C2: `src/CameraCatalog/Domain/**` plus its tests.
   - C3: `src/CameraCatalog/Api/**`.
   - C4: `apps/management-web/**`.
   - C5: a whitespace change to `Directory.Packages.props`.
   - C6: a new unknown root file.
   - C7: a PR stacked on C2.
3. **Seeded faults.**
   - In C2, add a failing test inside the selection, in `CameraCatalog.Domain.Tests`. The verdict must be red.
   - Add a failing test outside the selection, in `Automation.Domain.Tests`, and an `Automation` integration test that fails. The verdict
     must be green, and those projects must not be listed.
   - Dispatch a full run on C2's head. It must be red on both outside faults (SC-009, SC-010).
4. **Coverage equality.** On C2's head, compare the coverage summary of the selective run with that of the full dispatch (SC-011).
5. **Verdict matrix.** On a throwaway branch, make each job class fail, cancel one run, and leave one class unselected (SC-012).
6. **Full runs.** Measure the first `develop` push run after Story 1 merges and the first nightly run (SC-006, SC-007).
7. **Required check.** After the human applies FR-031, open a throwaway PR whose verdict is red and confirm that the merge button is
   blocked for a non-admin. Read the protection back with `gh api repos/{owner}/{repo}/branches/develop/protection` (Scenario 1.8).
8. **Record** jobs, critical path, wall-clock and runner-minutes for every run above in `specs/506-…/verification.md`.

---

## Decisions taken in this spec (D1–D13)

Each decision names the alternative it rejects. The owner kept all thirteen at the Specify gate and confirmed D2's extended list
explicitly.

| # | Decision | Rejected alternative, and why |
|---|---|---|
| D1 | Integration classes are selected by context folder (FR-013). | Running the whole suite on any `src/` change, which is what project references give (F3). In the sample that runs four integration shards on 64% of PRs. With D1 it is 42%, plus 22% that need one job. The extra residual is a cross-context flow tested in the *other* context's folder. The full run on develop catches it (Risks R2). |
| D2 | **Confirmed by the owner.** E2E runs unless every path is browser-unreachable. That includes Infrastructure, MigrationRunner, ServiceDefaults and `Shared.Kernel`/`CQRS` (FR-015). | The owner's literal five-item list: `apps/**`, Api, `Shared.Contracts`, gateway, AppHost. In the 200-PR sample e2e would run on 49% of PRs with that list, 60% after adding MigrationRunner, ServiceDefaults and `Shared.Kernel`/`CQRS`, 69% after also adding Infrastructure, and 89% today. Infrastructure is kept because it holds the only browser push channel and a §IV leg. |
| D3 | Architecture.Tests and the node guards run on every run, specs-only included (FR-004, FR-005). | Keeping spec 448's `none` bucket for `specs/**`. Its reader inventory has already missed `specs/*/quickstart.md` (F7). The cost is about 5 min on about 1% of PRs. |
| D4 | Coverage figures on a selective run must equal the figures of a full run. An assembly is in scope when production code reaching it changed, or when its own test project changed (FR-018). | (a) Gating only the assemblies whose own test project ran. That is cheaper, but a partial set of covering projects gives a lower figure and a false red. (b) Bringing into scope every assembly that a changed test project loads. That is complete, but every test project loads `Shared.Kernel`, so every test edit would become a full unit run (R11). (c) Gating nothing on selective runs, which leaves ADR-0065 to `develop` alone. |
| D5 | The .NET format check is scoped to the owning projects and no longer hides the test results (FR-025). | Keeping "format failure skips build and tests". With the lane's one-retry rule, one round trip should report both. The hook already scopes the same way (`pre-commit.mjs`). |
| D6 | A failed job cancels a PR run's in-flight jobs. Full runs run to completion (FR-024). | Letting every job finish. That gives more information per round trip, but it brings back the Docker spend on branches that fail their cheap checks, which today's `needs: backend` was there to stop. |
| D7 | Stacked PRs are selected against their merge-base with develop. PRs into `main` are full (FR-034, FR-001). | Selecting against the PR's own base. That is cheaper, but it repeats today's gap: a green child says nothing about its unmerged parent. |
| D8 | A newer push to develop still cancels an older full run. The verdict names the commit range (Scenario 1.4). | Never cancelling develop runs. Attribution is better, but a burst of merges queues 15-job runs back to back against the 20 shared slots. |
| D9 | The render-leg job runs only on full runs and on runs where e2e was selected (FR-033). | Spec 225 FR-023 as written, which runs it on every run to print "unmeasured". That costs a job slot on about 31% of PRs (estimate) and says nothing. |
| D10 | Lists are written so that an omission selects more (FR-016). | Inclusion lists, which is how spec 448's inventory missed F7. |
| D11 | When e2e is selected, the whole suite runs. | Selecting e2e specs per app. The specs do not map cleanly onto apps today. Left out of scope. |
| D12 | The nightly run happens whether or not develop changed. | Skipping when develop's tip already has a green full run. Running anyway catches drift in runner images and registries, and flakes. |
| D13 | A red full run on develop is re-run once before it counts (FR-038). | Treating the first red as real. Under ADR-0150's failures that appear only under CI load, that would stop the lane over a flake. |

---

## Questions answered at the Specify gate

Both were open at the draft and are answered. The tables stay as the record of what was weighed.

**Q1: What does the autonomous lane do when `develop`'s full run after a merge is red (and the red repeats on a re-run)?**
FR-037, Scenarios 4.3 and 4.4. This is new for ADR-0144. Today a PR's full run catches everything before the merge.

**Answer (owner, 2026-12-10): A.** After a red full run on `develop` that a re-run does not clear, the lane stops merging until
`develop` is green again, opens one tracking issue, and a human assigns the fix.

| Option | Answer | Implications |
|---|---|---|
| A (recommended) | **Stop the line.** The lane merges nothing until develop is green again. Green PRs stay parked, and at the cap of three it takes no new issue. It comments on one `ci: develop is red` issue, opening it if it does not exist, with the run and the commit range. A human enrols the fix with `agent:ready`. | Consistent with ADR-0144: the human still decides what is enrolled. While parked PRs are rebased onto a red develop, they cannot be told apart from it. Throughput falls to zero until someone acts. |
| B | **The lane fixes forward when the break is its own.** If the range contains only merges the lane made, it reopens the culprit issue and fixes it forward under the original enrolment, with one retry. Otherwise it does as A. | Faster recovery overnight. It needs ADR-0144 to let the lane re-enrol an issue it delivered, and that is the "human gate" ADR-0144 keeps. |
| C | **Carry on.** The lane keeps merging PRs whose verdict is green, and files the issue. | No stall. But breakages compound, later PRs inherit a red base that their selection may not even reach, and attribution gets harder with every merge. |

**Q2: Does the verdict become a required status check on `develop` (and `main`)?** FR-031, FR-036.

**Answer (owner, 2026-12-10): yes**, on both branches. A human makes the one-time branch-protection change, or an agent with the human's
go-ahead in that session; the lane never does. The lane's `--admin` merges bypass required checks, so the lane merges only when the
verdict on the head SHA is green (FR-036).

| Option | Answer | Implications |
|---|---|---|
| A (recommended) | **Yes.** The verdict is the only required check on both branches. | This restores ADR-0029's "required passing status checks" (none is configured today, F8) with one stable name. Merges without `--admin` are blocked on a red or missing verdict. Admin merges, which the lane uses, still bypass it, so the lane's own read (FR-036) remains its gate. |
| B | **No.** Keep it a reading convention, as today. | No change to repository settings. ADR-0029's drift stays, and is recorded in ADR-0194. |

---

## Conflicts with existing decisions, documents and guards

| Where | What it says today | After this spec |
|---|---|---|
| ADR-0144, *The lane does not wait for CI* | "the `pull_request` trigger … fires the full set — build, coverage gate, Docker integration tests, and a full-stack Playwright e2e" | It fires a selective set. Amended by ADR-0194 §7. |
| ADR-0144, *Merging* | "A cancelled, skipped-required or failed check is not green" | Read through the verdict (FR-028, FR-029, FR-036). |
| ADR-0144, *What this does not change* | "nothing merges that CI has not passed" | Kept. "Passed" means the PR's verdict (ADR-0194 §7). |
| ADR-0144, Alternatives | "Merge without waiting for green … letting CI report on develop. Rejected outright" | Not reopened. The PR still waits for everything its diff reaches. ADR-0194 §7 says why this differs. |
| ADR-0033 | "Maximum strictness on every code PR"; "Tiered gates … rejected — bugs … discovered only at release time". Also names `paths-ignore`, gitleaks and container smoke, none of which exists. | Amended. Bugs outside a selection are found on the next full run on develop, not at release. |
| ADR-0065 | The gate is enforced on every CI run. | Amended by FR-018 to FR-021. |
| ADR-0029 | "Required passing status checks" | None is configured (F8). Restored: the verdict becomes the one required check on `develop` and `main` (FR-031), applied by a human. |
| CLAUDE.md lines 63–65 | "Stacked PRs do get the full check set" | ADR-0194 proposes new text. CLAUDE.md is not edited by this spec. |
| CLAUDE.md lines 165–167 | "Nothing merges that CI has not passed; … the twenty-plus minutes the Docker integration and full-stack e2e jobs take" | ADR-0194 proposes new text. |
| Spec 448 / #3122 | The `none`, `backend` and `full` buckets; a specs-only diff runs nothing. | Replaced by the selection rule. The `none` bucket is removed (D3, F7). |
| Spec 225 FR-023 | render-leg runs when e2e was skipped, to say "unmeasured". | Amended only for the case where e2e was not selected (FR-033). |
| Spec 218 | Each shard builds its own copy. | Kept (FR-023). Only the waits go. |
| `ci.yml` frontend comment, spec 216 | Workspace concurrency is 1, "a resource decision … do not revert it to shave wall-clock time". | Kept (FR-014). |
| `AgentBriefClaimTests` | Briefs that list CI jobs must name exactly the workflow's jobs and their `needs`. Its parser reads inline `needs: [a, b]`. | `.claude/agents/infra-engineer.md` and `infra-reviewer.md` change in the same commit as the jobs. Keep `needs:` inline or teach the parser the new form. |
| `IntegrationTestSelectionTests` | Every filtered `dotnet test` carries `-- RunConfiguration.TreatNoTestsAsError=true`. The category clause is literal and quoted. The invocation count matches. | Any new integration filter keeps all three (Scenario 2.12). |
| `scripts/classify-ci-diff.test.mjs` | Asserts the three-bucket `if:` expressions. | Replaced by the new selector's guard, which is at least as strong: every fail-safe case of today's suite, plus FR-007 to FR-017. |
| `scripts/lint-scope.test.mjs` | `ci.yml` must contain `run: pnpm lint` and `run: pnpm test`, and must not re-spell the apps filter. | Per-package selection (FR-014) breaks the letter of this. Rewrite it to its intent: the e2e lint leg cannot be dropped, and the full run lints through the root scripts. |
| `scripts/pre-commit.test.mjs` | The hook's `dotnet format` flags equal `ci.yml`'s *Format check* flags. | Kept (FR-025). |
| `scripts/summarise-e2e-retries.test.mjs` | The summariser step has `if: always()`. | Kept. |
| The `e2e-shard-coverage` invocation check in `ci.yml` | The real step must read `pnpm test:e2e --shard=`. | Duration balancing (FR-027) probably changes that invocation. The check is rewritten to check the new shape. |
| `AppHostE2ESwitchTests`, `AppHostStackStatusTests`, `AppHostStackPersistenceTests` | There is exactly one `dotnet run --project src/AppHost` line in `ci.yml`. | Kept. The nightly run is a `schedule:` on `ci.yml`, not a second workflow. |
| `scripts/node-types-alignment.test.mjs` | Every `.github/workflows/*.yml` aligns its `setup-node` with `@types/node`. | Kept. It holds automatically when no new workflow file is added. |
| `scripts/render-leg-gate-report.mjs` | Downloads `playwright-report-*-of-4`. | Follows the shard naming. |
| `.claude/commands/next-issue.md`, `deliver-board.md` | "CI here runs the full check set"; the two named skip exceptions. | Rewritten to FR-036 and FR-037, in the same change as the workflow. |

---

## Risks

- **R1: A regression outside the selection reaches `develop`.** This is accepted by the owner. It is found by the next full run, about
  20 min after the merge (estimate), or by the nightly run. The run may cover several merges (D8), so finding the culprit can need a
  bisect, and ADR-0087's red/green-pair caveat applies.
- **R2: A cross-context flow tested in the other context's folder is not selected.** For example, SystemVariables reacting to
  OverlayDesigner's published revision. This is R1's most likely concrete form. Integration events cross contexts only through
  `Shared.Contracts`, which selects the whole suite, so the residual is a behaviour change behind an unchanged contract.
- **R3: An Application change that a UI flow depends on, with no integration assertion, skips e2e.** This is owner decision 2, and part of
  R1.
- **R4: A bug in the selector leads to under-selection: the PR is green and develop is red.** Mitigated by the selector's own guard, by
  fail-safe defaults (FR-008, FR-009, FR-016) and by the full run after the merge. The risk does not go away. It moves from "missed
  forever" to "found after merge".
- **R5: Parallel jobs spend minutes when a cheap check fails.** Bounded by FR-024. There is a window of a few minutes in which expensive
  jobs have started.
- **R6: Every merge triggers a full run on develop**, which competes for the 20 shared slots with PR runs. Bursts are absorbed by D8. If
  the queue grows anyway, the first lever is D12, the nightly run.
- **R7: A red `develop` stops the lane (Q1, option A).** A flake that the one re-run does not clear (D13) stops it too. Throughput is
  zero until a human acts. Accepted by the owner.
- **R8: A parked PR rebased onto a red `develop`** may go red for a failure that is not its own when its selection reaches the broken area.
  Under FR-037 the lane merges nothing while `develop` is red anyway. Once `develop` is green, the lane rebases its parked PRs and reads
  each verdict afresh, so a red caused by the broken base clears on that run.
- **R12: A broken verdict job blocks every human merge** once it is the required check (FR-031). An admin can still merge, and the fix
  goes forward like any CI fix. The verdict's own guard (unit tests over every job outcome) is what keeps this rare.
- **R9: Every PR still builds all of `src/`** (FR-004). That sets a floor of about 5 min on any PR. Getting below it would mean reusing
  build outputs across runs, which is out of scope.
- **R10: Duration data drifts.** Balance degrades over time. Coverage does not (FR-027).
- **R11: A test edit lowers the coverage of an assembly it is not named after.** For example, removing the only test in
  `CameraCatalog.Application.Tests` that executed some `Shared.Kernel` lines. Under FR-018 the PR does not gate `Shared.Kernel`, and the
  next full run does.

---

## Assumptions

- **A1.** GitHub-hosted runner speed is close to F1's. Every estimate in this spec is derived from F1 and from replaying the F2 sample
  against these rules. None of them has been measured under the new workflow. They are labelled *estimate*.
- **A2.** "Typical PR" means the median of the PR mix in F2: 27% backend changes that cross contexts, 19.5% one context, 10% docs only,
  10% global inputs (mostly dependency bumps), 5% frontend only, and the rest mixed.
- **A3.** The nightly run fires at one fixed time per day in UTC, outside the owner's working hours. The plan picks the time.
- **A4.** Integration classes stay in folders named after the context they test. FR-016's guard makes this convention checkable.

## Out of scope

- Selecting e2e specs per app (D11).
- Rebalancing the integration shards by duration. After Story 1, the slowest integration shard (12.5 min) is not on the critical path.
  Re-measure, and reopen only if it becomes so.
- Larger, self-hosted or paid runners. A merge queue. Caching build outputs across runs. Test selection from per-test coverage maps
  (ADR-0194, Alternatives).
- ADR-0065's `coverage-exempt` label, which is not implemented in `ci.yml` today. This spec neither adds it nor removes it.
- Checking in CI that each commit builds (ADR-0087). That stays with the author, as today.
