# Spec 504: The sweep re-adds a path MediaMTX has lost

**Feature Branch**: `fix/3295-mediamtx-paths-readded` (cut from `origin/develop` at `397f8ad2`)

**Created**: 2026-12-10. **Revision 2**: 2026-12-10, after the adversarial pass (`cb888d12`). That
pass found that revision 1 let a systemic failure run across every missing path, and that it assumed,
without evidence, that a path could not stay configured but not running. Both are now decided (§5, D1
to D4). §8 lists every delta. **Revision 3**: 2026-12-10, after phase 6 reviewed the fix (`9db42115`).
Two security should-fixes and the backend findings are decided in §5, D5 to D8. §8 lists every
delta.

**Status**: Ready for another phase 4 round once the revision-3 tests exist (tasks.md, Phase 1d). No
`[NEEDS CLARIFICATION]` remains. One judgement call the issue itself says belongs to the owner is
marked **[ASSUMPTION — OWNER DECISION INFERRED]** in §5. It is reversible by deleting one call.

**Issue**: [#3295](https://github.com/smartsolutionslab/smart-sentinel-eye/issues/3295),
*StreamDistribution: paths MediaMTX loses at runtime are never re-added, so a MediaMTX restart leaves
every camera dark*. Found in the whole-system review of `develop` at `397f8ad2`. **Related, not
here:** #3329 (tech-debt: fold the boot reconciler and the sweep into one converge pass, which
"needs a decision"), #3314 (message ordering, which this spec softens but does not fix).

**Lane.** Autonomous (ADR-0144). **Behaviour-changing**: a live stream whose path MediaMTX no longer
reports is now added back by the periodic sweep, and nothing added it back before. Phase 4a is
**red** (ADR-0139). An **adversarial pass is required** (`test-adversary`) because the failure mode is
an outage and a race.

**ADRs.** ADR-0171 (every control-API call authorizes through `/streams/authorize`, so no gateway call
may run before `ApplicationStarted`; reads are per page, never per path), ADR-0143 (the MediaMTX
client retries every method, which is safe for `add/` only because spec 309 made it idempotent),
ADR-0153 (one instance per service, so one sweep), ADR-0161 (a live MediaMTX path with no live row
behind it is an authorization exposure), ADR-0103 (no in-memory provider or Testcontainers, so the
decision is tested over fakes and the hosting over the Aspire stack), ADR-0105 (`Ensure.That`),
ADR-0141 (`Option<T>`), ADR-0050 (logging), ADR-0139 and ADR-0144 (red first; the lane implements and
does not decide), ADR-0036 (smallest change). Prior specs that bind: 309 (`add/` is idempotent on the
path name), 318 (a provisioning add yields to a concurrent retirement), 373 (sources are logged as
origin only), 378 (the periodic sweep and its integration-lane parking), 388 and 409 (a Warning a
periodic caller would repeat is throttled), 418 (how list reads end).

**New ADR needed: no.** No new technology, boundary, contract, client, credential or resource. The
periodic sweep exists (spec 378). This spec adds a second half to it that does what the boot pass
already does (`MediaMtxReconciler.cs:219-251`), for the same reason, on the sweep's cadence.
Revision 2's decisions are rules inside that half, and none of them changes a recorded decision. D1
applies ADR-0143's own reason, that a retry must not multiply harm, to the loop rather than to the
client.

**Latency budget (constitution §IV): N/A for all six legs.** The change is control-plane. It adds no
work to the media path or to the event-to-overlay path, and it changes no leg's steady-state figure.
It **does** introduce a recovery bound, which belongs to §Availability, not to §IV: after MediaMTX
loses its paths, a live stream's path exists again within one sweep interval (default 10 s) of
MediaMTX answering its control API. §5 and plan §8 state how that is measured.

---

## 1. Premises, verified by reading (`397f8ad2`); rows 1 and 8 also observed on the pinned image

