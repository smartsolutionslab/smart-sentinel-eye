# Feature Specification: Value-request dedup rows expire after seven days

**Feature Branch**: `fix/3318-dedup-ttl-sweep`

**Created**: 2026-12-14

**Status**: Ready for plan. No `[NEEDS CLARIFICATION]` markers remain. Assumptions are marked **[ASSUMPTION]**.

**Issue**: #3318. **Lane**: autonomous (ADR-0144), `agent:ready`. **Base**: `origin/develop` at `4e6f52ba`.

**Input**: "SystemVariables: variable_value_request_dedup is never cleaned up" (#3318).

**Governing decisions**:
- **spec 007 `plan.md:424-427`** decides the retention: *"dedup table … with a 7-day TTL. Duplicate within TTL → no-op (Wolverine
  outbox redelivery safety)."* `tasks.md:151` (T068) and `:153` (T070, "`seenAt timestamptz` for TTL housekeeping") are ticked against
  it. Spec 007 FR-018 and NFR-005 rest replay-safety on this dedup.
- ADR-0185 (`SystemVariableValueRequestedV1` is on the hot path and is sent Inline, not through a durable outbox), ADR-0189 (dead
  letters age out after 14 days; an undelivered durable outbox envelope never does), ADR-0153 (one instance per service), ADR-0088
  (Wolverine defaults).
- ADR-0036 (smallest change), ADR-0050 (`[LoggerMessage]`), ADR-0105 (guards), ADR-0103 (integration tests on the Aspire fixture),
  ADR-0139 and ADR-0144 (red first).
- The shape is `IdempotencyReservationSweep.cs` (spec 201). The shutdown rule is #3299's, as `AuditRetentionHostedService` applies it
  after spec 509: only an `OperationCanceledException` raised while our own stopping token is cancelled is shutdown.

**New ADR needed**: **No.** The window is spec 007's and an age-based sweep is an established pattern here. The lane would have had to
stop if no spec stated the window. That is exactly the position of the sibling table `wall_switch_request_receipts`, so this spec does
not touch it (*Out of scope*).

**Latency budget (§IV): leg touched: Event → overlay state (≤ 200 ms), through a shared table, not shared code.** The leg's
`INSERT … ON CONFLICT` (`SystemVariableValueRequestedV1Handler.cs:56` → `VariableValueRequestDedupStore.cs:25-29`) writes the table the
sweep deletes from. No code on the path changes. The sweep deletes in bounded batches so that no statement of its competes for long
(plan, *§IV*).

## The issue's claims, checked (`develop` at `4e6f52ba`, by reading)

| # | Claim in #3318 | Verdict | Evidence |
|---|---|---|---|
| 1 | The store's comment calls `seen_at` "for the future 7-day-TTL cleanup worker" | **True** | `VariableValueRequestDedupStore.cs:14-15`. The interface goes further and states the TTL as present fact: "a tiny dedup table with a 7-day TTL" (`IVariableValueRequestDedupStore.cs:22-24`). |
| 2 | `specs/007-automation/tasks.md:151` is ticked with the same promise | **True** | T068 `[x]` "…with 7-day TTL"; T070 `[x]` (`:153`). The migration that created the table says the same: "will drive a future 7-day-TTL cleanup worker" (`20260528193451_AddVariableValueRequestDedup.cs:10-12`). |
| 3 | No sweep exists | **True** | Outside migrations, the table is named only by the store's `INSERT`. SystemVariables registers two hosted services: `IdempotencyReservationSweepHostedService<SystemVariablesDbContext>` (`SystemVariablesInfrastructureModule.cs:89`), which sweeps `idempotency_key` only, and `ReverseIndexSeederHostedService` (`:184`). Spec 296 R-ttl recorded the same in October: "its '7-day TTL cleanup worker' was never built". |
| 4 | The only `DELETE` is in a one-time migration | **True, and narrower** | The only `DELETE` is in `FabScopeVariableValueRequestDedup.Down()` (`20260810050706_FabScopeVariableValueRequestDedup.cs:100-105`). That is the **revert** path, and it collapses rows that differ only by fab; it is not age-based. `Up()` deletes nothing. Meanwhile `Up()`'s runtime `RAISE WARNING` tells an operator "the table is TTL'd to 7 days" (`:59`), and its comments say so twice more (`:33-34`, `:92-94`). |
| 5 | Every rule-driven variable set inserts a row | **True, and wider** | The row is reserved *before* the set (`:56` before `:63`), so a request whose set then fails (unknown variable, type mismatch) also leaves a row. Only requests dropped for a missing or unusable fab, or an invalid name, leave none (`:46-54`). |
| 6 | Millions of rows a month, with unbounded index growth | **Plausible; not measured** | Spec 007 NFR-004 sizes the worst case at 100 matches/s, which is about 8.6 million rows a day. At one match a second it is about 2.6 million a month. Two indexes grow with the table and nothing prunes either: the primary key `(fab, variable_name, causing_event_identifier)` (`20260810050706_….cs:80-81`) and `ix_variable_value_request_dedup_seen_at` (`20260528193451_….cs:29-30`), which has never had a reader. |
| 7 | Fix: a sweep shaped like `IdempotencyReservationSweep` that deletes rows older than seven days | **Right shape, with three deliberate differences** | (a) **Batched**, not one `DELETE`: that sweep's population is a handful of crashed reservations, and this one is every rule firing for a week. (b) Its two `OperationCanceledException` catches are **unfiltered**, which spec 509 found wrong by #3299's rule; this one filters on its own token. (c) **No options class**: nothing configures that sweep's `TickInterval` anywhere, and spec 509 found unvalidated options to be a defect class of their own. See plan, *Divergences*. |

