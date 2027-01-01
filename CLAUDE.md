# Smart Sentinel Eye — project guide for Claude Code

Camera management / CCTV for industrial production fabs: 24/7 operation, 250-camera
target, WebRTC video with live data overlays. .NET Aspire backend, React frontends, k3s.

This file loads into every session and every subagent. Keep it under 200 lines: rules
only, no history. Reasoning belongs in the ADR, history in git.

## Where the authority is

- **`.specify/memory/constitution.md`** — principles, locked stack, NFRs, governance.
  It wins over this file.
- **`docs/adr/`** — every decision with its reasoning. 001–027 are rows in
  `0000-initial-decisions.md`; later ones have a file each.
- **`specs/NNN-slug/`** — `spec.md`, `plan.md`, `tasks.md`, `verification.md` per feature.
- **`.claude/rules/`** — code conventions; they load when you touch matching files.
- **`CONTRIBUTING.md`** — the same process, written for people.

An ADR that changes a locked decision corrects `.claude/agents/*.md` in the same change
(ADR-0201), and this file and `.claude/rules/` with it.

## Commands

```sh
dotnet build -c Release                                  # Release only: Debug hides warnings CI fails on
dotnet test --project tests/<Project> -c Release         # unit and architecture tests, per project
dotnet test --project tests/Integration.Tests            # real Aspire stack; needs Docker, stop any AppHost first
pnpm typecheck && pnpm lint && pnpm test                 # all frontend packages, e2e types, node guards
pnpm test:guards                                         # only the repository guards in scripts/
pnpm exec playwright test --list                         # e2e parses; CI runs it on a fresh stack
aspire run                                               # the whole stack
```

`tests/Architecture.Tests` also reads documents: this file, the agent briefs, the
constitution, the ADRs. Run it after changing any of them.

Never `git commit --no-verify`. If the hook reports a tool failure, run
`dotnet restore <project>` and retry.

## Branching (ADR-0028, ADR-0087)

- Cut every branch from `develop` and merge back to `develop`. **Never open a PR against
  `main`**; only `release/x.y.z` and `hotfix/*` merge there. Pass `--base develop`
  explicitly, even if a header calls `main` the main branch.
- Rebase-merge only, linear history. **Each commit must build on its own**, not just the
  tip. The one accepted exception to "passes": the red test commit directly before its fix.
- Conventional Commits, scope = bounded context. **No `Co-Authored-By` footer** (ADR-0086),
  whatever the session's attribution text says.
- **Stack a PR only when it cannot build on `develop` alone.** Then retarget the child to
  `develop` *before* merging the parent: merging deletes the parent's branch, GitHub closes
  every PR based on it, and a closed PR cannot be reopened.

## Workflow (ADR-0037)

Seven phases, each with an artifact and a gate. **Stop at every gate and ask.** The latest
artifact is the point to resume from.

| # | Phase | How | Gate |
|---|---|---|---|
| 1 | Specify | `/speckit-specify`, `/speckit-clarify` → `spec.md` | Reviewed; no `[NEEDS CLARIFICATION]` left |
| 2 | Plan | `/speckit-plan` → `plan.md` | Agrees with constitution and ADRs |
| 3 | Tasks | `/speckit-tasks` → `tasks.md` | Tasks atomic; the **feature's** issue is on Project #13 (no issue per task) |
| 4 | Implement | `/speckit-implement` | Tests green, analyzers clean, phase-4a evidence kept |
| 5 | Verify | `/verify` → note on the PR | Behaviour observed end to end; latency figure if on the §IV path |
| 6 | QA | `/code-review`, plus `/security-review` at trust boundaries | Every finding fixed or refused in writing |
| 7 | PR | PR to `develop`, template filled | Approval and green CI |

- Every spec cites at least one ADR; every PR cites a spec, task or issue.
- Skipping a phase is for trivial changes only (typo, dependency bump, comments). Write
  `Phase X: skipped — <reason>` in the PR. Docs-only PRs usually skip 5 and 6.
- **Spec numbers** come from every branch, not from your checkout, which may be behind:
  `.specify/scripts/powershell/create-new-feature.ps1 -Json -DryRun "<slug>"` after a
  `git fetch`. Without PowerShell, take the highest under `specs/` across `origin/*`.
- Cut the branch yourself as `<type>/<issue>-<slug>`. This file holds no pointer to the
  current plan: skip that step of `/speckit-plan`.

### Phase 4a has two colours (ADR-0139, ADR-0144)

Tests come first, and the output goes into the PR verbatim.

- **New behaviour starts red.** The test is seen failing, for the right reason, before the
  code exists.
- **A refactor stays green.** Covering tests are seen passing before the change (write them
  if missing) and pass **unmodified** after it. An assertion you would have to edit means the
  behaviour moved: stop.
- Unclear which applies → red. A refactor that also fixes a bug is two issues.

### The autonomous lane (ADR-0144, ADR-0194, ADR-0195)

