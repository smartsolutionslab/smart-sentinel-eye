# Implementation Plan: The database refuses a second copy of an event

**Spec**: [spec.md](./spec.md) | **Tasks**: [tasks.md](./tasks.md) | **Issue**: #3316

**Drafted for Q1 = A1.** The spec is blocked at the phase-1 gate on Q1. Nothing below runs until a human answers it. §Variant A2 and
tasks §If Q1 = B give the other two answers.

## Summary

Postgres cannot put a unique index on `(fab_id, event_id)` over `events`: the fab partitions are range-partitioned on `ingested_at`, and
every unique index on a partitioned table must include every partition key (spec premise 4, observed on PG17). So the key moves to its
own table. `event_keys` has primary key `(fab_id, event_id)` and is written by `EventRepository.Add` in the same unit of work as the event.
When two writers race, the second one's `SaveChanges` fails with `23505`. Its event row, its key and the `FabEventIngestedV1` captured
for the outbox all roll back together. The existence checks stay where they are, so a sequential redelivery never reaches the key. The
persistence loop answers a raced single store as a redelivery. The migration backfills keys for stored events and drops
`ux_events_fab_eventid`, which duplicated the primary key.

## Constitution and ADR check

| Rule | Verdict |
|---|---|
| §II value objects | `EventKey` is an Infrastructure persistence type, not a domain model, so `PrimitiveBoundaryTests` (Domain only) does not see it. It holds value objects anyway: `FabIdentifier`, `EventIdentifier`, `IngestedAt`. Its identifier property is `Event` (ADR-0094). |
| §III boundaries | EventIngestion only. No `Shared.Contracts` change, no cross-context reference. |
| §IV latency | Leg *Event → overlay state*. See §IV below. |
| §VI Aspire | No new resource. Same database (`event-ingestion-db`), same MigrationRunner (ADR-0067). |
| §VII observability | One new Information `[LoggerMessage]` for a raced single store (ADR-0050). No metric: a race needs two processes, and ADR-0153 runs one. |
| §Data Retention | No new value. Keys are pruned with their events (FR-010), and nothing prunes events yet. |
| ADR-0043 / ADR-0113 | Optimistic: the loser fails, it does not wait-then-proceed and it does not retry the insert. It is answered as a redelivery, so nothing is re-attempted (ADR-0182's carve-out is not needed). |
| ADR-0088 / ADR-0185 | The key rides the outbox's own `SaveChanges` (`OutboxTransactionalCommit.cs:40-41`). `FabEventIngestedV1` is not durable, so a rolled-back write sends nothing (`:31-32`). `OutboxSharesTheWritesFateTests` already pins that for the real outbox. |
| ADR-0141 / ADR-0105 | No new nullable parameter in Domain or Application. `EventKey.For` guards with `Ensure.That(...).IsNotNull()`. |
| ADR-0036 | Four production files plus one new entity, one new configuration and one migration. No change to Application behaviour, the batch handler's logic, the endpoints or DI. |

## Where the change lives

### 1. `src/EventIngestion/Infrastructure/Persistence/EventKey.cs` (new)

A sealed class with private setters and a private parameterless constructor for EF:
- `FabIdentifier Fab`, `EventIdentifier Event`, `IngestedAt IngestedAt`;
- `public static EventKey For(EventAggregate @event)`, which guards and copies the three values from the aggregate.

`IngestedAt` makes the key name its stored row exactly (`(fab_id, event_id, ingested_at)` is the `events` primary key). It is also the
column that retention will one day prune keys by (FR-010). Use the `EventAggregate` alias, as `EventRepository.cs:5` does, because the
property name `Event` shadows the type.

### 2. `src/EventIngestion/Infrastructure/Persistence/Configurations/EventKeyConfiguration.cs` (new)

- `public const string PrimaryKeyName = "pk_event_keys";`. FR-005 matches on this constant.
- `ToTable("event_keys")`, `HasKey(Fab, Event).HasName(PrimaryKeyName)`.
- Columns mirror `EventConfiguration.cs:36-78`: `fab_id` (`HasMaxLength(FabIdentifier.MaximumLength)`, converter), `event_id` (converter,
  `ValueGeneratedNever`), `ingested_at` (converter). All required.
- One-line *why* comment: a separate table because a unique index on partitioned `events` must include `ingested_at`.

### 3. `src/EventIngestion/Infrastructure/Persistence/EventIngestionDbContext.cs`

`public DbSet<EventKey> EventKeys => Set<EventKey>();`. Configurations are applied from the assembly (`:36`), so nothing else changes.

### 4. `src/EventIngestion/Infrastructure/Persistence/EventRepository.cs` (`:56-60`)

```csharp
public void Add(EventAggregate @event)
{
    Ensure.That(@event).IsNotNull();
    dbContext.Events.Add(@event);
    dbContext.EventKeys.Add(EventKey.For(@event));
}
```

`SaveAsync` does not change. Both handlers reach the database only through `Add` + `SaveAsync`. `Add` is the only production writer of
`events` (`grep -rn "Events.Add" src`), so the batch path gets the key with no change of its own (FR-006).

### 5. `src/EventIngestion/Infrastructure/Ingress/PersistenceLoopHostedService.cs` (`StoreOneAsync`, `:409-421`; predicate beside `:518-524`)

Before `NoteFailure`, in the existing catch:

```csharp
if (IsAnotherWritersCopy(ex))
{
    logger.EventStoredByAnotherWriter(envelope.Identifier, envelope.Fab);
    return Ending.Stored;
}
```

`IsAnotherWritersCopy` has the shape of `IsMissingPartition` and of `UniqueConstraintExceptionHandler.IsUniqueViolation`
(`src/ServiceDefaults/Persistence/UniqueConstraintExceptionHandler.cs:135-140`): a `PostgresException`, or a `DbUpdateException` whose
inner exception is one, with `SqlState == PostgresErrorCodes.UniqueViolation` **and** `ConstraintName ==
EventKeyConfiguration.PrimaryKeyName`. The constraint name keeps it from swallowing any other unique violation (guard L2).
`CompleteAsync` → `NoteRecovery` already handles a delivery that had been failing.

**Why here and not in the Application handler.** The handler cannot see Npgsql, and the loop already translates Postgres errors
(`IsMissingPartition`). The HTTP path keeps its 503 (`EventIngestStore.cs:74-84`): it mints a fresh v7 identifier per request, so it
cannot reach the conflict (FR-009).

### 6. `src/EventIngestion/Infrastructure/Log.cs`

One `[LoggerMessage(Level = LogLevel.Information)]`, `EventStoredByAnotherWriter(EventIdentifier identifier, FabIdentifier fab)`, with
a message along the lines of *"{Identifier} for {Fab} was stored by another writer first; acknowledged as a redelivery."*

### 7. Migration `src/EventIngestion/Infrastructure/Persistence/Migrations/<timestamp>_EventKeys.cs` (+ Designer, + snapshot)

Generate it with `dotnet ef migrations add EventKeys` (project `src/EventIngestion/Infrastructure`, the same way earlier EventIngestion
migrations were made), then append to `Up`, after `CreateTable`:

```sql
INSERT INTO event_keys (fab_id, event_id, ingested_at)
SELECT fab_id, event_id, min(ingested_at) FROM events GROUP BY fab_id, event_id;

DROP INDEX IF EXISTS ux_events_fab_eventid;
```

`Down`: `CREATE UNIQUE INDEX ux_events_fab_eventid ON events (fab_id, event_id, ingested_at);` and then `DropTable`. One *why* comment:
the dropped index duplicated the primary key. `GROUP BY` keeps one key per pair even where duplicates are already stored, and those
duplicate events stay (nothing deletes an event). It runs before any service starts (ADR-0067), so nothing writes during the backfill.
Dev and CI volumes are small. No production deployment exists to backfill (ADR-0153, ADR-0118).

### 8. Comments (FR-008), a short *why* each

| Site | Now | Becomes (sense, not wording) |
|---|---|---|
| `EventConfiguration.cs:15-21` | a unique `(fab_id, event_id)` constraint is added by the migration | The key includes `ingested_at` because Postgres requires partition keys in it. `(fab_id, event_id)` is unique in `event_keys`. |
| `IngestEventCommandHandler.cs:39-42` | the unique constraint is the durable backstop | Answers a redelivery without a failed insert. Two writers can both pass this check, and `event_keys` refuses the second at commit. |
| `InitialEventIngestion.cs:15-22`, `:58-60` | a separate unique index excludes `ingested_at` | The index repeated the primary key and enforced nothing. Migration `EventKeys` replaced it. |
| `IngestEventBatchCommandHandler.cs:79-82` | the `seen` set is the only guard, *"no database index rejects one"* | Without it, an in-batch duplicate would fail the whole insert on `event_keys`. |

`EventRepository.cs:38-39` (rewritten by spec 518) and `PersistenceLoopHostedService.cs:276-278` stay. Both are true after the fix.

### Not touched

`IEventRepository`, both handlers' logic, `EventsEndpoints*`, `EventIngestStore`, DI modules, `Shared.Contracts`, AppHost, `docs/adr/**`,
the constitution, the partition rollover and the provisioner. New fab partitions and new months need no key-table work.

## §IV: what the key costs on the ingest path

Leg: *Event → overlay state* (≤ 200 ms). Spec 006 NFR-001 sub-budget: ≤ 25 ms for the Postgres insert with its outbox row.

| Per stored event | Before | After |
|---|---|---|
| Heap tuples | 1 (`events`) | 2 (`events` + about 60 B in `event_keys`) |
| Index entries written | 4: `*_pkey`, the duplicate `ux_*` (premise 3), `ix_events_source_device_occurred`, `ix_events_ingested` | 4: `*_pkey`, the two secondaries, `pk_event_keys` |
| Round trips | one `SaveChanges` per batch or single | the same. EF batches the key inserts into the same command batch and transaction. |
| Waits | none | only on a key that another *uncommitted* transaction holds, which needs two processes. Then the writer waits for that commit and fails (observed: 2.57 s for a 3 s hold). With a single loop the whole batch waits, so a race costs the loser's batch the winner's remaining transaction time. That is never reached with one instance. |

The table is a non-partitioned B-tree that grows with the events (spec, *Partitioning and retention*). For v7 identifiers, inserts land on
the right edge of each fab's key range. Random identifiers (devices may send them, spec 518 premise 5) made the index 28 % larger in the
1 M probe (50 MB against 39 MB). Their cache behaviour at billions of rows is **not measured**, and that is a risk (§Risks).

**Measured in phase 5, not here.** `IngestThroughputMeasurementTests` (`Category=Measurement`) is run on `develop` and on the fix (SC-005).
Both p95 figures go in the PR. More than 5 ms of p95 regression blocks the merge.

## Variant A2 (only if Q1 = A2)

A1 plus four things:
- `EventKeySweepHostedService`, shaped like `VariableValueRequestDedupSweepHostedService` (spec 522): startup plus hourly, batched
  `ctid` `DELETE … LIMIT 1000` on `ingested_at < now() - <TTL>`, `OperationCanceledException` filtered on its own token, Warning on
  failure, no options class;
- `ix_event_keys_ingested_at`, one more index write per event (a BRIN index is cheaper on append-ordered data and is acceptable);
- the TTL as a constant, with the value from the human's answer;
- tests mirroring spec 522's R1-R4 and G1, and one added line in `EventIngestionRegistrationCharacterisationTests`.

FR-010 becomes *"keys older than the TTL are deleted, and events are untouched"*. The duty FR-010 puts on a future event-retention job
disappears.

## Rejected alternatives

- **A unique index on `events (fab_id, event_id)`.** Postgres refuses it (premise 4).
- **`INSERT … ON CONFLICT DO NOTHING` for the key.** The loser's event row would still commit, so there would be two rows and two
  announcements (mutant M-upsert). The point of FR-003 is that the conflict fails the loser's whole unit of work. A `RETURNING` variant
  would need raw SQL ahead of EF's `SaveChanges`, inside the outbox's transaction, before the domain events are dispatched. That
  reshapes `EventRepository.SaveAsync`'s dispatch-then-commit order (spec 021) for no gain.
- **Reserve first, as SystemVariables does** (`VariableValueRequestDedupStore.cs:24-32`, an autocommit `INSERT … ON CONFLICT DO NOTHING`
  before the work). A reserved key whose event write then fails (a missing partition, an outage) turns the retry into "already
  ingested". That is silent loss, the defect spec 020 closed. SystemVariables can tolerate a reservation that outlives a failed set
  (spec 522 premise 5). A plant-floor event cannot be re-requested. Guard I4 exists for this mutant (M-reserve).
- **A trigger that maintains `event_keys`.** It would cover every writer, but it is a hidden write absent from the EF model. The
  repository has no trigger precedent, and test seeds that write one pair twice would start failing for a reason they cannot see.
- **Serialise same-key writers (option C)**: `pg_advisory_xact_lock` from the application, or a `BEFORE INSERT` trigger that locks and
  checks. No storage and no retention. But it is pessimistic concurrency on the hot path, outside ADR-0043 and ADR-0113. Its correctness
  depends on a volatile function taking a fresh snapshot after the lock, and it adds a lock per row to every batch. It needs an ADR.
- **Partition `event_keys` by time.** Postgres requires `ingested_at` in the key, which breaks uniqueness. A range on the v7 timestamp
  inside `event_id` works only for v7 identifiers, which nothing enforces (spec 518 premise 5).
- **Repartition `events`.** That means rewriting the table and deciding retention, both out of the lane.
- **Map the conflict in `IngestEventCommandHandler`.** Application cannot see Npgsql. Infrastructure already maps Postgres errors in the
  loop.

## Tests

**Phase 4a colour: red (behaviour-changing).** I1, I2, I3, L1 and M1 must be observed failing on the unfixed code **by assertion**, not
by a build or SQL error. They do not touch `event_keys` by name; they count `events` rows, announcements and attempts. I4 and L2 are
guards: green before and after, red under their mutants.

### Red (new behaviour)

New class `tests/Integration.Tests/EventIngestion/RacingIngestsStoreOneEventIntegrationTests.cs`, `[Collection(AspireCollection.Name)]`,
fab **dresden** (spec 518's choice; `hamburg`'s partition is dropped by `FabStorageRefusalIntegrationTests`). Each test mints its own
`EventIdentifier.New()`.

**Harness** (nested in the class):
- A **unit** has its own `EventIngestionDbContext` (`aspire.CreateEventIngestionDbContextAsync()`) and the real
  `EventRepository(database, commit, dispatcher)`.
- The **dispatcher** hands each `EventIngestedDomainEvent` to the real `EventIngestedDomainEventHandler`. That handler gets a bus that
  records each `FabEventIngestedV1` into the unit's *captured* list, a no-op `IJourneyOrigin`, and a `NullLogger`.
- The **commit** calls `database.SaveChangesAsync`. Only if that returns does it move *captured* into a shared *released* list. This is
  the contract of `ITransactionalCommit` (`ITransactionalCommit.cs:24-33`), and `OutboxSharesTheWritesFateTests` pins it for the real
  outbox. So *released* counts the announcements that would reach the bus.
- **Handlers** are the real `IngestEventCommandHandler` and `IngestEventBatchCommandHandler`, with `SystemClock`, an
  `EventTypeAdmission` over a source that declares nothing (admit all, so shared-stack source modes cannot interfere), a dead-letter
  repository that throws if used, and `NullLogger`s.
- **Rows** are counted with `SELECT count(*) FROM events WHERE fab_id = 'dresden' AND event_id = {0}`.

| ID | Test (sentence name) | Shape | Red today, by assertion |
|---|---|---|---|
| **I1** | `A_writer_that_checked_before_another_committed_cannot_store_a_second_copy` | An `IEventRepository` decorator on unit A delegates `ExistsAsync`, then runs unit B's whole `HandleAsync` for the same envelope (B commits), then returns A's original answer (`false`). A then stores. Capture A's outcome (exception or result) in a local, then assert in this order: rows == 1; released for X == 1; A threw a `DbUpdateException` whose inner `PostgresException` has `SqlState == 23505`. | rows **2**, released **2**, A did not throw |
| **I2** | `A_writer_waiting_on_an_uncommitted_copy_is_refused_when_that_copy_commits` | Unit A: `BeginTransactionAsync`, `repository.Add`, `SaveChangesAsync` (uncommitted). Unit B: `Add` + `SaveAsync` started on a task. Then A commits. Await B with a 30 s bound. Assert rows == 1, then B faulted with `23505`. The outcome is the same whether B's insert ran before or after A's commit. | rows **2**, B completed |
| **I3** | `A_batch_that_races_a_single_ingest_of_one_of_its_events_commits_none_of_its_rows` | Batch unit over X1, X2, X3. Its decorator delegates `ExistingAsync`, runs a single unit's `HandleAsync` for X2 (commits), then returns the pre-race answer (empty). The batch then saves. Assert rows X2 == 1, X1 == 0, X3 == 0, released == [X2], and the batch threw `23505`. | X2 **2**, X1 **1**, X3 **1**, released **4** |

New partial `tests/EventIngestion.Infrastructure.Tests/PersistenceLoopHostedServiceTests.RacedEventKey.cs`, using the existing harness,
`ScriptedEventRepository.SaveFailures` and `RecordingCompletion`:

| ID | Test | Shape | Red today, by assertion |
|---|---|---|---|
| **L1** | `A_single_store_refused_by_the_event_key_is_acknowledged_as_stored_on_that_attempt` | `SaveFailures = [batch failure, DuplicateKey(EventKeyConfiguration.PrimaryKeyName)]`. The batch falls back, and the single store meets the key. Assert the completion was acknowledged as stored, no dead letter, and `Attempts == 2` after the cycle that follows (not carried). | carried and retried: `Attempts` **3**, and `Stored` holds a copy the real database would have refused |
| **L2** | `A_unique_violation_on_another_constraint_is_still_carried_and_retried` | The same, with constraint `"events_pkey"`. Assert it was carried (`Attempts == 3`) and acknowledged only after the retry stored it. | **green** (guard) |

`DuplicateKey(name)` is `new DbUpdateException("…", new PostgresException("duplicate key value violates unique constraint", severity:
"ERROR", invariantSeverity: "ERROR", sqlState: PostgresErrorCodes.UniqueViolation, constraintName: name))`. The constructor shape is the
one `OutboxBacklogHealthCheckTests.cs:201-205` already uses. L1 passes the **literal** `"pk_event_keys"`, not
`EventKeyConfiguration.PrimaryKeyName`. The constant does not exist until the fix, and referencing it would make L1 red by a build error.
The literal also pins the name FR-001 states. The engineer edits no test.

**M1** (red): in `tests/EventIngestion.Infrastructure.Tests/EventIngestionModelCharacterisationTests.cs`, add the `EventKey` block to
`ExpectedModel` in the file's existing format and position: the table `event_keys`, key `(fab_id, event_id)`, and the three columns with
their store types, CLR types, lengths and converters. It is red on `develop` because the model has no such entity. **This is the only
edit to an existing test file, it only adds lines, and the test-writer makes it.**

### Guards (green before and after, red under a mutant)

| ID | Test | Catches |
|---|---|---|
| **I4** | `A_write_that_fails_before_its_commit_leaves_nothing_that_refuses_its_retry` (in the new integration class). Unit A's commit throws instead of saving. Unit B then stores the same X with the real commit. Assert rows == 1, released == 1. | **M-reserve**: a key written outside the unit of work survives A's failure and refuses B, so rows == 0 |
| **L2** | above | **M-broad**: FR-005 matching any `23505` |

### Counterfactuals (the verifier applies each and names the test that goes red)

| Mutant | Expected red |
|---|---|
| **M-none**: remove the `EventKeys.Add` line from `EventRepository.Add` | I1, I2, I3 (rows 2), and nothing else |
| **M-upsert**: write the key with `ON CONFLICT DO NOTHING` (raw SQL in the same transaction) | I1, I2, I3 (the loser's event row commits) |
| **M-reserve**: write the key with an autocommit statement in `Add` | I4 |
| **M-broad**: drop the constraint-name test from `IsAnotherWritersCopy` | L2 |
| **M-narrow**: remove the FR-005 branch | L1 |

### Characterisation (must pass unmodified; observed green at T001 and after the fix)

- All of `EventIngestion.Application.Tests` and `EventIngestion.Domain.Tests`.
- All of `EventIngestion.Infrastructure.Tests` except the declared M1 addition. In particular `PersistenceLoopHostedServiceTests` and
  its partials, `EventRepositorySaveCharacterisationTests` and `EventRepositoryOutboxTests`. These write `database.Events` directly or use
  fakes, so the key is invisible to them.
- `Architecture.Tests` (boundaries, `PrimitiveBoundaryTests`, `EventIngestionRegistrationCharacterisationTests`; no DI change).
- Integration (EventIngestion): `ExistingEventsPerFabIntegrationTests`, `OutboxSharesTheWritesFateTests`, `RestartLosesNothingIntegrationTests`,
  `MqttResubscribeAfterBrokerOutageIntegrationTests`, `PoisonDeliveryEscapeIntegrationTests`, `OutageRecoveryIntegrationTests`,
  `FabStorageRefusalIntegrationTests`, `DirectWriteHonestyIntegrationTests`, `EventFabScopingIntegrationTests`. The four that drop
  `events_hamburg` leave keys behind for the rows they drop. Every later write uses a fresh identifier, so no orphaned key is ever met.

### Shard

`tests/Integration.Tests/ci-shards/shard-1.filter` gets one clause appended to its single line:
`|FullyQualifiedName~SmartSentinelEye.Integration.Tests.EventIngestion.RacingIngestsStoreOneEventIntegrationTests.`. Shard-1 has the
fewest classes (55 against 64, 56 and 58). The `integration-shard-coverage` job fails without the clause.

### For `test-adversary` (seams worth attacking)

- Two overlapping batches with their shared keys in opposite orders: a deadlock (`40P01`), the fallback, and the final counts (spec
  [ASSUMPTION A1]).
- The batch that loses to a concurrent batch: every envelope is acknowledged, each exactly once, with no dead letter.
- A key left by a dropped partition, then the same identifier redelivered: acknowledged, not stored (spec edge cases). Pin it, so the
  choice is visible.
- `ExecutionStrategyCharacterisationTests`: confirm EF's execution strategy does not retry `23505`. A retry would re-run the loser's whole
  unit of work.

## Verification (phase 5)

On a stack booted from the fix branch, holding the lane's stack lock:

1. **Schema.** MigrationRunner applied `EventKeys`. In the `event-ingestion-db` `psql`: `\d event_keys` shows `pk_event_keys`, and
   `\di ux_events_fab_eventid` finds nothing. Run before any test writes:
   `SELECT (SELECT count(*) FROM event_keys) = (SELECT count(*) FROM (SELECT DISTINCT fab_id, event_id FROM events) d);` returns `t`.
2. **Sequential redelivery through the real path.** Publish one MQTT message on `fab/dresden/plc/p5-525` with a fixed `eventId` Y, twice,
   with a device credential the way earlier verification notes did. Expect 1 row and 1 key for Y, one `Published FabEventIngestedV1 for
   Y`, and one `IdempotentReDelivery` for Y in the structured logs.
3. **A race forced through the real loop, winner commits.** In `psql`: `BEGIN;` insert the key and an `events` row for Z (dresden), and
   leave it open. Publish Z by MQTT. `pg_stat_activity` should show the service's `INSERT` waiting (`wait_event_type = 'Lock'`). Hold it
   for under 10 s, because the single loop stalls for every fab meanwhile. Then `COMMIT`. Expect `BatchFellBackToSingles`, then
   `IdempotentReDelivery` or `EventStoredByAnotherWriter` for Z, then no `Published FabEventIngestedV1 for Z`. Rows and keys for Z are 1
   each.
4. **A race, winner rolls back.** The same with W, ending `ROLLBACK`. The service stores W: 1 row, 1 key, one `Published …` for W.
5. **§IV.** `IngestThroughputMeasurementTests` p95 on `develop` and on the fix, both quoted (SC-005).

Write the note as `verify_3316.md` in the lane folder. The PR quotes the key lines.

## Risks

- **Unbounded key growth** until event retention exists, about 8.7 GB a day per fab at NFR-002's rate. A1 accepts this by answer; A2
  bounds it.
- **Random identifiers at scale.** The cache behaviour of a non-partitioned B-tree with random keys at billions of rows is unmeasured.
- **The loser's batch stalls** for the winner's remaining transaction time. That is real only with two processes.
- **Manual partition drops** (spec 006 FR-013) leave orphaned keys. A later copy of such an identifier is acknowledged and not stored
  (spec edge cases).
