# Plan 504: The sweep re-adds a path MediaMTX has lost

**Spec**: [spec.md](./spec.md). **Issue**: #3295. **Revision 2** (2026-12-10): the pass ends on a
systemic add failure (D1); a failed re-read takes the add back and ends the pass (D3); the count is
defined (D4); and the "configured but not running" state is pinned by a green characterisation
instead of being detected (D2). **Not here**: #3329 (one converge pass, periodic orphan removal),
#3314 (ordering), and the boot pass's defects N1/N2 (spec §4).

## 1. Context and layers

This touches one bounded context, **StreamDistribution**. It adds no contract, touches no other
context and adds no project reference (constitution §III). Only Infrastructure changes, because this
is a background reconcile over an existing port, like `MediaMtxSourceRepair` and
`StreamHealthWatcher`. There is no Domain, Application, Api or AppHost change.

| Layer | File | Change |
|---|---|---|
| Infrastructure | `src/StreamDistribution/Infrastructure/Reconciler/MediaMtxMissingPathReadd.cs` (**exists as a skeleton**, `03c86402`) | The re-add pass: the decision and the writes, with no database dependency (§3) |
| Infrastructure | `src/StreamDistribution/Infrastructure/Reconciler/MediaMtxSourceRepairSweep.cs` | One field and one call after `repair.RepairAsync`, sharing the tick's snapshot. The `<summary>` gains one clause ("and re-adds a live stream's missing path") |
| Infrastructure | `src/StreamDistribution/Infrastructure/Log.cs` | Six new `[LoggerMessage]`s (§5, rows 2 to 7). Success reuses `ReconcilerReaddedMissingPath` |

**Explicitly unchanged**:

- `MediaMtxReconciler.cs`, which keeps C7 byte-identical.
- `MediaMtxSourceRepair.cs` and `SourceRepairFailureLog.cs`, which keep every spec 378/388 test valid.
- `IRtspGateway.cs` and `MediaMtxRtspGateway*.cs`. D4 deliberately leaves `AddPathAsync` returning
  `Task`.
- `IStreamSourceSnapshot.cs` and `StreamSourceSnapshot.cs`, reused as they are.
- `MediaMtxSourceRepairOptions.cs`, `StreamDistributionInfrastructureModule.cs` (no new registration),
  `IntegrationLaneOverrides.cs` and `AppHost.cs`.

`AppHost.cs:168-169` still says the service "reconciles paths on startup". That sentence becomes
incomplete. It is left alone because this change touches nothing else in a file that is under
concurrent edit, and CLAUDE.md asks for comment trimming only in lines already being changed.

## 2. Types and invariants

There is no new domain type. The pass holds per-path refusal throttle state between ticks (§5) and no
other state.

- **`internal sealed class MediaMtxMissingPathReadd(ILogger logger, TimeProvider timeProvider)`**
  - Its entry point is
    `Task<int> ReaddAsync(IRtspGateway gateway, IStreamSourceSnapshot snapshot, CancellationToken cancellationToken)`.
  - It returns the count defined in FR-010 and D4: paths absent from this pass's runtime read whose
    add the pass kept.
  - It starts with `Ensure.That(gateway).IsNotNull()` and `Ensure.That(snapshot).IsNotNull()`.
  - It has the same shape as `MediaMtxSourceRepair`, so both have one owner (the sweep), one caller at
    a time, and are tested over the existing seam (`IStreamSourceSnapshot`; ADR-0103).
