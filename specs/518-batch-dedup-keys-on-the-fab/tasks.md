# Tasks: Batch deduplication keys on the fab

**Spec**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Issue**: #3320. No per-task issues.

**Board**: the lane picked #3320 from Project #13 (Todo, `agent:ready`), and that pick presupposes the issue is on the board. This agent's
`gh` token has the scopes `gist`, `read:org`, `repo` and `workflow`, but not `read:project`, so `projectItems` reads back empty and could
not confirm it. The orchestrator holds the card.

**Roles**:
- **test-writer**: T002-T006.
- **backend-engineer**: T007-T009. It receives T006's verbatim output as its brief.
- **orchestrator**: T001 and T010.
- **test-adversary** (optional): the seams in plan §Tests.

**Scope** (no other file changes):
- **Production**: `src/EventIngestion/Domain/Event/IEventRepository.cs`, `src/EventIngestion/Infrastructure/Persistence/EventRepository.cs`,
  `src/EventIngestion/Application/Commands/Handlers/IngestEventBatchCommandHandler.cs` and
  `src/EventIngestion/Infrastructure/Ingress/PersistenceLoopHostedService.cs`.
- **Tests**: the three new test files, the nested fakes in `PersistenceLoopHostedServiceTests.cs`, `InMemoryEventRepository.cs` (one
  member) and `tests/Integration.Tests/ci-shards/shard-3.filter`.
- **Not touched**: `Log.cs`, DI modules, `Shared.Contracts`, AppHost, migrations, `docs/adr/**`.

**Phase 4a colour: red (behaviour-changing).**
- A1-A4, L1-L2, I1 and I2 must each be observed failing on the unfixed code **by assertion** (not by a build error), and their output
  quoted verbatim in the PR. A red test that arrives green is a phase-4 failure: stop and report it, do not adjust it.
- I3 is a characterisation test, expected green before and after.

**Never modified** (the assertions must pass unchanged):
- every existing test in `EventIngestion.Application.Tests`;
- every test in `PersistenceLoopHostedServiceTests.cs`, `.TokenlessCancellation.cs` and `.WhoseCancellation.cs`;
- `EventRepositorySaveCharacterisationTests` and `EventRepositoryOutboxTests`.

Plan §Tests names the key ones. The only test lines the fix may touch are the two fakes' `ExistingAsync` members (plan §Tests, "Test code
the engineer may change").

**§IV**: leg touched: *Event → overlay state*. The predicate is unchanged, the projection adds the index's leading column, and
narrowing happens in memory over the batch. No figure is re-measured.

**Format**: `[ID] [P?] [Story] Description`. There is one story. Nothing is foundational: no Shared.Kernel, Shared.Contracts or AppHost
work. T003, T004 and T005 own disjoint files and are `[P]`. The fix (T007) is one atomic commit, because the interface change breaks
every implementer until all of them change, and each commit must build on its own.

## Phase 1: Baseline (orchestrator)

- [ ] **T001** [US1] On the branch with a clean tree, run
      `dotnet test tests/EventIngestion.Application.Tests tests/EventIngestion.Infrastructure.Tests -c Release`. Record the pass counts
      for `IngestEventBatchCommandHandlerTests`, `IngestEventBatchStrictModeTests` and `PersistenceLoopHostedServiceTests`. If anything is
      already red, stop and report it.

## Phase 2: Red first (test-writer)

- [x] **T002** [US1] Extend the nested fakes in `tests/EventIngestion.Infrastructure.Tests/PersistenceLoopHostedServiceTests.cs`, as plan
      §Tests "Fake extension" describes:
      - `ScriptedEventRepository.Stored`, an `IReadOnlyList<EventAggregate>` over its existing `stored` list;
      - `Harness.StoredEvents`.

      Change no existing assertion. Re-run T001's Infrastructure filter: the pass count must be the same, all green. Depends on T001.
