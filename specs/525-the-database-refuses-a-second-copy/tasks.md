# Tasks: The database refuses a second copy of an event

**Spec**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Issue**: #3316. No per-task issues.

**Q1 answered A1** (maintainer, 2026-12-14). These tasks apply as written; §If Q1 = A2 and §If Q1 = B below are not taken.

**Board**: the lane picked #3316 from Project #13 (Todo, `agent:ready`). The orchestrator holds the card, so this phase adds nothing to
the board.

**Roles**:
- **orchestrator**: T001, T008, T009, T010.
- **test-writer**: T002-T004. It returns the verbatim red output.
- **backend-engineer**: T005-T007. It receives T004's verbatim output as its brief, and **edits no test**.
- **test-adversary** (optional, after T007): the seams listed in plan §Tests.

**Scope** (no other file changes):
- **Production**: `EventKey.cs` (new), `Configurations/EventKeyConfiguration.cs` (new), `EventIngestionDbContext.cs`,
  `EventRepository.cs`, the new `<timestamp>_EventKeys` migration with its Designer and the model snapshot,
  `Ingress/PersistenceLoopHostedService.cs` and `Log.cs`, all under `src/EventIngestion/Infrastructure/`. Comment-only edits to
  `Configurations/EventConfiguration.cs`, `Migrations/20260528163630_InitialEventIngestion.cs`,
  `src/EventIngestion/Application/Commands/Handlers/IngestEventCommandHandler.cs` and `…/IngestEventBatchCommandHandler.cs`.
- **Tests**: `tests/Integration.Tests/EventIngestion/RacingIngestsStoreOneEventIntegrationTests.cs` (new),
  `tests/Integration.Tests/ci-shards/shard-1.filter` (one clause),
  `tests/EventIngestion.Infrastructure.Tests/PersistenceLoopHostedServiceTests.RacedEventKey.cs` (new), and
  `EventIngestionModelCharacterisationTests.cs` (lines added only).
- **Not touched**: `IEventRepository`, handler logic, endpoints, DI modules, `Shared.Contracts`, AppHost, `docs/adr/**`, the constitution.

**Phase 4a colour: red (behaviour-changing).** I1, I2, I3, L1 and M1 must each be observed failing on the unfixed code **by assertion**,
and their output quoted verbatim in the PR. A red test that arrives green is a phase-4 failure: stop and report it, do not adjust it. I4
and L2 are guards, green before and after.

**§IV**: leg *Event → overlay state*. Index writes per event are unchanged; one heap row is added per event. The figure is measured at
T010 (SC-005).

**Format**: `[ID] [P?] [Story] Description`. There is one story. Nothing is foundational: no Shared.Kernel, Shared.Contracts or AppHost
work. T002, T003 and T004 own disjoint files and are `[P]`. T005 is one atomic commit, because the entity, the repository line and the
migration only make sense together, and each commit must build on its own (CLAUDE.md, *Stacked PRs*). T006 needs T005's constant.

## Phase 1: Baseline (orchestrator)

- [x] **T001** [US1] On the branch, with a clean tree, run `dotnet build -c Release` and then
      `dotnet test tests/EventIngestion.Domain.Tests tests/EventIngestion.Application.Tests tests/EventIngestion.Infrastructure.Tests
      tests/Architecture.Tests -c Release`. Then, holding the stack lock, run Integration.Tests filtered to the nine classes in plan
      §Characterisation and `ExistingEventsPerFabIntegrationTests`. Record the pass counts. If anything is already red, stop and report it.
      Gate: all green, counts recorded.

## Phase 2: Red first (test-writer)

- [x] **T002** [P] [US1] Create `tests/Integration.Tests/EventIngestion/RacingIngestsStoreOneEventIntegrationTests.cs` with the harness and
      **I1, I2, I3** (red) and **I4** (guard) exactly as plan §Tests describes: fab `dresden`, real `EventRepository`, real
      `EventIngestedDomainEventHandler` with a recording bus, a commit that releases only after `SaveChangesAsync` returns, an admit-all
      admission source, and a throwing dead-letter repository. Count `events` rows by SQL. **Do not reference `event_keys` by name.**
      Append the class's clause to `tests/Integration.Tests/ci-shards/shard-1.filter` (plan §Shard).
      Gate: builds; I1, I2 and I3 fail **by assertion** with the values plan §Tests predicts; I4 passes. Depends on T001.
- [x] **T003** [P] [US1] Create `tests/EventIngestion.Infrastructure.Tests/PersistenceLoopHostedServiceTests.RacedEventKey.cs` with **L1**
      (red) and **L2** (guard) on the existing harness: `ScriptedEventRepository.SaveFailures`, `RecordingCompletion`, and a
      `DuplicateKey(string constraintName)` helper built as plan §Tests shows. L1 passes the **literal** `"pk_event_keys"`. Change no
      existing test.
      Gate: builds; L1 fails by assertion (carried and retried: `Attempts` 3); L2 passes; every other test in the project is unchanged and
      green. Depends on T001.
- [x] **T004** [P] [US1] Add the `EventKey` block (**M1**) to `ExpectedModel` in
      `tests/EventIngestion.Infrastructure.Tests/EventIngestionModelCharacterisationTests.cs`, in the file's existing format and order:
      table `event_keys`, key `(fab_id, event_id)`, and the columns `event_id` (uuid, `EventIdentifier`), `fab_id` (character varying(32),
      `FabIdentifier`) and `ingested_at` (timestamp with time zone, `IngestedAt`), all not null and converted. Only add lines.
      Gate: M1 fails by assertion on the missing entity. Then commit T002-T004 as one `test(event-ingestion): …` commit, and return the
      verbatim red output of I1, I2, I3, L1 and M1 plus the green output of I4 and L2. Depends on T002 and T003 (one commit).

