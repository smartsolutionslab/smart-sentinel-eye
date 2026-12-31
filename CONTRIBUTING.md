# Contributing to Smart Sentinel Eye

Thanks for working on Smart Sentinel Eye. This guide is the practical
companion to the **[constitution](.specify/memory/constitution.md)** —
read that first for principles and stack; this file is how we apply them
day-to-day.

> If anything here conflicts with the constitution, the constitution
> wins, and the contradiction is itself a bug — please open a PR to fix.

## TL;DR

1. Read `.specify/memory/constitution.md` and `docs/adr/0000-initial-decisions.md`.
2. New work? Run `/speckit-specify` — it creates a feature branch off `develop` and a spec.
3. Open a PR into `develop` using the template; squash- or rebase-merge after review + green CI.
4. Releases cut `release/x.y.z` from `develop`, stabilize, then merge to **both** `main` and `develop` and tag on `main`.

---

## Branching (GitFlow) — ADR-028

```
main              v1.0.0      v1.0.1     v1.1.0
  \             /            /         /
   release/1.0.0 ─┐         /         /
                  └── hotfix/cve-x ───/
   release/1.1.0  ────────────────────
develop  ───────────────────────────────────
  \    \    \
   001-camera-register
        002-camera-stream
              003-overlay-text
```

- **`main`** — production-released code only. Always tagged. Direct
  pushes forbidden.
- **`develop`** — integration line. Default branch on GitHub. New work
  merges here.
- **`NNN-feature-name`** — Spec-Kit feature branches, cut from
  `develop`, merge back into `develop`. Spec-Kit creates these on
  `/speckit-specify` with sequential numbering.
- **`release/x.y.z`** — cut from `develop` when freezing for release.
  Only fixes and release-prep commits land here. Merges to **both**
  `main` and `develop`.
- **`hotfix/<short>`** — cut from `main` for production fixes. Merges
  to **both** `main` and `develop`.

Non-spec work (ADR-only edits, infra config, dependency bumps) uses a
short-lived branch off `develop` with the Conventional Commit type as
the prefix (e.g. `docs/adr-029-protection`, `chore/bump-aspire`).

## Branch protection — ADR-029 + ADR-0087

Both `main` and `develop` enforce:

- ✅ PR required (no direct pushes)
- ✅ **Rebase-only merges** (no squash, no merge commits). Every
  feature-branch commit lands individually on the target branch.
- ✅ Required passing checks: build, unit, integration, NetArchTest,
  format/lint, secret scan, container smoke
- ✅ ≥ 1 approving review for PRs touching `src/` or `apps/web/`
  (docs-only PRs relaxed but still require checks)
- ✅ Force-push blocked
- ✅ Branch deletion blocked
- ⬜ Signed commits — deferred until GPG/SSH signing is set up

## Parallel slices — ADR-0109

Independent slices can be developed **concurrently**, each in its own git
worktree on its own branch off `develop`, each its own PR — by parallel agents
or contributors. The load-bearing constraint comes straight from rebase-only +
linear history above: **parallel branches that touch the same file collide.** A
batch is only parallelizable if its slices own **disjoint file sets.**

Treat these as **contention files** — single-owner per batch, or edit them
serially *before* the fan-out:

- `src/Shared.Kernel/*`, `src/Shared.Contracts/*`
- `src/AppHost/AppHost.cs`
- `apps/shared/*` (Dialog primitive, gateway client, `*.api.ts`)
- `e2e/support/*` and any spec touched by more than one slice
- `.github/workflows/ci.yml`, `Directory.Packages.props`, `global.json`

Clean splits: **one bounded context per agent**, or **one frontend feature +
its own e2e spec per agent**. The orchestrator integrates by rebase-merging in
dependency order; gates (ADR-0037) still bind. See ADR-0109.

Specialized **agent roles** per phase/concern live in `.claude/agents/`
(architect; infra/backend/frontend engineers; a constructive + an adversarial
tester; read-only backend/frontend reviewers). The orchestrator dispatches the
right role per slice and runs the matching reviewer before merge — ADR-0110.

## Commit messages — ADR-030

