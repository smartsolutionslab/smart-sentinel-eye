# Tasks 504: The sweep re-adds a path MediaMTX has lost

**Spec**: [spec.md](./spec.md). **Plan**: [plan.md](./plan.md). **Issue**: #3295. This is a
feature-level issue; there are no per-task issues. Board membership on Project #13 could not be read
from this session because the token lacks `read:project`. The orchestrator claimed the card at step 0
and is responsible for it.

**Phase 4a colour: RED** (behaviour-changing).

- **T003(a) is the ADR-0139 evidence.** It must be observed **failing on an assertion** against
  unchanged production code, and its output is quoted verbatim in the PR.
- **T004 and T005 cannot compile until the new class exists.** They are written in the working tree,
  their compile error is quoted, and they land with the fix. This is the precedent from spec 378
  R4-R6.
- A new-behaviour test that arrives green is a phase-4 failure: stop and report it, do not adjust it.
- T002 and T003(b) are **guards**, expected green both before and after the fix.

**Adversarial pass: required** (`test-adversary`, T005). The failure modes are an outage and a race.

**Engineer:** `backend-engineer` (T010-T012). **Test-writer:** T001-T004. **Test-adversary:** T005.
**Security-sensitive: yes** (path lifecycle, ADR-0161's orphan window), so phase 6 runs
`security-reviewer` alongside `backend-reviewer` and `/code-review`.

**Docker is up locally** (Docker Desktop 29.5.2, checked 2026-12-10), so the integration facts can be
run here. CI stays authoritative.

**Forbidden in every task:**

- Production code you may not touch: `MediaMtxReconciler.cs`, `MediaMtxSourceRepair.cs`,
  `SourceRepairFailureLog.cs`, `IRtspGateway.cs`, `MediaMtxRtspGateway*.cs`,
  `IStreamSourceSnapshot.cs`, `StreamSourceSnapshot.cs`, `MediaMtxSourceRepairOptions.cs`,
  `StreamDistributionInfrastructureModule.cs`, `IntegrationLaneOverrides.cs`, `AppHost.cs`,
  `Shared.Contracts` and every other context.
- Test code you may not touch: **any existing assertion** (including all of C7), the files of
  spec 099 and of `UnresolvedFabAuditRowIntegrationTests`, and the shard filters (no new integration
  class is added).
- Governance you may not touch: ADRs, the constitution and CLAUDE.md.
- Ways around a gate that are not allowed: a suppression, a threshold, `.editorconfig`, an analyzer
  config, a new HTTP client or credential, or `git commit --no-verify`.

**Commits**: Conventional Commits with **no `Co-Authored-By` footer** (ADR-0086). Each commit must
build on its own (ADR-0087). Verify with `dotnet build -c Release`, and stop the Aspire stack before
building.

Legend: `[ID] [P?] [Story]`. `[P]` means the task owns files disjoint from the other `[P]` tasks of
its phase (ADR-0109). **Foundational**: none. Nothing in this spec touches `Shared.Kernel`,
`Shared.Contracts`, the AppHost or an Aspire resource. T010 → T011 → T012 run in that order, because
each uses the previous one.

---

## Phase 0: Baseline (test-writer)

- [ ] **T001** [US1] On the branch with a clean tree, run and record the pass counts:
  ```sh
  dotnet test tests/StreamDistribution.Infrastructure.Tests -c Release --filter "FullyQualifiedName~Reconciler"
  dotnet test tests/Integration.Tests -c Release --filter "FullyQualifiedName~MediaMtxReconcilerIntegrationTests|FullyQualifiedName~MediaMtxSourceRepairLogVolumeIntegrationTests|FullyQualifiedName~MediaMtxReconcilerPassCharacterisationTests"
  ```
  If anything is red before you change anything, stop and report it.

## Phase 1: Red (test-writer; production code untouched)

- [ ] **T002** [P] [US1] **Guard: two test-double bodies, no assertion.** In
  `tests/Integration.Tests/StreamDistribution/MediaMtxSourceRepairLogVolumeIntegrationTests.cs`:
  - `RefusingGateway.GetAllPathsHealthAsync` returns its one path
    (`MediaMtxPath.For(CameraIdentifier.From(Guid.Parse(Camera, …)))`) mapped to any `RtspPathHealth`.
  - `ListFailingGateway.GetAllPathsHealthAsync` returns an empty dictionary.
  - Nothing else in the file changes (plan §7).
  - Run the class on unchanged code. All facts **pass**, which shows the edit is inert before the fix.
- [ ] **T003** [P] [US1] **R1: integration, against real MediaMTX and real Postgres.** In
  `tests/Integration.Tests/StreamDistribution/MediaMtxReconcilerIntegrationTests.cs`, which shard-2
  already lists, so there is **no filter edit**. Add a sweep harness next to `BuildReconcilerAsync`:
  - the same provider (`AddDbContextFactory`, the typed `MediaMtxRtspGateway` client with the Basic
    credential, `TimeProvider.System`, `MediaMtxConfiguredSourcesReadWarnings`);
  - `IRtspGateway` registered as a **delegating counter** over the real gateway. It counts
    `ListConfiguredPathSourcesAsync` calls (one per tick) and `AddPathAsync` calls;
  - a lifetime whose `ApplicationStarted` token is **already cancelled** (copy `StartedLifetime` from
    the log-volume file; the existing `NoOpHostApplicationLifetime` never fires);
  - `MediaMtxSourceRepairOptions { Interval = 50 ms }`, constructed as
    `new MediaMtxSourceRepairSweep(scopes, lifetime, options, TimeProvider.System, NullLogger<…>.Instance)`;
  - `StartAsync`, then wait (bounded at 30 s) until at least **3** list calls, then `StopAsync`.

  Add two facts:
  - **(a) RED.** `Sweep_re_adds_a_live_stream_s_path_that_mediamtx_lost_with_its_persisted_source`.
    Arrange:
    1. `PersistStreamAsync(camera, "rtsp://10.0.8.1/h264")`.
    2. `AddMediaMtxPathAsync(client, path, "rtsp://10.0.8.1/h264")`, so the path was live.
    3. `aspire.ResetMediaMtxAsync()`, which leaves MediaMTX in the state a restart leaves it in.

    Run the sweep for at least 3 passes. Then assert, in this order:
    1. `ListMediaMtxPathNamesAsync(client)` contains `path.Value`. This assertion comes first because
       `ReadConfiguredSourceAsync` calls `EnsureSuccessStatusCode`, so on a missing path it would throw
       instead of asserting.
    2. `ReadConfiguredSourceAsync(client, path)` is `"rtsp://10.0.8.1/h264"`.
    3. `GET /v3/paths/list` (runtime) contains `path.Value`.
    4. The counter recorded exactly **1** `AddPathAsync`, meaning no re-add once the path is present.

    **Expected red**: Shouldly fails on (1) with `should contain "cam-…" but did not`, because the
    unfixed sweep never adds. A thrown `HttpRequestException` is **not** an acceptable red.
  - **(b) Guard, green before and after.** `Sweep_does_not_re_add_a_retired_stream_s_path`. Persist a
    stream, retire it (the file's own seeding pattern), and make sure no path exists. Run at least 3
    passes. Assert that `ListMediaMtxPathNamesAsync` does not contain the path and that the counter
    recorded zero adds.

  Run:
  ```sh
  dotnet test tests/Integration.Tests -c Release --filter "FullyQualifiedName~MediaMtxReconcilerIntegrationTests"
  ```
  Return the **verbatim** output: (a) fails on the assertion above, and every other fact passes.

  **Commit T002 and T003 together, and nothing else:**
  `test(3295): the sweep re-adds a path MediaMTX lost (red)`. This commit builds. Its red fact is the
  accepted red/green pair described in CLAUDE.md and ADR-0087's Consequences.
- [ ] **T004** [P] [US1] **R2: unit tests over fakes.** Create
  `tests/StreamDistribution.Infrastructure.Tests/Fakes/PathReaddFakes.cs`, a stateful runtime-list
  gateway:
  - a `Present` set, whose `GetAllPathsHealthAsync` returns it and throws a configured `ListFailure`
    when one is set;
  - `AddPathAsync` records `Added (Path, Source)` and puts the path into `Present`, and fails per path
    when configured;
  - `RemovePathAsync` records `Removed`;
  - `RepointPathAsync` records `Patches`, which must stay empty;
  - hooks `AfterListCaptured`, `BeforeAddApplied` and `AfterAddApplied`;
  - an optional shared `Calls` log;
  - the `ListConfigured*` members throw `NotSupportedException`.

  Reuse the existing `SourceRepairSnapshot` (`Fakes/SourceRepairFakes.cs`) **unedited**, along with
  `CapturingLogger` and `ManualTimeProvider`.

  Create `tests/StreamDistribution.Infrastructure.Tests/Reconciler/MediaMtxMissingPathReaddTests.cs`:
  - `A_live_stream_whose_path_mediamtx_does_not_report_is_added_with_its_persisted_source`
  - `Every_missing_path_is_added_after_mediamtx_lost_them_all`: three streams and an empty
    `Present`, giving three adds with exact sources and `readded == 3`.
  - `A_path_mediamtx_reports_is_not_added_again`: two passes, zero adds.
  - `A_retired_stream_s_missing_path_is_not_added`
  - `A_stream_retired_after_the_database_read_has_the_path_it_just_got_removed_again`.
    `AfterAddApplied` calls `snapshot.Retire(path)`. Expect `Added == [path]`, `Removed == [path]`,
    `readded == 0`, and one Information line
    `Reconciler removed re-added MediaMTX path cam-…: its stream was retired during the pass.`
  - `The_pass_never_patches_and_never_removes_a_path_it_did_not_add`. A present path with no row is
    left alone, and `Patches` is empty.
  - `An_unreadable_mediamtx_list_adds_nothing_and_propagates`. `ListFailure` is an
    `HttpRequestException(HttpRequestError.InvalidResponse, …)`. `ReaddAsync` throws it, `Added` is
    empty, and the snapshot was never listed.
  - `Mediamtx_is_read_before_the_database`. The shared `Calls` reads
    `["mediamtx-list", "database-list", "add cam-…"]`.
  - `A_refused_add_is_logged_with_its_path_and_the_other_missing_paths_are_still_added`. A 400
    `HttpRequestException` for one path gives a Warning
    `Reconciler failed to re-add missing MediaMTX path cam-…; the next sweep retries.` with that
    exception, the other path added, and nothing thrown.
  - `A_repeated_refusal_warns_once_then_logs_debug_until_ten_minutes_pass`. Use `ManualTimeProvider`.
    Three passes give one Warning and two Debug lines
    `Reconciler still cannot re-add MediaMTX path cam-… (HttpRequestException 400); …`. Advance
    10 minutes and the next pass Warns again.
  - `No_log_line_carries_the_full_source_only_its_origin`. With persisted source
    `rtsp://cam/SECRET?token=SECRET`, the Information line ends `-> rtsp://cam.`, and no entry (message
    or exception text) contains `SECRET`.

  Run:
  ```sh
  dotnet test tests/StreamDistribution.Infrastructure.Tests -c Release --filter "FullyQualifiedName~MediaMtxMissingPathReadd"
  ```
  Return the **verbatim compile error** naming `MediaMtxMissingPathReadd`. **Do not commit**; hand the
  files to T010.

## Phase 1b: Adversarial (test-adversary)

- [ ] **T005** [US1] Create `tests/StreamDistribution.Infrastructure.Tests/Reconciler/MediaMtxMissingPathReaddRaceTests.cs`.
  It depends on T004's fake. Write one fact per row of plan §3's table, each driven by the fake hooks
  at that exact interleaving point:
  - retire between the MediaMTX read and the database read, which gives no add;
  - retire after the database read with its delete landing before our add, which gives add then delete;
  - retire with its delete landing after our add;
  - retire after our re-read.

  Then hunt further, and report every finding whether or not it fails:
  - a **non-`HttpRequestException`** per-path failure (Polly's `TimeoutRejectedException` if the
    project resolves it, otherwise `TimeoutException`) is isolated to its path, unlike the boot pass's
    N1;
  - a failing compensating delete logs
    `Reconciler failed to remove re-added MediaMTX path cam-… after its stream was retired; …` and the
    pass continues;
  - cancellation mid-pass propagates, and nothing further is added;
  - a 250-path burst after a total loss gives exactly one add per path, in one pass, with no early exit;
  - a concurrent provision's add lands between our list and our add, which gives no exception and one
    path;
  - two failing paths give two Warnings, because the throttle is per path;
  - a path that recovers, or leaves the database, drops out of the throttle state, so memory is
    bounded;
  - a repoint between the database read and the add: assert the pass wrote only the snapshot's value
    and sent no PATCH, because divergence is the repair's job next tick.

  Return the compile errors and the findings. Not committed alone; hand to T010.

## Phase 2: Green (backend-engineer; may not edit, delete, skip or relax any test above)

Brief: the verbatim output from T003 and T004/T005 is the target.

- [ ] **T010** [US1] `src/StreamDistribution/Infrastructure/Log.cs`: add the four new `[LoggerMessage]`s
  from plan §5, with these exact templates. `ReconcilerReaddedMissingPath` is reused, not duplicated.
- [ ] **T011** [US1] `src/StreamDistribution/Infrastructure/Reconciler/MediaMtxMissingPathReadd.cs`
  (new, `internal sealed`, constructor `(ILogger logger, TimeProvider timeProvider)`). Implement plan §3:
  - guards with `Ensure.That(...)`;
  - `GetAllPathsHealthAsync` read first, and nothing caught around it;
  - then `ListLiveSourcesAsync`;
  - per missing path: add, then `ReadCommittedSourceAsync` (`Option<StreamSourceUrl>`), and on
    `None` the yield delete with its own catch;
  - `catch (Exception) when (!cancellationToken.IsCancellationRequested)` per path;
  - the per-path `WarningRepeatGate<ReaddFailure>` throttle, pruned at the end of each pass;
  - sources logged only as `UrlRedaction.ToOrigin(...)`.

  House rules: `var`; collection expressions; no leading underscore; handlers destructure tuples; no
  `ConfigureAwait`; methods ≤ 30 LOC (advisory, ADR-0084); comments only where the reason is
  invisible (the §3 retire row deserves one line pointing at spec 318).
- [ ] **T012** [US1] `src/StreamDistribution/Infrastructure/Reconciler/MediaMtxSourceRepairSweep.cs`:
  - add the field `private readonly MediaMtxMissingPathReadd readd = new(logger, timeProvider);`;
  - in `RunPassAsync`, hoist `var snapshot = new StreamSourceSnapshot(context);`, call
    `repair.RepairAsync(gateway, snapshot, …)`, **then** `readd.ReaddAsync(gateway, snapshot, …)`, and
    then `failures.Clear()`;
  - extend the `<summary>` by one clause, saying it also re-adds a live stream's path that MediaMTX
    does not report.

  Nothing else in the file changes.

  **Commit T010-T012 with T004 and T005:**
  `fix(3295): the sweep re-adds a MediaMTX path that MediaMTX has lost`.

## Phase 3: Verify

- [ ] **T020** Local: `dotnet build -c Release` is clean, with no new warnings (advisory
  IDE1006/S-rules noted). Then run, all green:
  ```sh
  dotnet test tests/StreamDistribution.Infrastructure.Tests -c Release
  dotnet test tests/StreamDistribution.Application.Tests -c Release
  dotnet test tests/Architecture.Tests -c Release
  ```
  Also run `dotnet test tests/Integration.Tests -c Release --filter "Category=FixtureLogic"`, which
  confirms no composition snapshot moved.
- [ ] **T021** Integration (Docker locally, and CI as authority). T003(a) is now **green**. These pass
  **unmodified**:
  - `MediaMtxReconcilerPassCharacterisationTests` (C7);
  - every other `MediaMtxReconcilerIntegrationTests` fact;
  - `MediaMtxSourceRepairLogVolumeIntegrationTests` (with T002's doubles);
  - `StreamHealthTransitionTests` and `UnresolvedFabAuditRowIntegrationTests`;
  - `ProvisionRetireRaceIntegrationTests` and `RetireStreamIntegrationTests`.

  Note per-commit build for both commits (ADR-0087).
- [ ] **T022** Phase 5 (`/verify`, plan §8): restart a real `mediamtx` under a running
  stream-distribution on the dev stack, with at least 1 camera at `rtsp://fixture-video:8554/loop` on
  a wall. Record t0, t1 and t2 **twice**. Put the figures in the PR as an §Availability observation,
  with §IV written as `N/A — control plane; no leg's per-frame path changes`.

## Phase 4: Review

- [ ] **T030** Run `backend-reviewer`, then `/code-review`, then `security-reviewer` together with
  `/security-review` (path lifecycle, ADR-0161). Every finding is either fixed by the engineer or
  refused in writing in the PR body.

## Dependencies

```
T001 ──► T002 [P] ─┐
     ├─► T003 [P] ─┴─► commit "test(3295) … (red)"
     └─► T004 [P] ──► T005 ──► T010 ──► T011 ──► T012 ──► commit "fix(3295) …" ──► T020 ──► T021 ──► T022 ──► T030
```

T002, T003 and T004 own disjoint files and can run in parallel. T005 needs T004's fake. Phase 2 is
strictly sequential.

## Follow-ups for the orchestrator (not tasks of this spec)

- The boot pass's N1 (`HttpRequestException`-only catch, `MediaMtxReconciler.cs:210,244`) and N2
  (database read before MediaMTX, `:146-161`). File them as a bug, or note them on #3329. After this
  spec, their re-add consequence is bounded to one interval, and their orphan consequence is not
  bounded at all.
- ADR-0153's StreamDistribution evidence row has been stale since spec 378: it says "one-shot startup
  mutators" and there is now a periodic one as well. A human should decide whether that row needs an
  amendment.