| # | Claim in #3295 | Verdict | Evidence |
|---|---|---|---|
| 1 | MediaMTX keeps API-added paths in memory only, so a MediaMTX restart loses them | **Holds** | `src/AppHost/Resources/mediamtx.yml:60-62` declares `paths: {}`, "populated at runtime via the HTTP API". The container bind-mounts that file and has no volume for anything else (`src/AppHost/AppHost.cs:192-194`). MediaMTX's control API changes its running configuration and does not write it back. The repository already records the consequence in `MediaMtxReconciler.cs:29-33`: "a MediaMTX restart left every stream 404ing on WHEP open". **Observed 2026-12-10** on a standalone `bluenviron/mediamtx:1.21.0-ffmpeg` (the pinned image, which logs `MediaMTX v1.21.0`). 61 paths were added through the control API, then `docker restart` ran, and afterwards `/v3/config/paths/list` and `/v3/paths/list` both had `itemCount` 0. |
| 2 | `AddPathAsync` is called only from the provision handler and from the boot reconciler | **Holds** | `grep AddPathAsync src` finds two callers: `ProvisionStreamCommandHandler.cs:83` and `MediaMtxReconciler.cs:240`. |
| 3 | The boot reconciler runs once | **Holds** | `MediaMtxReconciler.StartAsync` registers one deferred pass on `ApplicationStarted` (`:68-73`). Nothing calls `ReconcileOnceAsync` again. The AppHost comment says so in as many words: "reconciles paths on startup" (`AppHost.cs:168-169`). |
| 4 | The periodic sweep skips any path MediaMTX does not list | **Holds** | `MediaMtxSourceRepair.cs:47-51`: `if (!observed.TryGetValue(path, out var observedSource) \|\| …) continue;`. Spec 378 §4 lists "making orphan removal or re-add periodic" as a non-goal, and FR-005 says "the pass never adds or removes a path". It is pinned by `MediaMtxSourceRepairTests.Paths_the_pass_does_not_own_are_not_touched` (`:118-134`, which asserts `Added.ShouldBeEmpty()`) and by `MediaMtxSourceRepairAdversarialTests.A_stream_provisioned_after_the_mediamtx_read_is_left_to_the_add_path`. |
| 5 | Nothing else re-adds the paths: no health probe, no retry | **Holds** | `StreamHealthWatcher` reads the runtime list every 2 s and turns an absent path into `"path not registered"` (`StreamHealthWatcher.cs:146-148`). That becomes Degraded and, after 5 minutes, Offline (`:41`). It only reports and never writes to MediaMTX. A provisioning retry is the outbox redelivering `CameraRegisteredV1`, which never re-fires for a camera that already exists. |
| 6 | Walls stay black until StreamDistribution restarts | **Holds, with one refinement** | Restarting StreamDistribution re-runs the boot pass, which re-adds. Tiles do not give up: a WHEP 404 maps to kind `network` (`WhepClient.ts:288`), which is not a refusal (`useWhepSession.ts:78-80`), so the tile retries with backoff capped at 15 s (`:60`). **Once a path exists again, a wall recovers on its own, without a reload.** So the defect is entirely on the server side. |
| 7 | The same applies to a provision or repoint whose MediaMTX call was dead-lettered | **Half holds** | A dead-lettered **provision** leaves a saved row with no path (spec 309 saves first). Only a StreamDistribution restart fixes that today, and this spec fixes it. A dead-lettered **repoint** is already repaired by spec 378's sweep. |
| 8 | (Adversary, revision 2) A path can be configured but not running, so `add/` answers "exists" for ever while the camera stays dark | **Does not occur on the pinned image** | **Observed 2026-12-10** on the same probe. 60 out of 60 `add/` calls were in the runtime list on the very next request (`/v3/paths/get` 200), and so were 30 out of 30 source `patch/` calls. Paths with `sourceOnDemand: true` and with `source: publisher` were listed at runtime too. The configured and runtime `itemCount` were equal (61/61). A second `add/` answers `400 {"error":"path already exists"}`, and an `RTSP://` source answers `400 invalid source`. See D2. |
| N1 | (Notes) The boot pass's per-path catch filters only `HttpRequestException`, so one Polly timeout aborts it | **Holds by reading** | `MediaMtxReconciler.cs:210` and `:244`. **Out of scope**: see §4. This spec bounds the re-add consequence to one interval. |
| N2 | (Notes) The boot pass reads the database before MediaMTX, so a concurrent provision's fresh path can be removed as an orphan | **Holds by reading** | `MediaMtxReconciler.cs:146-161`. **Out of scope**: see §4. This spec bounds the consequence to one interval, because the next sweep re-adds the path. |

**Verdict.** Every premise of the issue holds (rows 1 to 7). A MediaMTX restart, an OOM kill, a reschedule or an upgrade while
StreamDistribution stays up leaves every camera dark until someone restarts StreamDistribution.

## 2. User stories

### US1 (P1): A path MediaMTX has lost comes back within one sweep

As an operator watching a wall, when MediaMTX restarts and forgets every path while StreamDistribution
keeps running, I want each live camera's path to exist again within one sweep interval, so that the
tiles reconnect on their own and nobody has to restart a service to get the picture back.

**Independent end-to-end test.** On the dev stack (`aspire run`), register a camera at
`rtsp://fixture-video:8554/loop` and confirm its tile is live on a wall. Restart the `mediamtx`
resource with the dashboard's or the Aspire MCP's restart command. StreamDistribution keeps running,
which is the failure condition. Then observe:

1. Within one sweep interval of `mediamtx` turning healthy, stream-distribution logs
   `Reconciler re-added missing MediaMTX path cam-… -> rtsp://fixture-video:8554`.
2. `GET /v3/config/paths/get/cam-…` answers 200 with the persisted source.
3. The health watcher reports the stream Healthy.
4. The tile shows video again without a reload.

Record t0 (`mediamtx` healthy), t1 (the re-added line) and t2 (the tile live).

