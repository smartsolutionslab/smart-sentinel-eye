# Phase 5 verification: spec 528 (#3315), T011

**Result: PASS.** On a stack booted from `fix/3315-variable-request-dedup-key` at `3d7f9ebf`, one PLC event published over MQTT
matched two Active rules on one variable. Both requests applied, in declared order, and the later rule's value stayed: `p528` went
from version `0`, value `0` to version **`2`**, value **`75`**. `variable_value_request_dedup` held one row per rule, both naming the
one causing event. A redelivery of rule a's request, carrying `999` under a new message identifier, was a no-op.

**The `xmin` question (#3315's *Notes*).** The plan's step-5 criterion, equal `xmin`, **does not hold**, and it does not mean what the
plan assumed. Each dedup row's `xmin` is one less than (or two less than) its value write's `xmin`. The Postgres statement log, with
the virtual transaction id in the prefix, shows why. Each request runs in **one top-level transaction** on one backend:
`BEGIN` → dedup `INSERT` → `SAVEPOINT "__EFSavePoint"` → `UPDATE system_variables` → `RELEASE SAVEPOINT` → one `COMMIT`. EF Core's
automatic savepoint gives the `UPDATE` a subtransaction xid, so its tuple's `xmin` differs from the dedup row's even though both commit
together. **Criterion confounded, atomicity observed directly: PASS.** No bug issue was filed (agreed with the coordinator). Plan
step 5's wording is the coordinator's to correct in revision 2.

All times are UTC. Probe stamps come from the host clock (`perl` `Time::HiRes`); `seen_at` and statement-log stamps come from the
Postgres container's clock. Raw output stayed in the session scratchpad. **No token, password or client secret is reproduced here.**

## How

- **Machine.** Apple M1, 16 GiB, Darwin 27.2.0 arm64, Docker 29.5.2, .NET SDK 10.0.405, Aspire 13.6.5. Load average after the run:
  `4.65 7.39 22.82`.
- **Build.** `dotnet build -c Release src/AppHost/SmartSentinelEye.AppHost.csproj`, clean tree at `3d7f9ebf` (docs-only on top of
  `f05bb8bb`). Result: `0 Error(s)`, 71 warnings. The built `SmartSentinelEye.SystemVariables.Infrastructure.dll` contains
  `RuleScopeVariableValueRequestDedup`.
- **Stack.** Run from `.claude/worktrees/3315`, started at 19:50:06Z, on fresh containers (`PersistentStack=false`). PIDs: `dotnet run`
  47629, AppHost 47697, DCP `run-controllers` 47864.

  ```sh
  ASPIRE_DASHBOARD_UNSECURED_ALLOW_ANONYMOUS=true dotnet run -c Release --no-build --project src/AppHost/SmartSentinelEye.AppHost.csproj -- PersistentStack=false ScenarioSimulator=false
  ```
- **Lane lock.** `stack.lock` was taken with `mkdir` at **19:49:21Z**, owner `3315-verify`, after waiting from 18:36Z behind
  `3316-verify` and then `3313-verify-r3`. At that point `docker ps` was empty. It was released at **20:03:09Z**, after the stop below,
  with the owner still `3315-verify`.
- **Boot.** The Aspire MCP `wait_for_resources([system-variables, automation, event-ingestion, api-gateway, audit-observability],
  healthy)` returned success: all five Running/Healthy.
- **HTTP.** Through the gateway at `http://localhost:5180`. The bearer was the fixture's admin client (`client_credentials` on
  `integration-test-admin`; group `/fabs/munich`; `sse.variables.*`, `sse.rules.*`), minted against Keycloak's proxied `http`
  endpoint (`https://localhost:62700`). The dev-only secret was read from `AspireFixture.Auth.cs` into a mode-0600 scratch file and
  never printed. The files were deleted after the run.