- [x] **T003** [P] [US1] Create `tests/EventIngestion.Application.Tests/Commands/IngestEventBatchFabScopedIdentityTests.cs` with
      `[Collection(IngestVolumeCollection.Name)]` and an envelope builder that takes the fab, the identifier and `occurredAt`. Add A1-A4
      from plan §Tests:
      - `The_same_identifier_in_two_fabs_in_one_batch_is_stored_once_for_each_fab`
      - `An_identifier_already_stored_for_one_fab_is_still_stored_for_another_in_a_later_batch`
      - `A_duplicate_within_one_fab_is_stored_once_even_when_another_fab_shares_its_identifier`
      - `A_refusal_in_one_fab_does_not_stop_another_fab_storing_the_same_identifier`

      Run them and capture the **verbatim red output**. Each must fail on its Shouldly assertion for the reason the plan's table gives.
      Depends on T001.
- [x] **T004** [P] [US1] Create `tests/EventIngestion.Infrastructure.Tests/PersistenceLoopHostedServiceTests.FabScopedIdentity.cs` (a
      `partial` of the existing class). Add a private builder for a delivery with a given fab, identifier and `occurredAt`, and set
      `Window = TimeSpan.FromMinutes(1)` in each harness. Add L1-L2 from plan §Tests:
      - `Two_fabs_sharing_an_identifier_in_one_batch_are_both_stored_before_either_is_acknowledged`
      - `A_refusal_in_one_fab_is_not_recorded_against_another_fabs_delivery_of_the_same_identifier`

      Use a harness timeout of about 5 s, so a red run does not sit out the default. Run them and capture the **verbatim red output**.
      Depends on T002.
- [x] **T005** [P] [US1] Create `tests/Integration.Tests/EventIngestion/ExistingEventsPerFabIntegrationTests.cs` with
      `[Collection(AspireCollection.Name)]` and no category trait. Seed through `aspire.CreateEventIngestionDbContextAsync()`, and query
      through `new EventRepository(context, notUsed, notUsed)` with a nested fake that throws if called. Use fabs `munich` and `dresden`
      only, fresh v7 identifiers, and the device `existing-pairs-probe`. Add I1-I3 from plan §Tests:
      - `An_identifier_stored_only_for_another_fab_in_the_batch_is_not_reported` (red)
      - `The_same_identifier_stored_for_two_fabs_is_reported_once_for_each` (red)
      - `A_stored_pair_is_reported_and_an_unstored_one_is_not` (characterisation, green)

      On the result, assert with `.Count` and `ShouldBeEmpty()` only, so the file compiles against both signatures. Append the class
      clause to `tests/Integration.Tests/ci-shards/shard-3.filter`, on its single line, in the existing `|FullyQualifiedName~….` format.
      Stop any running AppHost first. Then run
      `dotnet test tests/Integration.Tests -c Release --filter "FullyQualifiedName~ExistingEventsPerFabIntegrationTests"` and capture the
      verbatim output: I1 and I2 red, I3 green. If the stack cannot boot locally, report that verbatim and stop; do not skip.
      Depends on T001.
- [x] **T006** [US1] Commit T002-T005 as one test commit (`test(event-ingestion): …`, ADR-0030). It must **build**, and it is expected to
      leave A1-A4, L1-L2, I1 and I2 red until the fix commit (CLAUDE.md, "Builds is not passes"). Hand the verbatim outputs of T003, T004
      and T005 to the engineer as its brief. Depends on T003, T004 and T005.

## Phase 3: Fix (backend-engineer; may not edit T002-T005 beyond the two permitted fake members)

