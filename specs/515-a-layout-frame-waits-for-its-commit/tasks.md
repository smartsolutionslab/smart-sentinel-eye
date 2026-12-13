# Tasks: A layout frame waits for its commit

**Spec**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Issue**: #3307. This is a feature-level issue; there are no
per-task issues. Board membership on Project #13 could not be read: this agent's token lacks `read:project` (A4). The orchestrator's
selection from the board is the gate's evidence.

**Engineer**: backend only (LayoutComposition Application and Infrastructure, plus one domain doc). No contract, AppHost, migration,
ServiceDefaults, frontend or e2e change, so there is **no foundational task** and nothing blocks a fan-out. The slice is too small to
split across engineers.

**Phase 4a colour: RED** (behaviour-changing).

- R1-R7 and I1-I3 must be observed failing **on an assertion** against unfixed code, for the reasons in plan *Tests*. Their verbatim
  output is quoted in the PR.
- G1 and the plan's "must pass unmodified" list are guards, expected green both before and after.
- A red test that arrives green is a phase-4 failure: stop and report it, do not adjust it.
- T002 is the one behaviour-preserving step. It is a test-construction refactor, observed green before and after.

**Docker and the stack.** Docker is up locally (29.5.2). One Aspire stack per machine: run `docker ps` first. On 2026-12-13 a stack
from another worktree was already running. Never stop a stack you did not start. If the stack is unavailable, record the gap verbatim:
the unit reds still carry the gate, and CI is authoritative for I1-I3.

**Forbidden in every task**

- Production code you may not touch: `src/Shared.Contracts/**`, `src/ServiceDefaults/**`, `SignalRLayoutLifecycleBroadcaster.cs`,
  `LayoutLifecycleHub.cs`, `Layout.cs`, every command handler and endpoint, `LayoutRepository.cs` (its comment already states the rule),
  `src/AppHost/**`, `apps/**`, `docs/adr/**` and `.specify/memory/constitution.md`.
- `durableOutboxMessageTypes` is not edited.
- The engineer (T020-T026, T031-T035) edits **no test file**. The test files of T002-T009 and T027-T028 are fixed once they are
  committed.

Format: `[ID] [P?] [Story] (role) Description. Files. Depends on.`

## Phase 1: Baseline

- [ ] **T001** [US1] (test-writer) On the branch with a clean tree, run `dotnet test tests/LayoutComposition.Application.Tests`,
      `dotnet test tests/LayoutComposition.Infrastructure.Tests` and
      `dotnet test tests/Architecture.Tests --filter FullyQualifiedName~LayoutCompositionRegistrationCharacterisationTests`, then record
      the pass counts. If anything is already red, stop and report it. Files: none.

## Phase 2: Red first (test-writer; tests and test helpers only)

- [ ] **T002** [US1] (test-writer, **characterisation, green**) Add
      `tests/LayoutComposition.Application.Tests/Fakes/DomainEventHandlerFactory.cs`:
      `Create<T>(FakeEventBus, FakeLayoutLifecycleBroadcaster)` via `ActivatorUtilities.CreateInstance<T>` (plan, *Unit, application
      layer*). Switch every `new LayoutRevision{Published,Archived}DomainEventHandler(...)` in the three files below to it, and change
      nothing else. Run the project and confirm the same pass count as T001 with every test unmodified apart from its construction line.
      Commit `test(layout-composition): build the layout domain-event handlers through DI in their tests`; it builds on its own.
      Files: `Fakes/DomainEventHandlerFactory.cs` (new),
      `EventHandlers/LayoutRevisionPublishedDomainEventHandlerTests.cs`,
      `EventHandlers/LayoutRevisionArchivedDomainEventHandlerTests.cs`,
      `EventHandlers/LayoutRevisionPublishedTileMappingCharacterisationTests.cs`. Depends on T001.
- [ ] **T003** [P] [US1] (test-writer) **R1, R2** and the two supersession deletions, exactly as in plan *Unit, application layer*.
      Delete `BroadcastCountingBus` with the test that used it. Files: the three test files of T002. Depends on T002.