- **MQTT.** The event went over the broker as `PlantFloor.PublishRawAsync` sends it. The client was `scenario-simulator` (its token
  from `client_credentials`, read from `PlantFloor.cs`), MQTT 3.1.1, QoS 1, to `mosquitto`'s proxied endpoint `tcp://localhost:62689`,
  topic `fab/munich/plc/verify-528`. The broker image has no `mosquitto_pub`, so a 40-line Python client sent CONNECT / PUBLISH /
  DISCONNECT and read CONNACK `rc=0` and PUBACK.
- **Database.** `postgres-xeamftvp`, the only Postgres container created by DCP 47864. The password stayed inside the container:

  ```sh
  docker exec -i postgres-xeamftvp sh -c 'PGPASSWORD="$POSTGRES_PASSWORD" psql -X -v ON_ERROR_STOP=1 -U "${POSTGRES_USER:-postgres}" -d system-variables-db' < <file>.sql
  ```
- **Broker capture.** Before the event, a queue `verify528.capture` was bound to the fanout exchange
  `SmartSentinelEye.Shared.Contracts.SystemVariables.SystemVariableValueRequestedV1` through the RabbitMQ management API. It holds a
  copy of every value request beside the `system-variables` and `audit-observability` queues. It was deleted before the stop, and
  the bindings were back to those two.

## Steps

| # | Plan step | Observed | |
|---|---|---|---|
| 1 | Boot; `system-variables`, `automation`, `event-ingestion` Running and healthy | all Running/Healthy (with `api-gateway`, `audit-observability`) | **PASS** |
| 2 | Variable `p528`, `v0`; rules `p528-a` (50) then `p528-b` (75), published; one event | `v0` = version `0`, value `0`; both rules Active; event `01a2761d-48d7-…` | **PASS** |
| 3 | `GET /system-variables/p528` → `75` at `v0 + 2` | version `2`, value `75`, ETag `"2"` | **PASS** |
| 4 | Two dedup rows: p528-a's then p528-b's rule, one causing event | exactly that | **PASS** |
| 5 | `xmin` of `system_variables` = `xmin` of p528-b's dedup row | **1208 ≠ 1207**; the criterion is confounded by EF's savepoint, and one transaction per request was observed directly | **PASS** (atomicity); criterion flagged |
| 6 | `\d variable_value_request_dedup`: four-column key, nil default | exactly that; migration applied in 8.5 ms on an empty table | **PASS** |
| 7 | §IV line; CI shard-1 / shard-3 run ids | §IV below; CI run `49448930386` | PASS |
| R | (beyond the plan) redelivery of one rule's request is a no-op | `999` redelivery: reservation `DO NOTHING`, no `UPDATE`, value stays `75` at version 4 | **PASS** |

### Step 2: arrange (19:52:09Z to 19:52:40Z)

Excerpt from the script output (bearer headers elided):

```
[19:52:09.888Z] POST /api/system-variables/system-variables?fabId=munich  {"name":"p528","type":"Number","initialValue":"0","truthyLabel":null,"falsyLabel":null}
  -> 201  Location: /system-variables/p528   "01a2761c-d3ad-7967-b355-88d7bc843d00"
[19:52:10.654Z] GET /api/system-variables/system-variables/p528?fabId=munich
  -> 200  ETag: "0"   {..."version":0,..."name":"p528","type":"Number","state":"Defined","value":"0",...}
[19:52:10.751Z] POST /api/automation/rules?fabId=munich  {"name":"p528-a","triggerSource":"plc","triggerKind":"Verify528","predicate":"$.payload.n == 1","actionType":"SetVariableValue","variableName":"p528","valueExpression":"50",...}
  -> 201  Location: /rules/p528-a   "01a2761c-d5bb-72f9-9c0f-b64360bbd6af"
[19:52:11.203Z] POST /api/automation/rules/p528-a/publish?fabId=munich   (If-Match: "0")
  -> 200    "01a2761c-d5bb-72f9-9c0f-b64360bbd6af"
[19:52:11.273Z] GET /api/automation/rules/p528-a?fabId=munich
  -> 200  ETag: "1"   {"ruleIdentifier":"01a2761c-d5bb-72f9-9c0f-b64360bbd6af",..."state":"Active","createdAt":"2026-12-14T19:52:10.93939+00:00",...}
[19:52:11.325Z] POST /api/automation/rules?fabId=munich  {"name":"p528-b",...,"valueExpression":"75",...}
  -> 201  Location: /rules/p528-b   "01a2761c-d754-7399-bd3d-d8c440710449"
[19:52:11.553Z] POST /api/automation/rules/p528-b/publish?fabId=munich   (If-Match: "0")
  -> 200    "01a2761c-d754-7399-bd3d-d8c440710449"
[19:52:11.653Z] GET /api/automation/rules/p528-b?fabId=munich
  -> 200  ETag: "1"   {"ruleIdentifier":"01a2761c-d754-7399-bd3d-d8c440710449",..."state":"Active","createdAt":"2026-12-14T19:52:11.34889+00:00",...}
[19:52:40.471Z] MQTT PUBLISH tcp://localhost:62689 topic fab/munich/plc/verify-528 qos1 payload {"eventId":"01a2761d-48d7-7907-a5c8-82fc83d8ca31","kind":"Verify528","occurredAt":"2026-12-14T19:52:40.457Z","payload":{"n":1}}
CONNACK 20020000 rc=0
PUBACK 40020001 packet_id=1
```

