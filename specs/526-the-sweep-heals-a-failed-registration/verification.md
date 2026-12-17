# Verification: A camera registered during a MediaMTX outage is healed by the sweep (spec 526, #3314)

**Phase 5** (ADR-0037, `.claude/commands/verify.md`), task T005, plan §6. **PASS.** On a dev stack I stopped only `mediamtx`. I
then registered C1 and re-addressed C2. Both deliveries were dead-lettered on their first attempt. Both rows stayed live: C1 in
`Provisioning` at its registered source, and C2 at its **new** address. After `mediamtx` came back, the 10 s sweep re-added both
paths within about 0.3 s of the first healthy answer, each at its persisted source. Nothing replayed the dead letters, and
stream-distribution did not restart.

**One finding, recorded under *Findings*.** The handlers never logged `ProvisionAttemptFailed` or `RepointAttemptFailed`, which
the plan expected. This outage presented as a hang, not a refusal. The gateway threw `Polly.Timeout.TimeoutRejectedException`,
which the command handlers do not catch, so the exception went straight to Wolverine. Under A the outcome is the same. Under B or
B' (plan §7) it would matter.

| Gate item (tasks.md T005) | Result | Evidence |
|---|---|---|
| Each path is re-added within one interval plus one pass of `t0`, at its persisted source (C2 at its **new** address) | **PASS** | `t0` 14:57:55.614Z. C2 re-added 14:57:55.910Z `-> rtsp://unreachable.test`, and C1 re-added 14:57:55.923Z `-> rtsp://fixture-video:8554`. `t1 − t0` is 0.296 s and 0.309 s, against a bound of 10 s plus one pass. MediaMTX's config list then held exactly `cam-C2 rtsp://unreachable.test/h264` and `cam-C1 rtsp://fixture-video:8554/loop` |
| Both registrations were dead-lettered on their first attempt | **PASS** | One `Failed to process message` and one `was moved to the error queue` per envelope (C1 14:55:05.541Z / .608Z, C2 14:57:26.263Z / .265Z). Each DLQ copy carries `x-death count 1, rejected`. Both source queues show `redeliver 0` |
| The dead letters are still unconsumed | **PASS** | `wolverine-dead-letter-queue`: 0 → 1 → 2 messages, `consumers 0` throughout. Still 2 at 14:59:14Z, both `redelivered: False` on a requeueing peek, and still 2 after the cleanup retires at 14:59:45Z |
| stream-distribution did not restart | **PASS** | PID 79025, started 14:52:59Z, still running with the same start time at 14:59:26Z. There is exactly 1 `StreamHealthWatcher started` line, 1 startup-pass line and 2 `Now listening` lines (http and https, both 14:53:13.771Z) across the whole run |
| `t_reg`, `t0`, `t1`, `t1 − t0` recorded, with the verbatim log lines | **PASS** | The timing table and the excerpts below |

All times are UTC. No token, password or secret is reproduced here. The raw evidence is in `_lane/verify_3314_runs.txt` (pollers,
filtered log windows, counts, DLQ peek) and `_lane/verify_3314_stream-distribution.log.gz` (stream-distribution's whole console
log, ANSI stripped).

**§IV: N/A — stream provisioning, not on the event-to-overlay path.** This is control plane: a Wolverine subscriber and the 10 s
sweep (spec 526 header, plan §1). The recovery bound belongs to §Availability (spec 504), and no leg figure is claimed.

---

## Timings