- **A1 (only the database's value is written).** Every `AddPathAsync` carries a `StreamSourceUrl.Value`
  that `ListLiveSourcesAsync` returned in this pass. The pass never calls `RepointPathAsync`.
- **A2 (absence comes from a complete read).** The present set is the key set of
  `GetAllPathsHealthAsync`. That read either returns every canonical path or throws
  (`IRtspGateway.cs:69-74`, `MediaMtxRtspGateway.cs:208-231`). The pass catches nothing around it, and
  it catches nothing around `ListLiveSourcesAsync` either.
- **A3 (deletes only its own adds).** `RemovePathAsync` is called only for a path this pass added in
  this pass, and only when the re-read after that add returns `None` or throws (FR-003).
- **A4 (bounded work).**
  - Each missing path costs at most one add, one re-read and one delete per pass.
  - **At most one add per pass fails with anything other than a refusal**, because that failure ends
    the pass (D1).
  - The pass makes no retry of its own. The client's resilience handler is the only retry
    (ADR-0143).
- **A5 (an early end changes no throttle state).** The per-path gate dictionary is pruned only after
  the loop completes. Every throw out of the pass leaves it exactly as the last completed pass left it,
  apart from gates the aborted pass itself opened or advanced.

## 3. The pass

```
ReaddAsync(gateway, snapshot, cancellationToken) -> readded count
  present = (await gateway.GetAllPathsHealthAsync()).Keys       // 1. MediaMTX first; throws if incomplete
  live    = await snapshot.ListLiveSourcesAsync()               // 2. then the database
  refusedThisPass = {}
  readded = 0
  for (path, source) in live where path not in present:         // one at a time, in the order returned
      try
          await gateway.AddPathAsync(path, source.Value)
      catch HttpRequestException { StatusCode: 400 } refusal:   // D1: the only per-path failure
          refusedThisPass += path
          log throttled refusal for path (§5)
          continue
      // any other exception, including a cancellation, propagates: the pass ends here (D1)

      committed = await ConfirmAsync(gateway, snapshot, path)   // FR-003; see below
      if committed is None:
          continue                                             // yielded to a retirement
      log ReconcilerReaddedMissingPath(path, UrlRedaction.ToOrigin(source.Value))
      readded++
  drop the gate of every path not in refusedThisPass            // A5: only on a completed loop
  return readded
```

`ConfirmAsync` re-reads the stream once and acts on the three outcomes:

```
ConfirmAsync(gateway, snapshot, path) -> Option<StreamSourceUrl>
  try
      committed = await snapshot.ReadCommittedSourceAsync(path)
  catch Exception reread when not caller-cancelled:            // D3
      await TakeBackAsync(gateway, path, reason: unconfirmed)   // logs its own line; never throws
      rethrow reread                                            // ExceptionDispatchInfo, same instance
  if committed is None:
      await TakeBackAsync(gateway, path, reason: retired)
  return committed
```

`TakeBackAsync` wraps `RemovePathAsync` in `catch (Exception) when (!cancellationToken.IsCancellationRequested)`
and logs one of the four lines in §5 rows 4 to 7. A failed take-back never ends the pass on its own:
the pass continues after a `None` (retired), and it was already ending after a failed re-read. A
cancellation during the take-back propagates.

**Why the add's failures split on 400 alone (D1).**

| Add outcome | Meaning | Handling |
|---|---|---|
| Success | Path created, or already there (gateway: 400 → GET → success, `MediaMtxRtspGateway.cs:77-85`) | Confirm (FR-003) |
| `HttpRequestException` with status 400 | MediaMTX rejected this path's configuration, for example `invalid source` (observed) | Per-path throttle; continue |
| `HttpRequestException` with 401/403/404/408/409/429/5xx, or with no status (transport) | The hook's ceiling (a flat 401 from MediaMTX), credential, routing or MediaMTX health | **End the pass** |
| `TimeoutRejectedException`, `BrokenCircuitException`, `TaskCanceledException` not from the caller's token | The resilience pipeline gave up on MediaMTX | **End the pass** |
| `OperationCanceledException` from the caller's token | Shutdown | **End the pass** (as before) |
| Anything else | Not classifiable, so not presumed path-specific | **End the pass** |

The rule needs no `when (!cancelled)` filter on the add, because only a 400 is caught there.

**Why this order closes the retire race.** A retire commits `Retired` first and then deletes the path
(`RetireStreamCommandHandler.cs:46`).

| Interleaving | Outcome |
|---|---|
| Retire commits before step 2 | Step 2 excludes the stream, so nothing is added. |
| Retire commits after step 2, and its delete lands **after** our add | The retire's own delete removes the path. Our re-read may also see `None` and delete again, which is harmless (a 404 is success, `MediaMtxRtspGateway.cs:113-117`). |
| Retire commits after step 2, and its delete lands **before** our add | Our add brings back a retired stream's path. The re-read, which comes after the add and so after the retire's commit, sees `None`, and we delete it. **This is the row that needs FR-003.** During a 250-path burst the step 2 snapshot can be seconds old by the last add, so the window is real. |
| Retire commits after step 2, its delete lands before our add, and **our re-read fails** | Revision 1 kept the add, so a retired stream's path stayed live until restart (adversary risk 6). Now the add is taken back (D3). Only if that delete also fails does the path stay, and the Warning says so. |
| Retire commits after our re-read | Its delete is sent after its commit, which is after our add returned, so its delete lands last. |
| A retried add (RetryEveryMethod) lands after our delete | Not detectable inside the pass. The result is an orphan until the next boot pass, the same exposure provisioning has (spec 318). Accepted, and #3329 would close it. |

**Why it cannot break a concurrent provision.** A provision saves the row and then adds the path
(spec 309). If the sweep's read misses the path and its add races the provision's add, `add/` answers
400 for whichever lands second. The gateway then confirms the path with a GET and returns success
(`MediaMtxRtspGateway.cs:77-85`). Both writers carry the same database string. If a repoint commits in
between, the next tick's repair fixes the source (spec 378).

**Why repair runs first in the tick.** See spec §5. The repair's behaviour stays exactly as it is,
including under a MediaMTX answer the runtime read rejects. Revision 2 pins this with T042.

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
- **Failure handling is inherited, and D1 and D3 rely on it.** Any throw from either half (the runtime
  read, the database read, a systemic add failure, a failed re-read) reaches the existing `catch` and
  `WarningRepeatGate<SweepFailure>` (spec 409). That gate logs a Warning on the first or a changed
  outcome and Debug for the same outcome within ten minutes. `failures.Clear()` runs only after both
  halves complete, so a tick whose re-add half ends early does not reset it.
- **Shutdown is inherited.** The caller's token cancels the gateway and EF calls, and nothing in the
  pass catches a cancellation.
- **Integration-lane parking is inherited.** `MediaMtxSourceRepair__Interval` is set to about 49.7 days
  under `isE2ETests` (`IntegrationLaneOverrides.cs:93-101`). The comment there already names "diverged
  **or absent**", so it needs no edit.

**Load.**

- Steady state adds one `GET /v3/paths/list` per 100 paths per tick: 3 at 250 cameras, which is 18 a
  minute on the `api` partition (2,000 a minute; `Program.cs:41-44`). The partition's total becomes
  about 126 a minute (health 90, repair 18, re-add 18).
- After a MediaMTX restart, one tick costs 250 adds plus 250 re-reads (indexed by `Path`) plus about 6
  list pages. That is inside the partition, and it happens once.
- **During a MediaMTX outage** (revision 2), one tick costs one list attempt, or one failing add with
  the handler's retries. That is the same order as the repair half's cost, not 250 times it.
- `DemoteRoutineMediaMtxProbeLogs` is keyed on the MediaMTX host, so the new read's resilience lines
  already log at Debug.

## 5. Logging (FR-006, FR-007; spec 373, 388, 409)

| # | Level | Template | When |
|---|---|---|---|
| 1 | Information | **existing** `Reconciler re-added missing MediaMTX path {Path} -> {SourceUrl}.` (`ReconcilerReaddedMissingPath`) | an add that is kept (D4); `{SourceUrl}` = `UrlRedaction.ToOrigin(source.Value)` |
| 2 | Warning | `Reconciler failed to re-add missing MediaMTX path {Path}; the next sweep retries.` (unchanged text) | a 400 refusal, first or changed outcome, with the exception |
| 3 | Debug | `Reconciler still cannot re-add MediaMTX path {Path} ({ExceptionType} {Status}); the Warning repeats at most every 10 minutes.` (unchanged text) | the same refusal within ten minutes |
| 4 | Information | `Reconciler removed re-added MediaMTX path {Path}: its stream was retired during the pass.` | FR-003 `None`, delete succeeded |
| 5 | Warning | `Reconciler failed to remove re-added MediaMTX path {Path} after its stream was retired; the next restart removes it as an orphan.` | FR-003 `None`, delete failed, with the delete's exception |
| 6 | Information | `Reconciler removed re-added MediaMTX path {Path}: its stream could not be confirmed live; the next sweep retries.` | FR-003 re-read failed, delete succeeded |
| 7 | Warning | `Reconciler failed to remove unconfirmed re-added MediaMTX path {Path}; if its stream was retired the path stays until the next restart.` | FR-003 re-read failed **and** delete failed, with the delete's exception (the re-read's exception goes to the sweep's own line) |

**Revision 2 text changes.**

- Rows 2 and 3 keep revision 1's text, which stays true for a refusal, so the tests that pin it keep
  their assertions. What changes is **which failures reach them**: a 400 only (D1). Every other add
  failure is logged once by the sweep, not per path.
- Rows 6 and 7 are new (D3). Revision 1's claim that a failed re-read is retried by "the next sweep"
  was untrue for a retired stream (adversary risk 6); row 7 now says what happens.
- Row 5 is unchanged and true. A retired stream's path that the boot pass sees with no live row is an
  orphan, and the boot pass removes it.

**Throttle.**

- Spec 388's rule, implemented by reusing the existing generic `WarningRepeatGate<TOutcome>`
  (`Infrastructure/WarningRepeatGate.cs`). The pass holds one gate per refused path in a
  `Dictionary<MediaMtxPath, WarningRepeatGate<ReaddFailure>>`.
- The outcome is `readonly record struct ReaddFailure(Type ExceptionType, HttpStatusCode? Status, HttpRequestError? Error)`,
  the same shape as `SourceRepairFailureLog.Outcome`. With only a 400 reaching the gate, `Status` is
  constant, but the type is kept so that a changed exception type still counts as a changed outcome.
- Rows 5 and 7 are not throttled: each fires at most once per retire race or per failed re-read, and a
  failed re-read ends the pass.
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
- `System.Runtime.ExceptionServices.ExceptionDispatchInfo` (BCL), used to rethrow the re-read's
  exception after the take-back, is the only new using.

## 7. Tests (phase 4a: RED; adversarial pass done, revision 2 adds a second round)

**No existing assertion outside the spec 504 files changes.** Two **test doubles** in
`tests/Integration.Tests/StreamDistribution/MediaMtxSourceRepairLogVolumeIntegrationTests.cs` drive the
real sweep, and their `GetAllPathsHealthAsync` used to throw `NotSupportedException`. That was changed
in `12e19157`, inert on unchanged code:

1. `RefusingGateway.GetAllPathsHealthAsync` returns the one seeded path as present.
2. `ListFailingGateway.GetAllPathsHealthAsync` returns an empty dictionary.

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
- `MediaMtxRtspGatewayIntegrationTests`' existing facts (T043 only appends)

**Spec 504's own test files** (`MediaMtxMissingPathReadd*Tests.cs`, `PathReaddFakes.cs`, the two new
facts in `MediaMtxReconcilerIntegrationTests`) were written **against revision 1** and are rewritten
where revision 2 changed the rule. That is not editing a pinned assertion: none of them has ever been
green, and their colour after the rewrite is still red. Tasks T030 to T043 list each change, the
reason, and the expected red.

