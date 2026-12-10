# Spec 504: The sweep re-adds a path MediaMTX has lost

**Feature Branch**: `fix/3295-mediamtx-paths-readded` (cut from `origin/develop` at `397f8ad2`)

**Created**: 2026-12-10

**Status**: Ready for plan. No `[NEEDS CLARIFICATION]` remains. One judgement call the issue itself
says belongs to the owner is marked **[ASSUMPTION — OWNER DECISION INFERRED]** in §5. It is
reversible by deleting one call.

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

**Latency budget (constitution §IV): N/A for all six legs.** The change is control-plane. It adds no
work to the media path or to the event-to-overlay path, and it changes no leg's steady-state figure.
It **does** introduce a recovery bound, which belongs to §Availability, not to §IV: after MediaMTX
loses its paths, a live stream's path exists again within one sweep interval (default 10 s) of
MediaMTX answering its control API. §5 and plan §8 state how that is measured.

---

## 1. Premises, verified by reading (`397f8ad2`)

| # | Claim in #3295 | Verdict | Evidence |
|---|---|---|---|
| 1 | MediaMTX keeps API-added paths in memory only, so a MediaMTX restart loses them | **Holds** | `src/AppHost/Resources/mediamtx.yml:60-62` declares `paths: {}`, "populated at runtime via the HTTP API". The container bind-mounts that file and has no volume for anything else (`src/AppHost/AppHost.cs:192-194`). MediaMTX's control API changes its running configuration and does not write it back. The repository already records the consequence in `MediaMtxReconciler.cs:29-33`: "a MediaMTX restart left every stream 404ing on WHEP open". |
| 2 | `AddPathAsync` is called only from the provision handler and from the boot reconciler | **Holds** | `grep AddPathAsync src` finds two callers: `ProvisionStreamCommandHandler.cs:83` and `MediaMtxReconciler.cs:240`. |
| 3 | The boot reconciler runs once | **Holds** | `MediaMtxReconciler.StartAsync` registers one deferred pass on `ApplicationStarted` (`:68-73`). Nothing calls `ReconcileOnceAsync` again. The AppHost comment says so in as many words: "reconciles paths on startup" (`AppHost.cs:168-169`). |
| 4 | The periodic sweep skips any path MediaMTX does not list | **Holds** | `MediaMtxSourceRepair.cs:47-51`: `if (!observed.TryGetValue(path, out var observedSource) \|\| …) continue;`. Spec 378 §4 lists "making orphan removal or re-add periodic" as a non-goal, and FR-005 says "the pass never adds or removes a path". It is pinned by `MediaMtxSourceRepairTests.Paths_the_pass_does_not_own_are_not_touched` (`:118-134`, which asserts `Added.ShouldBeEmpty()`) and by `MediaMtxSourceRepairAdversarialTests.A_stream_provisioned_after_the_mediamtx_read_is_left_to_the_add_path`. |
| 5 | Nothing else re-adds the paths: no health probe, no retry | **Holds** | `StreamHealthWatcher` reads the runtime list every 2 s and turns an absent path into `"path not registered"` (`StreamHealthWatcher.cs:146-148`). That becomes Degraded and, after 5 minutes, Offline (`:41`). It only reports and never writes to MediaMTX. A provisioning retry is the outbox redelivering `CameraRegisteredV1`, which never re-fires for a camera that already exists. |
| 6 | Walls stay black until StreamDistribution restarts | **Holds, with one refinement** | Restarting StreamDistribution re-runs the boot pass, which re-adds. Tiles do not give up: a WHEP 404 maps to kind `network` (`WhepClient.ts:288`), which is not a refusal (`useWhepSession.ts:78-80`), so the tile retries with backoff capped at 15 s (`:60`). **Once a path exists again, a wall recovers on its own, without a reload.** So the defect is entirely on the server side. |
| 7 | The same applies to a provision or repoint whose MediaMTX call was dead-lettered | **Half holds** | A dead-lettered **provision** leaves a saved row with no path (spec 309 saves first). Only a StreamDistribution restart fixes that today, and this spec fixes it. A dead-lettered **repoint** is already repaired by spec 378's sweep. |
| N1 | (Notes) The boot pass's per-path catch filters only `HttpRequestException`, so one Polly timeout aborts it | **Holds by reading** | `MediaMtxReconciler.cs:210` and `:244`. **Out of scope**: see §4. This spec bounds the re-add consequence to one interval. |
| N2 | (Notes) The boot pass reads the database before MediaMTX, so a concurrent provision's fresh path can be removed as an orphan | **Holds by reading** | `MediaMtxReconciler.cs:146-161`. **Out of scope**: see §4. This spec bounds the consequence to one interval, because the next sweep re-adds the path. |

