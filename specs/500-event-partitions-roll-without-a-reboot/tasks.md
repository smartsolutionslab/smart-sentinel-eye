# Tasks: Event partitions keep rolling while event-ingestion runs

**Spec**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Issue**: #3294. No per-task issues. **Board gate**: on 2026-12-10
#3294 was **not** on Project #13 and had no `agent:ready` label (`gh issue view 3294 --json projectItems,labels`). The orchestrator adds
it before phase 4 (`gh project item-add 13 --owner smartsolutionslab --url <issue-url>`).

**Engineer**: backend (EventIngestion.Infrastructure only). No AppHost, contract, migration, realm, frontend or e2e change, and no change to
`MigrationRunner/Program.cs`.

**Phase 4a colour: red (behaviour-changing).**

- R1, R2 and R3 must each be observed failing on code that has T001 applied and nothing else, and their output must be quoted verbatim in
  the PR.
- A red caused by a compile error does not count.
- A test that arrives green is a phase-4 failure: stop and report it. Do not adjust the test.
- This is **not** a refactor plus a fix. Moving the roll step serves only the fix, and the guards listed in plan "Tests" cover what it must
  preserve.

**Never touched**:

- Every guard listed in plan "Tests"; each must pass **unmodified**.
- `MigrationRunner/Program.cs`, `FabPartitionProvisioner.cs`, `CatalogFabStorageReadiness.cs`.
- The integration shard filters.
- The engineer may not edit any test file below.

**§IV: leg touched: Event → overlay state** (see the spec header).

Format: `[ID] [P?] [Story] Description`. One story. T001 is foundational and blocks every other task. After T001, the three test-writer
tasks own disjoint files and can run as `[P]`. The engineer tasks share files and run in order.

## Phase 1: Foundational declarations (backend)

- [ ] **T001** [US1] *Declarations only*, so the tests compile against the real names and fail on behaviour. This follows spec 320's T001
      precedent. Add:
  - `src/EventIngestion/Infrastructure/Persistence/EventPartitionRollover.cs`: the class and its primary constructor (plan item 1), plus
    `RollAsync(DateTimeOffset, CancellationToken)` and `static BuildMonthlyPartitionDdl(string, DateTimeOffset)`, both throwing
    `NotImplementedException`.
  - `src/EventIngestion/Infrastructure/Persistence/EventPartitionRolloverHostedService.cs`: the class, the public and internal constructors
    (plan item 3), `TickInterval`, and `ExecuteAsync` throwing `NotImplementedException`.
  - Neither type is registered. The migrator, the modules and `Log.cs` are untouched.
  - Release build clean. Every existing test still green. Record the baseline pass counts of `EventIngestion.Infrastructure.Tests`,
    `Architecture.Tests` and `MigrationRunner.Tests`. If anything is already red, stop and report it.

## Phase 2: Red first (test-writer; depends on T001)

- [ ] **T002** [P] [US1] R1 in `tests/Architecture.Tests/Persistence/EventIngestionRegistrationCharacterisationTests.cs`: insert the two
      expected lines (plan "Tests", R1) directly after the `FabPartitionProvisioner` line. Change nothing else in the file.
- [ ] **T003** [P] [US1] R2 in a new `tests/EventIngestion.Infrastructure.Tests/EventPartitionRolloverHostedServiceTests.cs`, plus
      `tests/EventIngestion.Infrastructure.Tests/Fakes/ManualTimeProvider.cs`. The fake is a copy of
      `tests/Identity.Infrastructure.Tests/Fakes/ManualTimeProvider.cs`, changed only in its namespace. Five facts, as in plan "Tests", R2.
      Use the internal constructor and the existing `RecordingLogger`. Write the 24 h values into the test instead of reading
      `TickInterval`.
- [ ] **T004** [P] [US1] R3 in a new `tests/EventIngestion.Infrastructure.Tests/EventPartitionRolloverDdlTests.cs`, as in plan "Tests", R3.
      Expected statements are written out in full, byte for byte the shape the migrator issues today (quoted identifiers, `'yyyy-MM-01'`
      bounds, trailing `;`).