| Mark | Time (UTC) | What |
|---|---|---|
| stack up | 14:51:32Z → 14:53:01Z | `dotnet run` started, and `wait_for_resources` reported every needed resource Healthy |
| stream-distribution start | 14:52:59Z (PID 79025) | Watcher started at 14:53:03.127Z, listening at 14:53:13.771Z, and the startup pass completed at 14:53:14.015Z (`Configured=0, expected=0`) |
| C2 registered (MediaMTX up) | 14:53:53.647Z → 201 | Path registered at 14:53:55.746Z. The row went `Provisioning → Healthy` at 14:53:56.456Z |
| `mediamtx` stopped | 14:54:16.653Z → by 14:54:26.941Z | `execute_resource_command(stop)`. The poller's first `metrics 0` came at 14:54:21.672Z, and the container was `Exited (0)` |
| **`t_reg`(C1)** | **14:54:35.052Z** → 201 at 14:54:35.279Z | `POST /cameras`. The row was saved by 14:54:35.301Z |
| C1 dead-lettered | 14:55:05.608Z | `t_reg` + 30.6 s: two 10 s attempt timeouts, then the 30 s total timeout cut the third attempt |
| **`t_reg`(C2)** | **14:56:55.460Z** → 204 at 14:56:55.699Z | `PATCH /cameras/{C2}`, `If-Match: "0"`, to `rtsp://unreachable.test/h264` |
| C2 dead-lettered | 14:57:26.265Z | `t_reg` + 30.8 s |
| `mediamtx` start issued | 14:57:48.772Z | `execute_resource_command(start)`. The command returned by 14:57:58.541Z |
| **`t0`** | **14:57:55.614Z** | The first `200` from `metrics`, the endpoint Aspire's health check probes (ADR-0177) |
| **`t1`**(C2) | **14:57:55.910Z** | `Reconciler re-added missing MediaMTX path cam-01a2847e-… -> rtsp://unreachable.test.` |
| **`t1`**(C1) | **14:57:55.923Z** | `Reconciler re-added missing MediaMTX path cam-01a2847f-… -> rtsp://fixture-video:8554.` |
| **`t1 − t0`** | **0.296 s (C2), 0.309 s (C1)** | The bound is one interval (10 s, the default; no override in the environment) plus one pass |
| C1 Healthy | 14:57:57.814Z | Audit `Degraded → Healthy` |

**How precise `t0` is.** The poller logs on change only. I reconstructed its cadence from its own log lines. The metrics sample
before the first `200` ran from about 14:57:53.4Z to 14:57:54.4Z and timed out unanswered. The sample that answered had been
pending since about 14:57:54.7Z. So MediaMTX began answering at most about 1.2 s before `t0`, and `t1 − t0` is at most about
1.5 s. Either reading is far inside the bound.

**Not the worst phase.** The re-adding pass was very probably the 14:57:53.8Z tick. The ticks run every 10 s from
`ApplicationStarted` (14:53:13.8Z). That pass's config-list call was pending through DCP's proxy and completed once MediaMTX
answered. Spec 504's verification saw the same thing in its run 2. I did not hit the worst phase, where MediaMTX turns healthy
just after a pass has failed and recovery costs up to a full interval. This is an inference from the tick arithmetic. The sweep
logs its per-tick attempts at Debug, which the console does not show.

## How

**Machine.** Apple M1, 16 GiB, Darwin 27.2.0 arm64, Docker 29.5.2, .NET SDK 10.0.405 (`~/.dotnet`), Aspire hosting 13.6.5
(Aspire CLI 17.0.0). The machine was heavily loaded: load average 37.6 when the lock was taken, and 82.5 at the boot's health
check.

**Code under test.** The worktree `.claude/worktrees/3314` at `c0188b70` (`fix/3314-stream-provisioning-retry`). This slice adds
one test file and no `src` change, so the services ran develop's production code. Before the lock was taken I ran
`pnpm install --frozen-lockfile` and `dotnet build src/AppHost/SmartSentinelEye.AppHost.csproj` (Debug, 0 errors, 70 warnings).

**Stack.** `ASPIRE_DASHBOARD_UNSECURED_ALLOW_ANONYMOUS=true dotnet run --no-build --project src/AppHost/SmartSentinelEye.AppHost.csproj -- PersistentStack=false ScenarioSimulator=false`,
on fresh containers. This is the dev lane, not the E2E or integration configuration. I confirmed it from stream-distribution's
process environment: no `MediaMtxSourceRepair__Interval` and no `E2ETests`, so the sweep ran at its 10 s default.

