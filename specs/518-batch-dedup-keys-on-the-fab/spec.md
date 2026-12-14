# Feature Specification: Batch deduplication keys on the fab

**Feature Branch**: `fix/3320-batch-dedup-per-fab`

**Created**: 2026-12-14

**Status**: Ready for plan. No `[NEEDS CLARIFICATION]` markers remain. Assumptions are marked **[ASSUMPTION]**.

**Issue**: #3320. **Lane**: autonomous (ADR-0144), `agent:ready`.

**Input**: "EventIngestion: batch deduplication ignores the fab" (#3320).

**Governing decisions**:
- spec 006 FR-002 is the authority for event identity: *"The pair `(fabId, eventId)` is the dedup key."* The same rule appears in
  spec 006 US1 scenario 4, FR-008 and NFR-006.
- spec 020 FR-001, FR-002 and FR-008: nothing is acknowledged before it is stored or recorded. FR-010: the batch path, which is one
  query per batch.
- ADR-0159: a deployment serves one or more fabs. This is why a batch that mixes fabs is the ordinary case.
- ADR-0175: one ingest channel, drained by one loop.
- ADR-0036 (smallest change), ADR-0139 (red first), ADR-0144 (lane), ADR-0103 (integration tests run on the Aspire fixture only),
  ADR-0052, ADR-0053 and ADR-0054 (test conventions).

**No new ADR is needed for this slice.** Spec 006 already decides that identity is scoped to the fab, and this spec makes the batch path
obey that decision. A wider identity question outside EventIngestion is flagged under *Out of scope*. It is not decided here.

**Latency budget (§IV): leg touched: Event → overlay state (≤ 200 ms).** Spec 006 NFR-001 gives this path a sub-budget inside that leg:
≤ 50 ms p95 from arrival to the outbox row being visible, of which ≤ 25 ms is the Postgres insert.

- **Happy path cost is unchanged.** The existence query keeps the same `WHERE` predicate and so the same index. Its projection gains
  `fab_id`, which is the leading key column of the index it already uses. The new in-memory step is O(batch), at most 200 entries.
- **Failure path improves.** Today an affected event never reaches the overlay at all, because it is acknowledged and dropped. After
  the fix it completes the leg like any other event.

No figure is re-measured. Plan §IV explains why, and gives an optional `EXPLAIN` check and an optional throughput run.

## The issue's premises, checked (2026-12-14, `origin/develop` at `5e95f56f`)

| # | Claim in #3320 | Verdict | Evidence |
|---|---|---|---|
| 1 | `ExistingAsync` returns matching identifiers across all fabs in the batch | **True, for two reasons** | `EventRepository.cs:43-50`. The predicate `fabs.Contains(Fab) && identifiers.Contains(Id)` is a **cross product**: a row stored for fab A matches a fab-B candidate with the same identifier whenever any fab-A envelope is also in the batch. The projection `Select(Id)` also **drops the fab**, so even an exact hit cannot say which fab it belongs to. The comment at `:38-42` excuses the false positive as needing *"a collision"* of Guid v7 identifiers. That premise is wrong (see row 5). |
| 2 | `seen` and `refused` in `IngestEventBatchCommandHandler` are keyed on `EventIdentifier` alone | **True for `seen`. `refused` is elsewhere** | `IngestEventBatchCommandHandler.cs:85` (`HashSet<EventIdentifier> seen = [.. already]`), `:108` and `:115` (`seen.Add(envelope.Identifier)`). The handler's own `refused` is a `List<RefusedEnvelope>` holding the whole envelope, so it is not keyed. The `refused` that *is* keyed on the identifier alone is in the loop (row 3). |
| 3 | `PersistenceLoopHostedService:183-187`: a skipped event is acknowledged and lost | **True, and the same dictionary also misattributes refusals** | A skipped envelope is not in `Refused`, so `:190-192` gives it `Ending.Stored`. `CompleteAsync` then calls `StoredAsync` (the PUBACK, `:266`). The delivery is acknowledged, but nothing was stored and nothing was dead-lettered. Separately, `refused` is keyed on the identifier (`:182-186`). When one fab's copy is refused and another fab's copy is skipped, the second delivery is *Rejected* with a reason that belongs to a different delivery. **If only the handler were fixed**, the second fab's event would be stored *and* dead-lettered as refused, and its delivery acknowledged as abandoned. So the loop must change together with the handler. |
| 4 | The single-event path would have stored it | **True** | `IngestEventCommandHandler.cs:43-44` calls `ExistsAsync(envelope.Fab, envelope.Identifier)`, and `EventRepository.cs:23-25` matches the exact pair. The loop's slow path (`StoreOneAsync`, `:377-423`) uses that handler, so only the batch fast path is wrong. |
| 5 | (Implicit) The trigger is real: two fabs can produce the same identifier | **Possible by construction. Not observed** | For `plc` and `inference`, the identifier comes from the payload's `eventId` (`MqttSubscriberHostedService.cs:268`), and `EventIdentifier.From` accepts any non-empty Guid (`EventIdentifier.cs:16-19`). Spec 006 FR-002 says devices send `"<guid v7>"`, but nothing enforces the version. The fab comes from the topic, which the broker ACL binds to the device. There is one subscription `fab/+/+/+` (`MosquittoOptions.cs:56`), one singleton channel (`EventIngestionInfrastructureModule.cs:242`) and one loop, so batches mix fabs as a matter of course. HTTP ingest mints its own identifiers server-side and does not use the channel (`EventIngestStore.cs`), so it is not a trigger. **[ASSUMPTION A1]**: random v7 identifiers (74 random bits) make an accidental collision negligible. The plausible triggers are producers that derive identifiers deterministically (name-based v5 from a device name and sequence number, where device names such as `station-4` repeat across fabs), a replay or migration tool that republishes one fab's capture into another, and a gateway image cloned together with its identifier state. |
| 6 | (Asked) Which rule is authoritative: `(fab, eventId)` or `eventId`? | **`(fab, eventId)`, recorded in a spec. No assumption needed inside EventIngestion** | Spec 006 FR-002, US1 scenario 4, FR-008 and NFR-006. The schema agrees: `PRIMARY KEY (fab_id, event_id, ingested_at)`, `PARTITION BY LIST (fab_id)` (`20260528163630_InitialEventIngestion.cs:24-35`). So does the aggregate's own doc (`Event.cs`: *"Dedup against (fab, identifier)"*), and so does the single-event path. The only contrary text is implementation commentary from spec 020: `IEventRepository.cs:26-27` (*"a Guid v7 identifier is unique on its own"*) and `EventRepository.cs:38-42`. Neither of those is a requirement. Outside EventIngestion, nothing records a decision either way (see *Out of scope*). |

### How #3316 interacts with this slice

#3316 reports that `ux_events_fab_eventid` is created on `(fab_id, event_id, ingested_at)`, so the database does not stop a duplicate
row. This spec does not fix #3316. The two issues interact in three ways:

- **Inside one batch, the in-memory `seen` set is the only duplicate guard for the same fab.** Two copies of one `(fab, id)` built in
  one batch get different `ingested_at` values from the clock, so both rows would insert, and two `FabEventIngestedV1` would be
  published. FR-002 below therefore keeps same-fab deduplication within a batch, and the existing tests that pin it stay unmodified.
- **The two fixes agree.** #3316's suggested key table is on `(fab_id, event_id)`, which is the key this slice adopts. Once it lands,
  two fabs sharing an identifier insert cleanly at the database level too. Until then, this slice is what stops the second fab's
  event from being dropped before it reaches the database.
- **One comment overlaps.** `EventRepository.cs:38-42` is one of the three comments #3316 lists as relying on the constraint. This
  slice rewrites that method, so it rewrites that comment as well and makes no claim about a constraint. #3316 keeps the other two
  comment sites (`EventConfiguration.cs:18-20`, `IngestEventCommandHandler.cs:39-42`).

## User Scenarios & Testing

### User Story 1: An event that shares its identifier with another fab's event is stored, not acknowledged into silence (Priority: P1)

Two fabs in one deployment each publish an event with the same `eventId`. The persistence loop drains both, in the same batch or in
consecutive ones. Both are stored, each under its own fab, and each delivery is acknowledged only after that. A copy repeated within one
fab is still stored once.

**Why this priority**: this is the whole defect, so it is one story and one slice. It is silent loss on the path spec 020 exists to
make lossless.

**Independent test**:
- `IngestEventBatchCommandHandler` runs over the in-memory repository with mixed-fab batches. It asserts what is stored and what is
  refused, for each fab.
- The real `PersistenceLoopHostedService` runs with the real handlers. It asserts that every acknowledged delivery was stored, and that
  each refusal is recorded only against its own delivery.
- An Aspire-stack test runs `EventRepository.ExistingAsync` against Postgres. It asserts that a pair is reported only when that exact
  `(fab, identifier)` is stored.

**Acceptance scenarios**

```gherkin
Scenario: two fabs share an identifier within one batch (the reported case)
  Given a deployment serving fabs munich and dresden
  And neither fab has stored event X
  When one batch carries munich's event X and dresden's event X
  Then event X is stored once for munich and once for dresden
  And both deliveries are acknowledged
  And nothing is dead-lettered

Scenario: an identifier already stored for one fab arrives for another fab
  Given munich has already stored event X
  When one batch carries a redelivery of munich's event X and dresden's event X
  Then munich's event X is not stored again
  And dresden's event X is stored
  And both deliveries are acknowledged

Scenario: an identifier stored for another fab does not count as already stored (the existence query)
  Given munich has stored event X, and dresden has not
  When the repository is asked which of (munich, Y) and (dresden, X) are already stored
  Then it reports neither

Scenario: a duplicate within one fab is still stored once (conflict: must not regress)
  Given neither fab has stored event X
  When one batch carries munich's event X, dresden's event X, and munich's event X again
  Then event X is stored exactly once for munich and exactly once for dresden
  And all three deliveries are acknowledged

Scenario: a refusal is recorded only against its own delivery (bad request)
  Given munich's event X is dated 30 days in the future, and dresden's event X is valid
  When both arrive in one batch
  Then munich's delivery is dead-lettered with the future-skew reason, under fab munich, and then released
  And dresden's event X is stored and its delivery acknowledged as stored
  And no dead letter is written for dresden
```

*Auth*: N/A for callers. The loop is an internal hosted service with no endpoint and no scope. **Fab boundary**: the slice makes sure that
each delivery's outcome depends only on its own `(fab, identifier)` pair (FR-003, FR-004). Nothing here
changes who may publish or read.

### Edge cases

- **Three or more fabs share one identifier in one batch.** Each is stored once under its own fab. The rule is per pair, so the count of
  fabs does not matter.
- **One fab's copy is held** (a declared discovery pair's unregistered kind, spec 317) **and another fab's copy is storable.** The held
  copy writes its dead letter, and the other copy is stored. Today the second copy is skipped and acknowledged.