- [ ] **T004** [P] [US1] (test-writer) **R3** and **G1** in `tests/LayoutComposition.Infrastructure.Tests/LayoutRepositoryFrameTests.cs`
      (new; private nested fakes; real handlers registered by type; unconnected Npgsql). Depends on T001.
- [ ] **T005** [P] [US1] (test-writer) **R4, R5, R6** in `tests/LayoutComposition.Infrastructure.Tests/LayoutLifecycleRelayTests.cs`
      (new). This is a Wolverine host with stubbed transports and `AllowedButWarn`, with a recording broadcaster and a capturing logger
      provider. Each test asserts that `ChainFor<T>()` is not null before it invokes. Depends on T001.
- [ ] **T006** [P] [US1] (test-writer) **R7**: append the two registration lines after `WallSceneChangedV1Handler`'s in
      `tests/Architecture.Tests/Persistence/LayoutCompositionRegistrationCharacterisationTests.cs`. Depends on T001.
- [ ] **T007** [P] [US1] (test-writer) **I1, I2, I3** in
      `tests/Integration.Tests/LayoutComposition/LayoutFramesFollowTheCommitIntegrationTests.cs` (new; `[Collection(AspireCollection.Name)]`,
      `ResetLayoutCompositionAsync` in `InitializeAsync`). Use the lock-hold procedure in plan *Integration*. Give the class a summary of
      at most four lines saying why the race is held at the database. Append
      `|FullyQualifiedName~SmartSentinelEye.Integration.Tests.LayoutComposition.LayoutFramesFollowTheCommitIntegrationTests.` to
      `tests/Integration.Tests/ci-shards/shard-3.filter`; it stays one line. Files: the new class and `shard-3.filter`. Depends on T001.
- [ ] **T008** [US1] (test-writer) Run the three unit projects and the Architecture filter. Then, on the stack, run
      `dotnet test tests/Integration.Tests --filter FullyQualifiedName~LayoutFramesFollowTheCommitIntegrationTests`. Return the
      **verbatim output**:
      - R1-R7 and I1-I3 red, each on its stated assertion;
      - G1 green;
      - every pre-existing test green.

      `dotnet build -c Release` must be clean, so the red commit builds on its own. Commit
      `test(layout-composition): a layout frame must not leave before its commit (red)`. Files: none beyond T003-T007.
      Depends on T003-T007.

## Phase 2b: Adversary (test-adversary; its tests are fixed once committed)