## Phase 3: Fix (backend-engineer; edits no test)

- [x] **T005** [US1] One commit, `fix(event-ingestion): the database refuses a second copy of an event`:
      - `EventKey.cs`, `EventKeyConfiguration.cs` (with `PrimaryKeyName = "pk_event_keys"`), and the `DbSet` in
        `EventIngestionDbContext.cs` (plan §1-3);
      - the `EventKeys.Add(EventKey.For(@event))` line in `EventRepository.Add` (plan §4);
      - `dotnet ef migrations add EventKeys`, plus the backfill and the index drop in `Up` and their reversal in `Down` (plan §7);
      - the FR-008 comment edits in `EventConfiguration.cs`, `InitialEventIngestion.cs`, `IngestEventCommandHandler.cs` and
        `IngestEventBatchCommandHandler.cs` (plan §8): a short *why* only, with no spec, task or issue numbers in source.

      Gate: `dotnet build -c Release` clean (no new warnings); I1, I2, I3, I4 and M1 green; T001's suites green and **unmodified**; L1 still
      red. Depends on T004.
- [x] **T006** [US1] One commit, `fix(event-ingestion): a raced single store is acknowledged as a redelivery`: `IsAnotherWritersCopy` and
      the FR-005 branch in `PersistenceLoopHostedService.StoreOneAsync`, and the `EventStoredByAnotherWriter` `[LoggerMessage]` in
      `Log.cs` (plan §5-6).
      Gate: L1 and L2 green; all of `EventIngestion.Infrastructure.Tests` green. Depends on T005.
- [x] **T007** [US1] Run `dotnet format --verify-no-changes` on the touched projects and the full T001 set, including the Integration
      classes and the new class. Gate: all green; Release build has 0 errors and no new warnings. Depends on T006.

## Phase 4: Verify (orchestrator)

- [x] **T008** [US1] Counterfactuals. Apply each mutant in plan §Counterfactuals on a scratch copy of T006's tree, run the named tests,
      record that exactly the expected ones go red, then revert. Gate: M-none → I1-I3; M-upsert → I1-I3; M-reserve → I4; M-broad → L2;
      M-narrow → L1. Depends on T007.
      **Result (backend-engineer, scratch worktree at `ba163b56`):**
      - M-none: I1, I2 and I3 red; I4 green.
      - M-upsert: I1, I2 and I3 red; I4 green.
      - M-broad: L2 only.
      - M-narrow: L1 only.
      - **M-reserve: I4 red, as the gate requires, plus I1, I2 and I3.** The mutant was an autocommit `INSERT` of the key in
        `Add`. That breaks the shared unit of work the race tests rely on, so the extra reds are a property of the mutant. They
        do not mean I4 fails to discriminate. Disclosed in the PR.
- [x] **T009** [US1] Check each commit on its own: `git rebase --exec "dotnet build -c Release" origin/develop`. The test commit is
      expected red on I1-I3, L1 and M1 (ADR-0087's accepted red/green pair). Gate: every commit builds. Depends on T007.
      **Result:** `d2d16f71`, `04e3f73c` and `ba163b56` each build in Release with 0 errors and 68 warnings, the baseline. An
      interim T006 draft added S104 and S138 and was amended before it was committed.
- [ ] **T010** [US1] Phase 5 on the stack, plan §Verification steps 1-5 (schema and backfill; a sequential redelivery; a forced race where
      the winner commits; one where it rolls back; `IngestThroughputMeasurementTests` p95 on `develop` and on the fix). Write
      `verify_3316.md` in the lane folder. Gate: every step's expectation observed, and p95 regression ≤ 5 ms (SC-005). Depends on T008.

## Dependencies

```
T001 ─┬─ T002 [P] ─┐
      ├─ T003 [P] ─┼─ T004 (commit + verbatim red) ─ T005 ─ T006 ─ T007 ─┬─ T008 ─ T010
      └────────────┘                                                     └─ T009
```

## If Q1 = A2

Do everything above. In addition:
- **T005a** (test-writer, after T004, before T005): red tests mirroring spec 522's R1-R4 and G1 for `EventKeySweepHostedService`, with
  the TTL from the answer as a literal, plus one added line in `EventIngestionRegistrationCharacterisationTests`.
- **T006a** (backend-engineer, after T006): the sweep, its index and its registration (plan §Variant A2).

The FR-010 wording changes as plan §Variant A2 says.

## If Q1 = B

The tasks above are void. **Phase 4a colour: characterisation (behaviour-preserving).**

- [ ] **TB1** (orchestrator) Run T001 as written. Gate: green, counts recorded.
- [ ] **TB2** (backend-engineer) One commit, `docs(event-ingestion): no database index deduplicates events`. Edit comments only, a short
      *why* each, at `EventConfiguration.cs:15-21`, `IngestEventCommandHandler.cs:39-42` and `InitialEventIngestion.cs:15-22`, `:58-60`.
      Each says there is no database guard: dedup is the existence check, which holds while one process stores device-supplied
      identifiers (ADR-0153, ADR-0175). The migration comment also says that `ux_events_fab_eventid` duplicates the primary key.
      `IngestEventBatchCommandHandler.cs:79-82` is already true and stays.
      Gate: T001's suites pass **unmodified**, and the Release build is clean.
- [ ] **TB3** (architect) Amend spec 525. Status becomes *Accepted gap*, and a section records that spec 006 NFR-006 holds within one
      process only. Comment on #2404 with the race and this spec, so ADR-0153 clause 3's audit of EventIngestion meets it. File a
      follow-up to drop the duplicate index; that is a performance change, not part of this answer.