- [x] **T007** [US1] Make one commit (`fix(event-ingestion): …`) as plan §"Where the change lives" describes:
      - `IEventRepository.cs`: `ExistingAsync` returns `IReadOnlySet<(FabIdentifier Fab, EventIdentifier Identifier)>`. Rewrite its
        `<summary>` to a short why, with no false "unique on its own" premise and no spec numbers.
      - `EventRepository.cs`: keep the `WHERE` predicate as it is. Project `Fab` and `Id`, and narrow the result to the candidate pairs in
        memory. Read the fab from the row, never from a candidate. Replace the comment at `:38-42` with at most two lines and no claim
        about a constraint.
      - `IngestEventBatchCommandHandler.cs`: make `seen` (`:85`) and the `StoreOrRefuse` parameter (`:108`) pair-typed, and change `:115`
        to `seen.Add((envelope.Fab, envelope.Identifier))`. Rewrite the comment at `:79-84` without the constraint claim.
      - `PersistenceLoopHostedService.cs`: key `refused` on the pair at `:182`, `:185` and `:190`. Leave `failingSince`, `:197` and the
        comment at `:176-181` alone.
      - The two fakes' `ExistingAsync` members, and nothing else in tests: `InMemoryEventRepository.cs:37-44` and
        `PersistenceLoopHostedServiceTests.cs:686-692`. Change the return type and drop the `.Select(candidate => candidate.Identifier)`.

      Add no type, log line, setting or comment beyond those named. Depends on T006.
- [x] **T008** [US1] Run `EventIngestion.Application.Tests` and `EventIngestion.Infrastructure.Tests` in Release, and the T005 integration
      filter. A1-A4, L1-L2 and I1-I3 must be green, and every pre-existing test green and unmodified. Then run the counterfactuals in plan
      §Verification, record each output, and revert each:
      - **C1**: drop the narrowing. I1 goes red.
      - **C2**: key `seen` on the identifier. A1-A4 go red.
      - **C3**: key `refused` on the identifier. L2 goes red and L1 stays green.

      Depends on T007.
- [ ] **T009** [US1] Stop the Aspire stack first, or MSB3027 masquerades as a broken build. Run `dotnet build -c Release`, then
      `dotnet format --verify-no-changes` on the four touched projects plus the three test projects. Both must be clean. Never use
      `--no-verify`. Check that each commit builds on its own. Depends on T008.

## Phase 4: Verify (orchestrator)

- [ ] **T010** [US1] Write the phase-5 verification note:
      - the §IV line from plan §IV;
      - the C1-C3 outputs;
      - optionally, the `EXPLAIN (ANALYZE, BUFFERS)` comparison of the old and new statement shapes on the dev stack, and an
        `IngestThroughputMeasurementTests` run, recorded if run and not a gate;
      - after the PR's CI run, the result and run id for the shard carrying `ExistingEventsPerFabIntegrationTests`, and for
        `RestartLosesNothingIntegrationTests`, `OutageRecoveryIntegrationTests` and `PoisonDeliveryEscapeIntegrationTests`.

      Depends on T009 and the PR.

## Dependencies

```
T001 ─┬─ T002 ── T004 ─┐
      ├─ T003 ─────────┼─ T006 ── T007 ── T008 ── T009 ── (PR) ── T010
      └─ T005 ─────────┘
```

T003, T004 and T005 may run in parallel: they own different files in different test projects. T004 waits for T002 because both touch
the `PersistenceLoopHostedServiceTests` class. There is no fan-out after T006.

## Noted, not in this issue (spec *Out of scope*)

- **`failingSince` is keyed on the identifier alone** (`PersistenceLoopHostedService.cs:75`). Retry windows are shared across fabs, but
  nothing is lost. Low; own issue.
- **Downstream identity.** `FabEventIngestedV1.Metadata.EventIdentifier` is the producer's identifier, and the audit deduplicates on
  `(event_identifier, occurred_at)` with no fab. Two fabs' same-identifier events with the same `occurredAt` audit as one. **Needs a
  decision**, possibly an ADR.
- **`GET /events/{eventId}`** returns an arbitrary one of a multi-fab caller's same-identifier events. Low.
- **Guid v7 is not enforced at MQTT ingress**, although spec 006 FR-002 expects it. Decision for a human.
- **A same-fab duplicate whose first copy is refused** is dead-lettered twice, and the stored count overcounts. Pre-existing; low.
- **#3316.** This slice rewrites `EventRepository.cs:38-42`, so #3316's comment list shrinks to `EventConfiguration.cs:18-20` and
  `IngestEventCommandHandler.cs:39-42`.