- [ ] **T005** [US1] R4 in `tests/Integration.Tests/EventIngestion/FabPartitionProvisioningIntegrationTests.cs`: add
      *A_provisioned_fab_has_storage_two_months_ahead*, using the class's existing helpers. No filter change; the class is already in
      shard 1. Its file is disjoint from T002-T004. It is not marked `[P]` only because running it needs the one local stack.
- [ ] **T006** [US1] Run the tests and return the output **verbatim**.
  - `dotnet test tests/EventIngestion.Infrastructure.Tests tests/Architecture.Tests`: every new R2 and R3 fact red on
    `NotImplementedException`, R1 red on the two missing registrations, and every pre-existing test green.
  - Stop any running AppHost, then run `dotnet test tests/Integration.Tests --filter "FullyQualifiedName~FabPartitionProvisioningIntegrationTests"`.
    Expect R4 red and the existing facts green. If no stack can boot locally, say so; R4 is then first observed in CI.
  - Depends on T002-T005.

## Phase 3: Fix (backend; receives T006's output as its brief)

- [ ] **T007** [US1] `EventPartitionRollover.cs`: implement `BuildMonthlyPartitionDdl` (horizon of three UTC months) and `RollAsync`
      (discovery moved from the migrator, then statements, with logs unchanged). Then change `EventPartitionRolloverMigrator.cs` (plan
      item 2): provision, then `rollover.RollAsync(DateTimeOffset.UtcNow, ct)`, and rewrite the class summary without the CronJob claim
      (FR-007). R3 green. Depends on T006.
- [ ] **T008** [US1] `EventPartitionRolloverHostedService.cs`: `ExecuteAsync` per plan item 3. `Log.cs`: add
      `EventPartitionRolloverFailed`. R2 green. Depends on T007.
- [ ] **T009** [US1] Registrations: `EventIngestionPersistenceModule.cs` gets the `EventPartitionRollover` singleton and the rewritten
      comment. `EventIngestionInfrastructureModule.cs` gets `AddHostedService<EventPartitionRolloverHostedService>()` in `AddPersistence`
      (plan items 4 and 5). R1 green, and `PersistenceCompositionCharacterisationTests` green unmodified. Depends on T008.
- [ ] **T010** [US1] Run `EventIngestion.Infrastructure.Tests`, `Architecture.Tests` and `MigrationRunner.Tests`: all green, with every
      guard unmodified.
  - Run the two counterfactuals from plan "Tests" (2-day tick, 2-month horizon), confirm each goes red, revert, and keep both outputs for
    the PR.
  - Stop any running AppHost, then run `FabPartitionProvisioningIntegrationTests`, `FabStorageRefusalIntegrationTests` and
    `FabPartitionRemovalIntegrationTests`: all green.
  - Release build clean, and `dotnet format --verify-no-changes` on the touched projects.
  - Depends on T009.

## Phase 4: Verify (phase 5)

- [ ] **T011** [US1] Run `/verify` on the dev stack following plan "Verification": the startup-pass log line, then SC-002 (drop the
      empty `events_berlin_<M+2>`, restart only event-ingestion, and see it recreated with the log line from event-ingestion). Write in the
      note that the 24 h tick is evidenced by R2 only. Depends on T010.

## Dependencies

```
T001 ─┬─ T002 [P] ─┐
      ├─ T003 [P] ─┤
      ├─ T004 [P] ─┼─ T006 ── T007 ── T008 ── T009 ── T010 ── T011
      └─ T005 ─────┘
```

T001 blocks everything. T002, T003 and T004 touch disjoint files and can fan out. T005 can be written alongside them, but running it needs
the single local stack. T007-T009 touch different files, but they are one engineer's sequence: each turns one red test set green
(R3, then R2, then R1), so each step can be checked on its own. T009 comes last so the hosted service is never registered before it is
implemented.
