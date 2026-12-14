# Phase 5 verification: spec 522 (#3318), T013

**Result: PASS.** On a stack booted from `fix/3318-dedup-ttl-sweep` at `1ada7f1d`, restarting `system-variables` ran the startup sweep.
- The sweep deleted all 2,500 seeded rows older than 7 days and kept the 3 younger ones.
- It logged exactly one Information line, *"Swept 2500 variable value request dedup row(s) older than seven days."*, and no Warning.
- One batch statement plans as an index range scan on `ix_variable_value_request_dedup_seen_at` feeding a TID scan. It ran in
  **3.288 ms**.
- A rule-driven set made after the sweep wrote its dedup row and set the variable.

All times are UTC. The plan's steps 1 to 8 (plan, *Verification (phase 5)*) were run in the plan's order. Every deviation is listed
under *Deviations*.

## How

- **Machine.** Apple M1, 16 GiB, Darwin 27.2.0 arm64, Docker 29.5.2, .NET SDK 10.0.405, Aspire 13.6.5. Load average after the run:
  `42.05 33.54 27.78`.
- **Build.** `dotnet build src/AppHost/SmartSentinelEye.AppHost.csproj` (Debug), clean tree at `1ada7f1d`. Result: `0 Error(s)`. The
  built `SmartSentinelEye.SystemVariables.Infrastructure.dll` contains `VariableValueRequestDedupSweepHostedService`.
- **Stack.** Run from `.claude/worktrees/3318`, started at 13:29:23Z. PIDs: `dotnet run` 49086, AppHost 49105, DCP `run-controllers`
  49197. Fresh containers.

  ```sh
  ASPIRE_DASHBOARD_UNSECURED_ALLOW_ANONYMOUS=true dotnet run --no-build --project src/AppHost/SmartSentinelEye.AppHost.csproj -- PersistentStack=false ScenarioSimulator=false
  ```
- **Lane lock.** `stack.lock` was taken with `mkdir` at **13:29:13Z**, owner `3318-verify`, after waiting from 13:17Z behind `3313-red`. It
  was released at **13:33:32Z**, after the stop below, with the owner still `3318-verify`.
- **Database.** Reads and writes used `postgres-tjftwrqp`, the only container created by DCP 49197. The password stayed inside the
  container:

  ```sh
  docker exec -i postgres-tjftwrqp sh -c 'PGPASSWORD="$POSTGRES_PASSWORD" psql -X -v ON_ERROR_STOP=1 -U "${POSTGRES_USER:-postgres}" -d system-variables-db' < <file>.sql
  ```
- **Restart.** The Aspire MCP, with `select_apphost` pointed at this worktree's AppHost, then
  `execute_resource_command(system-variables-wsgwfwph, restart)`. It ran from 13:31:05.940Z to 13:31:09.505Z and answered
  `Command 'restart' executed successfully on resource 'system-variables-wsgwfwph'.`. `wait_for_resources` then reported Running/Healthy.
- **Logs.** The Aspire MCP `list_structured_logs(system-variables, "dedup")` and `(…, "sweep")`. These were cross-checked against the
  dashboard telemetry API (`/api/telemetry/logs?resource=system-variables&limit=5000`, all 523 records, OTLP `timeUnixNano` rendered in
  UTC). That API holds both instances' records. The instances are told apart by their `Application started` / `Application is shutting
  down` lines.
- **HTTP (step 7).** Requests went through the gateway at `http://localhost:5180`. The bearer was the seeded `operator` (group
  `/fabs/munich`). It was minted by password grant on the dev-only `integration-test-persona` client against Keycloak's proxied endpoint.
  The script read the dev-only credentials from the repository's test fixtures. **No token, password or client secret is reproduced
  here.**

## Step 1: boot

`wait_for_resources([system-variables, automation, event-ingestion], healthy)` returned success, with all three Running/Healthy. The
first `system-variables` instance logged `Application started` at 13:30:54.339Z.

That instance's own startup pass met an empty table (step 2's "before" count is 0). It logged no sweep line. This is FR-005's "a run that
deleted none logs nothing", but it is also indistinguishable from a pass that did not run (see *Not covered*).

