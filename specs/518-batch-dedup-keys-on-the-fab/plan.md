# Implementation Plan: Batch deduplication keys on the fab

**Spec**: [spec.md](./spec.md) | **Tasks**: [tasks.md](./tasks.md) | **Issue**: #3320 | **Lane**: autonomous (ADR-0144)

## Summary

The batch fast path decides "already stored" and "refused" by the event identifier alone, in three places. Event identity is
`(fab, eventId)` (spec 006 FR-002). So an envelope that shares its identifier with another fab's event can be:
- **skipped** as a redelivery, which today means acknowledged and lost;
- **rejected** with a reason that belongs to a different delivery.

**Fix**: key all three places on the `(fab, identifier)` pair, which is the tuple shape `ExistingAsync` already takes as its parameter:
1. `ExistingAsync` returns the stored pairs, narrowed to the exact candidate pairs in memory.
2. The handler's `seen` set holds pairs.
3. The loop's refusal lookup holds pairs.

The query's `WHERE` predicate, the batch's single save, the slow-path fallback, the endings and the log lines are all unchanged.

## Constitution and ADR check

| Rule | Status |
|---|---|
| §IV latency budget | Leg *Event → overlay state* (≤ 200 ms). Happy-path cost is unchanged (§IV analysis below). Affected events go from never completing the leg to completing it. No figure is re-measured. |
| §III bounded contexts, `Shared.Contracts` | EventIngestion only: Domain (the interface), Application (the handler), Infrastructure (the repository and the loop). No contract change and no cross-context reference. |
| §II value objects (ADR-0139/0140) | No domain-model state changes. The returned set holds tuples of two existing value objects, the same tuple the parameter already uses. `PrimitiveBoundaryTests` is unaffected. |
| §VI Aspire composition root | No resource or wiring change. |
| §VII observability | No log line is added or changed. `IdempotentReDelivery` already logs the fab and the identifier, and after the fix it fires only for a true redelivery. |
| Spec 006 FR-002 (identity is `(fab, eventId)`) | This plan applies it. It is the authority, so no assumption is needed (spec premise 6). |
| Spec 020 FR-001, FR-008, FR-010 | Kept: nothing is acknowledged before it is stored or recorded, and there is still one existence query and one insert per batch. |
| ADR-0159 (multi-fab deployment), ADR-0175 (one channel) | Unchanged. They are why mixed-fab batches are ordinary. |
| ADR-0036 (smallest change) | Four production files, one key type per site. No new type, abstraction or setting. |
| ADR-0105 (`Ensure.That`) | The existing guard in `ExistingAsync` is kept. No new guard. |
| ADR-0141 (`Option<T>`, NRT) | No new parameter or nullable. |
| ADR-0139 / constitution §Testing | Behaviour-changing, so **red first**. |
| ADR-0103 (Aspire fixture, no Testcontainers) | The one integration class uses `AspireFixture`. |
| New ADR needed? | **No** for this slice. The downstream identity question (spec *Out of scope*, row 2) may need one. The lane cannot write it, so it is flagged for a human. |

## Where the change lives

**Bounded context**: EventIngestion. **Layers**: Domain (repository contract), Application (batch handler), Infrastructure (repository
and persistence loop). Api and `Shared.Contracts` are untouched.

**Entities and invariants**: none are added. The invariant this slice enforces is spec 006 FR-002: *an event is identified by
`(fab, eventId)`; two events with the same `eventId` in different fabs are different events.* The `Event` aggregate is unchanged.
Its EF key is already `(Fab, Id, IngestedAt)` (`EventConfiguration.cs:30`), so two same-identifier events from different fabs can be
tracked in one `DbContext` and inserted in one save.

**Messaging**: unchanged code path. Each stored event raises its own `EventIngestedDomainEvent`, which becomes its own
`FabEventIngestedV1` through the outbox, carrying its own `Fab`. Two fabs that share an identifier now produce two integration events,
and both carry that identifier as `Metadata.EventIdentifier`. Downstream handling of that case is spec *Out of scope*, row 2.