| | Value |
|---|---|
| PIDs (`dotnet run` / AppHost) | 67645 / 67796 |
| Endpoints (from the Aspire MCP `list_resources`) | camera-catalog `http://localhost:5183`, stream-distribution `http://localhost:5199`, mediamtx `api` `:49557` / `metrics` `:49569`, rabbitmq `management` `:49570`, Keycloak (proxied) `https://localhost:49565` |
| SIGTERM | 14:59:59.440Z, `kill -TERM 67796` |
| Gone | 14:59:59.440Z → 15:00:16Z: no AppHost, no `dotnet run`, no process from the 3314 worktree, none of its 8 containers |

**Probes.**
- **Token.** Minted with `client_credentials` on `integration-test-admin` (fab `munich`, `sse.cameras.write`) against the proxied
  Keycloak endpoint. It was kept in a mode-0600 scratch file and never printed.
- **Logs.** `aspire logs stream-distribution -f -t` was streamed to a file for the whole run.
- **MediaMTX.** A poller (`poll.py`) read `metrics` every 250 ms, with a 1 s timeout. It read `/v3/config/paths/get/cam-<C>` every
  fourth round, with Basic auth against the dev-only control-API secret, which the ADR-0171 hook admits. It logs on change only.
- **Rows.** A read-only `select` on `stream-distribution-db.streams` and on `audit-db.audit_events`, through
  `docker exec <postgres> psql`, so the database password never left the container.
- **Broker.** The RabbitMQ management API: queue depth and stats, plus one `POST …/wolverine-dead-letter-queue/get` with
  `ackmode: ack_requeue_true`. That peek requeues, so it is non-destructive.
- **Stop and start.** The Aspire MCP `execute_resource_command` on `mediamtx-myxgfefk` only.

**Lane lock.**
- Taken at 14:51:27Z on the first try: `mkdir _lane/stack.lock`, owner `3314-verify 2026-12-17T14:51:27Z`.
- Released at 15:00:31Z, with the owner still mine.
- I installed and built before taking the lock, so it was not held idle.
- `docker ps` held no running container when I took the lock.
- One container that was not mine, `v527-pg` (no Aspire creator label), was running by teardown. I did not touch it.
- Nothing removed my containers from outside, and there was no re-boot.

## Steps (plan §6)

| # | Step | Result |
|---|---|---|
| 1 | Wait for `stream-distribution`, `mediamtx`, `camera-catalog` Healthy; note stream-distribution's start | **PASS**: 14:53:01Z; PID 79025 started 14:52:59Z |
| 2 | Register C2 at `rtsp://fixture-video:8554/loop` with MediaMTX up; its path exists | **PASS**: 201 `01a2847e-d41d-7502-a091-d8762975b2f7`; `config/paths/get` 200 with the fixture source; runtime path `ready: True`; row `Healthy` |
| 3 | Stop `mediamtx` | **PASS**: `Command 'stop' executed successfully`; container `Exited (0)`; `metrics` unanswered from 14:54:21.672Z |
| 4 | Register C1 (`POST /cameras`, 201); its first attempt is dead-lettered; its row is `Provisioning` at the fixture source | **PASS, with a deviation** (*Findings*). 201 `01a2847f-74d4-7785-bfb8-102eb3d8d0a4`; dead-lettered on attempt 1; row `Provisioning` / `rtsp://fixture-video:8554/loop`. **No `ProvisionAttemptFailed`**: the failure was `TimeoutRejectedException`, not `RtspGatewayUnavailable` |
| 5 | Re-address C2 (`PATCH` with `If-Match`) to `rtsp://unreachable.test/h264`; dead-lettered; the row holds the new address | **PASS, with the same deviation**. 204; dead-lettered on attempt 1; row source `rtsp://unreachable.test/h264`. **No `RepointAttemptFailed`** |
| 6 | Start `mediamtx`; record `t0` | **PASS**: `t0` 14:57:55.614Z |
| 7 | Within one interval plus one pass: both re-added at their sources; `config/paths/get` 200 for both; C1 Healthy | **PASS**: re-adds at +0.296 s and +0.309 s; C1 404 at 14:57:55.896Z, then 200 `rtsp://fixture-video:8554/loop` at 14:57:56.993Z; C2 200 `rtsp://unreachable.test/h264` at 14:57:55.912Z; C1 `Degraded → Healthy` at 14:57:57.814Z |
| 8 | No replay, no restart | **PASS**: DLQ 2 and unconsumed; source queues `redeliver 0`; PID and start time unchanged |
| 9 | Record the timings; clean up by retiring C1 and C2 | **PASS**: timings above. Both retired with `POST /cameras/{id}/retire` → 204 at 14:59:44.908Z and 14:59:45.014Z (the API has no `DELETE`); both rows `Retired`; MediaMTX config list 0 |