## Step 2: seed and count (13:30:53Z)

```
--- before seed
 variable_name | count
---------------+-------
(0 rows)

 total_rows | expired_rows
------------+--------------
          0 |            0

--- seed
INSERT 0 2500
INSERT 0 3
 variable_name | count
---------------+-------
 p5old         |  2500
 p5young       |     3
(2 rows)

 total_rows | expired_rows
------------+--------------
       2503 |         2500

            db_now
-------------------------------
 2026-12-14 13:30:54.345257+00
```

The SQL is the plan's, verbatim, plus a total/expired count before and after.

## Step 3: §IV figure, `EXPLAIN (ANALYZE, BUFFERS)` of one batch (13:30:59Z)

```sql
BEGIN;
EXPLAIN (ANALYZE, BUFFERS)
DELETE FROM variable_value_request_dedup
WHERE ctid = ANY (ARRAY(
    SELECT ctid
    FROM variable_value_request_dedup
    WHERE seen_at < NOW() - INTERVAL '7 days'
    ORDER BY seen_at
    LIMIT 1000));
ROLLBACK;
```

```
 Delete on variable_value_request_dedup  (cost=28.00..39.10 rows=0 width=0) (actual time=3.173..3.174 rows=0 loops=1)
   Buffers: shared hit=2020
   InitPlan 1
     ->  Limit  (cost=0.28..27.98 rows=1000 width=14) (actual time=0.102..0.509 rows=1000 loops=1)
           Buffers: shared hit=11
           ->  Index Scan using ix_variable_value_request_dedup_seen_at on variable_value_request_dedup variable_value_request_dedup_1  (cost=0.28..69.53 rows=2500 width=14) (actual time=0.100..0.398 rows=1000 loops=1)
                 Index Cond: (seen_at < (now() - '7 days'::interval))
                 Buffers: shared hit=11
   ->  Tid Scan on variable_value_request_dedup  (cost=0.01..11.11 rows=10 width=6) (actual time=0.645..0.954 rows=1000 loops=1)
         TID Cond: (ctid = ANY ((InitPlan 1).col1))
         Buffers: shared hit=1011
 Planning:
   Buffers: shared hit=108
 Planning Time: 1.163 ms
 Execution Time: 3.288 ms
(15 rows)

ROLLBACK
 variable_name | count
---------------+-------
 p5old         |  2500
 p5young       |     3
```

- **The subquery uses `ix_variable_value_request_dedup_seen_at`.** It is an index range scan that stops at 1,000 rows, oldest first.
  The `ARRAY(...)` is evaluated once, as `InitPlan 1`.
- **The delete is a `Tid Scan`** on `ctid = ANY (InitPlan 1)`, not a semi-join over the table.
- **Execution Time 3.288 ms** for a full batch of 1,000 rows, all buffers hit. The `ROLLBACK` restored the 2,500 rows.
- **Table state.** `\d` showed the primary key `(fab, variable_name, causing_event_identifier)` and `ix_variable_value_request_dedup_seen_at
  btree (seen_at)`. `pg_stat_user_tables` showed `n_live_tup 2503` and `last_autoanalyze 2026-12-14 13:30:58.765458+00`, so the planner
  had fresh statistics for this plan.
- It was run **once**. It is a per-statement cost on a 2,503-row table, **not a leg figure**.

## Step 4: restart `system-variables`

The MCP `restart` ran from 13:31:05.940Z to 13:31:09.505Z. The old instance logged `Application is shutting down...` at 13:31:07.306Z.
The new one logged `Application started` at 13:31:12.696Z.

## Step 5: the logged N

There is exactly one sweep record in the whole run, across both instances (MCP and dashboard API agree):

```
2026-12-14T13:31:11.573Z Information [SmartSentinelEye.SystemVariables.Infrastructure.Persistence.VariableValueRequestDedupSweepHostedService] Swept 2500 variable value request dedup row(s) older than seven days.
    attributes: {"Count": "2500"}
```