- **p528-a** = `01a2761c-d5bb-72f9-9c0f-b64360bbd6af`, created 19:52:10.939Z. **p528-b** = `01a2761c-d754-7399-bd3d-d8c440710449`,
  created 19:52:11.349Z. Declared order is a, then b.
- **On the wire** (broker capture, excerpt): Automation published two requests for the event, 50 first, each naming its rule.

  ```
  {"name":"p528","value":"50",...,"causingEventIdentifier":"01a2761d-48d7-7907-a5c8-82fc83d8ca31","metadata":{"eventIdentifier":"01a2761d-4e69-…","fab":"munich",...,"rootIngestedAt":"2026-12-14T19:52:40.790736+00:00"},"rule":"01a2761c-d5bb-72f9-9c0f-b64360bbd6af"}
  {"name":"p528","value":"75",...,"causingEventIdentifier":"01a2761d-48d7-7907-a5c8-82fc83d8ca31","metadata":{"eventIdentifier":"01a2761d-4e6e-…","fab":"munich",...},"rule":"01a2761c-d754-7399-bd3d-d8c440710449"}
  ```

### Step 3: the value

```
[19:52:40.566Z] published
[19:52:40.683Z] poll: version 0 value 0
[19:52:43.219Z] poll: version 2 value 75
[19:52:46.241Z] GET /api/system-variables/system-variables/p528?fabId=munich
  -> 200  ETag: "2"   {"variableIdentifier":"01a2761c-d3ad-7967-b355-88d7bc843d00","version":2,"fab":"munich","name":"p528","type":"Number","state":"Defined","value":"75",...}
```

The poll (every ~0.25 s) did not catch version 1. The `system-variables` log has both sets, in order:

```
19:52:42.908Z Information Set variable 01a2761c-d3ad-7967-b355-88d7bc843d00 'p528' = '50' by a07a07a0-7000-7000-8000-000000000007.
19:52:42.961Z Information Set variable 01a2761c-d3ad-7967-b355-88d7bc843d00 'p528' = '75' by a07a07a0-7000-7000-8000-000000000007.
```

### Step 4: the keys (19:52:53Z)

The plan's query, verbatim:

```
           rule_identifier            |       causing_event_identifier       | xmin |            seen_at
--------------------------------------+--------------------------------------+------+-------------------------------
 01a2761c-d5bb-72f9-9c0f-b64360bbd6af | 01a2761d-48d7-7907-a5c8-82fc83d8ca31 | 1203 | 2026-12-14 19:52:42.870793+00
 01a2761c-d754-7399-bd3d-d8c440710449 | 01a2761d-48d7-7907-a5c8-82fc83d8ca31 | 1207 | 2026-12-14 19:52:42.942273+00
(2 rows)
```