**Revision 2's decisions are tested against the wrong implementation, not only against the skeleton.**
A test that is red only because the skeleton throws `NotImplementedException` proves nothing about D1
or D3. Each new decision fact therefore names the revision-1 behaviour it rejects and states the
assertion that behaviour fails. Where the test-adversary's revision-1 reference implementation is still
at hand, the fact is also run against it and that failure is quoted (tasks, Phase 1c gate).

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
- **Revision 2: also observe D1 once.** Stop `mediamtx` (not restart), wait two sweep intervals, and
  confirm that stream-distribution logs **one** `SourceRepairSweepFailed` Warning and then Debug lines,
  with no per-path re-add Warning. Then start it and confirm the t1 figure as above. Quote the log
  lines in the verification note.
- Before the fix, the same procedure leaves `GET /v3/config/paths/get/cam-…` at 404 indefinitely.
  Verify may show that on `origin/develop` for contrast; it is not required.

## 9. Risks

| Risk | Guard |
|---|---|
| Re-adding a retired stream's path (stream attribution) | FR-003 re-read and delete, including a take-back on a failed re-read (D3). Unit and adversarial facts per §3 row. An integration guard (a retired stream's path stays absent over at least 3 passes). `security-reviewer` at phase 6. |
| A partial MediaMTX list turns into an add storm on the `api` partition | A2: presence comes only from the complete-or-throw runtime read. Unit fact: an unreadable list adds nothing and propagates, for an `HttpRequestException` **and** for a non-HTTP exception. |
| **A systemic add failure storms MediaMTX, the shared breaker and the log (adversary risk 1)** | D1: a pass ends at the first add failure that is not a 400. Unit theory over ten failure kinds. Phase 5 observes it once (§8). |
| **A path MediaMTX keeps configured but never runs is "re-added" every tick (adversary risk 2)** | D2: not reachable on 1.21.0 (spec §1 row 8). T043 pins the image's behaviour green, so an image bump that changes it fails a test. |
| The new read breaks the repair half | Repair runs first, and the re-add runs only after it returns. All spec 378/388/409 tests are unmodified. T042 pins it on the real sweep. |
| A refused add floods the log every 10 s | Per-path throttle (§5). Unit fact: three refusals within ten minutes give one Warning and two Debug lines. Two refused paths give two Warnings. |
| An early end (a systemic failure, or a failed re-read) re-arms or drops a path's refusal Warning | A5. Unit fact T034. |
| A refusal for one source starves the paths after it | Only a 400 continues, so it cannot. A systemic failure does stop the rest of the tick, which is the point of D1. |
| The integration lane's outage tests are healed under them | Same interval, same parking. `StreamHealthTransitionTests` and `UnresolvedFabAuditRowIntegrationTests` unmodified and green in CI is the evidence. |
| An orphan left by a late retried add after the yield delete | Accepted (spec §6). #3329. |
| One unreadable database row blocks every re-add (adversary risk 5) | Accepted: pre-existing in the repair and the boot pass, and the repair fails first in the same tick. Follow-up in tasks.md. |
| The sweep's first tick overlaps a slow boot pass (adversary risk 7) | Accepted (spec §6): both write the same value idempotently, and any path the boot pass removes is back in one interval. |
| ADR-0153's evidence row says StreamDistribution has "two one-shot startup mutators". Since spec 378 there is also a periodic one, and this spec gives it a second write | Not corrected here, because the lane does not edit ADRs. Flagged to the orchestrator. One instance is still the rule, and both halves are idempotent at two replicas. |
| Recovery (≈ 10 s + tile backoff) read against "StreamKeeper failover ≤ 5 s" | Spec §4 states that NFR concerns the unbuilt sharded SFU (#1974). This spec makes no claim against it. |