- **N = 2500.** That is all the expired rows: the table held only the seeded ones, so N equals 2,500 rather than exceeding it. Three
  batches (1,000 + 1,000 + 500) are implied by the loop ending on the short batch. Individual batches are not logged.
- It came from the **new** instance, 1.1 s before its `Application started`. The startup pass runs during host start.
- `search "sweep"` returned the same single record. No `The variable value request dedup sweep failed` record exists.
- **Warning or above after the restart** (≥ 13:31:07.306Z): one record. It is Wolverine's codegen
  `Utilizing service location for Message Handler for …SystemVariableValueRequestedV1 …` at 13:32:30.236Z, on the first value request. It
  predates this branch (recorded in spec 511's phase 5) and is not from the sweep.
- **Before the restart**, the first instance logged Polly `OnTimeout`/`Retry` records at 13:30:52Z for `overlay-designer` and
  `identity` during the cold boot. They are unrelated to the sweep.

## Step 6: re-count (13:32:04Z)

```
            db_now
------------------------------
 2026-12-14 13:32:04.97105+00

 variable_name | count
---------------+-------
 p5young       |     3
(1 row)

 variable_name | count
---------------+-------
 p5old         |     0

 total_rows | expired_rows
------------+--------------
          3 |            0
```

**`p5old 0`, `p5young 3`.** The 6-day-old rows survived. Nothing in the table is older than 7 days.

## Step 7: the leg still writes

The sequence below ran after the sweep. Statuses and bodies are quoted from the script output. Bearer headers are elided.

```
[13:32:17.990Z] POST /api/system-variables/system-variables?fabId=munich  {"name":"v3318Verify","type":"Number","initialValue":"0",...}
  -> 201 Created  Location: /system-variables/v3318Verify   "01a274c1-0d11-79b6-ba55-040ef40571f0"
[13:32:18.818Z] GET  /api/system-variables/system-variables/v3318Verify?fabId=munich  -> 200  ETag: "0"  ..."version":0,..."value":"0"...
[13:32:18.928Z] POST /api/automation/rules?fabId=munich  {"name":"v3318-verify","triggerSource":"manual","triggerKind":"LineStop",
                     "predicate":"$.payload.line == 3","actionType":"SetVariableValue","variableName":"v3318Verify","valueExpression":"$.payload.line * 10",...}
  -> 201 Created  Location: /rules/v3318-verify   "01a274c1-0fb0-7428-b04b-dd1c197ff5b0"
[13:32:19.446Z] GET  /api/automation/rules/v3318-verify?fabId=munich  -> 200  ETag: "0"  ..."state":"Draft"...
[13:32:19.720Z] POST /api/automation/rules/v3318-verify/publish?fabId=munich  (If-Match: "0")  -> 200 OK
[13:32:21.871Z] POST /api/event-ingestion/events/manual?fabId=munich  {"deviceId":"v3318-verify","kind":"LineStop","occurredAt":"2026-12-14T13:32:21.000Z","payload":{"line":3}}
  -> 201 Created  Location: /events/01a274c1-1bd6-7489-b06e-791bf382d4f1
[13:32:31.246Z] poll result: v3318Verify value = 30
[13:32:31.297Z] GET  /api/system-variables/system-variables/v3318Verify?fabId=munich  -> 200  ETag: "1"  ..."version":1,..."value":"30"...
```

The `system-variables` log has the set:

```
2026-12-14T13:32:30.314Z Information [SmartSentinelEye.SystemVariables.Application.Commands.Handlers.SetVariableValueCommandHandler] Set variable 01a274c1-0d11-79b6-ba55-040ef40571f0 'v3318Verify' = '30' by a07a07a0-7000-7000-8000-000000000007.
```

**The fresh row** (13:32:38Z):

```
  fab   | variable_name |       causing_event_identifier       |            seen_at            |            db_now             |       age
--------+---------------+--------------------------------------+-------------------------------+-------------------------------+-----------------
 munich | v3318Verify   | 01a274c1-1bd6-7489-b06e-791bf382d4f1 | 2026-12-14 13:32:30.247643+00 | 2026-12-14 13:32:38.864472+00 | 00:00:08.616829
```

- `causing_event_identifier` is the ingested event's identifier from the `Location` above.
- `seen_at` (13:32:30.248Z) is the database `NOW()` at the reservation, about 66 ms before the set's log line. It was 8.6 s old when read.

## Step 8: clean up (13:32:51Z)

```
DELETE 3
 variable_name | count
---------------+-------
(0 rows)
```

## Stop

- `kill -TERM 49105` (the AppHost) was sent at 13:32:59.308Z.
- By 13:33:22Z the AppHost and `dotnet run` (49086) had exited, DCP 49197 was gone, and no container labelled with creator 49197
  remained.
- Three `dcp monitor-container` helpers from this stack (49342, 49345, 51789) exited by 13:33:27Z.
- After that, `ps` showed no `SmartSentinelEye`, `worktrees/3318` or `.nuget/packages/aspire.hosting` process.
- I stopped only what this run started. Yumney's AppHost 26727, with its DCP and its `mailpit` / `tunnel-proxy` containers, was running
  throughout and was not touched.

## Latency (§IV)

**Event → overlay state, through the shared table only. No figure is claimed for the leg, and §IV's table does not change.**
- The sweep adds no code to the leg. The `EXPLAIN` above gives the per-batch statement cost on this table: 3.288 ms, index plus TID
  scan, run once.
- The roughly 8.4 s from the event's `POST` (13:32:21.871Z) to the set (13:32:30.314Z) is the cold first value request after a restart (Wolverine's first-message
  codegen, warned at 13:32:30.236Z). It is not a leg measurement.

