# Feature Specification: The database refuses a second copy of an event

**Feature Branch**: `fix/3316-event-dedup-unique`

**Created**: 2026-12-14

**Status**: **Blocked at the phase-1 gate on Q1**, a design decision that touches partition maintenance and retention. Q1 carries the one
`[NEEDS CLARIFICATION]` marker in this spec. The plan and tasks are drafted for answer **A1**, so the lane can resume at phase 4 once Q1 is
answered A1. Answer A2 adds the delta in plan §Variant A2. Answer B replaces the tasks with the three in tasks §If Q1 = B. Assumptions are
marked **[ASSUMPTION]**.

**Issue**: #3316. **Lane**: autonomous (ADR-0144), `agent:ready`.

**Input**: "EventIngestion: `ux_events_fab_eventid` includes `ingested_at`, so the database does not prevent duplicate events" (#3316, and
its comment: two more comment sites; Postgres requires the partition key in any unique index on the partitioned `events` table).

**Governing decisions**:
- **Spec 006** decides the dedup key and promises the database enforces it: FR-002 (`spec.md:244-248`, *"The pair `(fabId, eventId)` is
  the dedup key"*), US1 scenario 4 (`:81-85`, *"unique constraint on `(fabId, eventId)` hit … no second `FabEventIngestedV1` fires"*),
  FR-008 (`:269-273`), FR-012 (`:290-294`, *"Indexes: `UNIQUE (fabId, eventId)`"*), NFR-006 (`:385-388`, *"the `(fabId, eventId)` unique
  constraint makes the whole ingress idempotent"*). Its plan wrote the impossible index (`plan.md:424`).
- **Spec 006** FR-013 (`:295-298`) and the constitution §Data Retention (`constitution.md:582`, events *"90 days hot in Postgres, then
  archived"*) state event retention. Nothing implements it (see *Partitioning and retention, the facts*).
- **Spec 518** (merged, `d21ab551`): batch deduplication keys on `(fab, identifier)`. It rewrote the `EventRepository.cs:38-42` comment
  #3316 lists, and left the other two sites to this issue (`specs/518-*/spec.md`, *How #3316 interacts*).
- **ADR-0153**: one instance per service. EventIngestion is *"hard-blocked, not degraded"* at two replicas (one MQTT client id). Clause 3:
  a service earns a second instance by enumerating its per-instance state and testing two instances.
- **ADR-0175**: one ingest channel, drained by one loop. **ADR-0159**: one deployment serves several fabs.
- **ADR-0088**, **ADR-0185**: the outbox shares the write's transaction; `FabEventIngestedV1` is not a durable type, so it is sent after
  the commit and never for a write that rolled back (`OutboxTransactionalCommit.cs:27-34`).
- **ADR-0043**, **ADR-0113**: optimistic concurrency, no retry-on-conflict. A unique key that fails the second writer is optimistic; a lock
  that makes it wait first is not.
- **ADR-0067** (MigrationRunner), ADR-0036 (smallest change), ADR-0139 and ADR-0144 (red first, two colours, the lane), ADR-0103 (Aspire
  fixture only), ADR-0052, ADR-0053, ADR-0054 (test conventions), ADR-0094 (identifier properties named after the noun), ADR-0105 (guards).

**No new ADR is needed under A1, A2 or B.** A1 and A2 implement spec 006's own requirement with the one storage shape Postgres allows. B
corrects the record. Option C (a lock) is rejected below partly because it *would* need one.

**Latency budget (§IV): leg touched under A1/A2: Event → overlay state (≤ 200 ms).** Spec 006 NFR-001 (`spec.md:361-366`) gives this path
≤ 50 ms p95 from arrival to the outbox row, of which ≤ 25 ms is the Postgres insert. Under A1 each stored event adds one row to the
key table inside the same batched insert, and the slice drops the redundant index (premise 3), so the count of index entries written per
event is unchanged: four before, four after. The only new wait is a writer inserting a key that another *uncommitted* transaction holds,
which happens only when two processes store the same event. Plan §IV has the numbers. **B touches no leg.**

## The issue's claims, checked (2026-12-14, `origin/develop` at `63000828`)

| # | Claim | Verdict | Evidence |
|---|---|---|---|
| 1 | The migration comment says the unique index is on `(fab_id, event_id)`; it is created on `(fab_id, event_id, ingested_at)` | **True** | Comment `InitialEventIngestion.cs:15-22` (*"a separate UNIQUE (fab_id, event_id) index that excludes ingested_at"*) and `:58-60`; DDL `:61-64`. |
| 2 | So deduplication is only check-then-insert | **True** | Single path: `IngestEventCommandHandler.cs:43-49` (`ExistsAsync`, then `Add` + `SaveAsync` at `:69-70`). Batch path: `IngestEventBatchCommandHandler.cs:71-73` (`ExistingAsync`), the in-memory `seen` set (`:83`, `:113`), `SaveAsync` (`:91`). The handler's own comment already says so (`:81-82`: *"no database index rejects one"*). `ingested_at` is the clock at ingest (`Event.cs:66`), so two writers of one event never share it, and the composite never collides. |
| 3 | (Not in the issue) The index guards anything | **No. It duplicates the primary key** | The primary key is `(fab_id, event_id, ingested_at)` (`InitialEventIngestion.cs:34`). The "unique" index has the same three columns. Observed on `timescale/timescaledb:2.27.1-pg17` (the AppHost image, `AppHost.cs:88-89`): every leaf carries two identical unique indexes, `events_munich_202612_pkey` and `events_munich_202612_fab_id_event_id_ingested_at_idx`. It costs one index write per event and enforces nothing the key does not. |
| 4 | The index the comments describe cannot be built | **True** | Observed on the same image: `CREATE UNIQUE INDEX … ON events (fab_id, event_id)` fails with *"unique constraint on partitioned table must include all partitioning columns. DETAIL: UNIQUE constraint on table "events_munich" lacks column "ingested_at" which is part of the partition key."* The sub-partition's key is `ingested_at`, so no unique index on `events` can omit it. |
| 5 | The comments at `EventRepository.cs:38-42`, `EventConfiguration.cs:18-20`, `IngestEventCommandHandler.cs:39-42` rely on the constraint | **Two of three still do; one was fixed by spec 518; two more found** | `EventRepository.cs:38-39` was rewritten by spec 518 and makes no constraint claim. Still false: `EventConfiguration.cs:15-21`, `IngestEventCommandHandler.cs:39-42`, and the migration (`InitialEventIngestion.cs:15-22`, `:58-60`), as #3316's comment says. A1 also makes `IngestEventBatchCommandHandler.cs:79-82` stale, because after the fix a database key *does* reject an in-batch duplicate. |
| 6 | Failure scenario: two consumers overlap (a rolling restart) and both store the event | **True by construction; unreachable on any artefact this repository has** | Observed on PG17: same `(fab_id, event_id)`, two `ingested_at`, two rows. In one process the race cannot happen: one MQTT client (`MosquittoOptions.cs:49`, 3.1.1, `CleanSession(false)`, `MosquittoConnectionFactory.cs:69-75`), one channel, one reader (`PersistenceLoopHostedService.cs:17-18`, registration `EventIngestionInfrastructureModule.cs:319-320`). Batches run one after another, so the second copy meets either the committed row (`ExistingAsync`) or the `seen` set. MQTT 3.1.1 resends an unacknowledged delivery only on reconnect (`MqttSubscriberHostedService.cs:146-147`). If the old copy is still in the channel, the same single loop drains it, so this stays sequential. HTTP writes mint fresh v7 identifiers (`EventsEndpoints.Writes.cs:124`, `:242`). **Two processes are needed.** A second process takes the session over and gets the redeliveries while the first still holds them in its channel. ADR-0153 says nothing deploys EventIngestion twice: there is no Deployment, no chart and no Kubernetes publisher (`constitution.md:481-486`), and two replicas evict each other. Spec 006 NFR-005 (`:381-384`) did assume rolling deploys. |
| 7 | And publishes `FabEventIngestedV1` twice | **True when both commit** | Each `Event.Ingest` raises `EventIngestedDomainEvent` (`Event.cs:78`). `EventRepository.SaveAsync` dispatches it before the commit (`:85-120`). `EventIngestedDomainEventHandler.cs:48-59` publishes one `FabEventIngestedV1` per domain event. Both writers commit, so both publish. |
| 8 | "Duplicate automations" | **Partly** | Automation handles each `FabEventIngestedV1`. Its highlight and scene-switch effects carry a fresh `Metadata.EventIdentifier` per effect (`FabEventIngestedV1Handler.cs:30-40`), so nothing downstream collapses them: a wall would highlight or switch twice. Variable sets are keyed on the causing event and deduplicated by SystemVariables for seven days (spec 522), so those apply once. |
| 9 | (Asked) A spec or ADR already accepts check-then-insert | **No** | Nothing accepts it. Spec 006 requires the opposite (above). Spec 075 noticed that the only unique constraint is the composite key (`specs/075-*/spec.md:84`, `:416`) and moved on. Spec 518 recorded the in-batch consequence and left the rest to this issue. |

## Partitioning and retention, the facts

- **`events` is partitioned twice.** `PARTITION BY LIST (fab_id)` (`InitialEventIngestion.cs:35`). Each fab's child is `PARTITION BY RANGE
  (ingested_at)` (`:43-45`; dresden `DresdenEventPartition.cs:35-39`; every later fab `FabPartitionProvisioner.cs:82-84`). The monthly
  children are created ahead by `EventPartitionRollover` (`MonthsAhead = 2`, `:11`; DDL `:105-107`) from the MigrationRunner and an hourly
  hosted service (spec 500). Decided by spec 006 FR-012 and `plan.md:52-56`. No ADR decides partitioning.
- **Retention is decided and not built.** The constitution says 90 days hot, then archived (`:582`). Spec 006 FR-013 deferred the
  archive-then-DROP job to "spec 007", which became Automation, and said the 30-day contract was *"enforced manually in v1"*. Nothing in
  `src` detaches, drops or deletes an `events` partition or row. Spec 019 FR-006 forbids provisioning from dropping one, and
  `FabPartitionRemovalIntegrationTests` guards that. Only tests drop partitions (`events_hamburg`, in five integration classes), to make
  storage fail. **Events grow without bound today.**
- **Consequence for any key table.** A key table must be non-partitioned, or partitioned on `fab_id` only. Postgres allows a unique
  `(fab_id, event_id)` only if every partition key is among its columns, so it cannot be partitioned by time. It cannot be pruned by
  dropping a partition. It grows by about 100 bytes per stored event (heap plus primary key, measured on PG17 with 1 M keys: 100.9 B for
  time-ordered identifiers, 112.5 B for random ones). At spec 006 NFR-002's 1 000 events/s per fab, that is about 8.7 GB a day per fab.

## Q1: How is `(fab, eventId)` made unique, and who prunes it? [NEEDS CLARIFICATION: design decision; it fixes the key table's partitioning and couples its pruning to an event retention nothing implements]

**Why the lane cannot settle it.** Spec 006 decided *that* the database enforces the key. The index it planned cannot exist (premise 4).
Every shape that can exist is a storage or retention commitment no spec or ADR states:
- a non-partitioned table on the hot path, whose pruning must ride along with an archive job that is unbuilt and has no owner; or
- a retention value for that table; or
- a written acceptance that NFR-006 does not hold across processes.

The lane brief says such a decision blocks the issue (ADR-0144: the lane implements decisions, it does not make them).

**Options.**

- **A1 (recommended): an `event_keys` table, pruned with its events.** `event_keys(fab_id, event_id, ingested_at)`, primary key `(fab_id,
  event_id)`, non-partitioned. It is written by `EventRepository.Add` in the event's own transaction with a **plain insert**, so a second
  writer's whole unit of work fails: no row, no key, no announcement. The existence checks stay on `events` and stay first. The migration
  backfills one key per stored pair and drops the redundant index. **No retention value is introduced.** A key lives exactly as long as
  its event. Nothing prunes events today, so nothing prunes keys, and whichever spec builds event retention inherits a written duty to
  delete keys by `(fab_id, ingested_at)`. Cost: about 100 B per event, with no added index write. *Why recommended:* it is spec 006's own
  requirement, built the one way Postgres allows. It is testable in one process, deterministically (plan §Tests). It needs no value
  nobody has decided.
- **A2: as A1, but keys expire after a TTL.** The key only has to outlive the gap between one writer's existence check and another's
  commit, which is seconds. Older redeliveries are still caught by the existence check on `events`, which keeps every row. A sweep shaped
  like spec 522's `VariableValueRequestDedupSweepHostedService` bounds the table to TTL × rate, and key retention stops depending on event
  retention. **Needs a human to pick the TTL** (any value from an hour to a week is safe; seven days would mirror spec 522). It adds a
  hosted service and an `ingested_at` index on the hot path. Delta in plan §Variant A2.
- **B: accept the gap in writing.** Correct the five comment sites to say there is no database guard and that dedup holds because one
  process stores device-supplied identifiers (ADR-0153, ADR-0175). Record in this spec that spec 006 NFR-006 does not hold across
  processes. Comment on #2404 (ADR-0153's tracking issue) so the race is enumerated beside EventIngestion's client-id row when that
  service earns a second instance. Zero runtime cost. The first rolling deploy built without reading this would store and announce
  duplicates for every in-flight event. Tasks §If Q1 = B.

*Rejected, not offered:* **C**, a lock or trigger that serialises same-key writers (plan §Rejected alternatives). It is pessimistic
concurrency on the ingest path, which ADR-0043 and ADR-0113 do not provide for, so it needs an ADR the lane cannot write.

---

Everything below specifies **A1**.

## User Scenarios & Testing

### User Story 1: One plant-floor event is stored and announced once, however many writers race for it (Priority: P1)

Two writers, for example the old and new EventIngestion process during a restart overlap, each hold a delivery of the same `(fab,
eventId)`. Both find it absent and both try to store it. The database lets exactly one commit. The other writer's whole unit of work
fails. Its event row, its key and its `FabEventIngestedV1` all roll back, and it answers its delivery as a redelivery. No wall highlights
or switches twice.

**Why this priority**: it is the whole issue. Spec 006 promised this guarantee and it has never held.

**Independent test**: an Aspire-fixture integration class drives two units of work against the real `event-ingestion-db`. Each unit has
its own `DbContext`, the real `EventRepository`, the real `EventIngestedDomainEventHandler`, and a commit that releases the captured
`FabEventIngestedV1` only if `SaveChanges` succeeds. The class asserts row counts and announcement counts. A unit test drives the real
`PersistenceLoopHostedService` with a scripted repository and asserts how a raced single store ends.

**Acceptance scenarios**

```gherkin
Scenario: two writers interleave check and insert (the reported case)
  Given munich has not stored event X
  And writer A has checked and found X absent
  And writer B has checked, found X absent, stored X and committed
  When writer A stores X
  Then A's write fails and nothing of it is committed
  And munich has exactly one row for X
  And exactly one FabEventIngestedV1 for (munich, X) was released

Scenario: a writer that waits on an uncommitted copy is refused when that copy commits (conflict)
  Given writer A has inserted X for munich and not yet committed
  When writer B stores X for munich
  And writer A commits
  Then B's write fails and munich has exactly one row for X

Scenario: a batch races a single ingest of one of its events (conflict, batch path)
  Given a batch of three munich events X1, X2, X3, none stored
  And after the batch's existence query, another writer stores X2 and commits
  When the batch is saved
  Then the batch's save fails and none of its rows is committed
  And munich has one row for X2 and none for X1 or X3
  And exactly one FabEventIngestedV1 was released, for X2

Scenario: the loop answers a raced single store as a redelivery (conflict, loop)
  Given a delivery whose single store is refused by the event key's primary key
  When the persistence loop completes it
  Then it is acknowledged as stored on that attempt
  And it is not carried to another cycle and no dead letter is written

Scenario: another database refusal is not mistaken for a race (guard)
  Given a delivery whose single store fails with a unique violation on any other constraint
  When the persistence loop completes it
  Then it is carried to the next cycle as today

Scenario: a write that fails leaves no key behind (bad request: storage refused)
  Given writer A's write of X fails before its commit
  When the delivery is stored again
  Then X is stored once

Scenario: a refused or held envelope claims no key (bad request: domain rule)
  Given an envelope refused for future skew, or held as an unregistered discovery kind
  Then no key is written for it, so a later valid copy of the same identifier is stored

Scenario: a sequential redelivery is unchanged
  Given munich has stored X
  When X arrives again
  Then it is answered EventAlreadyIngested by the existence check, before any insert

Scenario: two fabs may share an identifier (spec 518, must not regress)
  Given munich has stored X
  When dresden stores X
  Then dresden's X is stored; the key is per fab
```

*Auth*: N/A. No endpoint, scope or route changes. HTTP writes mint fresh identifiers and cannot reach the key conflict.

### Edge cases

- **The winner rolls back.** The waiting writer's insert proceeds and stores the event. Observed on PG17: *"B stored after A rolled back"*.
  This is why the key is written in the event's own transaction and never reserved ahead of it.
- **Two batches hold overlapping keys in different orders.** Postgres detects the deadlock (`40P01`, after `deadlock_timeout`, 1 s by
  default) and aborts one batch, which falls back to singles. Redeliveries arrive in the original order, so the order is consistent in
  practice. **[ASSUMPTION A1]**: EF keeps the insert order consistent between two batches built from the same channel order. Listed for
  `test-adversary`.
- **A key whose event was dropped.** Only an operator's manual partition drop can do this (spec 006 FR-013). A later copy of that
  identifier is answered as a redelivery and not stored. That is the dedup rule applied to an event that was ingested once.
- **Pre-existing duplicates** (from before this fix) stay in `events`. Nothing deletes an event. The backfill keeps the earliest
  `ingested_at`.
- **Test seeds that write `events` directly** (`database.Events.Add`) write no key. Keys are a property of the ingest path
  (`EventRepository.Add` is the only production writer, `EventRepository.cs:56-60`), not a database invariant.

## Requirements

- **FR-001** A non-partitioned table `event_keys(fab_id varchar(32), event_id uuid, ingested_at timestamptz)`, all `NOT NULL`, primary key
  `(fab_id, event_id)` named `pk_event_keys`.
- **FR-002** `EventRepository.Add` MUST add the event's key in the same unit of work as the event. The key is written by the same
  `SaveChanges` the outbox commit runs (`OutboxTransactionalCommit`). It MUST NOT be written by a separate statement or transaction,
  and MUST NOT be reserved ahead of the event.
- **FR-003** The key insert MUST be a plain insert: no `ON CONFLICT DO NOTHING`, no upsert. A second writer of one `(fab, eventId)` MUST
  fail its whole unit of work, so its event row, its key and its captured `FabEventIngestedV1` are not committed.
- **FR-004** `ExistsAsync` and `ExistingAsync` MUST keep querying `events`, unchanged, and MUST still run before any insert. A sequential
  redelivery keeps today's answer and never reaches the key.
- **FR-005** `PersistenceLoopHostedService.StoreOneAsync` MUST end a store that fails with SQLSTATE `23505` on constraint
  `pk_event_keys` as **Stored**: acknowledged on that attempt, not carried, no dead letter, logged at Information as another writer's
  copy. Any other exception keeps its current ending.
- **FR-006** The batch path MUST NOT change. A batch refused by the key falls back to singles (`PersistenceLoopHostedService.cs:166-170`),
  and those reach FR-004 or FR-005.
- **FR-007** The migration MUST create the table, then insert one key per distinct `(fab_id, event_id)` in `events` with the earliest
  `ingested_at`, then drop `ux_events_fab_eventid`. `Down` MUST recreate that index and drop the table. No event row is deleted.
- **FR-008** These comments MUST say what holds, in a short *why* only: `EventConfiguration.cs:15-21`, `IngestEventCommandHandler.cs:39-42`,
  `InitialEventIngestion.cs:15-22` and `:58-60`, and `IngestEventBatchCommandHandler.cs:79-82`. The last one changes because the `seen`
  set now spares the batch a key failure rather than being the only guard.
- **FR-009** HTTP ingest behaviour MUST NOT change.
- **FR-010** Nothing in this slice deletes a key. Keys are pruned only with their events (Q1 = A1).

## Success criteria

- **SC-001** I1, I2 and I3 (plan §Tests) are observed red on the unfixed code by assertion (two rows, or two announcements), and green
  after.
- **SC-002** L1 and M1 are observed red, then green. Guards L2 and I4 are green before and after, and red under their named mutants.
- **SC-003** Every characterisation suite in plan §Tests passes unmodified.
- **SC-004** Phase 5 on a booted stack (tasks T012): the migration has applied, keys equal the distinct pairs, and a race forced through
  the real loop stores one row and logs one `Published FabEventIngestedV1` for that identifier.
- **SC-005** §IV: `IngestThroughputMeasurementTests` p95 before and after is cited in the PR. A regression above 5 ms p95 at the
  measured rate blocks the merge and goes back to the plan.

## Out of scope

- **Event retention** (the archive-then-DROP job) stays unbuilt and unowned. Under A1 its future spec inherits FR-010's duty.
- **Running EventIngestion twice** (ADR-0153 clause 3). This slice makes one of that service's per-instance items safe. It does not
  touch the client-id eviction, which still blocks a second instance.
- **The same defect class in AuditObservability.** `ux_audit_event_identifier` is on `(event_identifier, occurred_at)` (migration
  `20260529124335_InitialAuditObservability.cs:66-68`) over a hypertable. It works today only because `occurred_at` comes from the
  message, so a redelivery repeats it. Noted, not filed by this spec.
- `MosquittoOptions.cs:48` (*"must be unique per fab"*) contradicts the single subscription `fab/+/+/+` (`:56`). A comment defect,
  unrelated to this issue.

## Assumptions

- **[ASSUMPTION A1]** EF Core's insert ordering is consistent between two batches built in the same channel order (edge cases).
- **[ASSUMPTION A2]** The connection uses the default `READ COMMITTED` isolation (nothing in EventIngestion sets another). The fix does
  not depend on this, because a unique index blocks a concurrent insert under every isolation level. The I2 scenario's wording does.