**Human commits** use [Conventional Commits](https://www.conventionalcommits.org/)
with scope = bounded context.

```
feat(camera-catalog): register camera by RTSP URL
fix(stream-distribution): handle SFU failover within 5 s
refactor(overlays): extract CEL evaluator to Shared.Kernel
docs(adr): add ADR-028 git workflow
test(automation): cover cron trigger conflict resolution
chore(repo): bump dotnet workload to 10.0.301
ci(workflows): cache aspire publish artefacts
```

Allowed **types:** `feat`, `fix`, `docs`, `refactor`, `test`, `chore`,
`perf`, `build`, `ci`.

Allowed **scopes:** the 9 bounded contexts —
`camera-catalog`, `stream-distribution`, `layout-composition`,
`system-variables`, `event-ingestion`, `overlays`, `automation`,
`identity`, `audit-observability` — plus `repo`, `infra`, `web`,
`tests`, `deploy`, `adr`, `workflows`.

**Body** explains *why*, not *what*. Required for non-trivial commits.

**No `Co-Authored-By` footer** (ADR-0086). Every commit is attributed
solely to the human author, regardless of LLM assistance. PR
descriptions remain the place to document significant LLM involvement.

**Breaking changes** use `!` after type/scope and a `BREAKING CHANGE:`
footer:

```
feat(api)!: rename camera.id to camera.publicId

BREAKING CHANGE: existing API consumers must use camera.publicId
instead of camera.id. Migration path: /docs/migrations/0042.md.
```

**Spec-Kit auto-commits** keep their `[Spec Kit] <stage>` prefix —
they're a separate namespace and don't need to conform.

There is no `commitlint`/Husky `commit-msg` hook today — Husky is
installed for the [pre-commit format hook](#pre-commit-format-hook), but
no `commitlint` dependency or `commit-msg` hook exists.
Non-conforming commit messages are caught only by review, not
tooling.

## Pull requests — ADR-031

PR title mirrors the squashed commit message (Conventional Commits
format). The repo's `.github/pull_request_template.md` provides the
body skeleton. **Mandatory sections:**

- **Linked** — spec(s) and ADR(s) the PR implements or amends.
- **Summary** — 2–4 bullets, what changed and why.
- **Latency budget impact** — which legs of the
  [latency budget](.specify/memory/constitution.md#iv-the-latency-budget-is-sacred)
  this PR touches, measured values vs budget. Use **`N/A`** if the PR
  is not on the streaming or overlay path.
- **Test plan** — checkbox list of what was tested and how.
- **Breaking change?** — `[ ] yes  [x] no`.

PR review:

- Reviewers may request additional context. Missing mandatory sections
  is a review blocker.
- `ultrareview` (cloud multi-agent review) is run by the author for
  PRs touching security boundaries: Identity & Authorization, Event
  Ingestion validation, StreamKeeper PTP/network code.

## CI gates — ADR-033

GitHub Actions runs the following on **every** PR into `develop` and
`main`. All are required for merge.

| Job | Tool |
|---|---|
| .NET build (Release) | `dotnet build` |
| .NET unit tests | xUnit |
| Boundary rules | `NetArchTest` (in test project) |
| Web build | `vite build` |
| Web type-check | `tsc --noEmit` |
| Web lint | ESLint |
| Web unit tests | `vitest run` |
| Secrets scan | `gitleaks` |
| Integration tests | Aspire AppHost via the `AspireFixture` (real Postgres, RabbitMQ, Keycloak, VersityGW, Azurite) |
| Container smoke | `aspire publish --target k8s` |

**Exemption:** PRs touching only `docs/`, `specs/`, or top-level `*.md`
skip integration and container smoke via `paths-ignore`. Format/lint
and secret scan still run.

Expect ~10–20 minutes per code PR. Self-hosted runners on the
roadmap once concurrency demands it.

## Versioning and releases — ADR-032

SemVer for the whole product. Tags only on `main`.

| Step | Action |
|---|---|
| 1. Feature work | Spec-Kit branch → PR → squash-merge to `develop`. Conventional Commit subject drives the change category. |
| 2. Cut release | `git checkout -b release/x.y.z develop` |
| 3. Stabilize | Only `fix`, `docs`, `chore` commits on the release branch. No new features. |
| 4. Tag and merge | PR `release/x.y.z` → `main`. After merge, tag `vx.y.z` on `main`. PR `release/x.y.z` → `develop` to pull stabilization fixes back. |
| 5. Changelog | Generated from Conventional Commits between this tag and the previous tag. Tool TBD (`release-please` or `changesets`). |

Pre-releases use `-alpha.N`, `-beta.N`, `-rc.N` suffixes. Hotfixes
bump patch and follow the same dual-merge pattern from `hotfix/<short>`.

## Code style — ADR-034 + ADR-0064 + ADR-0084

- **C#:** `dotnet format` enforces `.editorconfig` + Roslyn analyzers
  (`EnableNETAnalyzers=true`, `AnalysisLevel=latest`,
  `AnalysisMode=Recommended`) plus **SonarAnalyzer.CSharp**. Warnings
  are errors in `Release` builds, **except ADR-0084's five code-metric
  rules below, which are carved out via `WarningsNotAsErrors` and stay
  advisory.** The private-field naming rule's `IDE1006` is the second
  such carve-out: `dotnet build` now reports a leading underscore as an
  advisory warning, not a `Release` error (#2764).
- **TypeScript / React:** ESLint + Prettier with the configs shipped
  in `apps/web/`.
- **YAML / Markdown:** Prettier defaults.
- **Line length:** 160 (ADR-0064).
- **Code metric limits** — **advisory (warning, not build-failing)**, via
  SonarAnalyzer (ADR-0084):
  - Max LOC per file: **300** (S104)
  - Max LOC per method: **30** backend (S138). The **50 frontend** figure
    is ESLint's `max-lines-per-function`, a separate mechanism that is
    **not configured** — see ADR-0084's amendment.
  - Max parameters: **4** (S107)
  - Cyclomatic complexity: **≤ 10** (S1541)
  - Nesting depth: **≤ 3** (S134)
  - Test projects exempt — narrative test methods are valuable.

### Pre-commit format hook

`pnpm install` installs a Husky pre-commit hook (`.husky/pre-commit`, which
runs `scripts/pre-commit.mjs`) that checks the **staged** files against
CI's two format gates and blocks the commit if either would fail:

- **C#:** `dotnet format <owning project> --verify-no-changes --no-restore
  --exclude-diagnostics IDE1006 --include <staged .cs files>` — CI's
  `backend` flags, scoped to each file's nearest `.csproj` (above three
  projects, or when a staged file has no single owning project, it runs once
  against `SmartSentinelEye.slnx`). It checks the working-tree copy, because
  `dotnet format` cannot read the index, so with partial staging the C#
  verdict is for the working-tree file. The project must be restored
  (`dotnet restore`); a compile error from an unrestored project is reported
  as a tool failure with the restore command. A working-tree `.cs` file with
  CRLF line endings fails the `ENDOFLINE` check; the fix command resolves it.
- **Frontend:** `prettier --check` on the staged content of files inside
  `pnpm format:check`'s scope (`{apps,e2e}`, plus `playwright.config.ts`),
  honouring `.prettierignore`. Files outside that scope, such as `docs/`
  and `specs/`, are not checked, matching CI.

The hook only checks; it never rewrites your files or the index. The
failure output names each file and the command that fixes it
(`pnpm prettier --write <file>`, `dotnet format <project> --include
<file>`). A dotnet failure that is not a formatting verdict (a non-zero
exit other than 2, or exit 2 with a compile error such as an unrestored
project) is reported as a tool failure, with `dotnet restore <project>`
advice, and also blocks. A staged file Prettier cannot parse or git cannot
read is named ("could not parse" / "could not read") without a stack trace.
The hook checks only the staged files: a solution-wide `.editorconfig` or
`.prettierrc` change in a commit checks nothing beyond them, while CI
re-checks everything.

- **Skip once:** `git commit --no-verify`. CI's gates still apply.
- **Opt out of the install:** `HUSKY=0 pnpm install`. The install is also
  a no-op where there is no `.git` directory.
- **Worktrees:** `core.hooksPath=.husky/_` is set in the shared git config,
  so `.git/hooks` stop running for every worktree once any of them runs
  `pnpm install`. The hook scripts live in each worktree's own
  `.husky/_`, generated by `pnpm install`; a worktree without its own
  `.husky/_` runs no hooks at all.
- **GUI clients (Rider, Visual Studio):** Git runs the hook through its own
  `sh`, so `node` and `dotnet` must be on that `PATH`. Husky sources
  `~/.config/husky/init.sh` before each hook; set `PATH` there if needed.

### IDE code cleanup — don't bulk-run it

The C# house style is **`var` allowed anywhere, braces required on all
control flow**: `.editorconfig`'s `csharp_style_var_*` keys are all
`true:silent` — both spellings are legal, pick whichever reads better at the
call site (see `CLAUDE.md`'s house rules) — while `csharp_prefer_braces =
true:warning` is enforced as an error in `Release`, via the Roslyn analyzers
and the committed `SmartSentinelEye.slnx.DotSettings` (pins ReSharper to the
same).

**Do not bulk-run ReSharper / Rider _Cleanup Code_ or _Reformat Code_
across files, folders, or the whole solution**, and don't enable an
aggressive _Reformat and cleanup code on save_ profile. A solution-wide
cleanup pass produces large drive-by diffs — `var`-ification,
line-collapsing, brace churn — that:

- violate the smallest-change rule (ADR-0036) and bury the real change
  in noise,
- collide with everyone else's in-flight work on rebase, and
- for brace churn specifically, fight the one thing the enforcement
  above actually requires (braces are a build error in `Release`) —
  var-ification isn't itself a style violation (`var` is legal
  anywhere), but it is still exactly the unrelated diff noise the first
  bullet already rules out.

The committed `.DotSettings` already pins ReSharper to the house style,
so editor-default behaviour conforms — **keep it; don't override it
locally.** There is no automated whitespace safety net yet (see above);
review the diff before committing, rather than relying on a manual
sweep or an on-save cleanup profile to catch it. `AppHost` is exempt
from the brace rule (Aspire composition root, ADR-0105).

## Guided phased development — ADR-0037

Every feature or non-trivial change moves through **seven phases**.
Each phase has a concrete artifact and an **explicit gate** —
Claude Code stops between phases and asks for your confirmation
before continuing.

| # | Phase | Command(s) | Artifact | Gate |
|---|---|---|---|---|
| 1 | **Specify** | `/speckit-specify` (+ `/speckit-clarify`) | `specs/NNN-x/spec.md` | Spec reviewed; no `[NEEDS CLARIFICATION]` left. |
| 2 | **Plan** | `/speckit-plan` | `specs/NNN-x/plan.md` | Plan aligns with constitution + ADRs. |
| 3 | **Tasks** | `/speckit-tasks` + `/speckit-taskstoissues` | `tasks.md` + GitHub issues on Project #13 | Tasks atomic and independently testable. |
| 4 | **Implement** | `/speckit-implement` (Karpathy-guided) | Code + tests; format clean; analyzers clean | Tests green; commits follow ADR-0030. |
| 5 | **Verify** | `/verify` (or explicit run/test) | Verification note on the PR | Behaviour observed end-to-end. UI changes: run the app, click through golden + edge paths. Backend: Aspire AppHost integration green. Latency-sensitive: measured value per leg vs budget. |
| 6 | **QA / Review** | `/code-review`; `/security-review` if security-sensitive | Findings list, each resolved or noted | All findings resolved or carry written rationale in the PR. |
| 7 | **PR** | `gh pr create` with template; respond to CI | PR open against `develop`, template fully filled, CI green | Reviewer approval + green CI + merge. |

**Karpathy guidelines (ADR-0036)** are invoked automatically during
phases 4–6.

**Skipping a phase** is allowed only for trivial changes (typo fix,
dependency bump, comment-only). Write
`Phase X: skipped — <one-line reason>` in the PR body. Documentation-
and ADR-only PRs typically skip phases 5 and 6.

**Resumability.** Each phase's artifact is the resumption point. If
interrupted, the next session reads the latest artifact and continues
from there — no rework.

### Slash commands you'll use

```
/speckit-constitution   amend principles (rare; requires ADR)
/speckit-specify        phase 1; creates NNN-feature branch off develop
/speckit-clarify        de-risk ambiguities before planning (optional)
/speckit-plan           phase 2
/speckit-tasks          phase 3
/speckit-taskstoissues  push tasks into Project #13
/speckit-implement      phase 4
/speckit-checklist      (optional) completeness checklist
/speckit-analyze        (optional) cross-artifact consistency
/verify                 phase 5 — run the app / tests, confirm behaviour
/code-review            phase 6 — review the diff for correctness bugs
/security-review        phase 6 (security boundaries) — review for vulns
```

**Don't** write code outside this loop unless the work is docs / ADR /
infra (`chore`, `docs`, `ci`, `build` types) — those use a short
branch off `develop` and a docs-only PR.

## Coding behavior — Karpathy guidelines (ADR-0036)

The `andrej-karpathy-skills:karpathy-guidelines` skill is the
**baseline coding behaviour** for this repository. Whether the author
is human or an LLM agent, the same operational rules apply:

- **Smallest possible change.** Fix the bug, nothing else. Refactor
  changes shape, not behaviour. Don't mix.
- **Define "done" up front.** State the verifiable success criterion
  before writing code.
- **Surface assumptions; don't bury them.** Ask one or two clarifying
  questions before guessing. Mark unavoidable guesses in the PR body.
- **No speculative generality.** No abstractions for needs that don't
  exist yet — except the forward-compat interfaces in constitution §IX.
- **No drive-by error handling.** Validate at trust boundaries only.
  Swallowed exceptions are review blockers.
- **No drive-by comments.** Code says what; comments explain *why*,
  only when non-obvious. Task references belong in the PR body.
- **Read before write.** Mirror existing patterns; don't invent new
  ones without justification.

## Domain conventions — DDD

Driven by ADRs 0016, 0038–0045, 0066, 0069.

- **Bounded contexts (9)** are isolated. No cross-context project
  references; communicate only via `Shared.Contracts` integration
  events. Boundaries enforced by `NetArchTest` in
  `tests/Architecture.Tests/`.
- **Value objects are maximalist** (ADR-0038). Wrap every primitive
  at a domain boundary — IDs, semantic primitives (`Url`, `Percentage`,
  `Duration`), free-text fields (`CameraName`, `Description`).
  Framework-typed values (`DateTimeOffset`) may stay unwrapped.
- **Value objects are hand-written** sealed `record`s with private
  constructors, `.From(...)` factories, and `Ensure.That(...)`
  validation chains (ADR-0046, ADR-0059). They implement
  `IValueObject<T>` (ADR-0066).
- **Aggregate IDs are `Guid v7`** wrapped in `readonly record struct`
  with `IValueObject<Guid>` (ADR-0039, ADR-0090). Create with
  `Guid.CreateVersion7()`.
- **ID types use the `Identifier` suffix**, never `Id`
  (ADR-0090): `CameraIdentifier`, `LayoutIdentifier`,
  `OverlayIdentifier`, `OperatorIdentifier`, `KioskIdentifier`,
  `CellIdentifier`.
- **Properties and variables holding identifiers are named after the
  noun**, not the suffix (ADR-0094):
  ```csharp
  public OwnerIdentifier Owner { get; private set; }    // not OwnerIdentifier, not OwnerId
  var camera = CameraIdentifier.New();                  // not cameraIdentifier, not cameraId
  ```
- **Aggregate roots inherit `AggregateRoot<TId>`** which carries
  `Version` (ADR-0043) and the domain-event list. Behaviour lives on
  the aggregate — rich model, not anemic (ADR-0045).
- **Domain events** stay inside the context; **integration events**
  in `Shared.Contracts` with explicit `V<N>` suffix (ADR-0040,
  ADR-0073). Translation happens in a handler inside the publishing
  context.
- **Repository interfaces in `Domain/Repositories/`**, implementations
  in `Infrastructure/Persistence/` (ADR-0041). Per-aggregate
  interfaces only — no generic `IRepository<T>`.
- **Custom `Deconstruct(...)`** on value objects and request DTOs so
  endpoints can `var (name, url) = request;` (ADR-0069).
- **Plural variable names** for repository injections
  (`ICameraRepository cameras` — not `repository`, not `cameraRepo`).
- **No shortcuts or aliases** in any identifier (ADR-0091): spell out
  `Identifier`, `Repository`, `Manager`, `Configuration`, `Context`,
  `Database`, `Message`, `Authentication` / `Authorization`,
  `Request`, `Response`, `Service`, `Command`, `Query`, `Handler`,
  `Event`. Industry-standard exceptions (`Url`, `Json`, `Api`, `Sdk`,
  `Dto`, `Cqrs`, `Rbac`, `Ptz`, `Rtsp`, `Onvif`, etc.) remain.
- **Domain folder structure: per aggregate** (ADR-0092). Each
  aggregate root gets its own folder containing the aggregate, its
  identifier, all value objects, the repository interface, and an
  `Events/` subfolder for its domain events:
  ```
  CameraCatalog.Domain/
    Camera/
      Camera.cs, CameraIdentifier.cs, CameraName.cs, RtspUrl.cs,
      ICameraRepository.cs,
      Events/CameraRegisteredDomainEvent.cs
    CameraGroup/
      …
  ```
- **Domain events named `<Aggregate><Verb>DomainEvent`** to
  distinguish from integration events (`<Aggregate><Verb>V1`).

## Application & infrastructure conventions

Driven by ADRs 0042, 0047–0051, 0057, 0070, 0071, 0072.

- **Application folder structure: per message kind** (ADR-0093). Top-
  level folders `Commands/`, `Queries/`, `EventHandlers/`, `DTOs/`.
  Each command/query has its own file plus a paired
  `<Verb><Aggregate>Errors.cs`; handlers live in a `Handlers/`
  subfolder:
  ```
  CameraCatalog.Application/
    Commands/
      RegisterCameraCommand.cs, RegisterCameraErrors.cs,
      Handlers/RegisterCameraCommandHandler.cs
    Queries/
      GetCameraByIdentifierQuery.cs, …
      Handlers/GetCameraByIdentifierQueryHandler.cs
    EventHandlers/
      CameraRegisteredDomainEventHandler.cs       (in-process)
      OperatorRevokedIntegrationEventConsumer.cs  (from RabbitMQ)
    DTOs/
      CameraDto.cs
  ```
- **Handlers** implement `ICommandHandler<TCommand, TResult>` or
  `IQueryHandler<TQuery, TResult>` from `Shared.CQRS`. **Wolverine
  dispatches them under the hood** (ADR-0042, ADR-0057). Application
  code does not import Wolverine types.
- **Return `Result<T, Error>`** for expected business failures, with
  a sealed-record error hierarchy per handler (ADR-0047). Per-handler
  errors inherit from `ApiError(string Code, string Message,
  HttpStatusCode Status)` (ADR-0089) so endpoints emit RFC 7807
  Problem Details without per-case mapping. Exceptions are reserved
  for bugs and infra; never swallowed.
- **Use `Option<T>`** from `Shared.Kernel` for absences. NRT is
  **disabled** at the solution level (ADR-0048).
- **Every public async method takes `CancellationToken ct` as the
  last parameter** (ADR-0049). No `ConfigureAwait`. No
  sync-over-async.
- **Inject `ILogger<T>`**; Serilog provides the implementation;
  structured fields only (`{CameraId}` placeholders, not string
  interpolation) (ADR-0050).
- **DI registration** lives in per-context `Add<Context>{Infrastructure,Api}`
  extension methods (ADR-0051). No assembly scanning for application
  code; Wolverine's handler discovery is the framework exception.
- **API style: Minimal APIs only** (ADR-0070). Endpoints registered
  via `Map<Context>Endpoints` static methods; handlers are static
  local functions inside the registration method.
- **CQRS read models** use Marten inline projections in Postgres
  (ADR-0071) for event-sourced contexts (Overlays, Automation).
  Reads bypass the event stream.
- **Multi-step sequences** use **Wolverine sagas** with explicit
  state machines and compensating actions (ADR-0072). Single-step
  rules do not use sagas.
- **Wolverine defaults** (ADR-0088): per-module queue isolation
  (`{moduleQueuePrefix}.{eventType.FullName}`) prevents competing-
  consumer races; eager transaction mode wraps every handler in an
  EF / Marten transaction; Postgres-backed outbox per context.
- **Database migrations** run via the dedicated
  `SmartSentinelEye.MigrationRunner` worker, ordered before any Api
  starts (ADR-0067). Api services never run migrations themselves.

## Testing conventions

Driven by ADRs 0052–0054, 0063, 0065, 0068, 0081.

| Concern | Choice |
|---|---|
| Framework | xUnit |
| Assertions | **Shouldly** (MIT-licensed, fluent) |
| Mocking | **Moq** for interfaces; **hand-written fakes** for repositories/stateful collaborators |
| Real infrastructure | Real containers via the Aspire fixture (`AspireFixture`, `DistributedApplicationTestingBuilder`); no Testcontainers — ADR-0103 |
| Naming | Sentence-style with underscores: `Register_a_camera_with_valid_input_returns_the_new_id()` |
| Test data | Hand-written fluent builders in `tests/.../Builders/`. No AutoFixture. |
| Layout (initial) | `tests/Architecture.Tests/` + `tests/Integration.Tests/` only; per-context per-layer test projects added per-feature |

**Coverage gates** (CI-enforced, ADR-0065):

- `<Context>.Domain` ≥ 90%
- `<Context>.Application` ≥ 80%
- `Shared.Kernel` and `Shared.Contracts` ≥ 90%
- `<Context>.Infrastructure` and `.Api` — no gate (integration tests
  cover them).

Bypass via PR label `coverage-exempt` (requires justification).

**Test pyramid shape is intentionally not fixed** (ADR-0081) — it
emerges from real defect-discovery data once features ship.

## Frontend conventions

Driven by ADRs 0074–0080.

- **Two apps** (ADR-0074): `apps/management-web/` (admin + operator)
  and `apps/kiosk-web/` (always-logged-in display). Shared code in
  `apps/shared/`.
- **Redux Toolkit + RTK Query** for state (ADR-0075). One store per
  app; real-time updates dispatch into the store.
- **Realtime transport is SignalR** (ADR-0152), with transport
  negotiation (WebSockets → SSE → long polling, configuration-derived,
  not yet observed) handled inside it. Server side:
  `LayoutLifecycleHub` at `/hubs/layouts`, sending through
  `ILayoutLifecycleBroadcaster`. Client side: `@microsoft/signalr` in
  `apps/shared/src/realtime/layoutHub.ts`. Operator commands go over
  REST, not the realtime channel.
- **UI primitives** built on Radix UI + Tailwind tokens (ADR-0077,
  ADR-0078). All visual code in `apps/shared/ui/`. No external
  component library.
- **Forms** use React Hook Form + Zod (ADR-0079). One Zod schema per
  concept, reused across form validation and API client types.
- **Browser auth**: `react-oidc-context` for the management app
  (auth-code with PKCE), **custom flow for kiosk** using
  device-bound `client_credentials` (ADR-0080).
- **Imports and exports** (spec 492, enforced by eslint in every app's
  `src`):
  - A relative import has **no extension**: `./Button`, not
    `./Button.js`. The suffix names a file TypeScript would emit, and
    nothing here emits (`noEmit`, Vite bundles, Bundler module
    resolution), so it tells a reader nothing true. Dynamic imports and
    `vi.mock` paths follow the same rule. Config files Node evaluates
    directly (`vite.config.ts`) keep the extension they need and are
    outside `src`.
  - **Named exports.** A default export is allowed only where a tool
    requires one: the two federated surfaces the shell reads as
    `module.default`, and the federation runtime plugin's factory.
  - **A re-export file is a package's public entry.** `export * from`
    and `export { x } from` are allowed only in the `apps/shared` files
    its `exports` map publishes and that re-export on purpose (the
    barrels, and `CameraViewer`). Elsewhere, import from the module that
    defines the thing: a second path to the same code hides the real
    dependency and makes cycles and moves harder to see. The rule stops
    an accidental barrel; adding a deliberate one means editing
    `eslint.frontend-imports.mjs`, where a reviewer sees it.
  - **What the rules cannot see:** a specifier built at runtime, and
    files `eslint src` does not lint.

## ADRs — when to write one

Write a new `docs/adr/NNNN-<slug>.md` when you:

- Change anything in the constitution.
- Pick a new technology or library.
- Change a bounded context boundary, message schema, or persistence
  choice.
- Decide a non-trivial policy (security, retention, latency budget).
- Supersede or partly undo a previous ADR.

ADR template lives in `docs/adr/_template.md`. Keep them short — one
context, one decision, one consequences section.

## CODEOWNERS and issue templates — ADR-035

- `.github/CODEOWNERS` currently assigns all reviews to
  [@notonlywhite](https://github.com/notonlywhite). Per-context owners
  added as the team grows.
- `.github/ISSUE_TEMPLATE/` has bug, feature, and ADR-proposal
  templates. Open-ended discussions go in **GitHub Discussions**, not
  Issues.

## Security and secret handling

- No secrets in the repo. `.env*` are gitignored.
- `gitleaks` runs in CI; a hit blocks the PR.
- Reportable security issues: please use
  [GitHub Security Advisories](https://github.com/smartsolutionslab/smart-sentinel-eye/security/advisories/new),
  not public issues.

---

If you spot drift between this document and reality, file a PR with
type `docs`. This document is meant to match what we actually do — if
it doesn't, one of the two is wrong.