**Verdict.** Every premise holds. A MediaMTX restart, an OOM kill, a reschedule or an upgrade while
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
    Then each path is added with exactly its persisted source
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
    And the pass leaves no live path behind a retired stream

  Scenario: Conflict. The stream is provisioned concurrently
    Given a stream's row is saved and its provisioning add/ is in flight while the sweep runs
    When both the provisioning add and the sweep's add complete, in either order
    Then MediaMTX holds exactly one path for it, with the persisted source
    And neither caller fails, because add/ is idempotent on the path name (spec 309)

  Scenario: Conflict. A repoint commits between the sweep's database read and its add
    Given the sweep re-adds a path with source "A"
    And a repoint committed "B" after the sweep read the database
    When the next sweep runs
    Then the source repair points the path at "B" (spec 378, at most one interval)

  Scenario: Bad request. MediaMTX refuses the add
    Given MediaMTX refuses the add for one missing path because it cannot use the source
    When consecutive sweeps run within ten minutes
    Then the first logs a Warning naming the path, with the exception
    And the following ones log Debug until the outcome changes or ten minutes pass
    And the other missing paths are still added, and no sweep throws

  Scenario: Failure. A per-path failure that is not an HTTP error
    Given the add for one path fails with a resilience timeout rather than an HttpRequestException
    When the sweep runs
    Then that path's failure is logged and the pass continues with the next path

  Scenario: Failure. MediaMTX's path list cannot be read to its end
    Given the runtime path list throws, for example because a page has no items array or the read missed its deadline
    When the sweep runs
    Then no path is added in that tick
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
- **FR-002** Absence is acted on only when it comes from a list read to its end. The runtime read
  throws rather than return part of the list (`IRtspGateway.cs:69-74`). When it throws, the pass adds
  nothing and the exception reaches the sweep's existing throttled failure handling
  (`SourceRepairSweepFailed` / `SourceRepairSweepStillFailing`).
- **FR-003** After each add returns, the pass re-reads that stream's committed source
  (`ReadCommittedSourceAsync`). If that read is **None**, because the stream was retired or is gone,
  the pass deletes the path it just added (`RemovePathAsync`). This applies spec 318's rule that an add
  yields to a concurrent retirement. There is one re-read per added path, and the pass never loops.
- **FR-004** The pass writes only the database's value. It never sends a PATCH and never writes a
  value it read from MediaMTX. A source that changes after the database read is left to the source
  repair on the next tick (spec 378).
- **FR-005** The only path the pass deletes is one it added in the same pass (FR-003). Orphan removal
  stays the boot pass's job (see §4 and #3329).
- **FR-006** A per-path failure is any exception except cancellation of the caller's token. It covers
  the add, the re-read and the compensating delete. It is caught and logged with the path, and the
  pass continues. Logging follows spec 388's rule, per path: a first or changed outcome logs a
  Warning with the exception, and the same outcome within ten minutes logs Debug. A path that
  succeeds, or no longer needs adding, leaves the throttle state.
- **FR-007** Every new log line that names a source renders it with `UrlRedaction.ToOrigin` (spec 373).
  A successful re-add reuses the existing `ReconcilerReaddedMissingPath` line. No log line carries a
  full URL, a path segment or a query.
- **FR-008** The re-add runs inside the existing `MediaMtxSourceRepairSweep`, on its existing
  `MediaMtxSourceRepair:Interval`. It needs no new hosted service, option, DI registration or AppHost
  change. The integration lane's existing parking of that interval
  (`IntegrationLaneOverrides.cs:87-101`) therefore parks the re-add too.
- **FR-009** The following do not change:
  - `MediaMtxReconciler` (the boot pass). C7 passes **unmodified**.
  - `MediaMtxSourceRepair` and every test that pins it.
  - `IRtspGateway` and `MediaMtxRtspGateway`.
  - `Shared.Contracts`, any other context, the HTTP client, the credential and the resilience setup.

