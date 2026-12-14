# Implementation Plan: Value-request dedup rows expire after seven days

**Spec**: [spec.md](./spec.md) | **Tasks**: [tasks.md](./tasks.md) | **Issue**: #3318 | **Lane**: autonomous (ADR-0144)

## Summary

Spec 007 gave `variable_value_request_dedup` a 7-day TTL, and nothing ever enforced it. The fix adds one hosted service to
SystemVariables' Infrastructure layer. It deletes rows whose `seen_at` is more than 7 days behind Postgres `NOW()`, in batches of at
most 1 000, once at startup and then hourly. A failed run is logged and leaves the host running. The fix needs no migration, because the
`seen_at` index has existed since the table was created. It also needs no contract change and no change to the handler or the store's SQL.

## Constitution and ADR check

| Rule | Status |
|---|---|
| §II value objects | Not engaged. No domain model changes. The new type is an Infrastructure hosted service, and §II binds domain models. |
| §III bounded contexts | One context, Infrastructure layer only. No `Shared.Contracts` change and no cross-context reference. |
| §IV latency budget | **Event → overlay state.** The sweep shares a table with the leg, not code. It is batched so that it does not contend (*§IV* below). |
| §VI Aspire | No new resource. The worker runs inside the existing `system-variables` resource. |
| §VII observability | Two `[LoggerMessage]` lines. No new metric: nothing asks for one. |
| §IX / ADR-0036 | No options class, no shared abstraction (that is #3334's job), and no leader election (ADR-0153). |
| ADR-0185 / ADR-0189 | Unchanged. The redelivery horizon they define is analysed in the spec. |
| ADR-0153 one instance | No coordination is needed. If a second instance ever runs, two sweeps are still safe: the `DELETE` is idempotent (*Divergences*). |
| ADR-0103 | Integration tests run on the Aspire fixture. No Testcontainers. |
| ADR-0105 guards | `Ensure.That(...)` on the primary-constructor dependencies inside `RunOnceAsync`, as in the sibling. |
| ADR-0050 logging | Two methods in `SystemVariables/Infrastructure/Log.cs`. |
| ADR-0084 metrics | One file under 300 LOC, every method under 30. |
| ADR-0139 / §Testing | Behaviour-changing, so **red**. |
| ADR-0141 `Option<T>` | No signature takes an absence. |
| New ADR needed? | **No.** |

## Where the change lives

### 1. New `src/SystemVariables/Infrastructure/Persistence/VariableValueRequestDedupSweepHostedService.cs`

```csharp
public sealed class VariableValueRequestDedupSweepHostedService(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    ILogger<VariableValueRequestDedupSweepHostedService> logger) : BackgroundService
{
    public const int BatchSize = 1_000;

    private static readonly TimeSpan Retention = TimeSpan.FromDays(7);
    private static readonly TimeSpan TickInterval = TimeSpan.FromHours(1);

    private const string DeleteExpiredBatchSql =
        """
        DELETE FROM variable_value_request_dedup
        WHERE ctid = ANY (ARRAY(
            SELECT ctid
            FROM variable_value_request_dedup
            WHERE seen_at < NOW() - {0}
            ORDER BY seen_at
            LIMIT {1}));
        """;
    ...
}
```

- **`ExecuteAsync`** is the shape of `AuditRetentionHostedService.cs:38-58`. It runs `PeriodicTimer(TickInterval, timeProvider)`, runs one
  pass at startup, then one pass per tick. The outer catch is
  `catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)`.
- **`RunOnceSafelyAsync`** (private) uses the two-catch form of `AuditRetentionHostedService.cs:61-75`. It rethrows an
  `OperationCanceledException` only `when (cancellationToken.IsCancellationRequested)`, and logs any other exception with
  `ValueRequestDedupSweepFailed`.
- **`RunOnceAsync`** is public, so the tests drive it without a timer. It guards its dependencies, resolves `SystemVariablesDbContext` in
  its own scope (the singleton-resolving-scoped rule `IdempotencyReservationSweep.cs:108-113` follows), then loops:

  ```csharp
  var swept = 0;
  int deleted;
  do
  {
      deleted = await dbContext.Database.ExecuteSqlRawAsync(
          DeleteExpiredBatchSql, [Retention, BatchSize], cancellationToken);
      swept += deleted;
  }
  while (deleted == BatchSize);

  if (swept > 0)
  {
      logger.SweptExpiredValueRequestDedupRows(swept);
  }
  ```

- **Why the SQL has this form.**
  - **`NOW()`, not the application clock**: `TryReserveAsync` stamps `seen_at` with `NOW()` (`VariableValueRequestDedupStore.cs:28`),
    so both sides of the comparison read one clock. This mirrors `IdempotencyReservationSweep.cs:46-51`. The `TimeSpan` parameter binds
    as a Postgres `interval`, as it does there.
  - **Selected by `seen_at`, deleted by `ctid`**: this keeps the sweep **key-agnostic**, so #3315 can widen the primary key without
    touching it. Rows are insert-only (`ON CONFLICT DO NOTHING` never updates), so a row's `ctid` cannot move between the subquery and
    the delete inside one statement. `= ANY (ARRAY(...))` evaluates the subquery once and keeps the outer delete a TID scan, where
    `IN (subquery)` can plan a semi-join over the whole table.
  - **`ORDER BY seen_at LIMIT`** makes `ix_variable_value_request_dedup_seen_at` the cheap plan, so each batch is an index range scan,
    oldest first. Phase 5 records the plan to confirm it.
- **Comments in the file** (CLAUDE.md: a short why only, no spec or issue numbers):
  - one line on the batch loop: no single statement may outlive the command timeout or hold a long transaction on the hot path's
    database;
  - one line on `NOW()`: it is the clock `seen_at` is stamped with;
  - one line on `RunOnceSafelyAsync`: a failed sweep must not stop the host, because this process also handles the hot path's value
    requests.

### 2. `src/SystemVariables/Infrastructure/Log.cs`

- `SweptExpiredValueRequestDedupRows(this ILogger logger, int count)` at **Information**:
  *"Swept {Count} variable value request dedup row(s) older than seven days."*
- `ValueRequestDedupSweepFailed(this ILogger logger, Exception exception)` at **Warning**:
  *"The variable value request dedup sweep failed; it will retry on the next tick."*

Warning, not Error, because it is the sibling janitor's level (`ServiceDefaults/Log.cs:76-78`). A failed run costs one hour of rows,
nothing else. Spec 509 chose Error for audit retention because retention there is a compliance obligation. This sweep is housekeeping.

### 3. `src/SystemVariables/Infrastructure/SystemVariablesInfrastructureModule.cs`

`AddValueRequestBridge` (`:131-134`) gains `.AddHostedService<VariableValueRequestDedupSweepHostedService>()` as the last link of its
chain, after `SystemVariableValueRequestedV1Handler`. The sweep is registered next to the table it serves, which also fixes the line's
position in the registration characterisation list (R4).

### 4. `src/SystemVariables/Infrastructure/Persistence/VariableValueRequestDedupStore.cs:14-15`

Replace "The `seen_at` column is for the future 7-day-TTL cleanup worker." with one sentence naming the sweep:
`<see cref="VariableValueRequestDedupSweepHostedService"/> ages rows out by <c>seen_at</c>.` Touch nothing else in the file: #3315 edits
its SQL.

`IVariableValueRequestDedupStore.cs:22-24` ("a tiny dedup table with a 7-day TTL") becomes true and is **not** edited. This spec keeps
out of the interface #3315 will change.

## Divergences from `IdempotencyReservationSweep`

| | Sibling | Here | Why |
|---|---|---|---|
| Delete | One `DELETE` | Batches of 1 000 until one comes back short | The sibling's population is a few crashed reservations. Here it is a week of rule firings: up to ~360 000 rows an hour at spec 007 NFR-004's worst case. *Rejected alternatives* explains why one statement would fail. |
| Cancellation | `catch (OperationCanceledException)`, unfiltered, in both places (`:66`, `:88`) | Filtered on our own token in both places | #3299's rule. Spec 509 found the sibling's form wrong, so copying it verbatim would copy the defect. |
| Options | `IdempotencyReservationSweepOptions.TickInterval`, bound from configuration | Constants | Nothing in the repository sets that key (`grep -rn ReservationSweep src/AppHost src/*/Api`). Spec 509 found unvalidated sweep options to be a defect class, so an options type here would be a knob for a need that does not exist (ADR-0036). |
| Log cadence | Only when non-zero, because a swept reservation is an anomaly | Only when non-zero, where non-zero is the **steady state** | About one Information line an hour under load. That line is the only evidence the table is bounded, and phase 5 reads it. |

## Rejected alternatives

- **One unbatched `DELETE`, the sibling's form.** Nothing sets `CommandTimeout`, so Npgsql's 30 s default applies
  (`PostgresTelemetry.cs:73-79`). The first run against a long-lived table would delete every row since the table was created, could
  time out and roll back every hour, and would then never make progress. Even when it finished, it would be one long transaction that
  holds back vacuum for the whole `system-variables-db`, and that database also holds the Wolverine message store schema
  `wolverine_system_variables`. It would also be a single WAL burst on the hot path's database.
- **Partition by `seen_at` and drop old partitions**, as EventIngestion does for events. That needs a migration that rewrites the table,
  plus a rollover worker. It is far bigger than the defect.
- **Delete inline in `TryReserveAsync`.** That puts the deletes on the hot path itself (§IV).
- **`pg_cron`** is not in the stack and would be new infrastructure.
- **One generic sweep in ServiceDefaults for both receipt tables.** That is #3334, and the wall table has no decided window.
- **An advisory lock or leader election.** ADR-0153 runs one instance. If two ran, overlapping batches would make the second sweeper wait
  for the first's row locks and then delete nothing, which is harmless.
- **No startup pass**, to narrow G-outage. Doing so would help only if the requeued delivery were handled within the first hour, which
  depends on queue order. It would also cost the restart-based observation phase 5 relies on. The sibling runs at startup, and so does
  this sweep.

## Tests

The phase-4a colour is **red**. The tests compile against a **shell** (tasks T002): the class, its constructor and `BatchSize`, with an
empty `RunOnceAsync`, an `ExecuteAsync` that returns at once, and no registration. This is the one place 4a and 4b interleave, as spec
201's T014 did.

**Integration** (Aspire fixture, ADR-0103): new `tests/Integration.Tests/SystemVariables/VariableValueRequestDedupSweepIntegrationTests.cs`,
`[Collection(AspireCollection.Name)]`.
- It builds the sweep the way `StaleIdempotencyReservationIntegrationTests.CreateSweepAsync` does (`:593-607`): a `ServiceCollection`
  with `AddDbContext<SystemVariablesDbContext>(UseNpgsql(...))` on
  `aspire.App.GetConnectionStringAsync(AspireFixture.SystemVariablesConnectionName)`, `TimeProvider.System` and a `NullLogger`. It calls
  `RunOnceAsync` directly and never waits for a tick.
- R1 and G1 **reserve through the real `VariableValueRequestDedupStore`**, then backdate the row they wrote with
  `UPDATE … SET seen_at = NOW() - {interval}`. Damaging a real row, rather than hand-inserting one, is the precedent the sibling's tests
  follow.
- Each test mints its own causing event identifier. R2 uses a per-run variable name, so no reset is needed.
- The 7-day window is a **literal in the test**, not read from the class, so the tests pin spec 007's value.

**Unit** (no Docker): new `tests/SystemVariables.Infrastructure.Tests/Persistence/VariableValueRequestDedupSweepFailureTests.cs`.
- It points `SystemVariablesDbContext` at `Host=127.0.0.1;Port=1` (connection refused, fast and deterministic) and uses the existing
  `Fakes/CapturingLogger.cs`.
- It waits for a condition against a deadline of about 5 s (ADR-0150) and never sleeps.

| # | Test (ADR-0053) | Kind | Setup → assertion | On the shell | Counterfactual that must turn it red |
|---|---|---|---|---|---|
| R1 | `A_dedup_row_older_than_seven_days_is_deleted_by_the_sweep` | integration | Reserve `(munich, oeeLine1, E)`; backdate to `NOW() - (7 d + 1 h)`; `RunOnceAsync`; count of that key = 0 | **Red**: `should be 0 but was 1` | A window longer than 7 d + 1 h |
| R2 | `Every_expired_row_is_deleted_in_one_run_even_past_one_batch` | integration | `INSERT … SELECT 'munich', {name}, gen_random_uuid(), NOW() - INTERVAL '8 days' FROM generate_series(1, BatchSize + 1)`; `RunOnceAsync` once; count by `{name}` = 0 | **Red**: `should be 0 but was 1001` | **M3**: delete one batch per run, with no loop → `was 1` |
| G1 | `A_dedup_row_younger_than_seven_days_survives_the_sweep_and_still_refuses_a_redelivery` | integration | Reserve; backdate to `NOW() - (7 d - 1 h)`; `RunOnceAsync`; row exists **and** a second `TryReserveAsync` returns `false` | **Green**: the shell deletes nothing. This is a guard on the part of behaviour that must not move. | **M1**: drop the age predicate, or use a window of 6 d → red |
| R3 | `A_sweep_that_cannot_reach_the_database_logs_a_warning_and_keeps_running` | unit | `StartAsync`; wait for a Warning entry carrying an exception; then `ExecuteTask` is not completed; `StopAsync` returns; no entry at Error or above | **Red**: no Warning within the deadline | **M2**: call `RunOnceAsync` directly, without the wrapper → `ExecuteTask` faults → red |
| R4 | `The_system_variables_registrations_are_these_in_this_order` (existing) | architecture | `ExpectedRegistrations` gains `"Singleton IHostedService -> VariableValueRequestDedupSweepHostedService"` immediately after `"Scoped SystemVariableValueRequestedV1Handler -> SystemVariableValueRequestedV1Handler"` | **Red**: list mismatch | Registering anywhere else, or not at all |

**R1 and G1 together pin the window** to between 6 d 23 h and 7 d 1 h. R1 fails if the window grows, and G1 fails if it shrinks. **R3
also covers the startup pass**, because with a one-hour tick the only pass that can run inside the deadline *is* the startup pass.

**Mutants M1–M3** are applied locally after green, run, quoted in the PR and reverted. They are never committed. This is how G1, which
arrives green by construction, is seen to be able to fail.

**R4 is the one edit to an existing assertion**, and it is declared here so that phase 4 does not read it as a weakened gate. The list
gains a line, nothing in it moves, and the line is written before the registration it pins.

**Not tested, by design:**
- The filtered `OperationCanceledException` catches. A token-less cancellation from Npgsql has no seam here without a fake database.
  The reviewer checks both `when` clauses by reading (T014).
- Shutdown during a batch. A connection that hangs until it is cancelled is environment-dependent, so a test for it would be flaky.

**Shared-database caveat.** The live `system-variables` service runs the same sweep against the same database: once at fixture boot,
then hourly. It can only delete rows older than 7 days. At worst it could delete R1's or R2's rows in the milliseconds between backdate
and assertion, which would only make a passing test pass early. On the shell build, the live service sweeps nothing either, so the red
observation is clean. G1 is unaffected.

**Shard**: add `FullyQualifiedName~SmartSentinelEye.Integration.Tests.SystemVariables.VariableValueRequestDedupSweepIntegrationTests.` to
`tests/Integration.Tests/ci-shards/shard-1.filter`, the shard with the fewest classes (54, against 64, 56 and 58). CI's
`integration-shard-coverage` job checks it.

## §IV — Event → overlay state

**The path.** `FabEventIngestedV1` → Automation → `SystemVariableValueRequestedV1` → `SystemVariableValueRequestedV1Handler.cs:56`
(`INSERT … ON CONFLICT DO NOTHING`) → the set → `ResolvedOverlayTextChangedV3` → LayoutComposition pushes the frame. The `INSERT` is on
the leg. The sweep adds no code to that path. The ways it could still slow the path down:

1. **Locks.** `DELETE` and `INSERT` both take `ROW EXCLUSIVE` on the table, and those do not conflict. The delete row-locks only rows
   older than 7 days. The hot path inserts a key whose causing event was just ingested. A unique-index insert waits only on an
   uncommitted tuple with the **same** key, which means a redelivery of a 7-day-old request: G-outage territory, not the steady state.
2. **Statement length.** Each batch is at most 1 000 rows, found through the `seen_at` index and deleted by TID, in its own autocommit
   transaction. No long transaction holds back vacuum on the database, which also hosts the message store the leg publishes through.
3. **Volume.** Each tick deletes about one hour of inserts. At spec 007 NFR-004's worst case of 100 matches/s, that is ~360 000 rows, or
   ~360 batches an hour. In development it is a handful.
4. **Connections.** One pooled connection at a time, the same as the hourly `IdempotencyReservationSweep` already running in this process.
   ADR-0125's pool is not widened.

**Demonstration.**
- Phase 5 records `EXPLAIN (ANALYZE, BUFFERS)` of one full batch on the running stack, inside `BEGIN … ROLLBACK`. That shows the index is
  used and gives the per-statement cost.
- Phase 5 also shows the leg still writing after a sweep.
- The leg's existing latency tests run unmodified in CI.

This spec claims **no figure for the leg**, and constitution §IV's table does not change.

## Verification (phase 5)

Against the booted AppHost. Write the observed values into `verification.md`, not only into the report.

1. Boot the AppHost and wait until `system-variables` is Running and healthy.
2. Open `psql` on `system-variables-db`, the same way spec 201's phase 5 reached `camera-catalog-db`. Seed and count:

   ```sql
   INSERT INTO variable_value_request_dedup (fab, variable_name, causing_event_identifier, seen_at)
   SELECT 'munich', 'p5old', gen_random_uuid(), NOW() - INTERVAL '8 days' FROM generate_series(1, 2500);
   INSERT INTO variable_value_request_dedup (fab, variable_name, causing_event_identifier, seen_at)
   SELECT 'munich', 'p5young', gen_random_uuid(), NOW() - INTERVAL '6 days' FROM generate_series(1, 3);
   SELECT variable_name, count(*) FROM variable_value_request_dedup
   WHERE variable_name IN ('p5old', 'p5young') GROUP BY variable_name;
   ```

   Expect `p5old 2500` and `p5young 3`. 2 500 rows means three batches, the last one short.
3. **§IV figure.** Run `BEGIN; EXPLAIN (ANALYZE, BUFFERS) <the batch statement with INTERVAL '7 days' and LIMIT 1000>; ROLLBACK;`. Record
   the plan (`ix_variable_value_request_dedup_seen_at` for the subquery, a TID scan for the delete) and the execution time.
4. Restart the `system-variables` resource, from the dashboard or with the Aspire MCP `execute_resource_command`. The startup pass runs.
5. In `system-variables`' structured logs: exactly one *"Swept N variable value request dedup row(s) older than seven days."* with
   N ≥ 2 500. N can be larger, because it counts every expired row in the table. There is no Warning from the sweep.
6. Re-count: `p5old 0`, `p5young 3`.
7. **The leg still writes.** Trigger one rule-driven set, with the scenario simulator or by spec 007's checkpoint (publish a rule, then
   publish a matching event). A new row appears with `seen_at` close to `NOW()`, and the kiosk tile shows the value.
8. Clean up: `DELETE FROM variable_value_request_dedup WHERE variable_name = 'p5young';`.

Before the fix, steps 4–6 leave `p5old` at 2 500 and log nothing. The red tests already show that, so running it on `develop` is optional.

## Risks

- **G-outage, G-replay and G-3103** (spec): residual, named, and sent to follow-ups F1 and F2.
- **One Information line an hour** in steady state. It is deliberate (*Divergences*).
- **The planner choosing a sequential scan** for the subquery under a generic plan. With `ORDER BY seen_at LIMIT 1000` the index is the
  cheap plan, and phase 5's `EXPLAIN` checks it on the real table.
- **Bloat after a large catch-up.** Deleted tuples are reclaimed by autovacuum. A catch-up run's dead tuples are a one-off, and the steady
  state is one hour's worth.
