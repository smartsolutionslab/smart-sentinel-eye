# Plan 504: The sweep re-adds a path MediaMTX has lost

**Spec**: [spec.md](./spec.md). **Issue**: #3295. **Not here**: #3329 (one converge pass, periodic
orphan removal), #3314 (ordering), the boot pass's defects N1/N2 (spec §4).

## 1. Context and layers

This touches one bounded context, **StreamDistribution**. It adds no contract, touches no other
context and adds no project reference (constitution §III). Only Infrastructure changes, because this
is a background reconcile over an existing port, like `MediaMtxSourceRepair` and
`StreamHealthWatcher`. There is no Domain, Application, Api or AppHost change.

| Layer | File | Change |
|---|---|---|
| Infrastructure | `src/StreamDistribution/Infrastructure/Reconciler/MediaMtxMissingPathReadd.cs` (**new**) | The re-add pass: the decision and the writes, with no database dependency (§3) |
| Infrastructure | `src/StreamDistribution/Infrastructure/Reconciler/MediaMtxSourceRepairSweep.cs` | One field and one call after `repair.RepairAsync`, sharing the tick's snapshot. The `<summary>` gains one clause ("and re-adds a live stream's missing path") |
| Infrastructure | `src/StreamDistribution/Infrastructure/Log.cs` | Four new `[LoggerMessage]`s (§5). Success reuses `ReconcilerReaddedMissingPath` |

**Explicitly unchanged**:

- `MediaMtxReconciler.cs`, which keeps C7 byte-identical.
- `MediaMtxSourceRepair.cs` and `SourceRepairFailureLog.cs`, which keep every spec 378/388 test valid.
- `IRtspGateway.cs` and `MediaMtxRtspGateway*.cs`.
- `IStreamSourceSnapshot.cs` and `StreamSourceSnapshot.cs`, reused as they are.
- `MediaMtxSourceRepairOptions.cs`, `StreamDistributionInfrastructureModule.cs` (no new registration),
  `IntegrationLaneOverrides.cs` and `AppHost.cs`.

`AppHost.cs:168-169` still says the service "reconciles paths on startup". That sentence becomes
incomplete. It is left alone because this change touches nothing else in a file that is under
concurrent edit, and CLAUDE.md asks for comment trimming only in lines already being changed.

## 2. Types and invariants

There is no new domain type. The pass holds per-path throttle state between ticks (§5) and no other
state.

- **`internal sealed class MediaMtxMissingPathReadd(ILogger logger, TimeProvider timeProvider)`**
  - Its entry point is
    `Task<int> ReaddAsync(IRtspGateway gateway, IStreamSourceSnapshot snapshot, CancellationToken cancellationToken)`.
  - It returns the number of paths that were added and kept. A path deleted again under FR-003 does
    not count.
  - It starts with `Ensure.That(gateway).IsNotNull()` and `Ensure.That(snapshot).IsNotNull()`.
  - It has the same shape as `MediaMtxSourceRepair`, so both have one owner (the sweep), one caller at
    a time, and are tested over the existing seam (`IStreamSourceSnapshot`; ADR-0103).