### 1. `src/EventIngestion/Domain/Event/IEventRepository.cs` (`:19-33`)

The return type becomes `Task<IReadOnlySet<(FabIdentifier Fab, EventIdentifier Identifier)>>`, which is the parameter's own element type.
The method keeps its name and its parameter.

The `<summary>` is rewritten because it states the false premise (*"a Guid v7 identifier is unique on its own"*). It keeps a short why
and nothing else: an identifier is unique only within its fab, and the fab is also the partition key. No spec, task or issue numbers
(CLAUDE.md comment rule).

### 2. `src/EventIngestion/Infrastructure/Persistence/EventRepository.cs` (`:27-53`)

The predicate is unchanged. The projection carries the fab, and the result is narrowed to the exact candidate pairs:

```csharp
HashSet<(FabIdentifier Fab, EventIdentifier Identifier)> stored = [.. candidates];
if (stored.Count == 0)
{
    return stored;
}

FabIdentifier[] fabs = [.. candidates.Select(candidate => candidate.Fab).Distinct()];
EventIdentifier[] identifiers = [.. candidates.Select(candidate => candidate.Identifier)];

var rows = await dbContext.Events
    .Where(eventEntity => fabs.Contains(eventEntity.Fab) && identifiers.Contains(eventEntity.Id))
    .Select(eventEntity => new { eventEntity.Fab, eventEntity.Id })
    .ToArrayAsync(cancellationToken);

stored.IntersectWith(rows.Select(row => (row.Fab, row.Id)));
return stored;
```

This is a sketch. The engineer owns the exact shape, but these three constraints hold:
- **the `WHERE` predicate stays as it is** (FR-005);
- **the fab is read from the row, never from the candidate**. Mapping bare identifiers back onto candidates would reintroduce the
  defect, and integration test I1 catches it;
- **the result is narrowed to the candidate pairs**, so the contract "which of these are stored" is exact. This is not needed to fix the
  loss: a stored pair outside the batch can never match a batch envelope. But I1 pins it, so the contract and its test agree.

