# ADR-0194: A pull request runs what its diff reaches; develop and a nightly run run everything

**Status:** Accepted (owner, 2026-12-10, at spec 506's Plan gate)
**Date:** 2026-12-10
**Amends:** ADR-0033 (gates on every code PR), ADR-0065 (the coverage gate on a partial run), ADR-0144 (what "CI has passed" means, and the merge read)
**Relates to:** ADR-0028 (the unfiltered `pull_request` trigger stays), ADR-0029 (required checks, restored by §9), ADR-0037 (phase 7's "CI green"), ADR-0087 (each commit stands alone; bisect), ADR-0103 (an integration run boots the whole AppHost), ADR-0109 (`ci.yml` is a contention file)
**Specified by:** `specs/506-ci-runs-what-the-diff-reaches/spec.md`
**Supersedes:** —
**Superseded by:** —

## Context

The pipeline is slow, and most of the slowness is queueing. The organisation is on GitHub Free: 20 concurrent jobs, shared by four active
repositories. Run 43754486129, a full run on free runners, took 37.6 minutes wall-clock and 120 runner-minutes across 16 jobs. Its critical
path was `changes` (0.1 min), then `backend` (13.3 min), then the slowest of four e2e shards (22.5 min). PR #3347 took about two and a half
hours to get through about forty minutes of work, and all of the difference was queue.

Three causes, measured, not assumed:

1. **Every code PR runs everything.** In the last 200 PRs merged into `develop` (#2943–#3284), 178 (89%) ran the full set. Only the spec 448
   classifier narrows anything, and only for diffs made entirely of specs or of the docs Architecture.Tests reads.
2. **Serialisation that buys nothing.** `integration-shards`, `integration-shard-coverage` and `e2e-shards` declare `needs: backend` (e2e
   also `frontend`), yet each one restores and builds its own copy. Spec 218 measured passing build outputs between jobs as net-negative,
   so the wait carries no data. It only delays: no e2e shard can start until 13 minutes in.
3. **Shards are balanced by count, not duration.** The e2e shards took 11.3, 16.2, 17.4 and 22.5 minutes (slowest/mean 1.33). The
   integration shards took 5.1, 6.5, 8.1 and 12.5 (1.55).

Four facts limit what selection can safely do:

- **Project references reach almost everything.** `AppHost` references all nine Api projects, the gateway, `MigrationRunner` and
  `ScenarioSimulator`. `Integration.Tests` references `AppHost`. `Architecture.Tests` references every Domain, Application, Infrastructure
  and Api project. Following references backwards from any change under `src/` therefore always reaches both of those test projects.
  References can narrow the unit-test projects. They cannot narrow integration, which is one project, or Architecture.Tests.
- **An integration run boots the whole stack** (ADR-0103). `AspireFixture` waits for every service to reach Running before it runs a test.
  So running only one context's integration classes still fails when any other service cannot start.
- **Architecture.Tests is a repository guard as well as a boundary test.** About sixty of its classes read files: the agent briefs, CLAUDE.md,
  ADRs, the constitution, `ci.yml`, `dependabot.yml`, frontend source under `apps/`, the realm JSON, Dockerfiles, the integration tests'
  source, `README.md` and `specs/*/quickstart.md`. The node guard suite (`test:guards`) also reads `src/`, `apps/`, `docs/domain` and
  `ci.yml`. Neither suite can be selected through project references.
- **Hand-kept path inventories drift.** The `none` bucket from spec 448 skips `RetiredSeededPasswordTests`, which reads
  `specs/*/quickstart.md`. That reader survey missed it. A specs-only PR can therefore pass CI and then fail on `develop`.

## Decision

### 1. Two run modes

- **Full** runs every job. This applies to every push to `develop` or `main`, to a nightly scheduled run on `develop`, to a manual
  dispatch, to every PR into `main`, and to every diff that changes a global input or that cannot be read.
- **Selective** applies to PRs into `develop` and to stacked PRs. It runs only the tests that the diff reaches, plus the guards that always
  run (§3).

A regression outside the selection is found **after merge**, by the next full run on `develop` or by the nightly run. **A red `develop` is
fixed forward, not reverted.** This trade-off is the decision; the rest of this ADR bounds it.

### 2. The selection rule

A changed path counts on both sides of a rename or delete. Each path is mapped to what owns it:

- **.NET.** The owning project, then every project that references it, directly or indirectly. These are read from the base and the head
  project graphs. Every test project in that set runs.
- **Integration.** A change under `src/<Context>/**` or `tests/Integration.Tests/<Context>/**` selects that context's integration classes.
  Any other change that can reach the stack selects the whole suite: `AppHost`, the gateway, `ServiceDefaults`, `MigrationRunner`,
  `ScenarioSimulator`, the `Shared.*` projects, any part of `Integration.Tests` outside the nine context folders, and any path the rule does
  not recognise.
- **Frontend.** The changed workspace package plus every package that depends on it. A change to `apps/shared` selects all five packages.
- **E2E.** The whole suite runs **unless** every changed path is in the set the browser cannot reach: `src/<Context>/Domain/**`,
  `src/<Context>/Application/**`, `src/ScenarioSimulator/**`, `tests/**`, and the roots only guards read.
- **Global inputs** force a full run. These are the build props, `global.json`, `.editorconfig`, `.gitattributes`, the solution file, the
  analyzer inputs, the NuGet and pnpm manifests and lockfiles, the root TypeScript, ESLint and Prettier configs, the workflow files, and
  every script a workflow executes, including the selector itself.

**An omission must select more, not less.** Every hand-kept list is written so that a missing entry leads to a full or larger run. A path
the rule does not know leads to a full run. Selection is otherwise derived from what the repository already declares: project references,
workspace dependencies and folder names.

### 3. Guards that always run

Architecture.Tests and the node guard suite run on **every** run, including a specs-only PR. Both read the repository as files (see
Context), and the one inventory that tried to say which paths they do not read has already turned out wrong. The constitution's "a failing
arch test blocks merge" needs no exception.

### 4. The coverage gate on a selective run (amends ADR-0065)

A full run gates all twenty assemblies, exactly as now. A selective run gates a gated assembly in two cases: when changed production code
reaches it through references, and when its own test project (`<Assembly>.Tests`) changed. For each such assembly it runs every test
project that references it. Each gated figure is then the figure a full run would report on the same commit. A changed test project does
not bring into scope the other gated assemblies it loads. Every test project loads `Shared.Kernel`, so the alternative would make every test
edit a full unit run. The effect of such an edit on those assemblies is gated on the next full run. An assembly not in scope is reported as
*not measured on this run*, not as absent. #1142's rule still holds for every assembly that is measured: if it is missing from the report,
the run fails.

### 5. Parallelism

No job waits for another job unless it uses that job's output. Each job builds what it runs; spec 218's measurement stands. E2E shards are
balanced by measured duration. On a PR run, a failed job cancels the run's jobs that are still running. This keeps today's guarantee that
a branch failing its cheap checks does not spend the Docker budget, without making the expensive jobs wait. A full run on `develop` runs to
completion, so that it reports every failure at once.

### 6. One verdict

Every run ends in **one** check whose conclusion is the run's verdict. The check succeeds only when the selection was computed, or fell back
to a full run, and every selected job succeeded. A job skipped because the selection left it out reads as *not selected*. A selected job that
was skipped, cancelled or failed makes the verdict red. Report-only jobs never affect it. The verdict's summary lists each changed path, its
owner, what was selected and why, and every job's result.

### 7. What "passed" means (amends ADR-0144)

ADR-0144 says that *nothing merges that CI has not passed*. That stays true. "Passed" now means that the PR run's verdict is green on the
PR's current head SHA. That run covers everything the diff reaches. The full run on `develop` after the merge covers everything else. This
is **not** the alternative ADR-0144 rejected ("merge without waiting for green"). The PR still waits for green on every test its diff can
affect; only tests the diff cannot reach report after the merge.

### 8. Stacked PRs and bisect

The `pull_request` trigger stays unfiltered (ADR-0028). For a PR whose base is neither `develop` nor `main`, the selection is computed
against its merge-base with `develop`. A stacked child's run therefore also covers its parent's unmerged changes. This is stronger than
today, when a green child says nothing about its parent. CI verifies the tip of a PR, as before. The selection covers the PR's whole diff,
so no commit's change falls outside it. ADR-0087's per-commit build obligation stays with the author. A newer push to `develop` still
cancels an older full run in progress. The newer run tests a superset, so the verdict names the commit range since the last green full run.
Finding the culprit within that range may need a bisect, and ADR-0087's red/green-pair caveat applies to it.

### 9. The verdict is the required check (answered at the spec 506 gate)

The verdict is the one required status check on `develop` and on `main`, pinned to the GitHub Actions app. This restores ADR-0029's
"required passing status checks", of which none was configured (verified 2026-12-10). Because GitHub reads a skipped required check as
passing, the verdict job is never skipped: it runs on every run, cancelled runs included, and a cancellation concludes red.

Branch protection is a repository setting, not a file. A human changes it once, or an agent the human explicitly tells to in that
session, and only after the verdict job has reported on `develop`. The autonomous lane never changes branch protection.

The lane merges with `--admin`, and `--admin` bypasses required checks. The required check therefore gates human merges, and the lane's
own read (§7) gates the lane's: it merges only when the verdict on the PR's current head SHA concluded success. `--admin` is the lane's
way past the review requirement, never past a red, missing or pending verdict.

### 10. A red full run on `develop` stops the line (answered at the spec 506 gate)

A full run on `develop` that fails gets one re-run of its failed jobs before it counts as red, and both attempts are kept (ADR-0150's
CI-load failures). The re-run is started by the status command that the lane runs before every merge, and that a human can run, not by
a second workflow. That keeps `ci.yml` the only workflow and keeps `actions: write` out of every job that does not cancel its own run.
The cost, accepted at the Plan gate, is that a red nightly run waits for its re-run until someone asks for `develop`'s status. If the re-run does not clear it, `develop` is red, and the autonomous lane stops merging: it merges no PR, a fix included,
until a full run on `develop` concludes green. Green PRs stay parked, and at the cap of three the lane takes no new issue. The lane
opens one tracking issue, `ci: develop is red`, or comments on it if it is open, with the run, the failing jobs and the commit range
since the last green full run. A human assigns the fix. The lane does not enrol one; if a human enrols it, the lane may deliver it as
far as a parked PR, and a human merges it. No CI job writes the issue: every job keeps a token that cannot write issues, code or pull
requests, and the lane files the issue with its own credentials.

This keeps ADR-0144's human gate where it was. What the lane works on is still decided by a human, and so is how a broken `develop` is
repaired.

## Consequences

**Easier:**

- A single-context Domain or Application PR runs about four jobs instead of sixteen (estimate).
- Across the 200-PR sample, the median number of jobs falls from 16 to about 10 (estimate), and runner-minutes fall more, because e2e and
  the full integration suite no longer run on most PRs.
- With no waits on `backend` and with duration-balanced e2e shards, the critical path of a full run falls from about 37 minutes to about
  20 (estimate).
- There is one check to read. The lane's two named exceptions for skipped checks are replaced by the verdict.
- A stacked child's run now covers its parent.

**Harder:**

- A regression outside the selection reaches `develop`. Examples: a flow between contexts that is tested in the other context's folder, or
  a change in an Application handler that a browser flow depends on but no integration test asserts. It is found by the next full run,
  after the merge, possibly mixed with other merges, and fixed forward.
- Every PR still builds all of `src/`, because Architecture.Tests always runs. A docs-only PR takes about five minutes, and a specs-only
  PR goes from about ten seconds to about five minutes. That costs about 1% of PRs.
- When a gated assembly's tests change, the coverage gate runs every test project that references that assembly. A change to
  `Shared.Kernel.Tests` therefore runs the whole unit suite.
- While `develop` is red, the lane merges nothing (§10). Overnight, one regression outside a selection can stop the whole run until a
  human acts.
- Once the verdict is the required check (§9), a defect in the verdict job blocks every human merge until it is fixed forward or an admin
  merges. The verdict logic is covered by its own tests over every job outcome.
- A full run on `develop` after every merge competes with PR runs for the 20 slots. Bursts of merges are absorbed by cancel-in-progress,
  at the cost of attribution (§8).
- Guards that read `ci.yml` and the briefs must change with the workflow. They must be changed to check the new shape at least as strongly
  as before, never weakened: AgentBriefClaimTests, IntegrationTestSelectionTests, the classifier guard, lint-scope, pre-commit,
  summarise-e2e-retries, the e2e shard-coverage invocation check, and the three FixtureLogic tests that require exactly one AppHost boot
  line in `ci.yml`.

**Constrained:** the nightly run must be a `schedule:` trigger on `ci.yml`, not a second workflow. The three FixtureLogic tests require
exactly one AppHost boot line, and a second workflow would need its own.

## Alternatives Considered

- **Keep every PR on the full set; only remove the serialisation and balance the shards.** This needs no risky selection and halves the
  critical path, so it ships first as spec 506's US1. On its own it is rejected, because it leaves about 120 runner-minutes and 16 jobs on
  every PR, and the queue is driven by those numbers.
- **Run the whole integration suite on any change under `src/`.** Project references would do exactly this (see Context). It would run four
  integration shards on 64% of the sampled PRs, compared with 42% under the per-context rule plus 22% that need a single job. Rejected
  because it gives up most of the saving to close a residual that the full run on `develop` already catches.
- **Per-job path filters, with no dependency graph.** These are hand-kept inclusion lists, and an omission skips a test silently. That is
  the drift §2 is written against.
- **Selection with no full-run safety net.** Rejected by the owner's first decision.
- **Pass build outputs between jobs.** Spec 218 measured this as net-negative on the critical path, and traced three real defects to it.
- **Test-impact analysis from per-test coverage maps.** This is finer than project references, but it needs a stored coverage map per
  commit and machinery to keep the map honest. Revisit if project-level selection turns out too coarse.
- **Larger or self-hosted runners.** Ruled out by the owner: the repository stays on GitHub Free.
- **A merge queue that runs the full set before each merge.** This would restore full coverage before merge, but it serialises merges
  behind full runs. §9 makes the required check it would need. Revisit if reds after merge become frequent.

## Implementation Notes

- **Done on acceptance (2026-12-10):** an "Amended by: ADR-0194" line in the headers of ADR-0033, ADR-0065 and ADR-0144. In ADR-0144,
  the sentence that
  says the `pull_request` trigger "fires the full set — build, coverage gate, Docker integration tests, and a full-stack Playwright e2e"
  becomes historical. The merge condition ("a cancelled, skipped-required or failed check is not green") is read through the verdict (§6).
- **ADR-0033's own text has drifted.** It names `paths-ignore`, a gitleaks job and a container-smoke job, and none of them exists. Its row
  "Tiered gates … rejected — bugs … are discovered only at release time" does not describe this decision: bugs outside a selection are
  found on the next full run on `develop`, not at release.
- **CLAUDE.md changes.** Each is applied in the spec 506 PR that makes it true, not before: the lane paragraph with the
  red-`develop` stop (plan §12, PR 2), and the stacked-PR and "passed" sentences with selection switching on (PR 4).
  - Lines 63–65. Replace "Stacked PRs do get the full check set — `ci.yml`'s `pull_request` trigger is deliberately unfiltered, because a
    stacked PR's base is itself unreviewed code. Do not narrow it back to `[develop, main]`." with: "Stacked PRs get a CI run on every
    push — `ci.yml`'s `pull_request` trigger is deliberately unfiltered, because a stacked PR's base is itself unreviewed code. Do not
    narrow it back to `[develop, main]`. The run is selective (ADR-0194), and its selection is computed against `develop`, so it covers
    the unmerged parent's changes too."
  - Lines 165–167. Replace "The green gate itself is unchanged. **Nothing merges that CI has not passed**; the loop simply stops standing
    still for the twenty-plus minutes the Docker integration and full-stack e2e jobs take." with: "The green gate itself is unchanged.
    **Nothing merges that CI has not passed** — on a PR that means the run's verdict check is green on the head SHA, and the run covers
    what the diff reaches (ADR-0194). Everything else is covered by the full run on `develop` after the merge, and a red `develop` is fixed
    forward."
  - Add, under "The autonomous lane", after the paragraph on parked PRs: "**A red `develop` stops the line** (ADR-0194 §10). After a
    full run on `develop` fails and its one re-run does not clear it, the lane merges nothing — a fix included — until a full run on
    `develop` is green. It opens or updates the one `ci: develop is red` issue, and a human assigns the fix. The verdict is the required
    check on `develop` and `main`, but `--admin` bypasses it, so the lane merges only on a green verdict for the head SHA, and never
    changes branch protection."
- **§9 is applied after spec 506's PR 1 merges** and its verdict has reported green on `develop`. The orchestrator applies it, with the
  owner's go-ahead given at that point, to `develop` and `main`: the check `verdict`, pinned to GitHub Actions, with `strict: false`.
  Spec 506's verification note records the protection as read back from the API.
- **Done at the Plan gate (2026-12-10):** the repository setting "Allow GitHub Actions to create and approve pull requests" is switched
  off, at the owner's request; read back as `can_approve_pull_request_reviews: false`. Until then a workflow token could approve a PR,
  and with one required review that was a way around review. The default workflow token is still `write` at repository level; spec
  506's PR 1 limits every `ci.yml` job to `contents: read`, plus what each job needs.
- `.claude/agents/infra-engineer.md` and `.claude/agents/infra-reviewer.md` list the CI jobs, and AgentBriefClaimTests holds them to the
  workflow. `.claude/commands/next-issue.md` and `deliver-board.md` describe CI as "the full check set" and spell out the merge read. All
  four change in the same commit as the workflow they describe.