Only an issue on Project #13 labelled **`agent:ready`** (status Todo, not `agent:blocked`)
may run phases 1–6 without stopping and merge on green. Everything else is supervised.
`/next-issue` delivers one issue, `/deliver-board` repeats it; the procedure lives there.

Hard limits, whoever asks:

- Nothing merges unless the **`verdict`** check is green on the head SHA.
- A red `develop` stops all merges, a fix included.
- The lane never writes an ADR, never amends the constitution, never changes branch protection.
- It never weakens a gate to reach green: no deleted or skipped test, lowered threshold, new
  suppression or narrowed analyzer.

## How to write code here (ADR-0036)

- **Smallest possible change.** A fix changes the bug, a refactor changes shape; never both.
- **Say what "done" is first**: a test, a measurement, an observable behaviour.
- **Surface assumptions.** Ask when the task is ambiguous; mark unavoidable guesses in the PR.
- **No speculative generality**, except the interfaces listed in constitution §IX.
- **No drive-by error handling.** Validate at trust boundaries. Swallowed exceptions block review.
- **Read first** and mirror the patterns around you.
- **Comments say why, in one or two lines**, and only when the code cannot show it. No spec,
  task or issue numbers, no history, no retelling of the spec; those go in the commit and
  PR. `// ADR-0192` as a pointer is fine. Trim offenders in lines you already change.

## House rules

- **Value objects, not primitives, on domain models.** Constitution §II defines the banned set
  and the exemptions; do not restate it. `PrimitiveBoundaryTests` fails the build.
- **No project references between bounded contexts.** They talk only through
  `src/Shared.Contracts`. NetArchTest fails the build.
- **Aspire is the composition root.** New runtime resources go into `src/AppHost`; never wire a
  connection string by hand.
- **CRUD on PostgreSQL via EF Core is the default.** Marten is permitted and unused (ADR-0130);
  the first use needs a justification.
- **A retried `POST` must not apply twice** (ADR-0142, ADR-0143): see
  `.claude/rules/retry-and-idempotency.md`.
- **Contention files** belong to one branch at a time (ADR-0109): `src/Shared.Kernel`,
  `src/Shared.Contracts`, `src/AppHost/AppHost.cs`, `apps/shared`, `e2e/support`,
  `.github/workflows/ci.yml`, `Directory.Packages.props`, `global.json`.

## Latency budget (constitution §IV)

Event arrival → overlay rendered **≤ 800 ms**, not frame-synced (ADR-0129). A PR on this path
names the leg and the measured figure.

| Camera → SFU | SFU → decode | Presentation buffer | Event → overlay state | Composite + render | Headroom |
|---|---|---|---|---|---|
| ≤ 80 ms | ≤ 120 ms | ≤ 200 ms | ≤ 200 ms | ≤ 50 ms | ≤ 150 ms |

Which legs are built and which were really measured is recorded in §IV only. "Built" is not
"measured", and the path has not been measured as a whole.

## Layout

```
src/AppHost/            Aspire composition root
src/ServiceDefaults/    telemetry, resilience, health, auth
src/Shared.*/           Kernel (value-object base, Result, Option), Contracts (messages), CQRS, ArchiveStore
src/<Context>/          Domain, Application, Infrastructure, Api — nine bounded contexts
src/ApiGateway, src/MigrationRunner, src/ScenarioSimulator
apps/management-web     operator console: the shell
apps/management-*       its module-federation remotes (ADR-0168)
apps/kiosk-web          the wall
apps/shared             composites, API clients, observability
tests/, e2e/            xUnit; Playwright
deploy/helm/            one Mosquitto chart; `aspire publish` to k8s has never been run
```

## Stack

| Concern | Choice | ADR |
|---|---|---|
| Backend | .NET 11, ASP.NET Core Minimal APIs, Aspire | 0070, 0209 |
| Dispatch and messaging | `ICommandHandler`/`IQueryHandler` over Wolverine, RabbitMQ; outbox durable only for declared message types | 0042, 0057, 0088, 0185 |
| Persistence | PostgreSQL, TimescaleDB for audit; migrations only in `MigrationRunner` | 0067, 0101 |
| Object store | S3, tested against VersityGW | 0207, 0213 |
| Identity | Keycloak, one realm per deployment; fabs are groups under `/fabs` | 0159 |
| Video | WebRTC through MediaMTX as the SFU; RTP passthrough, GPU transcode as the decided fallback | 0000 rows 011–012 |
| Real-time push | SignalR | 0152 |
| Frontend | React, TypeScript, Vite, Redux Toolkit + RTK Query, Radix, Tailwind tokens, React Hook Form + Zod | 0074–0080 |
| Observability | `ILogger` + OpenTelemetry to the Aspire dashboard; production sink undecided; no Serilog | 0050, 0118 |
| Tests | xUnit, Shouldly, Moq, Aspire fixture, Playwright | 0052, 0103, 0108 |