- **One fab's copy is refused by a strict source, and another fab's copy is storable.** As in scenario 5: the refusal is recorded once,
  under its own fab, with its own reason.
- **The batch fails and falls back to storing one at a time.** This is unchanged. The single-event path is already correct per fab
  (premise 4).
- **The same `(fab, id)` appears twice in one batch and the first copy is refused.** Both deliveries are dead-lettered (two rows for one
  event), and `StoreArrivalsAsync` returns a stored count of `arrived - refused`, which overcounts. This already happens today, is
  **unchanged and out of scope**, and is recorded here so nobody takes it for covered.
- **A redelivery across batches within one fab.** This is unchanged: `ExistingAsync` reports the pair, and the envelope is skipped and
  acknowledged (spec 020 FR-003).

## Requirements

- **FR-001** `IEventRepository.ExistingAsync` MUST report **`(fab, identifier)` pairs**. It MUST report exactly those candidate pairs that
  are stored. A row stored under a different fab from a candidate's MUST NOT be reported for that candidate.
- **FR-002** `IngestEventBatchCommandHandler` MUST treat an envelope as already stored, or already in this batch, only when its
  **`(fab, identifier)` pair** has been seen. A repeat of the same pair within one batch MUST still be stored once and not counted twice.
- **FR-003** `PersistenceLoopHostedService.StoreArrivalsAsync` MUST match each arrived delivery to a batch refusal by **`(fab, identifier)`
  pair**. A delivery is *Rejected* only if its own pair was refused, and only with its own reason.