## Deviations from the plan

1. **No kiosk tile.** Step 7's "the kiosk tile shows the value" was not observed. The worktree has no `node_modules`, so `kiosk-web`
   and the other JS resources went to `Finished` at boot. The value was read through `GET /system-variables/v3318Verify` and the `Set
   variable` log line instead.
2. **The event came through the manual-ingest HTTP route** (`POST /events/manual`), not MQTT and not the scenario simulator
   (`ScenarioSimulator=false`). Step 7 allows "publish a rule, then publish a matching event", and the event went through the same
   `FabEventIngestedV1` → Automation → `SystemVariableValueRequestedV1` path.
3. **"The same way spec 201's phase 5 reached `camera-catalog-db`."** Spec 201's `verification.md` records that its `psql` walkthrough
   was *not separately performed*, so it has no recipe to copy. `psql` here ran through `docker exec`, as in the lane's earlier
   phase-5 runs.
4. **Debug build** of the AppHost and services, as `dotnet run` uses. The Release build is phase 4's (T012).
5. A total/expired count, `\d` and `pg_stat_user_tables` were added around the plan's SQL, and they read only. The plan's statements
   were run verbatim.

## Not covered

- **The hourly tick.** Only the startup pass was observed live. The tick interval and the retry after a failure are covered by the unit
  test `A_sweep_that_failed_tries_again_an_hour_later_and_still_ends_cleanly` (`1ada7f1d`), on a virtual clock, not by this run.
- **The failure path live.** No database outage was staged, so the Warning (FR-004) was not seen on the running stack. It is covered by
  R3 in phase 4.
- **The first instance's startup pass.** It met an empty table and, by design, logged nothing. A pass that did not run would look the
  same.
- **Scale.** 2,500 rows, three batches. The plan's worst case (~360 000 rows an hour, ~360 batches) and the first catch-up on a
  long-lived table were not exercised. Bloat and autovacuum after a large catch-up were not observed.
- **Plan stability.** The `EXPLAIN` ran one second after autoanalyze had refreshed the table's statistics. A plan on stale or absent
  statistics, or a generic plan, was not checked.
- **Concurrency with the hot path.** No value request was in flight during the sweep, so lock interaction (plan §IV points 1–2) was
  reasoned, not observed.
- **The kiosk tile** (deviation 1), MQTT ingestion (deviation 2), and a persistent dev volume with real pre-fix rows
  (`PersistentStack=false`).