```gherkin
Feature: The sweep re-adds a MediaMTX path that MediaMTX has lost

  Background:
    Given StreamDistribution is running and the sweep has passed ApplicationStarted
    And the sweep interval is the production default of 10 s

  Scenario: Happy path. MediaMTX restarted and lost every path
    Given three live streams whose persisted sources are "rtsp://10.0.8.1/h264", "rtsp://10.0.8.2/h264" and "rtsp://10.0.8.3/h264"
    And MediaMTX reports none of their paths
    When the next sweep runs
    Then each path is added with exactly its persisted source, one add at a time
    And one Information line "Reconciler re-added missing MediaMTX path cam-… -> rtsp://10.0.8.N." is logged per path

  Scenario: Happy path. One path lost, for example a dead-lettered provision
    Given two live streams, one of whose paths MediaMTX reports and one it does not
    When the next sweep runs
    Then only the missing path is added
    And the reported path receives no add, patch or delete from this pass

  Scenario: Converged. Nothing is missing
    Given every live stream's path is reported by MediaMTX
    When two consecutive sweeps run
    Then no add is sent

  Scenario: Conflict. The stream is retired after the sweep read the database
    Given the sweep has read MediaMTX (path absent) and then the database (stream live)
    And a retire then commits and removes the path before the sweep's add lands
    When the sweep's add completes
    Then the sweep re-reads the stream, finds it retired, and deletes the path it just added
    And the pass continues with the next missing path
    And the pass leaves no live path behind a retired stream

  Scenario: Conflict. The stream is provisioned concurrently
    Given a stream's row is saved and its provisioning add/ is in flight while the sweep runs
    When both the provisioning add and the sweep's add complete, in either order
    Then MediaMTX holds exactly one path for it, with the persisted source
    And neither caller fails, because add/ is idempotent on the path name (spec 309)

  Scenario: Conflict. A repoint commits between the sweep's database read and its add
    Given the sweep re-adds a path with source "A"
    And a repoint committed "B" after the sweep read the database
    Then the sweep keeps the path, sends no PATCH and does not delete it
    When the next sweep runs
    Then the source repair points the path at "B" (spec 378, at most one interval)

  Scenario: Bad request. MediaMTX refuses the add
    Given MediaMTX answers 400 to the add for one missing path because it cannot use the source
    When consecutive sweeps run within ten minutes
    Then the first sends the add and logs a Warning naming the path, with the exception
    And the following ones send nothing for that path and log nothing for it
    And the other missing paths are still added, and the pass does not end early
    When ten minutes have passed since the refusal, or the stream's source has changed
    Then the next sweep sends the add again

  Scenario: Abuse. A caller registers many cameras whose source MediaMTX refuses
    Given 200 live streams whose sources MediaMTX answers with 400
    When the sweep runs every 10 s for ten minutes
    Then each refused path costs one add and one confirming GET in those ten minutes, not one per tick
    And the shared api budget of the authorize hook stays available to every other caller

  Scenario: Failure. An add fails for a reason that is not about the path
    Given three missing paths
    And the first add fails with 401, 403, 429, a 5xx, a transport error, a timeout, an open circuit breaker or any other exception that is not a 400
    When the sweep runs
    Then the pass ends at that failure, and the remaining paths are not attempted in this tick
    And no per-path line is logged for it
    And the sweep logs its existing throttled pass failure, and the next tick starts over

  Scenario: Failure. The re-read after an add fails
    Given the sweep added a missing path
    And reading that stream back from the database then fails
    When the pass handles the failure
    Then it deletes the path it just added, because the stream cannot be confirmed live
    And the pass ends, and the next tick adds the path again if the stream is live

  Scenario: Failure. Taking an add back fails
    Given the sweep added a path and then had to take it back (the stream was retired, or could not be confirmed live)
    And the delete failed
    When the next sweep runs
    Then before it reads MediaMTX it re-reads that stream and, if the stream is not live, deletes the path again
    And it keeps doing so on every tick until the delete succeeds or the stream is live again
    And while that delete keeps failing the pass ends there, and the sweep logs its throttled pass failure

  Scenario: Failure. MediaMTX's path list cannot be read to its end
    Given the runtime path list throws, for example because a page has no items array or the read missed its deadline
    When the sweep runs
    Then no path is added in that tick, and the database is not listed for the re-add
    And the source repair, which runs first, has already run in that tick
    And the sweep logs its existing throttled pass failure and retries on the next tick

  Scenario: Scope. What the pass does not touch
    Given a canonical path with no database row, a retired stream with no path, and a non-canonical path
    When the sweep runs
    Then nothing is removed, nothing is patched by this pass, and the retired stream's path is not added

  Scenario: Auth. The re-add authorizes like every other gateway call
    When the host starts
    Then no re-add call is made before ApplicationStarted (ADR-0171)
    And every re-add call goes through the existing MediaMTX client and its Basic credential, with no new client or credential

  Scenario: Integration lane. Spec 099's outage technique stays valid
    Given the integration lane parks the sweep at the largest PeriodicTimer interval
    When a test deletes a MediaMTX path on purpose to provoke an outage
    Then nothing re-adds it under the test
```

There is no other story. Re-add is the only behaviour this issue's title names, and it can be built
and observed end to end alone.

## 3. Functional requirements

- **FR-001** On every sweep tick, **after** the existing source repair, a re-add pass reads
  MediaMTX's **runtime** path list (`IRtspGateway.GetAllPathsHealthAsync`, using only its keys) and
  **then** the database's non-retired streams (`IStreamSourceSnapshot.ListLiveSourcesAsync`). For each
  live stream whose path the list does not contain, it calls `AddPathAsync(path, persistedSource.Value)`.
  It makes one add at a time, in the order the snapshot returns the streams, and reads each list once
  per pass.
- **FR-002** Absence is acted on only when it comes from a list read to its end. The runtime read
  throws rather than return part of the list (`IRtspGateway.cs:69-74`). When **any** exception comes
  out of it, the pass adds nothing, does not list the database, and the exception reaches the sweep's existing throttled failure handling
  (`SourceRepairSweepFailed` / `SourceRepairSweepStillFailing`).
- **FR-003** **An add is kept only when the stream is confirmed live afterwards.** After each add
  returns, the pass re-reads that stream's committed source (`ReadCommittedSourceAsync`) exactly once.
  There is one re-read per added path, and the pass never loops.
  - **Some**: the add is kept, logged and counted. A source that moved since the database read is
    kept too (FR-004).
  - **None**, because the stream was retired or is gone: the pass deletes the path it just added
    (`RemovePathAsync`) and continues. This applies spec 318's rule that an add yields to a concurrent
    retirement.
  - **The re-read throws** anything except a cancellation of the caller's token: the pass deletes the
    path it just added, then **ends** by rethrowing the re-read's exception (D3).
  - **The caller's token is cancelled during the re-read**: the cancellation propagates and nothing is
    deleted. The process is stopping, and the next boot pass removes any orphan.
- **FR-004** The pass writes only the database's value. It never sends a PATCH and never writes a
  value it read from MediaMTX. A source that changes after the database read is left to the source
  repair on the next tick (spec 378).
- **FR-005** The pass deletes a path in two cases only:
  - straight after its own add, when the re-read says the stream is not live or cannot say (FR-003);
  - when retrying such a delete that failed (FR-011).

  In the first case the add may have found the path already there: another writer can have created
  it a moment earlier, and the add cannot tell (D4). §6 records the residue (D7). Orphan removal stays
  the boot pass's job (see §4 and #3329).