- **A1 (only the database's value is written).** Every `AddPathAsync` carries a `StreamSourceUrl.Value`
  that `ListLiveSourcesAsync` returned in this pass. The pass never calls `RepointPathAsync`.
- **A2 (absence comes from a complete read).** The present set is the key set of
  `GetAllPathsHealthAsync`. That read either returns every canonical path or throws
  (`IRtspGateway.cs:69-74`, `MediaMtxRtspGateway.cs:208-231`). The pass catches nothing around it.
- **A3 (deletes only its own adds).** `RemovePathAsync` is called only for a path this pass added in
  this pass, and only when the re-read after the add returns `None`.
- **A4 (bounded work).** Each missing path costs at most one add, one re-read and one delete per pass.
  The pass makes no retry of its own; the client's resilience handler is the only retry (ADR-0143).

## 3. The pass

```
ReaddAsync(gateway, snapshot, cancellationToken) -> readded count
  present = (await gateway.GetAllPathsHealthAsync()).Keys        // 1. MediaMTX first; throws if incomplete
  live    = await snapshot.ListLiveSourcesAsync()                // 2. then the database
  failedThisPass = {}
  for (path, source) in live where path not in present:
      try
          await gateway.AddPathAsync(path, source.Value)
          committed = await snapshot.ReadCommittedSourceAsync(path)   // Option<StreamSourceUrl>
          if committed is None:                                       // retired, or gone, meanwhile
              await YieldToRetirementAsync(gateway, path)             // RemovePathAsync; own log + catch
              continue
          log ReconcilerReaddedMissingPath(path, origin(source.Value))
          forget throttle state for path
          readded++
      catch Exception ex when caller token not cancelled:
          failedThisPass += path
          log throttled failure for path (§5)
  drop throttle state for every path not in failedThisPass        // memory stays bounded by the failing set
  return readded
```

`YieldToRetirementAsync` wraps `RemovePathAsync` in its own `catch (Exception) when (!cancelled)`.
That failure has its own message, which says the path stays until the next boot pass: the stream is
retired, so no later sweep will look at it, and "the next sweep retries" would be untrue.

**Why this order closes the retire race.** A retire commits `Retired` first and then deletes the path
(`RetireStreamCommandHandler.cs:46`).

| Interleaving | Outcome |
|---|---|
| Retire commits before step 2 | Step 2 excludes the stream, so nothing is added. |
| Retire commits after step 2, and its delete lands **after** our add | The retire's own delete removes the path. Our re-read may also see `None` and delete again, which is harmless (a 404 is success, `MediaMtxRtspGateway.cs:113-117`). |
| Retire commits after step 2, and its delete lands **before** our add | Our add brings back a retired stream's path. The re-read, which comes after the add and so after the retire's commit, sees `None`, and we delete it. **This is the row that needs FR-003.** During a 250-path burst the step 2 snapshot can be seconds old by the last add, so the window is real. |
| Retire commits after our re-read | Its delete is sent after its commit, which is after our add returned, so its delete lands last. |
| A retried add (RetryEveryMethod) lands after our delete | Not detectable inside the pass. The result is an orphan until the next boot pass, the same exposure provisioning has (spec 318). Accepted, and #3329 would close it. |

**Why it cannot break a concurrent provision.** A provision saves the row and then adds the path
(spec 309). If the sweep's read misses the path and its add races the provision's add, `add/` answers
400 for whichever lands second. The gateway then confirms the path with a GET and returns success
(`MediaMtxRtspGateway.cs:77-85`). Both writers carry the same database string. If a repoint commits in
between, the next tick's repair fixes the source (spec 378).

**Why repair runs first in the tick.** See spec §5. The repair's behaviour stays exactly as it is,
including under a MediaMTX answer the runtime read rejects.

## 4. Hosting (`MediaMtxSourceRepairSweep`)

```csharp
private readonly MediaMtxSourceRepair repair = new(logger, timeProvider);
private readonly MediaMtxMissingPathReadd readd = new(logger, timeProvider);   // new
...
await using var context = await factory.CreateDbContextAsync(stoppingToken);

var snapshot = new StreamSourceSnapshot(context);
await repair.RepairAsync(gateway, snapshot, stoppingToken);
await readd.ReaddAsync(gateway, snapshot, stoppingToken);                       // new
failures.Clear();
```

- The pass runs in the same scope and on the same `DbContext` as the repair. `StreamSourceSnapshot`
  issues `AsNoTracking` queries, so sharing it carries no tracking state from one half to the other.
- **ADR-0171 is inherited.** `WaitForApplicationStartedAsync` comes before the first tick. The
  existing `MediaMtxSourceRepairSweepTests.No_pass_starts_before_ApplicationStarted` covers the new
  half unmodified, because no scope means no gateway call.
- **Failure handling is inherited.** A throw from either half (the runtime read, or the database read
  inside either pass) reaches the existing `catch` and `WarningRepeatGate<SweepFailure>`
  (spec 409). Per-path failures never throw out of the pass.
- **Shutdown is inherited.** The caller's token cancels the gateway and EF calls. The per-path filter
  `when (!cancellationToken.IsCancellationRequested)` lets the cancellation propagate to `ExecuteAsync`.
- **Integration-lane parking is inherited.** `MediaMtxSourceRepair__Interval` is set to about 49.7 days
  under `isE2ETests` (`IntegrationLaneOverrides.cs:93-101`). The comment there already names "diverged
  **or absent**", so it needs no edit.

**Load.**

- Steady state adds one `GET /v3/paths/list` per 100 paths per tick: 3 at 250 cameras, which is 18 a
  minute on the `api` partition (2,000 a minute; `Program.cs:41-44`). The partition's total becomes
  about 126 a minute (health 90, repair 18, re-add 18).
- After a MediaMTX restart, one tick costs 250 adds plus 250 re-reads (indexed by `Path`) plus about 6
  list pages. That is inside the partition, and it happens once.
- `DemoteRoutineMediaMtxProbeLogs` is keyed on the MediaMTX host, so the new read's resilience lines
  already log at Debug.

## 5. Logging (FR-006, FR-007; spec 373, 388, 409)

| Level | Template | When |
|---|---|---|
| Information | **existing** `Reconciler re-added missing MediaMTX path {Path} -> {SourceUrl}.` (`ReconcilerReaddedMissingPath`) | an add that is kept; `{SourceUrl}` = `UrlRedaction.ToOrigin(source.Value)` |
| Warning | `Reconciler failed to re-add missing MediaMTX path {Path}; the next sweep retries.` | a first or changed per-path outcome, with the exception |
| Debug | `Reconciler still cannot re-add MediaMTX path {Path} ({ExceptionType} {Status}); the Warning repeats at most every 10 minutes.` | the same outcome within 10 minutes |
| Information | `Reconciler removed re-added MediaMTX path {Path}: its stream was retired during the pass.` | FR-003 yield, delete succeeded |
| Warning | `Reconciler failed to remove re-added MediaMTX path {Path} after its stream was retired; the next restart removes it as an orphan.` | FR-003 yield, delete failed, with the exception. Not throttled: a retired stream is never looked at again, so this logs at most once per path |

**Throttle.**

- Spec 388's rule, implemented by reusing the existing generic `WarningRepeatGate<TOutcome>`
  (`Infrastructure/WarningRepeatGate.cs`). The pass holds one gate per failing path in a
  `Dictionary<MediaMtxPath, WarningRepeatGate<ReaddFailure>>`.
- The outcome is `readonly record struct ReaddFailure(Type ExceptionType, HttpStatusCode? Status, HttpRequestError? Error)`,
  the same shape as `SourceRepairFailureLog.Outcome`.
- `SourceRepairFailureLog` is **not** generalised. That would mean refactoring a pinned class
  inside a bug fix (ADR-0036).
- `{Status}` renders as the integer status code or `-`, as in the existing pair.
- No line carries a full URL. The failure lines carry no URL at all, and the exception messages the
  gateway builds already exclude the peer's reason phrase (spec 409 FR-104).

## 6. Messaging and boundaries

- **No messaging.** There is no domain event and no integration event. The pass makes MediaMTX match
  a record that already announced itself. A recovery shows up as the health watcher's own transitions
  back to Healthy.
- The pass references nothing outside StreamDistribution and `Shared.Kernel` (`Ensure`, `Option`,
  `UrlRedaction`). It never writes the aggregate. It adds no HTTP client, credential or resilience
  setting.

## 7. Tests (phase 4a: RED; adversarial pass required)

**No existing assertion changes.** Two **test doubles** in
`tests/Integration.Tests/StreamDistribution/MediaMtxSourceRepairLogVolumeIntegrationTests.cs` drive the
real sweep, and their `GetAllPathsHealthAsync` throws `NotSupportedException` ("The source repair
never probes a path." and "The reconcile pass never probes a path."). After this change the sweep does
read that list, so the bodies change:

1. `RefusingGateway.GetAllPathsHealthAsync` returns the one seeded path as present. Any
   `RtspPathHealth` will do, for example `new(IsReady: false, LastError: "not ready", LastFrameAt: null, DetectedMode: TranscodeMode.Unknown)`.
   The pass then adds nothing, so its `AddPathAsync` and `RemovePathAsync` may keep throwing.
2. `ListFailingGateway.GetAllPathsHealthAsync` returns an empty dictionary. Its tests seed no stream,
   so the pass adds nothing. The `ListConfiguredPathSourcesAsync` call sequence that
   `A_successful_pass_resets_the_sweep_failure_warning` counts is unchanged, because only the repair
   calls it.

Both are edited in phase 4a and **observed green on unchanged code**, which shows the edit is inert
today. No assertion in the file is touched.

Everything else is pinned and must pass **unmodified**:

- `MediaMtxReconcilerPassCharacterisationTests` (C7)
- `MediaMtxReconcilerStartupOrderingTests`
- every `MediaMtxSourceRepair*Tests`
- `MediaMtxSourceRepairSweepTests` and `MediaMtxSourceRepairSweepAdversarialTests`, whose probes
  fail before any gateway call
- `StreamDistributionRegistrationCharacterisationTests`, since there is no new registration
- `AppHostCompositionCharacterisationTests`, since there is no new variable
- `StreamHealthTransitionTests` and `UnresolvedFabAuditRowIntegrationTests`
- `ProvisionRetireRaceIntegrationTests`

**New tests.** Files, names and the expected red are in tasks.md:

- **Integration (assertion-red on unchanged code, Docker).** These are new facts in
  `MediaMtxReconcilerIntegrationTests`, which shard-2 already lists. They run the **real**
  `MediaMtxSourceRepairSweep` over the real gateway, real MediaMTX and real Postgres, after
  `aspire.ResetMediaMtxAsync()` has removed the paths.
- **Unit (compile-red until the new class exists, then green).** A new
  `MediaMtxMissingPathReaddTests` over hand-written fakes (ADR-0052). The precedent is spec 378 R4-R6:
  written in the working tree, the compile error quoted, landed with the fix.
- **Adversarial.** One fact per row of §3's table, plus the hunts listed in tasks T005.

## 8. Verification and the recovery figure (phase 5)

- **§IV: N/A for all six legs.** Nothing is added to the media path or the event-to-overlay path, and
  the leg table is not touched. Camera → SFU (≤ 80 ms) is a per-packet ingest latency. A re-added
  path's ingest is whatever MediaMTX's pull gives, exactly as for a provisioned one.
- **§Availability: a recovery figure is recorded, not claimed against a budget.** On the dev stack,
  restart `mediamtx` under a running stream-distribution (Aspire MCP
  `execute_resource_command mediamtx resource-restart`, or the dashboard). Record three times:
  - t0: `mediamtx` healthy (`list_resources`);
  - t1: the last `Reconciler re-added missing MediaMTX path` line (`list_structured_logs`, resource
    `stream-distribution`);
  - t2: the stream Healthy again (the health watcher's transition log), or the tile live in the wall.

  The expectation is t1 − t0 ≤ interval + one pass (about 11 s). t2 − t1 adds the source pull, one
  health tick (2 s) and the tile's backoff (≤ 15 s cap). **Run it twice**, because the first run
  after machine churn looks like a regression. Put both figures in the PR body under the latency
  section as an availability observation, marked N/A for §IV.
- Before the fix, the same procedure leaves `GET /v3/config/paths/get/cam-…` at 404 indefinitely.
  Verify may show that on `origin/develop` for contrast; it is not required.

## 9. Risks

| Risk | Guard |
|---|---|
| Re-adding a retired stream's path (stream attribution) | FR-003 re-read and delete. Unit and adversarial facts per §3 row. An integration guard (a retired stream's path stays absent over at least 3 passes). `security-reviewer` at phase 6. |
| A partial MediaMTX list turns into an add storm on the `api` partition | A2: presence comes only from the complete-or-throw runtime read. Unit fact: an unreadable list adds nothing and propagates. |
| The new read breaks the repair half | Repair runs first, and the re-add runs only after it returns. All spec 378/388/409 tests are unmodified. |
| A refused add floods the log every 10 s | Per-path throttle (§5). Unit fact: three refusals within ten minutes give one Warning and two Debug lines. Two failing paths give two Warnings. |
| A non-HTTP per-path failure (a Polly `TimeoutRejectedException`) aborts the pass, which is the boot pass's defect N1 | `catch (Exception) when (!cancelled)`. Unit fact with a non-`HttpRequestException`. |
| The integration lane's outage tests are healed under them | Same interval, same parking. `StreamHealthTransitionTests` and `UnresolvedFabAuditRowIntegrationTests` unmodified and green in CI is the evidence. |
| An orphan left by a late retried add after the yield delete | Accepted (spec §6). #3329. |
| ADR-0153's evidence row says StreamDistribution has "two one-shot startup mutators". Since spec 378 there is also a periodic one, and this spec gives it a second write | Not corrected here, because the lane does not edit ADRs. Flagged to the orchestrator. One instance is still the rule, and both halves are idempotent at two replicas. |
| Recovery (≈ 10 s + tile backoff) read against "StreamKeeper failover ≤ 5 s" | Spec §4 states that NFR concerns the unbuilt sharded SFU (#1974). This spec makes no claim against it. |