- [ ] **T009** [US1] (test-adversary) Assume the planned fix is wrong and hunt. Each test must compile against the T008 commit, and its
      colour there must be stated. At minimum:
      - **(a)** a lost race on `POST .../revert`: no `Archived` frame, 409. Integration, in T007's class or a sibling that is added
        to `shard-3.filter`.
      - **(b)** a commit cancelled with `OperationCanceledException`, which is what an aborted request does: no frame. Unit, in a new
        file beside T004's.
      - **(c)** a commit failing with a non-concurrency `DbUpdateException`: no frame.
      - **(d)** `Metadata.Fab` that is whitespace, or that `FabIdentifier.From` refuses: no frame to any group, and the failure is
        visible (log, or Wolverine's error path) rather than silent.
      - **(e)** two committed publishes in quick succession: every frame names a revision that is Published or Archived at the moment
        it is read.

      Report the risks you cannot pin as tests, notably duplicate delivery (A2), as findings, **not** as gating tests that would stay
      red after a correct fix. Commit `test(layout-composition): adversarial cases for post-commit layout frames`; it builds on its
      own. Files: new test files only, plus `shard-3.filter` if a new integration class is added. Depends on T008.

## Phase 3: Fix (backend-engineer; receives T008's and T009's output as its brief; edits no test file)

- [x] **T020** (ce1b4f6e) [US1] (backend-engineer) Add the four `[LoggerMessage]` entries (plan, *Where the change lives*). Files:
      `src/LayoutComposition/Application/Log.cs`. Depends on T009.
- [x] **T021** (ce1b4f6e) [P] [US1] (backend-engineer) Create `LayoutRevisionPublishedV2Handler.cs` and `LayoutRevisionArchivedV1Handler.cs`
      exactly in the plan's shape: guard, destructure, no-fab drop with Warning, broadcast, Debug log. The doc comment is one or two
      lines of why. Files: `src/LayoutComposition/Application/EventHandlers/LayoutRevisionPublishedV2Handler.cs` and
      `.../LayoutRevisionArchivedV1Handler.cs` (new). Depends on T020.
- [x] **T022** (ce1b4f6e) [P] [US1] (backend-engineer) Remove the broadcaster dependency and call from both domain-event handlers and trim their
      summaries. Files: `src/LayoutComposition/Application/EventHandlers/LayoutRevisionPublishedDomainEventHandler.cs` and
      `.../LayoutRevisionArchivedDomainEventHandler.cs`. Depends on T020.
- [x] **T023** (ce1b4f6e) [US1] (backend-engineer) Register both subscribers after `WallSceneChangedV1Handler` and widen the comment to the
      three same-context relays. Files: `src/LayoutComposition/Infrastructure/LayoutCompositionInfrastructureModule.cs`.
      Depends on T021.
- [x] **T024** (ce1b4f6e) [P] [US1] (backend-engineer) Make the comment true: the domain event is no longer translated "to a SignalR broadcast".
      Files: `src/LayoutComposition/Domain/Layout/Events/LayoutRevisionPublishedDomainEvent.cs`. Depends on T020.
- [x] **T025** (ce1b4f6e, 99da3768) [US1] (backend-engineer) Run the three unit projects, the Architecture project, and on the stack the T007/T009
      integration classes plus `SignalRRevocationIntegrationTests`, `LayoutLifecycleIntegrationTests`,
      `AggregateVersionConflictIntegrationTests` and `OverlayFrameFabScopingIntegrationTests`. Everything must be green and unmodified.
      Run the SC-003 counterfactual and confirm R1, R3 and I1 go red, then revert it. Run `dotnet build -c Release` (clean, no new
      warnings) and `dotnet format --verify-no-changes` on the touched projects. Keep the outputs, the printed archive→push figure
      (SC-002) and I1's frame counts (FR-007) for the PR. Commit
      `fix(layout-composition): send layout hub frames from the integration-event subscribers, after the commit`; it builds on its
      own, with no `--no-verify` and no `Co-Authored-By`. Depends on T021-T024.
      Closed by T034. Was open on ce1b4f6e: unit 276/202/38 and Architecture 3307 green; format and Release build clean; the seven
      T007 and adversarial integration tests green cold and warm; I1 counts Published=2, Archived=2. But
      `SignalRRevocationIntegrationTests` fails its 1000 ms guard on a fresh stack (1117-5160 ms against 97 ms unfixed), because the
      first archive per process waits on the relay chain's first-use code generation. A second archive on the same stack measured
      23 ms. SC-003 counterfactual not run; the red output of T008 stands for it.
      T034 evidence (99da3768): guard alone on three fresh stacks 58, 111 and 24 ms; I1 Published=2, Archived=2; 22 of 22 integration
      green; unit 276/202/40, Architecture 3307; start-up builds 1086 ms (V2) and 19 ms (V1).
      **Diagnosed** (plan, *Revision 1*). The process's first handler-chain build includes the C# compiler's cold start, and the
      archive's relay waits for the publish relay's build behind Wolverine's process-wide lock. **Closed by T034**, which re-runs
      this whole list against the warm-up.
- [x] **T026** (585b6f8d) [P] [US1] (backend-engineer) Add the two subscribers to *Consumed* and correct the relay count in the sentence
      below the table. Commit `docs(domain): layout composition relays its own layout events to the hub`. Files:
      `docs/domain/layout-composition.md`. Depends on T025.

## Phase 3b: Cold start (Revision 1; plan, *Revision 1*)

**Phase 4a colour: RED.** The guard `SignalRRevocationIntegrationTests` is already observed red cold, and stays unmodified: 1117,
1224, 1617 and 5160 ms on ce1b4f6e, and 1607 ms in the diagnosis probe (lane file `diag_3307.txt`). R8 and R9 are new. They must
fail on an assertion against 5a4579f0. A red test arriving green is a phase-4 failure.

- [x] **T027** (739777e5) [P] [US1] (test-writer) **R8**: append `"Singleton IHostedService -> LayoutRelayWarmUpHostedService"` after the
      `"Scoped ITransactionalCommit -> OutboxTransactionalCommit<LayoutCompositionDbContext>"` line of `ExpectedRegistrations`. Files:
      `tests/Architecture.Tests/Persistence/LayoutCompositionRegistrationCharacterisationTests.cs`. Depends on 5a4579f0.
- [x] **T028** (739777e5; R9b anchor 1e50b0d7) [P] [US1] (test-writer) **R9a** and **R9b** in `tests/LayoutComposition.Infrastructure.Tests/LayoutRelayWarmUpTests.cs`
      (new), exactly as in plan *Tests (Revision 1)*. The warm-up type is looked up by its full name, and that lookup is the red. The
      host copies `LayoutLifecycleRelayTests`' shape, with private nested fakes. The `HandlerGraph` category logs at Debug. Give the
      class a summary of at most three lines saying why the observable is Wolverine's build log rather than a timing. Files: the new
      file only. Depends on 5a4579f0.
- [x] **T029** (739777e5; red output in the PR body) [US1] (test-writer) Run `dotnet test tests/LayoutComposition.Infrastructure.Tests` and
      `dotnet test tests/Architecture.Tests --filter FullyQualifiedName~LayoutCompositionRegistrationCharacterisationTests`. Return
      the **verbatim output**: R8, R9a and R9b red on their assertions, and every other test green. `dotnet build -c Release` must be
      clean. Commit `test(layout-composition): the layout relay chains are built before the first frame (red)`. It builds on its own.
      Depends on T027 and T028.

**Engineer (backend-engineer).** The brief is T029's output, plus plan *Revision 1* and the lane file `diag_3307.txt`. The engineer
edits **no test file**. The forbidden-files list above still applies, and `Directory.Packages.props` joins it.

- [x] **T031** (99da3768) [US1] Add `RelayHandlerBuiltAtStartup` (Information) to `src/LayoutComposition/Infrastructure/Log.cs`, exactly as in
      plan *Decision*. Depends on T029.
- [x] **T032** (99da3768) [US1] Create `src/LayoutComposition/Infrastructure/LayoutRelayWarmUpHostedService.cs`, exactly as in plan
      *Decision*:
      - `public sealed`, constructor `(HandlerGraph handlers, ILogger<LayoutRelayWarmUpHostedService> logger)`;
      - in `StartAsync`, build `LayoutRevisionPublishedV2` and then `LayoutRevisionArchivedV1` synchronously with
        `handlers.HandlerFor(...)`, logging each duration;
      - no `BackgroundService`, no try/catch, no null check;
      - a doc comment of at most two lines of why.

      Depends on T031.
- [x] **T033** (99da3768) [US1] Register `builder.Services.AddHostedService<LayoutRelayWarmUpHostedService>();` directly after the
      `AddWolverineForContext<LayoutCompositionDbContext>(…)` call in `AddLayoutCompositionInfrastructure`. Add one line of why: it
      must start after Wolverine's runtime has built the handler graph. Files:
      `src/LayoutComposition/Infrastructure/LayoutCompositionInfrastructureModule.cs`. Depends on T032.
- [x] **T034** (99da3768) [US1] Re-run **T025's whole list** on top of T033: unit, Architecture, the T007/T009 integration classes, the four
      integration guards, the Release build and `dotnet format --verify-no-changes`. Add:
      - R8, R9a and R9b green;
      - SC-002 cold: `SignalRRevocationIntegrationTests` **alone** on at least three fresh stacks, quoting every figure;
      - SC-005: layout-composition's two `Built the … relay handler at start-up` lines, followed by its `Now listening on` line.

      Commit `fix(layout-composition): build the layout relay chains at start-up, before the first frame`. It builds on its own and
      touches no test file; no `--no-verify`, no `Co-Authored-By`. Then tick T025 and T034 with both fix SHAs. If the cold guard
      still fails, stop and report the figures; do not adjust anything. Depends on T033.
- [x] **T035** (79a8058d) [P] [US1] Add one sentence to `docs/domain/layout-composition.md:140`: the two layout relays' chains are built at
      start-up, so the first frame after a restart does not wait on code generation. Commit
      `docs(domain): layout composition builds its layout relay chains at start-up`. Depends on T034.

## Phase 4: Verify

- [x] **T030** (891fd9ff) [US1] (orchestrator / `/verify`) Phase 5 per plan *Verification* and plan *Verification additions (Revision 1)*.
      The PR body quotes:
      - T008's red output, T029's red output, and the guard's cold red figures from T025 and `diag_3307.txt`;
      - T025/T034's green output, and the cold archive→push figures from at least three fresh stacks;
      - the start-up build lines;
      - the frame counts;
      - the supersession list for the two deleted tests.

      Depends on T034, T035 and the PR.
      Observed on a dev stack at 891fd9ff (lane file `verify_3307.md`). Under a 100 ms commit, each relay span started after
      the request's own `COMMIT` duration had elapsed: 89.3/105.1/103.6 ms after `RELEASE SAVEPOINT` against 87.4/104.1/102.7 ms.
      The two start-up lines preceded `Now listening on`. On develop (71118f14), the frame reached the client before the commit
      ended, in 4 of 6 requests before the `UPDATE` began.

## Dependencies

```
T001 → T002 (own commit) → T003 ─┐
T001 → (T004 ∥ T005 ∥ T006 ∥ T007) ┴→ T008 (red commit) → T009 (adversary commit)
     → T020 → (T021 ∥ T022 ∥ T024) → T023 → T025 (fix commit) → T026 (docs commit) → PR → T030
```

Revision 1, on top of 5a4579f0:

```
(T027 ∥ T028) → T029 (red commit) → T031 → T032 → T033 → T034 (fix commit; closes T025) → T035 (docs commit) → PR → T030
```

T027 and T028 own disjoint files. There is no foundational task: nothing in `Shared.*`, the AppHost or `ServiceDefaults` changes.

T004-T007 own disjoint files and can start beside T002 (ADR-0109). All of them land together in T008's commit, which is the one that
must show red.

## Follow-ups for the orchestrator to file (not this spec's work)

1. **ADR-0185 `:300` is stale** after this spec: two more declared types now have a same-context handler. Doc-only, for the owner;
   the lane may not edit ADRs.
2. **Same-context relays run twice** (A2). I1 counted 2 per type, and the diagnosis probe saw the same for walls. **File it.** It
   applies to `WallSceneChangedV1Handler` too.
3. **A cell leaves a still-live layout when a newer revision is published** (`LayoutGrid.tsx:96-100` ignores the revision number).
   Candidate; intent unchecked.
4. **SystemVariables' domain-event handlers take `IOverlayTextVersions`.** Check them against ADR-0088's "publish and nothing else"
   rule. Candidate; unchecked.
5. **Every other Wolverine chain is still built on first use, in every context** (Revision 1). In each process, the first build
   carries the C# compiler's cold start: 1.4-2.9 s measured here. That includes the §IV-path consumers. The options are a warm-up
   per context, a warm-up of all chains in `WolverineDefaults`, or `TypeLoadMode.Static` with pre-generated code. All are
   solution-wide, so **this is for a human, ADR-shaped**. Link spec 023: its unexplained "about 5 s per new message type" fits
   each type on its journey being the first build in a different consuming process. That is a candidate, not verified. The
   instrument is `Wolverine.Runtime.Handlers.HandlerGraph` at Debug.

## Phase 6 closures

- [x] S1/CR4: the warm-up checks `ChainFor` first and throws `InvalidOperationException` naming the type; R9c green (705a3b01).
- [x] CR5: the relay logs say "Relayed ... to the broadcaster" (705a3b01).
- [x] CR2: the Archived relay summary states frames carry no ordering guarantee (705a3b01).