Two rows: p528-a's then p528-b's rule identifier, both naming the published `eventId` as the causing event. The whole table held
2 rows.

### Step 5: is the reservation atomic with the write?

**The plan's comparison, as written** (19:59:10Z):

```
SELECT xmin FROM system_variables WHERE fab = 'munich' AND name = 'p528';
 xmin
------
 1208
```

p528-b's dedup row is **1207**. They differ, so the plan says stop, and its premise ("equal means one transaction") was checked.

**The tuple chain** (`pageinspect`, `heap_page_items(get_raw_page('system_variables', 0))`, read at 19:59:47Z before anything pruned
the page):

```
 lp | t_xmin | t_xmax | t_ctid
----+--------+--------+--------
  1 |   1122 |   1204 | (0,2)      <- the POST that defined p528
  2 |   1204 |   1208 | (0,3)      <- the 50 write (p528-a)
  3 |   1208 |      0 | (0,3)      <- the 75 write (p528-b)
```

Each value write's xid is one more than its dedup row's: 1203 → 1204, 1207 → 1208. That fits one transaction with a savepoint, and
also two back-to-back transactions, so `xmin` alone cannot decide.

**The transaction, observed.** `ALTER SYSTEM SET log_statement = 'all'` and `log_line_prefix = '%m [%p] db=%d vxid=%v xid=%x '`,
then `pg_reload_conf()`. `%v` is the virtual transaction id: one value for a whole top-level transaction, savepoints included. A
second identical event (`n: 1`, `eventId 01a27624-3af9-…`) was then published at 20:00:15.667Z. Excerpt, `system-variables-db`,
backend 187, whitespace collapsed:

```
20:00:15.794 [187] vxid=39/24 xid=0    statement: BEGIN TRANSACTION ISOLATION LEVEL READ COMMITTED
20:00:15.795 [187] vxid=39/24 xid=0    execute: INSERT INTO variable_value_request_dedup (fab, variable_name, rule_identifier, causing_event_identifier, seen_at) VALUES ($1, $2, $3, $4, NOW()) ON CONFLICT (…) DO NOTHING
                                       Parameters: $1 = 'munich', $2 = 'p528', $3 = '01a2761c-d5bb-72f9-9c0f-b64360bbd6af', $4 = '01a27624-3af9-78e8-9442-8c342e11e578'
20:00:15.797 [187] vxid=39/24 xid=1385 execute: SELECT s.variable_id, … FROM system_variables AS s WHERE s.fab = $1 AND s.name = $2 …
20:00:15.805 [187] vxid=39/24 xid=1385 execute: SAVEPOINT "__EFSavePoint"
20:00:15.807 [187] vxid=39/24 xid=1385 execute: UPDATE system_variables SET value_packed = $1, version = $2 WHERE variable_id = $3 AND version = $4
                                       Parameters: $1 = 'Number|50', $2 = '3', $3 = '01a2761c-d3ad-7967-b355-88d7bc843d00', $4 = '2'
20:00:15.808 [187] vxid=39/24 xid=1385 execute: RELEASE SAVEPOINT "__EFSavePoint"
20:00:15.808 [187] vxid=39/24 xid=1385 statement: COMMIT
20:00:15.852 [187] vxid=39/26 xid=0    statement: BEGIN TRANSACTION ISOLATION LEVEL READ COMMITTED
20:00:15.852 [187] vxid=39/26 xid=0    execute: INSERT INTO variable_value_request_dedup (…) … ON CONFLICT (…) DO NOTHING
                                       Parameters: $1 = 'munich', $2 = 'p528', $3 = '01a2761c-d754-7399-bd3d-d8c440710449', $4 = '01a27624-3af9-78e8-9442-8c342e11e578'
20:00:15.853 [187] vxid=39/26 xid=1388 execute: SELECT s.variable_id, … FROM system_variables AS s …
20:00:15.855 [187] vxid=39/26 xid=1388 execute: SAVEPOINT "__EFSavePoint"
20:00:15.856 [187] vxid=39/26 xid=1388 execute: UPDATE system_variables SET value_packed = $1, version = $2 WHERE variable_id = $3 AND version = $4
                                       Parameters: $1 = 'Number|75', $2 = '4', $3 = '01a2761c-d3ad-7967-b355-88d7bc843d00', $4 = '3'
20:00:15.857 [187] vxid=39/26 xid=1388 execute: RELEASE SAVEPOINT "__EFSavePoint"
20:00:15.859 [187] vxid=39/26 xid=1388 statement: COMMIT
```