The comment at `:38-42` is replaced by at most two lines. They say that the predicate prunes partitions but pairs any listed fab with any
listed identifier, so the exact pair is checked in memory. The comment makes **no claim about a database constraint** (#3316).

### 3. `src/EventIngestion/Application/Commands/Handlers/IngestEventBatchCommandHandler.cs` (`:79-85`, `:108`, `:115`)

- `:85` becomes `HashSet<(FabIdentifier Fab, EventIdentifier Identifier)> seen = [.. already];`.
- `:108`: the `StoreOrRefuse` parameter takes the same type.
- `:115` becomes `if (!seen.Add((envelope.Fab, envelope.Identifier)))`.
- The call at `:71-73` is unchanged, because it already passes pairs.
- `StoreOrRefuse` keeps four parameters (the ADR-0084 limit is advisory, and this does not move it).

The comment at `:79-84` sits directly above the changed line, and it says a same-batch duplicate *"would violate the unique constraint and
fail the whole batch"*. Per #3316 that is false: the duplicate would insert twice. Rewrite it as a short why: one set answers both
"already stored" and "already in this batch", per fab. Name no constraint.

### 4. `src/EventIngestion/Infrastructure/Ingress/PersistenceLoopHostedService.cs` (`:182`, `:185`, `:190`)

- `:182` becomes `Dictionary<(FabIdentifier Fab, EventIdentifier Identifier), IngestEventError> refused = [];`.
- `:185` becomes `refused[(refusal.Envelope.Fab, refusal.Envelope.Identifier)] = refusal.Reason;`.
- `:190` becomes `refused.TryGetValue((delivery.Envelope.Fab, delivery.Envelope.Identifier), out var reason)`.
- `:197` (`arrived.Count - refused.Count`) is unchanged.
- `failingSince` (`:75`) is **not** changed (spec *Out of scope*, row 1).

The comment at `:176-181` stays true (indexer rather than `ToDictionary`) and is not touched.

### Not touched

- `IngestEventCommandHandler`, which is already fab-correct;
- `ExistsAsync` and `GetByIdentifierAsync`;
- `EventConfiguration` and the migrations (#3316's territory);
- `Log.cs`, the DI modules, `Shared.Contracts`, the AppHost.

## §IV: does the existence query cost more?

**No material change, and the reasons can be checked by reading.**

- **Same predicate, same plan.** `WHERE fab_id = ANY(@fabs) AND event_id = ANY(@identifiers)` is unchanged. Pruning to the listed fabs'
  partitions, and the index chosen within them, depend only on the predicate.
- **Projection.** The statement goes from `SELECT event_id` to `SELECT fab_id, event_id`. `fab_id` is the leading column of both the
  primary key and `ux_events_fab_eventid`, so an index scan already has it in hand and no heap access is added. The returned rows are the
  batch's redeliveries only: zero in steady state, at most 200 after an outage.
- **In memory.** One `HashSet` of at most 200 pairs is built and intersected. In the handler, the `seen` set hashes a value tuple, a
  ≤ 32-character fab string plus a Guid, instead of a Guid. Each is O(batch) at microsecond scale, against a leg budgeted in tens of
  milliseconds.

**How it can be measured, if anyone doubts it (best effort, not a gate)**:
1. **Plan comparison.** On the dev stack's `event-ingestion-db`, run `EXPLAIN (ANALYZE, BUFFERS)` on the old and the new statement
   shapes, with about 200 identifiers across `munich` and `dresden`. Expect the same plan nodes: an `Append` over the fabs' monthly
   partitions, with an index scan on each. Take the statement text from EF's command log (`Microsoft.EntityFrameworkCore.Database.Command`
   at `Information`). Record both plans in the verification note.
2. **Throughput and arrival-to-visible latency.** Run `IngestThroughputMeasurementTests` (`Category=Measurement`, not in CI) before and
   after on the dev stack. It reports the drain rate and the latency against this leg's ≤ 200 ms (spec 020 FR-012). This is optional,
   because the predicate argument above does not depend on it.

The PR's §IV line reads: *"Event → overlay state: existence query keeps its predicate; projection adds the index's leading column; O(batch)
in-memory narrowing. No figure re-measured. Affected events now complete the leg instead of being dropped."*

## How #3316 interacts

This is restated from spec §"How #3316 interacts" because it constrains the tests:
- **Same-fab deduplication within a batch must survive.** Until #3316 lands, `seen` is the only thing that stops two copies of one
  `(fab, id)` in one batch inserting twice. The tests that pin this are characterisation tests and stay unmodified.
- **The tests must not lean on the constraint.** No test in this plan asserts a database refusal.
- **The keys agree.** #3316's suggested `event_keys(fab_id, event_id)` uses the same pair as this slice.

## Rejected alternatives

- **Exact pair matching in SQL** (`(fab_id, event_id) IN (…)` through raw SQL, or a join on `unnest(@fabs, @ids)`). EF Core cannot
  translate `Contains` over a list of tuples, so this needs hand-written SQL, and it changes the plan the spec 020 throughput figure was
  taken against. The in-memory narrowing gets the same result over at most 200 rows.
- **One existence query per fab in the batch.** This means one more round trip per extra fab, and spec 020 FR-010 is about removing round
  trips.
- **A new `EventKey` value object.** The `(FabIdentifier Fab, EventIdentifier Identifier)` tuple is already in this contract. A type
  introduced for four sites is a refactor folded into a fix (ADR-0036). Revisit it if the key spreads beyond EventIngestion.
- **Make the aggregate's identity `(fab, id)`.** `AggregateRoot<EventIdentifier>` is shared kernel, and its ripple reaches every
  repository and DTO. That is far beyond the defect.
- **Enforce Guid v7 at ingress, so identifiers are "globally unique".** It does not remove the replay and clone triggers, which keep v7
  identifiers. It changes behaviour for producers. And spec 006 FR-002 already makes identity scoped to the fab. This is listed for a
  human in spec *Out of scope*.
- **Fix only the handler.** The loop's refusal lookup would then dead-letter and abandon a stored event (spec premise 3). All three sites
  move together.

## Tests

Hand-written fakes only (ADR-0052, ADR-0054). Names are sentence-style (ADR-0053). Every red test must fail on `5e95f56f` **by
assertion, not by a build error**. The tests are written before the interface changes, so they must compile against both signatures. On
the result of `ExistingAsync` they use only `.Count` and `ShouldBeEmpty()`, never an element-type-specific assertion.

### Red (new behaviour)

**Application**: new class `IngestEventBatchFabScopedIdentityTests` in
`tests/EventIngestion.Application.Tests/Commands/IngestEventBatchFabScopedIdentityTests.cs`, with
`[Collection(IngestVolumeCollection.Name)]` like its siblings.
- It uses the real `IngestEventBatchCommandHandler` over `InMemoryEventRepository`, with `AdmitAllEventTypeAdmissionSource` and a
  `FakeClock`.
- It has its own envelope builder that takes the fab, the identifier and `occurredAt`. Fabs are `munich` and `dresden`.
- The fake's `ExistingAsync` is already exact per pair but returns bare identifiers. So these tests isolate **the handler's** keying.

| # | Test | Batch(es) | Asserts | Red reason on `5e95f56f` |
|---|---|---|---|---|
| A1 | `The_same_identifier_in_two_fabs_in_one_batch_is_stored_once_for_each_fab` | `[(munich,X), (dresden,X)]` | 2 events stored, one for each fab; `Refused` empty | 1 stored: dresden's copy fails `seen.Add(X)` at `:115` |
| A2 | `An_identifier_already_stored_for_one_fab_is_still_stored_for_another_in_a_later_batch` | `[(munich,X)]`, then `[(munich,X), (dresden,X)]` | 2 events stored, one for each fab | 1 stored: `already = {X}` seeds `seen` at `:85` |
| A3 | `A_duplicate_within_one_fab_is_stored_once_even_when_another_fab_shares_its_identifier` | `[(munich,X), (dresden,X), (munich,X)]` | exactly 1 for munich and exactly 1 for dresden | dresden has 0 |
| A4 | `A_refusal_in_one_fab_does_not_stop_another_fab_storing_the_same_identifier` | `[(munich,X) dated +30 days, (dresden,X)]` | dresden's X is the only event stored; one refusal, whose envelope's fab is munich and whose reason is `OccurredAtTooFarInFuture` | nothing stored: dresden is skipped after munich's `seen.Add(X)` |

**Infrastructure (loop)**: new partial file `tests/EventIngestion.Infrastructure.Tests/PersistenceLoopHostedServiceTests.FabScopedIdentity.cs`.
- It drives the real loop with the real handlers, using the existing `Harness`.
- It has a private builder that makes a delivery with a given fab, identifier and `occurredAt`.
- It sets `Window = TimeSpan.FromMinutes(1)`, so abandonment by the retry window cannot satisfy a condition (see the harness note at
  `PersistenceLoopHostedServiceTests.cs:542-558`).

| # | Test | Deliveries | Run until | Asserts | Red reason on `5e95f56f` |
|---|---|---|---|---|---|
| L1 | `Two_fabs_sharing_an_identifier_in_one_batch_are_both_stored_before_either_is_acknowledged` | `(munich,X)`, `(dresden,X)`, both healthy | both completions `Stored == 1` | `StoredEvents` holds 2 events, one for each fab; `DeadLetters` is empty | `StoredEvents` holds 1. Dresden was **acknowledged as stored without being stored**, which is the reported loss. |
| L2 | `A_refusal_in_one_fab_is_not_recorded_against_another_fabs_delivery_of_the_same_identifier` | `(munich,X)` dated +30 days, `(dresden,X)` healthy | munich `Abandoned == 1` and dresden `Stored + Abandoned >= 1` | dresden `Stored == 1` and `Abandoned == 0`; exactly one dead letter, with `Fab == munich`; `StoredEvents` is exactly dresden's X | dresden `Abandoned == 1`, and 2 dead letters |

L2 is the test that **only the loop's fix** turns green. With the handler fixed and the loop unfixed, dresden's event is stored, but
`refused[X]` still makes its delivery *Rejected*, so L2 stays red. L1 goes green with the handler fix alone.

**Integration (SQL observed)**: new class `ExistingEventsPerFabIntegrationTests` in
`tests/Integration.Tests/EventIngestion/ExistingEventsPerFabIntegrationTests.cs`, with `[Collection(AspireCollection.Name)]` and no
category trait, so it runs in the CI shards.
- **It is justified** because the cross-product false positive exists only in what Postgres returns for the predicate. Handler fakes
  cannot model it. A wrong fix that maps bare identifiers back onto candidates passes every unit test above.
- **Seeding** uses the existing pattern (`DeadLetterFabScopingIntegrationTests.cs:144-148`):
  `await using var database = await aspire.CreateEventIngestionDbContextAsync();`, then
  `database.Events.Add(Event.Ingest(..., new SystemClock()))`, then `SaveChangesAsync()`.
- **The query** runs on a fresh context through `new EventRepository(context, notUsed, notUsed)`. A private nested class implements
  `ITransactionalCommit` and `IDomainEventDispatcher` and throws if called, because `ExistingAsync` uses neither.
- **Data**: fresh `Guid.CreateVersion7()` identifiers in every test, and a distinctive device (`existing-pairs-probe`) so other
  listing tests are not disturbed. Fabs are `munich` and `dresden` only (spec **[ASSUMPTION A2]**; never `hamburg`).
- **Shard**: add the class's clause to `tests/Integration.Tests/ci-shards/shard-3.filter`, which has the fewest classes (53). The format
  is `|FullyQualifiedName~SmartSentinelEye.Integration.Tests.EventIngestion.ExistingEventsPerFabIntegrationTests.`, on the file's single
  line. Without it, `integration-shard-coverage` fails.

| # | Test | Seed | Query | Asserts | Red reason on `5e95f56f` |
|---|---|---|---|---|---|
| I1 | `An_identifier_stored_only_for_another_fab_in_the_batch_is_not_reported` | `(munich,X)` | `[(munich,Y), (dresden,X)]` | `ShouldBeEmpty()` | returns `{X}`: the cross-product predicate matches munich's row, and the projection drops its fab |
| I2 | `The_same_identifier_stored_for_two_fabs_is_reported_once_for_each` | `(munich,X)`, `(dresden,X)` | `[(munich,X), (dresden,X)]` | `Count == 2` | `Count == 1`: a set of bare identifiers collapses the two |

### Characterisation (behaviour-preserving parts; must pass **unmodified**, observed green at T001 and after the fix)

- **I3**, `A_stored_pair_is_reported_and_an_unstored_one_is_not`, in the new integration class. Seed `(munich,X)`, query
  `[(munich,X), (munich,Y)]`, assert `Count == 1`. It is green before and after, and it guards against an over-broad fix that stops
  reporting true redeliveries.
- `tests/EventIngestion.Application.Tests/Commands/IngestEventBatchCommandHandlerTests.cs`, all 11 tests, especially:
  - `An_event_already_stored_is_not_inserted_again_but_is_still_acknowledged`
  - `A_duplicate_inside_one_batch_is_inserted_once`
  - `A_duplicate_within_a_batch_is_counted_once`
  - `Two_refused_envelopes_are_each_paired_with_their_own_reason`
  - `The_retry_after_a_failed_batch_counts_each_event_exactly_once`

  These pin same-fab deduplication, which #3316 leaves with no other guard.
- `IngestEventBatchStrictModeTests`, `IngestEventQuarantineTests` and `IngestEventCommandHandlerTests`. More simply: every test in
  `EventIngestion.Application.Tests`.
- Every test in `PersistenceLoopHostedServiceTests.cs`, `.TokenlessCancellation.cs` and `.WhoseCancellation.cs`, especially:
  - `A_batch_is_stored_in_one_save_not_one_per_event` (FR-010);
  - `An_envelope_no_rule_will_accept_is_recorded_before_it_is_released`;
  - `A_batch_refusal_records_the_rule_it_broke_not_the_retry_window`;
  - `A_redelivery_of_an_already_stored_event_is_completed_as_stored_not_dead_lettered`.
- `EventRepositorySaveCharacterisationTests` and `EventRepositoryOutboxTests`.
- In CI: `RestartLosesNothingIntegrationTests`, `OutageRecoveryIntegrationTests` and `PoisonDeliveryEscapeIntegrationTests`.

### Test code the engineer may change (forced by the interface; nothing else)

- `tests/EventIngestion.Application.Tests/Fakes/InMemoryEventRepository.cs:37-44`: change the `ExistingAsync` return type to pairs and
  drop `.Select(candidate => candidate.Identifier)`.
- `tests/EventIngestion.Infrastructure.Tests/PersistenceLoopHostedServiceTests.cs:686-692` (`ScriptedEventRepository.ExistingAsync`): the
  same two changes.

These two members are the only test lines the fix commit may touch. Any other test edit is a blocked outcome (CLAUDE.md, phase 4a).

### Fake extension the test-writer makes first (mechanical, no assertion changes)

- `ScriptedEventRepository` exposes `Stored` as `IReadOnlyList<EventAggregate>`, backed by its existing `stored` list.
- `Harness` exposes `StoredEvents => repository.Stored`.

### For `test-adversary` (seams worth attacking)

- Three fabs sharing one identifier in one batch.
- Munich's copy **held** (`DeclareDiscoveryForMunichPlc`) while dresden's copy is stored. Assert one hold dead letter, under munich, and
  dresden's event stored.
- Munich's copy **strict-refused** (`DeclareStrictForMunichPlc`) while dresden's copy is stored. Assert that the dead letter's reason
  names only munich.
- A batch whose save throws, so the singles fallback runs, with two fabs sharing an identifier. Both must end stored.
- `ExistingAsync` with a duplicate candidate pair: it is reported once.
- Interleaved order: `[(dresden,X), (munich,X), (dresden,X)]`.

## Verification (phase 5)

- Run `dotnet test` in Release on `EventIngestion.Application.Tests` and `EventIngestion.Infrastructure.Tests`: all green. Run the
  integration class locally:
  `dotnet test tests/Integration.Tests -c Release --filter "FullyQualifiedName~ExistingEventsPerFabIntegrationTests"`.
- **Counterfactuals, one for each site (SC-002).** Record each output, then revert:
  - **C1, repository**: drop the in-memory narrowing and return the projected rows as pairs. I1 goes red.
  - **C2, handler**: key `seen` on the identifier alone (for example `seen.Add(envelope.Identifier)` over
    `already.Select(pair => pair.Identifier)`). A1-A4 go red.
  - **C3, loop**: key `refused` on `Envelope.Identifier` alone. L2 goes red and L1 stays green.
- §IV: the PR line as above. The `EXPLAIN` comparison and the measurement run are best effort, and their results are recorded if run.
- CI: the shard that carries `ExistingEventsPerFabIntegrationTests` is green, and so are the CI regressions listed under
  *Characterisation*.

## Risks

- **The signature change ripples, but not far.** It touches one interface, one implementation, one caller and two fakes.
  `tests/Architecture.Tests/EventIngestionEndpointHost.cs:134` mocks `IEventRepository` but sets up no `ExistingAsync`, so it is
  unaffected (checked by grep).
- **The integration red run needs the local Aspire stack.** If it cannot boot, report that verbatim. Phase 4a has no skip. Stop any
  running AppHost first, or the fixture's ports collide.
- **The audit can now record one of two same-identifier events.** Before the fix the second fab's event was lost outright, so this is
  strictly better. It is recorded as a follow-up in spec *Out of scope*, row 2.
- **Tuple equality depends on `FabIdentifier` having value equality.** It does (`sealed record` over `StringValueObject`), and A1-A4
  would fail if it did not.