## Where the TTL is decided

**Spec 007, and only there.** `plan.md:424-427` states it ("with a 7-day TTL. Duplicate within TTL → no-op"), and T068 and T070 are
ticked against it. No ADR names a retention for this table. Constitution §Data Retention lists audit, events, metrics and variable-change
history, and not this table. Spec 014 (the fab-scope migration's comments) and spec 296 (R-ttl) **restate** the value; neither decides it.

The tests pin 7 days as a literal and do not read the constant. A change to the window therefore fails a test and has to go back to
spec 007.

## Is deleting safe? The redelivery horizon

A row matters only while another copy of its request can still arrive. Deleting it after that point costs nothing. Deleting it before
re-opens the double application that spec 007 NFR-005 closes. These are the ways a `SystemVariableValueRequestedV1` can arrive again on
`develop`:

| Path | Can it redeliver after the row was written? | Horizon | Evidence |
|---|---|---|---|
| Publisher outbox (Automation) | **No.** The type is sent Inline, so no outbox copy exists to resend. | none | `AutomationInfrastructureModule.cs:47-50` passes no `durableOutboxMessageTypes`. ADR-0185's hot-path table lists the type as not durable (#3103). |
| Broker → SystemVariables listener | **Yes**, if the acknowledgement is lost after the handler's writes commit (a crash or a dropped channel). | Until a consumer attaches again. With one instance (ADR-0153), that is the next start of `system-variables`: normally seconds. | The listener is Inline and holds the delivery unacknowledged while it runs (`WolverineDefaults.cs:158-177`; ADR-0185 `:17-18`). SystemVariables declares no durable inbox; only Identity does (`IdentityInfrastructureModule.cs:74`). Listener queues carry no TTL: the only broker policy matches `^wolverine-dead-letter-queue$` (`src/AppHost/Resources/rabbitmq/dead-letter-policies.json`). |
| Wolverine retry of a failing handler | Only around the failing attempt | seconds | SystemVariables registers no failure policy (`OnException` appears nowhere under `src/SystemVariables`), so Wolverine's defaults apply. |
| Dead-letter replay | Only if the dead-lettered attempt had already committed its write | ≤ 14 days, and only by an operator | ADR-0189; `WolverineDefaults.DeadLetterRetention` (`WolverineDefaults.cs:45`). No replay tooling exists in `src`. |
| Durable outbox | **Not today.** If #3103 makes the type durable: an envelope the broker accepted but whose confirmation was lost is resent when Automation recovers. | unbounded: ADR-0189 sets no `DeliverWithin` | ADR-0185, ADR-0189. |

**Verdict: 7 days is longer than every redelivery horizon that arises without an outage of more than 7 days or a deliberate replay by an
operator.** Before this spec none of the gaps below could double-apply, because no row was ever deleted. The price was a table that only
grows. Spec 007 chose that trade when it designed the table. This spec builds it, and names what it costs:

- **G-outage.** The process crashes in the milliseconds between the handler's commit and its acknowledgement, and `system-variables`
  then stays down for more than 7 days. On restart the startup sweep can delete the row before the listener handles the redelivery
  again, and the request is applied a second time. That is one stale absolute value written once more, and then overwritten by whatever
  is applied after it. Both conditions are needed, in a 24/7 service.
- **G-replay.** An operator replays a dead letter between day 7 and day 14, and the dead-lettered attempt had already committed its write.
  That requires a failure to escape the handler *after* `VariableRepository.SaveAsync` commits (`VariableRepository.cs:79`). By reading,
  the only step after that commit is the Inline release of outgoing messages, which `OutboxTransactionalCommit.cs:27-33` describes as
  *lost* on a failed send, not thrown. **No trigger has been identified.** This is from reading only; nothing was run. A TTL of at least
  14 days would close the gap outright, but that changes spec 007's decision and is a human's call (follow-up F1).
  **Decided by the owner on 2026-12-26: the window stays at 7 days and the gap is accepted.** 14 days would double the table (about
  60 to 120 million rows at spec 007's peak) against a case with no known trigger.
- **G-3103.** If #3103 declares `SystemVariableValueRequestedV1` durable, the outbox horizon becomes unbounded, and a resend after an
  Automation outage of more than 7 days would be applied twice. #3103 must re-check this window when it decides (follow-up F2).

## Interactions

- **#3315** (open, `agent:ready`) changes the dedup key, adding the rule and possibly an action ordinal through a V2 contract. The sweep
  is **key-agnostic**: it selects by `seen_at` and deletes by `ctid` (plan), so a widened primary key needs no change here. If #3315
  moves to a new table, the sweep's table name follows. The merge surface is small: #3315 edits the store's SQL and the interface's
  signature, while this spec edits two comment lines in the store and nothing in the interface. Whichever lands second rebases. #3315's
  open note (does a Wolverine transaction wrap the dedup insert and the write?) is not answered here. The horizon table above holds under
  either answer. G-replay is the one place where the answer would matter, and even there it changes only which trigger is needed.
- **#3334** (open, `tech-debt`) proposes one shared receipt store with a sweep for both dedup tables. This spec builds the SystemVariables
  sweep only, and #3334 can fold it in later. Generalising now would need a retention window for the wall table, and nobody has stated
  one (spec 296 R-ttl).
- **#3103** decides the hot path's durability. See G-3103.

## User Scenarios & Testing

### User Story 1 — A dedup row is forgotten seven days after it was written (Priority: P1)

SystemVariables deletes `variable_value_request_dedup` rows whose `seen_at` is more than 7 days old and keeps every younger row. The table
then holds about a week of rule firings instead of all of them, and a redelivery within the week is still refused.

**Why this priority**: it is the whole defect. One story, one slice.

**Independent test**: integration tests drive the sweep's `RunOnceAsync` against the real `system-variables-db` on the Aspire fixture,
and a unit test runs the worker against an unreachable database. Phase 5 observes it on the running stack (plan, *Verification*).

**Acceptance scenarios**

```gherkin
Scenario: a row older than the window is deleted (the issue)
  Given a dedup row for (munich, oeeLine1, E) written 7 days and 1 hour ago
  When the sweep runs
  Then that row no longer exists

Scenario: a row inside the window is kept, so its redelivery is still refused (the dedup must not regress)
  Given a dedup row for (munich, oeeLine1, E) written 6 days and 23 hours ago
  When the sweep runs
  Then that row still exists
  And reserving (munich, oeeLine1, E) again answers "already seen"

Scenario: a backlog larger than one batch is cleared in one run
  Given one more expired row than a single batch deletes
  When the sweep runs once
  Then no expired row remains

Scenario: the database cannot be reached (the sweep must not take the hot path down)
  Given system-variables cannot reach its Postgres
  When the startup sweep runs
  Then a Warning carrying the exception is logged
  And the worker keeps running and tries again on the next tick
  And the host does not stop

Scenario: the host stops during a sweep (by reading; no test seam)
  Given a sweep is deleting a batch
  When the host stops
  Then the sweep ends without logging a failure
  And every batch that completed stays deleted, because each batch is its own statement
```

*Bad request*: N/A. The sweep takes no input.
*Auth*: N/A. No endpoint, scope, token or fab resolution is touched. The sweep is deliberately **fab-agnostic**: the window belongs to
the row, not to the fab.

## Requirements

- **FR-001** A hosted service in SystemVariables MUST delete every `variable_value_request_dedup` row whose `seen_at` is older than
  **7 days** (spec 007). The comparison MUST use Postgres `NOW()`, the clock `TryReserveAsync` already stamps `seen_at` with.
- **FR-002** It runs once at startup and then once an hour **[ASSUMPTION A1]**.
- **FR-003** It deletes in batches of at most `BatchSize` rows **[ASSUMPTION A2]**, each batch its own statement, oldest first, and
  repeats until a batch comes back short. One run clears any backlog.
- **FR-004** A run that fails for any reason other than the worker's own shutdown MUST log a **Warning** with the exception and MUST end
  neither the worker nor the host. Only an `OperationCanceledException` raised while the worker's stopping token is cancelled counts as
  shutdown (#3299).
- **FR-005** A run that deleted rows logs one **Information** line with the count. A run that deleted none logs nothing.
- **FR-006** No change to `IVariableValueRequestDedupStore`, the store's SQL, `SystemVariableValueRequestedV1Handler`, any contract, or any
  migration. The `seen_at` index the sweep reads already exists.
- **FR-007** No options class and no configuration key. The window is spec 007's, and the interval and batch size are constants.
- **FR-008** The store's comment stops calling the worker a future one.
- **FR-009** Every new-behaviour test MUST be observed failing first, with the failure quoted in the PR (ADR-0139). Every existing test
  passes **unmodified**, with one declared exception: `SystemVariablesRegistrationCharacterisationTests.ExpectedRegistrations` gains
  exactly one line. That line is written first and observed red, because the registration is the behaviour being added.

## Success criteria

- **SC-001** R1–R4 (plan, *Tests*) fail on the shell for the stated reasons and pass after the fix. G1 passes both before and after, and
  turns red under mutant M1.
- **SC-002** Phase 5, on the running stack: after `system-variables` restarts, every seeded row older than 7 days is gone, every younger
  seeded row remains, and the Information line names the count. A rule-driven set made after the sweep still inserts its row.
- **SC-003** `dotnet build -c Release` is clean, `dotnet format --verify-no-changes` passes on the touched projects, and the
  `integration-shard-coverage` job is green.

## Out of scope (recorded, not fixed)

- **`wall_switch_request_receipts`** (LayoutComposition): it grows the same way, but **no window has been decided** for it. Spec 296 R-ttl
  accepted unbounded growth, and #3334 tracks it. The lane cannot choose a retention value.
- **#3334's shared store**, **#3315's key**, and #3315's question about the transaction.
- **Raising the window to ≥ 14 days** to close G-replay: that is spec 007's decision (F1).
- **`IdempotencyReservationSweep.cs`'s unfiltered catches**: spec 509 already recorded them as out of scope. They are not re-fixed here.
- **The "TTL'd to 7 days" text in the fab-scope migration**, including its runtime `RAISE WARNING`: it becomes true with this spec, and
  migrations are not edited.
- **Naming (ADR-0091)**: "Dedup" is a shortening. The new type takes the store's name, `VariableValueRequestDedup…`, rather than renaming
  the store, which would be a refactor in a file #3315 is editing.

## Follow-ups (for the lane coordinator to file)

- **F1**: should spec 007's window be at least ADR-0189's 14-day dead-letter retention? (G-replay) This is a decision for a human.
- **F2**: a comment on #3103: making `SystemVariableValueRequestedV1` durable makes the redelivery horizon unbounded against this 7-day
  window (G-3103).

## Assumptions

- **A1 [ASSUMPTION]** The tick is hourly, mirroring `IdempotencyReservationSweepOptions.TickInterval`'s default. Spec 007 says nothing
  about cadence. A row therefore lives at most 7 days plus one tick plus one run.
- **A2 [ASSUMPTION]** `BatchSize` is 1 000. It is an implementation bound, not a retention value, and it is observable only as timing.
- **A3** The board gate (#3318 on Project #13) cannot be read with this agent's token, which lacks `read:project`. It rests on the
  orchestrator's selection from the board, as in spec 509.