- **FR-004** Every acknowledgement promise from spec 020 is unchanged:
  - nothing is acknowledged as stored unless it is stored (FR-001);
  - a refusal is recorded before it is released (FR-008);
  - the batch remains one existence query and one insert (FR-010).
- **FR-005** The existence query's `WHERE` predicate MUST stay as it is (the fab list and the identifier list), so the partition pruning
  and the index use from spec 020 are unchanged. Narrowing to exact pairs happens in memory, over at most `BatchSize` rows.
- **FR-006** The change MUST be confined to EventIngestion. It MUST NOT add a contract, a migration, a setting, a log message or a
  cross-context reference. Comments that the change makes false MUST be corrected **in the lines the change touches** (CLAUDE.md
  comment rule), and nowhere else.
- **FR-007** The new-behaviour tests MUST be observed failing on the unfixed code **by assertion**, and that output MUST be quoted in the
  PR (ADR-0139).

## Success criteria

- **SC-001** The red tests in plan §Tests fail on `5e95f56f` for the reasons the plan gives, and pass after the fix. Every characterisation
  test plan §Tests names passes with its assertions **unmodified**.
- **SC-002** Each of the three sites has a test that only its own fix turns green. This is shown by three counterfactuals in phase 5
  (plan §Verification).
- **SC-003** `dotnet build -c Release` is clean. `EventIngestion.Application.Tests` and `EventIngestion.Infrastructure.Tests` are
  green. In CI, the integration shard carrying the new class is green, and so are `RestartLosesNothingIntegrationTests` and
  `OutageRecoveryIntegrationTests`.