## 4. Non-goals

- **Making orphan removal periodic**, and **folding the boot pass and the sweep into one pass**. Both
  are #3329, which is tech-debt and explicitly "needs a decision". Periodic deletion is destructive and
  needs its own race analysis. This spec deletes only what it added itself.
- **The boot pass's two defects** from the issue's Notes (N1 and N2 in §1). This spec does not fix
  them, but it bounds their *re-add* consequences: a path the boot pass failed to add, or wrongly
  removed, is back after one interval. Their *orphan* consequence, an orphan left in place when an
  aborted pass never removes it, remains. The orchestrator should file them separately or note them
  on #3329.
- **Detecting a MediaMTX restart as an event** (§5, alternative b).
- **Shortening the sweep interval.** That is spec 378's value, and it also governs the repair.
- **SFU failover.** Founding decision 012's "failover under 5 s" (constitution §Availability,
  "StreamKeeper failover ≤ 5 s") concerns a sharded SFU that is not built (#1974). This spec does not
  discharge it and does not claim to.
- **#3314** (CameraRegisteredV1 / CameraAddressChangedV1 ordering). This spec softens its outcome,
  because a missing path is re-added, and fixes nothing about the ordering.

## 5. Judgement calls

- **[ASSUMPTION — OWNER DECISION INFERRED] Re-add becomes periodic.** The issue says "Spec 378 lists
  re-add in the sweep as a non-goal, so this needs an owner decision." Spec 378 §4 set that as a
  scope boundary for its own change. No ADR or owner ruling records that re-add must stay at startup
  only. The issue's author filed it with this fix suggested in the body and labelled it `agent:ready`
  fourteen minutes later (issue timeline, 2026-12-10 06:32 → 06:46). This spec reads that label as
  the decision, **for the re-add half only**. It does not read the label as covering the parenthetical
  "(and orphan-removal)", because that deletes paths and #3329 still asks for a decision on it.
  Reversing this spec means removing one call from the sweep.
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
  within spec 378's accepted bound.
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

## 6. Edge cases (accepted, with their bound)

| Case | Outcome |
|---|---|
| Offset pagination can skip a present path when another path is removed between page reads (`StreamHealthWatcher.cs:136-138`) | A spurious add. `add/` answers 400, the gateway's GET confirms the path exists, and nothing changes. It costs two calls, never a duplicate and never a changed source (`MediaMtxRtspGateway.cs:71-85`). |
| A path is configured but not yet created at runtime (MediaMTX applies config changes asynchronously) | The same no-op. |
| A source MediaMTX keeps refusing, for example the `RTSP://` scheme spec 378's risk table records | Two calls per tick for that stream. One Warning, then Debug (FR-006). Such a stream was never live, because provisioning's add failed the same way. |
| A burst after a restart: N adds, one after another, in one tick | 250 adds plus about 6 list pages at the target, well inside the `api` partition. Past about 1,800 cameras, one tick would exceed it. That is far past the target and recorded, not guarded. |
| A retried add (RetryEveryMethod) lands after FR-003's compensating delete | The path is an orphan until the next boot pass. This is the same exposure provisioning already has (spec 318). Periodic orphan removal (#3329) would close it. |
| Two replicas | Both re-add, and add/ is idempotent. ADR-0153 forbids replicas anyway. |

## 7. Acceptance

1. Every new-behaviour scenario in §2 has a test, and each was observed red first. The
   integration-level red is an assertion failure on unchanged production code.
2. `MediaMtxReconcilerPassCharacterisationTests` (C7) passes with **nothing** edited.
3. Every existing `MediaMtxSourceRepair*`, `MediaMtxReconciler*` and `StreamHealthWatcher*` test
   passes with **no assertion edited**. The only permitted edit is to two test doubles: plan §7 names
   both and says why.
4. `StreamHealthTransitionTests` and `UnresolvedFabAuditRowIntegrationTests` pass unmodified, which
   shows the integration-lane parking still holds.
5. Phase 5 has restarted a real `mediamtx` under a running StreamDistribution and recorded t0, t1 and
   t2 (§2).
6. `security-reviewer` has reviewed the change, because it touches the path lifecycle and ADR-0161's
   orphan window.