### Step 2: C2 before the outage

Excerpt (the log, wrapped lines joined; the probe output follows):

```
2026-12-17T14:53:55.746Z [stream-distribution]       Registered MediaMTX path cam-01a2847e-d41d-7502-a091-d8762975b2f7 -> rtsp://fixture-video:8554.
2026-12-17T14:53:55.769Z [stream-distribution]       Provisioned stream 01a2847e-da31-7aee-ba21-ac644fd3f5ad for camera 01a2847e-d41d-7502-a091-d8762975b2f7 at path cam-01a2847e-d41d-7502-a091-d8762975b2f7.

14:54:03.910Z
01a2847e-d41d-7502-a091-d8762975b2f7|cam-01a2847e-d41d-7502-a091-d8762975b2f7|Healthy|rtsp://fixture-video:8554/loop
config cam-01a2847e-d41d-7502-a091-d8762975b2f7 rtsp://fixture-video:8554/loop
runtime itemCount 1 [('cam-01a2847e-d41d-7502-a091-d8762975b2f7', True)]
```

### Step 3: the outage, as stream-distribution saw it

Excerpt (the first Warning of each background loop; stack frames omitted):

```
2026-12-17T14:54:25.906Z [stream-distribution] warn: SmartSentinelEye.StreamDistribution.Infrastructure.HealthWatcher.StreamHealthWatcher[373729144]
2026-12-17T14:54:25.906Z [stream-distribution]       MediaMTX health sweep failed; skipping this tick for every stream.
2026-12-17T14:54:25.906Z [stream-distribution]       System.Net.Http.HttpRequestException: MediaMTX list /v3/paths/list did not finish within 5 s; page 0 was being read.
2026-12-17T14:54:28.791Z [stream-distribution] warn: SmartSentinelEye.StreamDistribution.Infrastructure.Reconciler.MediaMtxSourceRepairSweep[1574095046]
2026-12-17T14:54:28.791Z [stream-distribution]       MediaMtxSourceRepairSweep pass failed; the next tick retries.
2026-12-17T14:54:28.791Z [stream-distribution]       System.Net.Http.HttpRequestException: MediaMTX list /v3/config/paths/list did not finish within 5 s; page 0 was being read.
```

Neither loop logged a further Warning during the outage, because the repeat gate demotes repeats to Debug.

### Step 4: C1 registered during the outage