## Assumptions

- **[ASSUMPTION A1]** The trigger is plausible but not observed (premise 5). The fix does not depend on how likely it is. The rule is
  spec 006 FR-002, and the batch path breaks it.
- **[ASSUMPTION A2]** In the integration stack, `munich` and `dresden` both have event partitions for the current month. This is
  backed by `FabPartitionProvisioningIntegrationTests.Every_fab_in_the_realm_has_event_storage`, which asserts `events_munich` and
  `events_dresden`. Do not use `hamburg`: `FabStorageRefusalIntegrationTests` drops its partition in the shared stack.

## Out of scope (noted, not changed)

| Item | Why it is not in this slice | Severity |
|---|---|---|
| `failingSince` is keyed on the identifier alone (`PersistenceLoopHostedService.cs:75`, `:481`, `:496-504`) | Two fabs' failing copies of one identifier share a retry-window clock. One can be abandoned early, or recovered with a reset window. Nothing is lost, because exhaustion dead-letters. This is retry accounting, not deduplication. | Low. Own issue. |
| Downstream event identity. `FabEventIngestedV1.Metadata.EventIdentifier` is the producer's identifier (`EventIngestedDomainEventHandler.cs:58`). The audit deduplicates on `(event_identifier, occurred_at)` with no fab (`AuditEventRepository.cs:70`). | Once this slice lands, two fabs' same-identifier events are both published. If they carry the same `occurredAt` (likely for a replay or a deterministic producer), the audit records one of them. ADR-0102 describes `EventMetadata.EventIdentifier` as minted per logical event. Ingestion reuses the producer's identifier, and no document decides whether that identifier must be unique across fabs. | Medium. **Needs a decision**, possibly an ADR. |
| `GET /events/{eventId}` for a caller with several fabs (`GetEventQueryHandler.cs:20-22`) | `FirstOrDefault` with no order returns one of the caller's fabs' events with that identifier, chosen arbitrarily. Both are within the caller's authority, so this is ambiguity, not exposure. | Low. |
| Guid v7 is not enforced at MQTT ingress | Spec 006 FR-002 expects v7 from devices. Enforcing it changes behaviour for producers, and it would not remove the replay and clone triggers. | Decision for a human. |
| The same-fab duplicate whose first copy is refused (edge cases) | This is pre-existing and unrelated to the fab. | Low. |
| #3316 (the index does not stop duplicates) | It is a separate issue. Its interaction with this slice is described above. | Tracked. |