- **One transaction per request.** The reservation and the value write share one vxid (`39/24`, then `39/26`) and end in one
  `COMMIT`. Nothing commits between the `INSERT` and the `UPDATE`.
- **Why the `xmin` differ.** The dedup `INSERT` is the transaction's first write, so its row carries the top-level xid (1385, 1388:
  the `xid=` shown from the next statement on). The `UPDATE` runs inside EF Core's automatic savepoint (`__EFSavePoint`, created
  because `SaveChanges` runs inside the transaction Wolverine's Eager middleware began). Its tuple carries the **subtransaction's** xid.
  This matches spec 528's reading, which predicted one transaction but not the savepoint.
- **All `xmin` pairs**, dedup row vs. the value tuple it produced (final `heap_page_items` at 20:02:25Z: `1122→1204→1208→1386→1390→1617→1622`):

  | Event | Rule | dedup `xmin` | value tuple `xmin` | top-level xid / vxid in the log |
  |---|---|---|---|---|
  | 1 (19:52:40Z) | p528-a (50) | 1203 | 1204 | statement log off |
  | 1 | p528-b (75) | **1207** | **1208** (the plan's comparison) | statement log off |
  | 2 (20:00:15Z) | p528-a (50) | 1385 | 1386 | 1385 / `39/24` |
  | 2 | p528-b (75) | 1388 | 1390 | 1388 / `39/26` |
  | 3 (20:02:13Z) | p528-a (50) | 1616 | 1617 | 1616 / `119/4` |
  | 3 | p528-b (75) | 1620 | 1622 | 1620 / `119/8` |

  In every logged case the dedup row's `xmin` equals the top-level xid of the transaction that also ran the `UPDATE` and the single
  `COMMIT`.
- **Verdict.** Criterion confounded, atomicity observed directly: **PASS.** No issue filed; the coordinator agreed, and owns the
  correction of plan step 5's criterion.
- `log_statement` and `log_line_prefix` were reset with `ALTER SYSTEM RESET` and `pg_reload_conf()` at 20:02:25Z (`SHOW` afterwards:
  `none`, `%m [%p] `). `pageinspect` was dropped. Both were on the throwaway stack only.

### Step 6: the deploy shape (19:51:24Z, before any event)

```
                                        Table "public.variable_value_request_dedup"
          Column          |           Type           | Collation | Nullable |                   Default
--------------------------+--------------------------+-----------+----------+----------------------------------------------
 variable_name            | character varying(64)    |           | not null |
 causing_event_identifier | uuid                     |           | not null |
 seen_at                  | timestamp with time zone |           | not null |
 fab                      | character varying(32)    |           | not null |
 rule_identifier          | uuid                     |           | not null | '00000000-0000-0000-0000-000000000000'::uuid
Indexes:
    "variable_value_request_dedup_pkey" PRIMARY KEY, btree (fab, variable_name, rule_identifier, causing_event_identifier)
    "ix_variable_value_request_dedup_seen_at" btree (seen_at)

 dedup_rows
------------
          0
```

`__EFMigrationsHistory` lists `20261214173750_RuleScopeVariableValueRequestDedup` as the latest. The MigrationRunner log (dashboard
telemetry API, OTLP `timeUnixNano`):

```
19:50:48.051803Z Applying migration '20261025071806_AddIdempotencyResourceVersion'.
19:50:48.057488Z Applying migration '20261214173750_RuleScopeVariableValueRequestDedup'.
19:50:48.065970Z SystemVariables migrations applied.
```

**8.5 ms** from `Applying` to the context's completion line, on an **empty** table: the database was fresh
(`PersistentStack=false`), and the table had been created by an earlier migration in the same run. This answers the phase-6
reviewer's question only for the empty case; see *Not covered*.

### Step R: a redelivery of one rule's request (beyond the plan)

This is the spec's scenario "a redelivered request from one rule is still applied once". p528-a's captured request from event 1 was
republished to the exchange at 20:01:36.856Z. It had a **new** AMQP `message_id` (`4688baed-…`), a **new**
`metadata.eventIdentifier`, the same `rule` and `causingEventIdentifier`, and value **`999`**. RabbitMQ answered `{"routed":true}`.

```
[20:01:38.080Z] version 4 value 75
…                (one poll a second)
[20:01:43.694Z] version 4 value 75
sv queue messages 0 unacked 0 deliver_get 5 ack 5
```

Statement log (excerpt, backend 185, whitespace collapsed):

```
20:01:37.057 [185] vxid=38/31 xid=0    statement: BEGIN TRANSACTION ISOLATION LEVEL READ COMMITTED
20:01:37.057 [185] vxid=38/31 xid=0    execute: INSERT INTO variable_value_request_dedup (…) … ON CONFLICT (fab, variable_name, rule_identifier, causing_event_identifier) DO NOTHING
                                       Parameters: $1 = 'munich', $2 = 'p528', $3 = '01a2761c-d5bb-72f9-9c0f-b64360bbd6af', $4 = '01a2761d-48d7-7907-a5c8-82fc83d8ca31'
20:01:37.062 [185] vxid=38/31 xid=0    execute: insert into wolverine_system_variables.wolverine_incoming_envelopes(…) values (…)   [id '4688baed-…', status 'Handled']
20:01:37.063 [185] vxid=38/31 xid=1549 statement: COMMIT
```

- The handler received the redelivery and reached the reservation. The `INSERT` inserted nothing (no xid was assigned by it), and
  **no `UPDATE system_variables`** followed in that window (count 0).
- The value stayed `75` at version 4. No `Set variable … '999'` line exists in the `system-variables` log. The final snapshot (after
  event 3) holds exactly 6 dedup rows, two per event, so the redelivery added none. The dedup-hit line itself is Debug and not
  exported at the dev log level (`Default: Information`), so it was not seen.

## Latency (§IV)

**Leg: Event → overlay state (RabbitMQ + projection), ≤ 200 ms.** The change is on the event-to-overlay path, as plan §IV says. A
variable write raises `VariableValueChangedDomainEvent`, whose handler publishes `ResolvedOverlayTextChangedV3` for each overlay that
references the variable. With two matching rules, the second write (and its push) now happens.

**No leg figure is claimed, and §IV's table does not change.** `p528` had no overlay bound, so the path ended at the value commit.
What was observed is a sub-path, measured on two warm events (the cold first event is excluded):

| Event | MQTT PUBLISH sent (host) | `rootIngestedAt` | p528-a `COMMIT` (Postgres) | p528-b `COMMIT` (Postgres) | `Set … '75'` log (host) | PUBLISH → p528-b commit |
|---|---|---|---|---|---|---|
| 2 | 20:00:15.743 | 20:00:15.763 | 20:00:15.808 | 20:00:15.859 | 20:00:15.860 | **≈ 116 ms** |
| 3 | 20:02:13.311 | n/a | 20:02:13.400 | 20:02:13.416 | 20:02:13.418 | **≈ 105 ms** |

- Two clocks are involved (host and the Docker VM). The host-stamped `Set … '75'` line lands 1–2 ms after the Postgres `COMMIT`, so
  the skew is small but not zero.
- The second rule's write cost 51 ms (event 2) and 16 ms (event 3) after the first rule's commit. It is serial on the one listener.
- Event 1 (cold: first value request, Wolverine codegen warned at 19:52:42.863Z) took ≈ 2.4 s from the PUBLISH to the second
  reservation. That is not a leg figure.
- CI's `AcceptToDecideLatencyTests` and `EventReachesItsEffectsTests` run unmodified (plan §IV). Their runs are cited below once the
  PR has them.

**CI run ids, shard-1 and shard-3 (K4, C3, C4, R2):** run [`49448930386`](https://github.com/smartsolutionslab/smart-sentinel-eye/actions/runs/49448930386), PR #3458 at `408d84fe`
(the branch on develop after #3457), all 16 checks passed.
- Shard 1/4: job `152223839909`. It also runs `VariableValueRequestDedupSweepIntegrationTests`, part of N3's after-net (T019-2).
- Shard 3/4: job `152223839962`.

These are the jobs' pass results; their per-test lines were not copied here.

## Stop

- `kill -TERM 47697` (the AppHost) was sent at 20:02:44Z.
- By 20:02:59Z the AppHost and `dotnet run` (47629) had exited, and no container labelled with creator 47864 remained.
- By 20:03:04Z DCP 47864 and its monitor helpers (47874, 47886, 48655, 48792, 48795) were gone, and no `worktrees/3315` process was
  running.
- I stopped only what this run started. One exited `tunnel-proxy-4d4eeb46-…` container (creator 54956, exited three hours earlier)
  was not mine and was left alone. So were the other projects' containers and processes seen while waiting for the lock.

## Deviations from the plan

1. **MQTT, not `POST /events/manual`.** The event came over the broker as the simulator, with `triggerSource "plc"` (the T011 brief
   asked for a simulated PLC/MQTT event, and R2 uses the same entry). `triggerKind` and `predicate` are the plan's.
2. **Release build** (`dotnet run -c Release --no-build`). The phase-4 Release output was rebuilt incrementally at `3d7f9ebf`.
3. **Step 5 went past "stop".** The `xmin` differed. Instead of stopping, the premise was tested: `pageinspect` read the tuple chain,
   and a second event was traced with statement logging. The plan's criterion is wrong for this code path, and its conclusion holds.
   No issue was filed (agreed with the coordinator).
4. **Two more events** (events 2 and 3) and a **redelivery** were added, for step 5's direct observation, the redelivery scenario and
   the two §IV samples. The final state was version 6, `Number|75`, with 6 dedup rows.
5. **Stack changes on the throwaway stack:** a capture queue on the value-request exchange, `pageinspect` in `system-variables-db`, and
   `log_statement`/`log_line_prefix`. Each was undone before the stop.
6. **No develop comparison.** It was optional (plan, *Verification*); the red run in `_lane/red_3315.txt` already shows `50` at
   `v0 + 1`.

## Not covered

- **The migration on a populated table.** The phase-6 reviewer asked for the row count and the migration's duration. Count **0**,
  duration **8.5 ms**, on a fresh database (`PersistentStack=false`). The primary-key rebuild under `ACCESS EXCLUSIVE`, against
  Npgsql's default 30 s command timeout, was **not** exercised at realistic size (spec 522 bounds the table to about a week of
  firings).
- **CI shard-1 and shard-3 run ids:** recorded above (run `49448930386`).
- **The dedup-hit log line.** It is Debug, and the dev stack exports Information. The redelivery was observed through the statement
  log and the unchanged value instead.
- **A request that names no rule (deploy window, FR-004)**, live. Every request here carried a rule. It is covered by the integration
  test `A_request_naming_a_rule_and_one_naming_none_reserve_independently` (phase 4).
- **A refusal path's lone reservation commit** (`VariableNotFound` and others) was not staged.
- **Atomicity for event 1** was inferred from the same `xmin` pattern. Statement logging was on only for events 2 and 3 and the
  redelivery.
- **Ordering under concurrency.** One listener, three events, sequential. No multi-listener, multi-instance or tie (R-tie) case was
  exercised.
- **The overlay push and kiosk tile.** No overlay referenced `p528`, so `ResolvedOverlayTextChangedV3` and the full Event → overlay
  state leg were not observed. The JS resources went to `Finished` (no `node_modules` in the worktree).
- **The wall-switch store**, which has the same shape (tasks, *Noted*), was not re-observed.