Excerpt (wrapped lines joined; Polly's stack traces omitted):

```
2026-12-17T14:54:35.301Z [stream-distribution]       Stream 01a2847f-7510-70fc-9999-4d31e6277c2e provisioned for camera 01a2847f-74d4-7785-bfb8-102eb3d8d0a4 at path cam-01a2847f-74d4-7785-bfb8-102eb3d8d0a4 by 21c3332d-c9ba-4414-afc5-a93344d31da8.
2026-12-17T14:54:45.323Z [stream-distribution]       Execution attempt. Source: '-standard/http://localhost:49557/Standard-Retry', Operation Key: '', Result: 'The operation didn't complete within the allowed timeout of '00:00:10'.', Handled: 'True', Attempt: '0', Execution Time: 10006.3649ms
2026-12-17T14:54:55.804Z [stream-distribution]       Execution attempt. Source: '-standard/http://localhost:49557/Standard-Retry', Operation Key: '', Result: 'The operation didn't complete within the allowed timeout of '00:00:10'.', Handled: 'True', Attempt: '1', Execution Time: 10003.1936ms
2026-12-17T14:55:05.323Z [stream-distribution]       Resilience event occurred. EventName: 'OnTimeout', Source: '-standard/http://localhost:49557/Standard-TotalRequestTimeout', Operation Key: '', Result: ''
2026-12-17T14:55:05.541Z [stream-distribution] fail: SmartSentinelEye.Shared.Contracts.CameraCatalog.CameraRegisteredV1[105]
2026-12-17T14:55:05.541Z [stream-distribution]       Failed to process message SmartSentinelEye.Shared.Contracts.CameraCatalog.CameraRegisteredV1#08df5c4d-aa7a-259c-0200-000000000000 from rabbitmq://queue/stream-distribution.SmartSentinelEye.Shared.Contracts.CameraCatalog.CameraRegisteredV1
2026-12-17T14:55:05.541Z [stream-distribution]       Polly.Timeout.TimeoutRejectedException: The operation didn't complete within the allowed timeout of '00:00:30'.
2026-12-17T14:55:05.608Z [stream-distribution] fail: Wolverine.Runtime.WolverineRuntime[108]
2026-12-17T14:55:05.608Z [stream-distribution]       Envelope Envelope #08df5c4d-aa7a-259c-0200-000000000000/CorrelationId=f5c0eebc977e7956f24584425d948201 (SmartSentinelEye.Shared.Contracts.CameraCatalog.CameraRegisteredV1) from SmartSentinelEye.ServiceDefaults to rabbitmq://queue/stream-distribution.SmartSentinelEye.Shared.Contracts.CameraCatalog.CameraRegisteredV1 was moved to the error queue
```

The trace for `Failed to process message` runs, from the bottom up, through:
- `CameraRegisteredIntegrationEventHandler.Handle` (`:line 50`, the command call);
- `ProvisionStreamCommandHandler.HandleAsync` (`:line 74`, the add after the save);
- `RegisterPathAsync` (`:line 83`);
- `MediaMtxRtspGateway.AddPathAsync` (`:line 68`).

So the row was saved first, as plan §1 relies on (spec 309), and the add's exception escaped the handler unconverted.

Probe output:

```
14:56:45.799Z
01a2847e-d41d-7502-a091-d8762975b2f7|Healthy|rtsp://fixture-video:8554/loop|
01a2847f-74d4-7785-bfb8-102eb3d8d0a4|Provisioning|rtsp://fixture-video:8554/loop|
DLQ messages 1 ready 1 unacked 0 consumers 0
CameraRegisteredV1 queue messages 0 consumers 1 redeliver 0 deliver 2 ack 1
```

`deliver 2 / ack 1` is C2's delivery (acked) and C1's (rejected into the dead-letter exchange). C2's row still reads `Healthy`
because the health watcher skips every tick while it cannot list MediaMTX.

### Step 5: C2 re-addressed during the outage

Excerpt (wrapped lines joined):

```
2026-12-17T14:57:26.258Z [stream-distribution]       Resilience event occurred. EventName: 'OnTimeout', Source: '-standard/http://localhost:49557/Standard-TotalRequestTimeout', Operation Key: '', Result: ''
2026-12-17T14:57:26.263Z [stream-distribution] fail: SmartSentinelEye.Shared.Contracts.CameraCatalog.CameraAddressChangedV1[105]
2026-12-17T14:57:26.263Z [stream-distribution]       Failed to process message SmartSentinelEye.Shared.Contracts.CameraCatalog.CameraAddressChangedV1#08df5c4d-fe2b-6f52-0200-000000000000 from rabbitmq://queue/stream-distribution.SmartSentinelEye.Shared.Contracts.CameraCatalog.CameraAddressChangedV1
2026-12-17T14:57:26.263Z [stream-distribution]       Polly.Timeout.TimeoutRejectedException: The operation didn't complete within the allowed timeout of '00:00:30'.
2026-12-17T14:57:26.265Z [stream-distribution] fail: Wolverine.Runtime.WolverineRuntime[108]
2026-12-17T14:57:26.265Z [stream-distribution]       Envelope Envelope #08df5c4d-fe2b-6f52-0200-000000000000/CorrelationId=92336abf3093bc7eaaafd6581a9835ca (SmartSentinelEye.Shared.Contracts.CameraCatalog.CameraAddressChangedV1) from SmartSentinelEye.ServiceDefaults to rabbitmq://queue/stream-distribution.SmartSentinelEye.Shared.Contracts.CameraCatalog.CameraAddressChangedV1 was moved to the error queue
```

The trace runs, from the bottom up, through:
- `CameraAddressChangedIntegrationEventHandler.Handle`;
- `RepointStreamCommandHandler.HandleAsync` (`:line 46`);
- `SaveAndRepointGatewayAsync` (`:line 63`, the re-point after the save);
- `MediaMtxRtspGateway.RepointPathAsync`.

Probe output:

```
01a2847e-d41d-7502-a091-d8762975b2f7|Healthy|rtsp://unreachable.test/h264
01a2847f-74d4-7785-bfb8-102eb3d8d0a4|Provisioning|rtsp://fixture-video:8554/loop

14:57:46.457Z DLQ before start
DLQ messages 2 ready 2 unacked 0 consumers 0
CameraRegisteredV1 messages 0 deliver_get 2 redeliver 0 ack 1 x-dead-letter-exchange wolverine-dead-letter-queue
CameraAddressChangedV1 messages 0 deliver_get 1 redeliver 0 ack 0 x-dead-letter-exchange wolverine-dead-letter-queue
```

### Steps 6-7: MediaMTX back, the sweep re-adds both

Excerpt from poller B (change lines only; the C1 path is listed first):

```
14:57:47.920Z metrics 0
14:57:49.928Z config/paths/get/cam-01a2847f-74d4-7785-bfb8-102eb3d8d0a4 0
14:57:51.933Z config/paths/get/cam-01a2847e-d41d-7502-a091-d8762975b2f7 0
14:57:55.614Z metrics 200
14:57:55.896Z config/paths/get/cam-01a2847f-74d4-7785-bfb8-102eb3d8d0a4 404 {"status":"error","error":"path configuration not found"}
14:57:55.912Z config/paths/get/cam-01a2847e-d41d-7502-a091-d8762975b2f7 200 rtsp://unreachable.test/h264
14:57:56.993Z config/paths/get/cam-01a2847f-74d4-7785-bfb8-102eb3d8d0a4 200 rtsp://fixture-video:8554/loop
```

Excerpt from stream-distribution, from the start command to 14:58:20Z. These are the only lines left after removing the
revocation-list polling and the HTTP-client chatter (wrapped lines joined):

```
2026-12-17T14:57:55.840Z [stream-distribution]       Registered MediaMTX path cam-01a2847e-d41d-7502-a091-d8762975b2f7 -> rtsp://unreachable.test.
2026-12-17T14:57:55.910Z [stream-distribution] info: SmartSentinelEye.StreamDistribution.Infrastructure.Reconciler.MediaMtxSourceRepairSweep[1416149307]
2026-12-17T14:57:55.910Z [stream-distribution]       Reconciler re-added missing MediaMTX path cam-01a2847e-d41d-7502-a091-d8762975b2f7 -> rtsp://unreachable.test.
2026-12-17T14:57:55.921Z [stream-distribution]       Registered MediaMTX path cam-01a2847f-74d4-7785-bfb8-102eb3d8d0a4 -> rtsp://fixture-video:8554.
2026-12-17T14:57:55.923Z [stream-distribution] info: SmartSentinelEye.StreamDistribution.Infrastructure.Reconciler.MediaMtxSourceRepairSweep[1416149307]
2026-12-17T14:57:55.923Z [stream-distribution]       Reconciler re-added missing MediaMTX path cam-01a2847f-74d4-7785-bfb8-102eb3d8d0a4 -> rtsp://fixture-video:8554.
```

The re-add came from the sweep (`MediaMtxSourceRepairSweep`), not from a handler. No handler ran for either camera between
14:57:26Z and the cleanup retires at 14:59:44Z, and the sweep logged no `Reconciler repaired` line: C2's path came back at its new address directly. The origins only
are logged (spec 373).

Probe output at 14:58:50Z:

```
01a2847e-d41d-7502-a091-d8762975b2f7|Degraded|rtsp://unreachable.test/h264|not ready
01a2847f-74d4-7785-bfb8-102eb3d8d0a4|Healthy|rtsp://fixture-video:8554/loop|
config list itemCount 2 [('cam-01a2847e-d41d-7502-a091-d8762975b2f7', 'rtsp://unreachable.test/h264'), ('cam-01a2847f-74d4-7785-bfb8-102eb3d8d0a4', 'rtsp://fixture-video:8554/loop')]
runtime itemCount 2 [('cam-01a2847e-d41d-7502-a091-d8762975b2f7', False, 'rtspSource'), ('cam-01a2847f-74d4-7785-bfb8-102eb3d8d0a4', True, 'rtspSource')]
```

The `StreamHealthChangedV1` audit rows (time, camera, from → to, error):

```
14:53:56.456Z  C2  Provisioning → Healthy
14:57:55.763Z  C1  Provisioning → Degraded  path not registered
14:57:57.804Z  C2  Healthy → Degraded       not ready
14:57:57.814Z  C1  Degraded → Healthy
```

- C1's `path not registered` at 14:57:55.763Z is the watcher's first tick after MediaMTX answered. It ran 0.16 s before the
  sweep's re-add.
- C2 is `Degraded` because nothing serves its new address. That is the expected state for `rtsp://unreachable.test/h264`.

### Step 8: no replay, no restart

Excerpt (the requeueing DLQ peek at 14:59:14Z, reduced to the fields shown):

```
peeked 2
sent-at 2026-12-17 14:54:35:226868 Z | x-death count 1 rejected stream-distribution.SmartSentinelEye.Shared.Contracts.CameraCatalog.CameraRegisteredV1 | redelivered False | camera 01a2847f-74d4-7785-bfb8-102eb3d8d0a4 url rtsp://fixture-video:8554/loop
sent-at 2026-12-17 14:56:55:639636 Z | x-death count 1 rejected stream-distribution.SmartSentinelEye.Shared.Contracts.CameraCatalog.CameraAddressChangedV1 | redelivered False | camera 01a2847e-d41d-7502-a091-d8762975b2f7 url rtsp://unreachable.test/h264
DLQ messages 2 ready 2 unacked 0 consumers 0
```

Probe output at 14:59:26Z:

```
  PID STARTED
79025 Thu Dec 17 15:52:59 2026        <- local time (CET), i.e. 14:52:59Z
watcher-started lines: 1
startup-pass lines: 1
now-listening lines: 2
re-added lines: 2
repaired lines: 0
failed-to-process: 2
moved-to-error-queue: 2
ProvisionAttemptFailed: 0 RepointAttemptFailed: 0 PathRegistrationFailed: 0 PathRepointFailed: 0
CameraRegisteredV1 messages 0 consumers 1 deliver_get 2 redeliver 0 ack 1
CameraAddressChangedV1 messages 0 consumers 1 deliver_get 1 redeliver 0 ack 0
0        <- rows in wolverine_stream_distribution.wolverine_dead_letters
```

The dead letters live on the broker, not in Postgres. The listeners are Inline (`WolverineDefaults.cs`), and their queues name
`wolverine-dead-letter-queue` as the dead-letter exchange. So the Postgres dead-letter table stays empty.

## Findings

- **F1: a hang-shaped MediaMTX outage bypasses `RtspGatewayUnavailable`.**
  - Under `execute_resource_command(stop)`, DCP's proxy for the mediamtx endpoints keeps listening, so a connection is accepted and
    then hangs. The standard resilience handler times out each attempt at 10 s and the whole call at 30 s. It throws
    `Polly.Timeout.TimeoutRejectedException`, which is not an `HttpRequestException`.
  - `ProvisionStreamCommandHandler.RegisterPathAsync` (`:85`) and `RepointStreamCommandHandler` (`:65`) catch only
    `HttpRequestException`. So neither returns `RtspGatewayUnavailable`. The integration-event handlers never reach their
    `ProvisionAttemptFailed` / `RepointAttemptFailed` log or their own `InvalidOperationException`, and Wolverine dead-letters
    the raw timeout instead.
  - **Under A nothing changes.** The row is saved first, the dead letter comes on attempt 1, and the sweep heals the path. Every
    T005 gate item holds.
  - **The spec and plan are too narrow here.** Spec §2 row 2 ("throws on `RtspGatewayUnavailable`") and plan §6 steps 4-5 assume
    a refused connection. Plan §7's B design keys `StreamGatewayUnavailableException` on `RtspGatewayUnavailable` alone. Under B
    or B', an outage of this shape would still dead-letter at once, unretried. Whoever takes up #3434 should know this.
  - **The production shape is not established here.** On k3s, a MediaMTX pod with no ready endpoint may refuse or may hang, so
    the shape is a deployment property. This run observed the hang only.

## Deviations

- **The handlers logged no `ProvisionAttemptFailed` or `RepointAttemptFailed`.** Plan §6 steps 4-5 expect them; see F1.
  "Dead-lettered on its first attempt" was established from Wolverine's own lines and the broker instead: one
  `Failed to process message` and one `moved to the error queue` per envelope, `x-death count 1`, and `redeliver 0`.
- **Two `t_reg`s.** C1's is its `POST /cameras` and C2's is its `PATCH`. I ran them one after the other, each after the previous
  dead letter, so the log windows do not interleave.
- **`t0` is the first `200` from `metrics`, not Aspire's Healthy event.** `metrics` is the endpoint Aspire's health check probes.
  The MCP `start` command returned only at 14:57:58.541Z, after the re-adds. `wait_for_resources` confirmed `mediamtx` Healthy
  afterwards, with no timestamp.
- **The cleanup used `POST /cameras/{id}/retire`.** Plan §6 step 9 says `DELETE /cameras/{id}`, but the API has no `DELETE`.
- **The poller's MediaMTX calls used a fixed label as the Basic-auth user** (`verify-3314`), with the dev-only control-API
  secret. At 2 calls every 4 rounds they stayed far below the `api` partition's 2000/min budget, which they share with the
  service's own calls.

## Not covered

- **A refused-connection outage.** This is the shape in which the handlers do return `RtspGatewayUnavailable` and log
  `ProvisionAttemptFailed`. It needs a MediaMTX endpoint that refuses rather than hangs, which an Aspire stop does not produce.
  The unit pins (`ProvisionStreamCommandHandlerTests`, `CameraRegisteredIntegrationEventHandlerTests`) cover that branch.
- **The worst phase of the bound.** That is MediaMTX turning healthy just after a pass failed. Here a pass was in flight.
- **A replay of the dead letters.** Under A it is deliberately not part of the heal. CH1 and CH2 pin its safety at handler level.
- **The kiosk tile** (optional; spec 504's phase 5 covered it), **R1 and R2** (out of scope, #3434), **B / B'**, and **scale**:
  two cameras only.
- **Media flow for C1.** `ready: True` and the Healthy audit row are the evidence. No WHEP session was opened.
- **Latency.** None was measured or claimed. §IV N/A.