- **FR-006** **An add can fail in two ways (D1).**
  - A **refusal** is an `HttpRequestException` with `StatusCode` 400 from `AddPathAsync`: MediaMTX
    rejected this path's configuration. The gateway already turns "path already exists" into success
    (`MediaMtxRtspGateway.cs:77-85`), so a 400 that reaches the pass is about this path's source. A
    refusal is logged with the path as a Warning with the exception, and the pass **continues**.
  - **A refused (path, source) is not tried again for ten minutes** (monotonic clock), unless the
    stream's committed source changes (D5). Within that window the pass sends nothing for the path
    and logs nothing for it. When the window ends, the next pass tries once; a second refusal logs a
    Warning again and opens a new window. So each refused path costs at most one add, one confirming
    GET and one Warning per ten minutes.
  - **Any other exception from `AddPathAsync` ends the pass.** The pass rethrows it, the paths not yet
    attempted wait for the next tick, and nothing is logged per path for it. This covers 401 and 403
    (MediaMTX reports the hook's 429 as a flat 401), 408, 429, 5xx, a transport error with no status,
    a timeout, an open circuit breaker and anything unclassified. Its logging is the sweep's existing
    per-outcome throttle.
  - A failed compensating delete after a `None` is logged, the path is kept for retry (FR-011), and the
    pass continues (plan §5, row 5).
- **FR-007** Every new log line that names a source renders it with `UrlRedaction.ToOrigin` (spec 373).
  A successful re-add reuses the existing `ReconcilerReaddedMissingPath` line. No log line carries a
  full URL, a path segment or a query.
- **FR-008** The re-add runs inside the existing `MediaMtxSourceRepairSweep`, on its existing
  `MediaMtxSourceRepair:Interval`. It needs no new hosted service, option, DI registration or AppHost
  change. The integration lane's existing parking of that interval
  (`IntegrationLaneOverrides.cs:87-101`) therefore parks the re-add too. The sweep's existing
  `catch (Exception) when (!stoppingToken.IsCancellationRequested)` is what turns an ended pass into
  one throttled Warning, not a stopped loop.
- **FR-009** The following do not change:
  - `MediaMtxReconciler` (the boot pass). C7 passes **unmodified**.
  - `MediaMtxSourceRepair` and every test that pins it.
  - `IRtspGateway` and `MediaMtxRtspGateway`.
  - `Shared.Contracts`, any other context, the HTTP client, the credential and the resilience setup.
- **FR-010** **Refusal state and the count.**
  - The refusal state is one entry per path: the refused source and when it was refused (D8).
  - It is pruned only when a pass **completes**. A pass that ends early (FR-003, FR-006 or FR-011)
    leaves it as it was, so an early end neither shortens nor drops a refusal's window.
  - On completion, a path that was neither refused nor skipped in that pass leaves the state: it was
    added, found present, or left the database.
  - `ReaddAsync` returns the number of paths that were absent from this pass's runtime read and whose
    add the pass kept under FR-003 (D4).
  - Both the refusal state and the pending take-backs (FR-011) live in the sweep's one instance of the
    pass, so they persist from tick to tick. A pass built per tick would lose both.
- **FR-011** **A failed take-back is retried (D6).**
  - A path whose take-back delete failed (FR-003, either case) is kept as **pending**.
  - Each pass starts, before it reads MediaMTX, by working through the pending paths. For each it
    re-reads the stream once:
    - **Some**: the stream is live again, so the path is wanted. It leaves the pending set and nothing
      is deleted.
    - **None**: the path is deleted. On success it leaves the pending set, with an Information line.
  - Any exception from that re-read or that delete, except a cancellation of the caller's token,
    **ends the pass**. The path stays pending. A delete has no failure that is about one path: the
    gateway treats 404 as success, and every other answer is an auth, rate, server or transport fault
    that would fail the adds after it too (D1's reasoning).
  - Pending paths are never pruned by time. They leave only through one of the two outcomes above.

## 4. Non-goals

- **Making orphan removal periodic**, and **folding the boot pass and the sweep into one pass**. Both
  are #3329, which is tech-debt and explicitly "needs a decision". Periodic deletion is destructive and
  needs its own race analysis. This spec deletes only what it added itself.
- **The boot pass's two defects** from the issue's Notes (N1 and N2 in §1). This spec does not fix
  them, but it bounds their *re-add* consequences: a path the boot pass failed to add, or wrongly
  removed, is back after one interval. Their *orphan* consequence, an orphan left in place when an
  aborted pass never removes it, remains. The orchestrator should file them separately or note them
  on #3329.
- **The same stop rule (D1) for the source repair.** The repair continues per path today. It only
  touches *diverged* paths, which are none in steady state. The re-add touches every path after a
  restart, and that is why only the re-add needs the rule.
- **The WHEP hook admitting a Retired stream** (`AuthorizeWhepCommandHandler.cs:136` refuses only
  Offline). This is the root cause that makes a leftover path watchable. Changing who may watch is an
  authorization decision, so it needs an ADR. The security reviewer files it separately, and this spec
  only shortens how long a leftover path can exist (D6).
- **Case-insensitive scheme acceptance.** `RtspUrl.From` (CameraCatalog `RtspUrl.cs:96`) and
  `StreamSourceUrl` (`StreamSourceUrl.cs:103`) accept `RTSP://`, which MediaMTX refuses. This is
  pre-existing, and the security reviewer files it separately. D5 bounds what such a source costs the
  sweep, whatever the cause of the refusal.
- **Telling a created path from one that already existed.** That needs `AddPathAsync` to change, which
  is a change to the domain port (D4, D7). It is the owner's call, and this spec does not make it.
  #3360 tracks it.
- **Detecting a MediaMTX restart as an event** (§5, alternative b).
- **Shortening the sweep interval.** That is spec 378's value, and it also governs the repair.
- **SFU failover.** Founding decision 012's "failover under 5 s" (constitution §Availability,
  "StreamKeeper failover ≤ 5 s") concerns a sharded SFU that is not built (#1974). This spec does not
  discharge it and does not claim to.
- **#3314** (CameraRegisteredV1 / CameraAddressChangedV1 ordering). This spec softens its outcome,
  because a missing path is re-added, and fixes nothing about the ordering.

## 5. Decisions and judgement calls

- **[ASSUMPTION — OWNER DECISION INFERRED] Re-add becomes periodic.** The issue says "Spec 378 lists
  re-add in the sweep as a non-goal, so this needs an owner decision." Spec 378 §4 set that as a
  scope boundary for its own change. No ADR or owner ruling records that re-add must stay at startup
  only. The issue's author filed it with this fix suggested in the body and labelled it `agent:ready`
  fourteen minutes later (issue timeline, 2026-12-10 06:32 → 06:46). This spec reads that label as
  the decision, **for the re-add half only**. It does not read the label as covering the parenthetical
  "(and orphan-removal)", because that deletes paths and #3329 still asks for a decision on it.
  Reversing this spec means removing one call from the sweep.

- **D1 (revision 2). The pass ends at the first failure that is not a refusal.**
  - **Why.** The first revision tried every missing path whatever failed. Re-adding after a restart
    means about 250 adds in one tick, and a failure that is not about one path (the hook's ceiling,
    reported as 401; a 5xx; a broken connection) fails every one of them the same way. A transient
    failure (5xx, 408, 429, transport, timeout) is attempted up to four times per add, because
    `RetryEveryMethod` (`StreamDistributionInfrastructureModule.cs:103`) opts `POST` back in. All of
    them feed the one circuit breaker per MediaMTX authority (`ServiceDefaults/Extensions.cs:43-58`)
    that the health watcher, provisioning and retire share, so a burst of them opens it for those
    callers too. The 401 case is not retried and does not open the breaker, but it still fails 250
    times. At the resilience handler's 30 s total per call, a pass could run for hours, holding the
    next repair tick back. And it would log 250 Warnings with stack traces every ten minutes.
  - **Bound now.** Per tick, at most one failing add (with the handler's own retries for that one call)
    beyond the successful ones. That failure is logged by the sweep's existing per-outcome throttle,
    once per ten minutes. The paths not reached are attempted from the start on the next tick, and
    paths already re-added are present by then and skipped. So progress is kept.
  - **Rejected alternatives.**
    - *A per-pass failure budget*: N failures still multiply retries and breaker pressure, and N is a
      number nobody can justify.
    - *A per-pass time budget*: it still sends every failing call that fits in the budget.
    - *Ending at the first failure of any kind*: one source MediaMTX refuses permanently would then
      starve, on every tick, whichever paths the live list (which has no `ORDER BY`) happens to put
      after it.
  - **Accepted residue.** Many refusals in one pass each cost two calls (the 400 and the gateway's
    confirming GET). The `api` partition overflows only above roughly 150 refused paths per tick. That
    means this MediaMTX rejects the persisted sources wholesale, which provisioning would hit the same
    way. It is recorded, not guarded.

- **D2 (revision 2). "Configured but not running" does not occur on the pinned image, so no detection
  code.** The probe (§1 row 8) found no window at all between `add/` and the runtime list, including
  for on-demand and publisher paths. The only way the pass reads a present path as absent is offset
  pagination shifting under a concurrent removal (`StreamHealthWatcher.cs:136-138`). That gives a
  one-off spurious add, which the gateway answers as "already registered", and not a loop. Detection
  code (a second runtime read after the burst) would therefore be dead code on this image. Instead, a
  **green integration characterisation** of the pinned MediaMTX pins the behaviour, so an image bump
  that changes it fails a test rather than a wall (tasks T043). `ContainerImagePinTests` already makes
  any bump an explicit diff.

- **D3 (revision 2). A failed re-read takes the add back and ends the pass.** The first revision logged
  it as a per-path failure and kept the add. A retire racing that failure then left a retired camera's
  path live until the next restart (ADR-0161), and the Warning ("the next sweep retries") was untrue,
  because a retired stream is never looked at again.
  - **What it costs.** Usually nothing a live stream had before this pass: its path was missing a
    moment ago, and the next tick adds it again once the database answers. **Revision 3 correction
    (B2):** there is one exception. The add may have found the path already there, either because a
    concurrent provision created it or because a pagination skip hid a present path. Then the
    take-back deletes a path someone else made, and viewers who were watching lose the picture until
    the next tick re-adds it. §6 records this residue (D7).
  - **Why the pass ends.** The re-read is a database call. The list read moments earlier succeeded, so
    a failure now is not about one path.
  - **If the delete also fails,** the path is kept pending and retried at the start of every pass
    (D6, FR-011). The Warning says so.

- **D4 (revision 2). "Re-added" is defined, not changed.** The pass cannot tell an add that created
  the path from one that found it already there: `AddPathAsync` returns nothing either way, by design
  (spec 309).
  - **The definition.** The count and the Information line mean "this path was absent from this pass's
    runtime read, and after the pass's add it is present and its stream is live". Both cases satisfy
    it.
  - **Why that suffices.** With D2 there is no loop, and the gateway's own Information line
    (`MediaMTX path … was already registered; treating add as success`) already marks the "found
    there" case in the log.
  - **Rejected.** Making `AddPathAsync` return an outcome would change the domain port and every
    implementation of it (the gateway and more than a dozen test doubles), for a count no caller
    reads: the sweep ignores it. If an owner wants the distinction, that is the change to ask for.

- **D5 (revision 3, security S1). A refused (path, source) waits ten minutes, or until its source
  changes.**
  - **Why.** Two validators accept a source that MediaMTX refuses: `RTSP://` in upper case (§4). So a
    caller with camera-create in one fab can register about 160 such cameras. Under revision 2 each
    one cost two control calls on every tick (the add's 400 and the gateway's confirming GET). Every
    control call authorizes through StreamDistribution's hook, and all of them share one `api` budget
    of 2,000 a minute (`Api/Program.cs:42-44`). 160 × 2 × 6 ticks is 1,920 a minute, on top of about
    126 a minute of normal traffic. Once that budget is spent, MediaMTX answers **every** control
    call for **every** fab with 401: provisions, repoints, retires and the health watcher. One fab
    could take down the control plane of all of them. The re-add is what made that a per-tick cost,
    so the bound belongs here.
  - **Bound now.** At most one add and one GET per refused path per ten minutes. 160 such paths cost
    32 calls a minute, and even 2,000 cost 400.
  - **Why keyed on the source too.** A repoint or a fix of the camera's address is retried on the very
    next pass, so an operator who corrects a source does not wait ten minutes.
  - **What it costs.** A source MediaMTX starts accepting without the source changing (for example
    after an image bump) is found within ten minutes instead of within one tick. Such a stream was
    never live, because its provisioning add was refused the same way. A restart of StreamDistribution
    clears the state.
  - **Why ten minutes.** It is the repeat interval spec 388 already uses for the same refusal's
    Warning, so the Warning and the retry now coincide: each retry that is refused again warns once.
  - **Rejected.** A global cap on refusals per pass: it still lets one fab's refusals use up another
    fab's share of the pass.

- **D6 (revision 3, security S2). A failed take-back stays pending and is retried first in every
  pass.**
  - **Why.** Under revision 2 a take-back whose delete failed was never retried. For a retired stream,
    nothing else would ever remove that path:
    - the retire handler had already finished on its own delete's 404;
    - the sweep reads only live rows;
    - the boot pass runs only at a restart.

    The WHEP hook admits a Retired stream (§4), so any holder of `sse.streams.read` in that fab could
    keep watching a retired camera until the next restart (ADR-0161).
  - **Bound now.** The path is retried every tick until it is gone. While the delete keeps failing,
    the cause is systemic (FR-011), and the sweep's throttled Warning reports it.
  - **Why first, and why a failure ends the pass.** Removing an exposure comes before restoring a
    picture. A delete that fails would fail the adds after it the same way.
  - **The residue.** `RetryPendingTakeBacksAsync` has no per-path catch
    (`MediaMtxMissingPathReadd.cs:54-64`). A delete that throws on every pass therefore ends every
    pass before the re-adds. The repair half, which runs before it, is unaffected. No per-path trigger
    is known: a 404 counts as success, and the control API's auth checks a password, not the path.
    This is recorded, not guarded. An optional future fix is a per-path catch that keeps the path
    pending.
  - **A second residue (§6, Risk 5).** The retry runs only after the repair returns, so one unreadable
    row, which fails the repair first, holds every pending take-back back for as long as it stays.
  - **Rejected.** Retrying only at the next restart, which is what revision 2 did. Leaving the retry to
    the boot pass's orphan removal, which is #3329.

- **D7 (revision 3, B2). A take-back can delete a path the add did not create: residue, not a port
  change.**
  - **When.** This needs two faults at once: the add found the path already there (a concurrent
    provision, or a pagination skip), **and** the re-read then failed or answered `None`.
    - Under `None`, deleting is right whoever created the path, because the stream is retired
      (spec 318).
    - Under a failed re-read, a live stream's path can go. The picture is back within one interval
      plus the tile's backoff (≤ 10 s + 15 s).
  - **Rejected.**
    - Changing `AddPathAsync` to report "created" or "already existed": that is a domain-port change
      and the owner's call (§4). #3360 tracks it.
    - Deferring the unconfirmed take-back to the pending set (D6): that leaves a retired camera
      watchable for as long as the database keeps failing. ADR-0161 ranks that exposure above a
      viewer's brief gap.

- **D8 (revision 3, B4 and B5). Refusal state is a source and a timestamp, and refusal Warnings are
  per path.**
  - **The state.** `WarningRepeatGate<ReaddFailure>` is replaced with one
    `(refused source, refused-at timestamp)` entry per path. Only a 400 ever reached the gate, so its
    outcome never varied, which is speculative generality (ADR-0036). D5 needs the source in the key
    anyway.
  - **The log lines.** Revision 2's Debug repeat line can no longer fire: within the window there is no
    attempt, so it is removed. The Warning text changes to say when the retry happens.
  - **Log volume under a wholesale refusal (B5), accepted.** Take an image bump, or a source format
    every camera uses, that MediaMTX now rejects. 250 refused paths then give 250 Warnings with their
    exception once every ten minutes, about 25 a minute, and 50 control calls a minute. The lines are
    kept per path because each one names a camera somebody has to fix, and it is the same per-path
    rule spec 388 applies to the repair. A summary line would hide which cameras are affected.

- **Presence comes from the runtime list, not the configured-sources list the repair already reads.**
  The configured read **returns a partial list** when it cannot finish: a page cap, an unreadable
  `pageCount`, or a page without `items` (spec 418; `MediaMtxRtspGateway.PageReading.cs:226-256`).
  Read as "absent", a partial list re-adds every path past the cut on every tick. At 250 cameras, a
  page 0 with no `items` would cost about 500 control-API calls per tick (each spurious add/ answers
  400 and is confirmed by a GET), roughly 3,000 a minute against the `api` partition's 2,000 a minute
  (`Program.cs:41-44`). The health sweep and every real provision would then be refused. The runtime
  read throws instead, which is exactly the property an absence decision needs, and the health
  watcher already relies on it. The cost is one more list call per 100 paths per tick, which is 18 a
  minute at the 250-camera target.
- **Repair first, then re-add, in the same tick.** The runtime read fails in more situations than the
  configured read. Running it first would let a malformed MediaMTX answer stop spec 378's repair,
  which works today. In this order the repair's behaviour is exactly as it is now, and the re-add is
  purely additive. The cost: a repoint that races a re-add is corrected one tick later, which is
  within spec 378's accepted bound. Revision 2 pins this order with a green integration guard
  (tasks T042).
- **Inside the existing sweep, not a sibling hosted service.** A sibling would need a second timer, a
  second failure gate, a new registration (which means an edited characterisation line) and a new
  lane override. Inside the sweep it inherits all four.
- **Alternatives rejected.**
  - (a) **Re-add in `StreamHealthWatcher`**, which already sees absences every 2 s. That puts writes
    into a reporter. The watcher also runs ungated in every lane, so it would heal the absences spec
    099's tests and `AspireFixture.ResetMediaMtxAsync` create on purpose.
  - (b) **Detect a restart as an event** (a `/v3/info` start time, or a list that suddenly empties).
    That is edge-triggered: it misses a single lost path or a dead-lettered provision, and it fails
    silently if the edge is missed. A level-triggered comparison heals every cause.
  - (c) **Re-run the whole boot pass periodically.** That makes orphan removal periodic too, together
    with its database-first ordering (N2). A concurrent provision's fresh path would then be at risk
    on every tick, not only at boot. It would also break C7's pinned lifecycle.
  - (d) **Make MediaMTX persist its paths**, by generating `mediamtx.yml` from the database. That
    moves the durable source of truth out of StreamDistribution, which the AppHost comment records as
    the owner, and it needs a file-write path into a container. It would be an ADR, not a fix.
- **[ASSUMPTION] No real MediaMTX restart in the automated test.** The integration test removes every
  path through the control API (`AspireFixture.ResetMediaMtxAsync`). That produces exactly the state a
  restart leaves behind, a running MediaMTX holding no `cam-` paths, without restarting a container
  that the whole shard shares. The real restart, and the recovery figure, are phase 5's job (plan §8).

## 6. Edge cases and accepted risks (with their bound)

| Case | Outcome |
|---|---|
| Offset pagination can skip a present path when another path is removed between page reads (`StreamHealthWatcher.cs:136-138`) | A spurious add. `add/` answers 400, the gateway's GET confirms the path exists, and nothing changes. It costs two calls, never a duplicate and never a changed source (`MediaMtxRtspGateway.cs:71-85`). |
| A path configured but not running (adversary risk 2) | Revision 1 called this transient without evidence. On the pinned image it was **not observed at all** (§1 row 8; D2). The only no-op add left is the pagination row above, or a concurrent provision, and each happens once, not every tick. T043 pins the image's behaviour. |
| A source MediaMTX keeps refusing, for example `RTSP://` (observed: `400 invalid source`) | Revision 3 (D5): one add, one GET and one Warning per ten minutes for that stream, or at once when its source changes. The pass continues. Such a stream was never live, because provisioning's add failed the same way. |
| **S1, decided (D5).** Many refused cameras registered on purpose to spend the shared `api` budget | At most 2 calls per refused path per ten minutes. 160 paths cost 32 a minute, not 1,920. |
| **Source flip, accepted (D5).** A caller changes a refused camera's source again and again, because a source change ends the refusal window | Each flip costs the sweep at most one add and one confirming GET. The flip already costs the caller a repoint PATCH (`RepointStreamCommandHandler.cs:63`), and the caller's requests are capped at 100 a minute per source IP at the gateway (`GatewayHost.cs:78`). So the sweep adds at most about twice the caller's own traffic. Bounded, and accepted. |
| **B5, accepted (D8).** MediaMTX refuses every source at once (an image bump, a format) | 250 Warnings with their exception per ten minutes, and 50 control calls a minute. |
| A systemic add failure (401/5xx/transport/timeout/open breaker) during a burst (adversary risk 1) | The pass ends at the first one (D1). The rest wait one tick. The sweep logs one Warning per outcome per ten minutes. |
| A burst after a restart: N adds, one after another, in one tick | 250 adds plus about 6 list pages at the target, well inside the `api` partition. Past about 1,800 cameras, one tick would exceed it. That is far past the target and recorded, not guarded. |
| A retried add (RetryEveryMethod) lands after FR-003's compensating delete | The path is an orphan until the next boot pass. This is the same exposure provisioning already has (spec 318). Periodic orphan removal (#3329) would close it. |
| **Risk 5, accepted.** One database row whose path or source no longer passes its value object makes the whole live-stream read throw (`StreamConfiguration.cs:60,67`) | The tick fails and nothing is re-added. This is not new: the boot pass and the repair do the same read, and the repair throws first because it runs earlier in the same tick. Row-level tolerance for all three readers is a follow-up (tasks.md), not part of this fix. **It also stops the pending take-backs (D6).** Their retry runs only after `repair.RepairAsync` returns (`MediaMtxSourceRepairSweep.cs:71-72`), and the repair's `ListLiveSourcesAsync` throws first. So while the row stays bad, no pending take-back is retried, although the per-path `ReadCommittedSourceAsync` each one needs would have succeeded. A retired camera whose take-back failed then stays WHEP-watchable by holders of `sse.streams.read` in its fab. This needs two faults, a failed take-back and an unreadable row, and no attacker can write such a row, because every write goes through `From`. Moving the retry ahead of the repair would change the order T042 pins, so that is the owner's call. Residue, not a defect. |
| **Risk 6, decided (D3).** A failed re-read coinciding with a retire | The add is taken back. If that delete also fails, the path is retried at the start of every pass (D6). |
| **S2, decided (D6).** A take-back delete fails, for a retired stream or an unconfirmed one | The path stays pending. Every pass retries it first: it is deleted if the stream is not live, and dropped from the pending set if the stream is live again. While the delete fails, each pass ends there. |
| **D6 residue, accepted.** A pending take-back whose delete throws on every pass, for that path alone | `RetryPendingTakeBacksAsync` has no per-path catch (`MediaMtxMissingPathReadd.cs:54-64`), so every pass ends before the re-adds, though the repair still runs. No per-path trigger is known: a 404 counts as success, and the control API's auth checks a password, not the path. An optional future fix is a per-path catch that keeps the path pending. |
| **B2, accepted (D7, #3360).** A take-back after an add that found the path already there | Under `None` this is correct. Under a failed re-read, a live stream's viewers lose the picture for up to one interval plus the tile's backoff. It needs a concurrent provision or a pagination skip at the same moment as a database failure. |
| **Risk 7, accepted.** The first sweep tick, one interval after `ApplicationStarted`, overlaps a slow boot pass | Both write the database's value through an idempotent `add/`. The boot pass's orphan removal reads the database first (N2), so it can remove a path the sweep just added for a stream provisioned after that read, and the next tick re-adds it. This converges within one interval. No test is added, because the outcome is the same as either pass alone. |
| **Risk 8, decided (D4).** The count and the Information line include an add that found the path already there | Defined as correct: the path was absent from this pass's read and is now present with a live stream. With D2 this happens once per race, never in a loop. |
| Two replicas | Both re-add, and add/ is idempotent. ADR-0153 forbids replicas anyway. |

## 7. Acceptance

1. Every new-behaviour scenario in §2 has a test, and each was observed red first. The
   integration-level red is an assertion failure on unchanged production code. Each revision-2
   decision fact names the revision-1 behaviour it rejects (tasks.md, Phase 1c gate).
2. `MediaMtxReconcilerPassCharacterisationTests` (C7) passes with **nothing** edited.
3. Every existing `MediaMtxSourceRepair*`, `MediaMtxReconciler*` and `StreamHealthWatcher*` test
   passes with **no assertion edited**. The only permitted edit is to two test doubles: plan §7 names
   both and says why. Spec 504's own never-green tests are rewritten only as tasks.md Phase 1c says.
4. `StreamHealthTransitionTests` and `UnresolvedFabAuditRowIntegrationTests` pass unmodified, which
   shows the integration-lane parking still holds.
5. The revision-2 guards are green on unchanged code and stay green after the fix: the repair runs
   first, and a runtime-list failure does not stop it (T042); the pinned MediaMTX runs every
   configured path at once (T043).
6. **Revision 3.** Every D5 and D6 fact was observed red against `9db42115` and is green after the
   revision-3 fix. That includes the real-sweep fact that a refused re-add is tried once and warned
   once across at least four ticks (B1). Spec 504's own tests that pinned revision 2's refusal
   behaviour are rewritten only as tasks.md Phase 1d says. Each rewrite is red against `9db42115`,
   because the behaviour moves on purpose. No other test changes.
7. Phase 5 has restarted a real `mediamtx` under a running StreamDistribution and recorded t0, t1 and
   t2 (§2) twice, and has observed D1 once with `mediamtx` stopped (plan §8).
8. `security-reviewer` has reviewed the change, because it touches the path lifecycle and ADR-0161's
   orphan window.

## 8. Revision 2 deltas

| Where | Revision 1 | Revision 2 |
|---|---|---|
| FR-003 | `None` → delete; a failed re-read was a per-path failure and the add was kept | The add is kept only on `Some`. A failed re-read deletes the add and ends the pass (D3). |
| FR-006 | Every per-path failure was caught, the pass continued, and the Warning was throttled | Only a 400 refusal is per path. Every other add failure ends the pass (D1). |
| FR-010 | none | The throttle is pruned only on a completed pass; the count is defined (D4). |
| §1 | Row 1 read only | Row 1 observed; row 8 added (D2). |
| §6 | Assumed a configured-not-running window was transient | Observed absent (D2). Risks 5 and 7 accepted, 6 decided. |
| Logging | Four new messages plus the reused success line | Six new (plan §5): an "unconfirmed" take-back pair is added. The refusal pair keeps its text but now fires only for a 400. The retired take-back Warning was already true and is unchanged; a failed re-read no longer claims "the next sweep retries" for a path whose stream may be retired. |

## 9. Revision 3 deltas (phase 6 findings on `9db42115`)

| Finding | Decision | Where |
|---|---|---|
| S1: refusals a caller can manufacture spend the shared `api` budget | A refused (path, source) waits ten minutes, or until its source changes | D5, FR-006, §2 "Abuse" |
| S2: a failed take-back is never retried | Pending take-backs are retried first in every pass; a failure ends the pass | D6, FR-011, §2 |
| B1: nothing pins that refusal state survives across ticks | A real-sweep fact: one add and one Warning over at least four ticks | FR-010, tasks T090 |
| B2: a take-back can delete a path the add did not create | Residue; the port change is the owner's call. D3's "costs nothing" is corrected | D3, D7, FR-005, §6 |
| B3: `ReaddAsync` is over 30 lines | Extract the per-path add and confirm | plan §3 |
| B4: `ReaddFailure` never varies | One (source, timestamp) entry per path; the Debug repeat line is removed | D8, plan §2, §5 |
| B5: wholesale refusal log volume | Accepted: per-path Warnings, one per ten minutes each | D8, §6 |
| B6: fact (a) waits on the wrong condition, and one race fact is misnamed | Wait on the condition; rename | tasks T091, T089 |
| B7: comments naming specs and issues, and a stale summary | Trim them in the lines already touched | tasks T092, T102 |
| Root cause: the WHEP hook admits Retired | Out of scope; it needs an ADR, and security files it | §4 |
| `RTSP://` accepted by two validators | Out of scope; pre-existing, and security files it | §4 |
