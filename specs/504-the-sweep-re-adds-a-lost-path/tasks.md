# Tasks 504: The sweep re-adds a path MediaMTX has lost

**Spec**: [spec.md](./spec.md). **Plan**: [plan.md](./plan.md). **Issue**: #3295. This is a
feature-level issue; there are no per-task issues. Board membership on Project #13 could not be read
from this session because the token lacks `read:project`. The orchestrator claimed the card at step 0
and is responsible for it.

**Revision 2 (2026-12-10).** Phases 0, 1 and 1b ran against revision 1 and are recorded as done
below, with their commits. The adversarial pass then forced four decisions (spec §5, D1 to D4). The
new **Phase 1c** brings the spec 504 tests in line with them, before any production code is written.
Phase 2 is the engineer's, and it starts only after Phase 1c is committed.

**Phase 4a colour: RED** (behaviour-changing).

- **T003(a) is the ADR-0139 evidence.** It must be observed **failing on an assertion** against
  unchanged production code, and its output is quoted verbatim in the PR. T041 keeps it that way.
- The unit and adversarial facts compile against the skeleton from `03c86402`. Against it they fail
  with `NotImplementedException`, which is necessary but **not sufficient** for a revision-2 decision
  fact; see the Phase 1c gate.
- A new-behaviour test that arrives green is a phase-4 failure: stop and report it, do not adjust it.
- T002, T003(b), T042 and T043 are **guards**, expected green both before and after the fix.

**Adversarial pass: done** (`cb888d12`, 12 facts). Its risks 1 to 8 are decided or accepted in spec
§5 and §6.

**Engineer:** `backend-engineer` (T010-T012). **Test-writer:** T001-T004, T030-T043.
**Test-adversary:** T005 (done).
**Security-sensitive: yes** (path lifecycle, ADR-0161's orphan window), so phase 6 runs
`security-reviewer` alongside `backend-reviewer` and `/code-review`.

**Docker is up locally** (Docker Desktop 29.5.2, checked 2026-12-10), so the integration facts can be
run here. CI stays authoritative. Run one Aspire stack at a time: check `docker ps` first.

**Forbidden in every task:**

- Production code you may not touch: `MediaMtxReconciler.cs`, `MediaMtxSourceRepair.cs`,
  `SourceRepairFailureLog.cs`, `IRtspGateway.cs`, `MediaMtxRtspGateway*.cs`,
  `IStreamSourceSnapshot.cs`, `StreamSourceSnapshot.cs`, `MediaMtxSourceRepairOptions.cs`,
  `StreamDistributionInfrastructureModule.cs`, `IntegrationLaneOverrides.cs`, `AppHost.cs`,
  `Shared.Contracts` and every other context.
- Test code you may not touch: **any existing assertion outside spec 504's own files** (including all
  of C7), `Fakes/SourceRepairFakes.cs`, the files of spec 099 and of
  `UnresolvedFabAuditRowIntegrationTests`, and the shard filters (both integration classes used here
  are already in shard-2). Spec 504's own files are listed in plan §7 and may be rewritten **only as
  Phase 1c says**. No spec 504 fact is deleted: a superseded fact is rewritten to the new rule.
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

## Phase 0: Baseline (test-writer) — done

- [x] **T001** [US1] Baseline pass counts recorded before `03c86402`.

## Phase 1: Red (test-writer) — done against revision 1

- [x] **T002** [P] [US1] Guard: the two log-volume doubles answer the runtime list (`12e19157`).
- [x] **T003** [P] [US1] Integration (a) red and (b) guard in `MediaMtxReconcilerIntegrationTests`
  (`12e19157`). T041 changes (a)'s last assertion.
- [x] **T004** [P] [US1] `Fakes/PathReaddFakes.cs` and `Reconciler/MediaMtxMissingPathReaddTests.cs`
  (`151e9542`).

## Phase 1b: Adversarial (test-adversary) — done

- [x] **T005** [US1] `Reconciler/MediaMtxMissingPathReaddRaceTests.cs` (`151e9542`) and
  `Reconciler/MediaMtxMissingPathReaddAdversarialTests.cs` (`cb888d12`).

## Phase 1c: Revision 2 (test-writer; production code untouched)

All names below are in `tests/StreamDistribution.Infrastructure.Tests/` unless a path says otherwise.
"Revision 1" means plan §3 as committed in `dc3b9112`: it caught every add failure per path, kept the
add on a failed re-read, and pruned throttle state at the end of every pass.

**Gate for every decision fact (T031 to T035).** Report two things for each:

1. the verbatim failure against the skeleton;
2. the revision-1 behaviour it rejects, with the assertion that behaviour fails.

If the adversary's revision-1 reference implementation is still at hand, also run the fact against it
and quote that failure. A decision fact that revision 1 would pass is not a decision fact: report it
and do not commit it.

- [ ] **T030** [US1] **Fake: `Fakes/PathReaddFakes.cs`.** Every change must leave the existing facts'
  meaning intact.
  - `Present` keeps a source per path. `MarkPresent(path)` keeps its signature, and gains an overload
    `MarkPresent(path, source)`. `SourceOf(path)` returns it.
  - **An add for a path already present behaves like the real gateway's 400 → GET → success branch**
    (`MediaMtxRtspGateway.cs:77-85`): it returns normally, leaves the stored source unchanged, and
    records the path in a new `AlreadyRegistered` list, not in `Added`.
  - `FailEveryAddWith(Exception)` makes every add throw that instance. The attempt is still written to
    `Calls` first, as now.
  - `RemoveFailure`, when set, makes `RemovePathAsync` throw it after writing `remove {path}` to
    `Calls`. Removing an absent path still succeeds, as the real gateway's 404 does.
  - Run all three spec 504 unit files. Everything that was red stays red for the same reason, and
    nothing turns green.

- [ ] **T031** [US1] **D1 theory, a rewrite in `Reconciler/MediaMtxMissingPathReaddRaceTests.cs`.**
  - Replace `A_non_http_failure_for_one_path_is_isolated_to_that_path` with
    `[Theory] An_add_failure_that_is_not_a_refusal_ends_the_pass_at_that_add`, using `MemberData`.
  - The ten cases:
    1. `HttpRequestException` 401;
    2. 403;
    3. 429;
    4. 500;
    5. 503;
    6. `HttpRequestException(HttpRequestError.ConnectionError, …)` with no status;
    7. Polly `TimeoutRejectedException`;
    8. Polly `BrokenCircuitException`;
    9. `TaskCanceledException` with an inner `TimeoutException`, while the caller's token is **not**
       cancelled;
    10. `InvalidOperationException`.
  - Arrange: three live streams, none present, `Calls = []`, and `FailEveryAddWith(failure)`.
  - Assert:
    - `ReaddAsync` throws, and the thrown exception `ShouldBeSameAs(failure)`;
    - exactly **one** `add …` entry in `Calls`;
    - `snapshot.CommittedReads` is empty;
    - no log entry at Warning or Debug.
  - **Red, skeleton**: `NotImplementedException` is not the same instance.
  - **Red, revision 1**: `Should.ThrowAsync` reports that nothing was thrown, and three adds were
    attempted.

- [ ] **T032** [US1] **D1, a rewrite in `Reconciler/MediaMtxMissingPathReaddAdversarialTests.cs`.**
  - Rename `A_client_timeout_surfacing_as_a_cancellation_nobody_requested_is_isolated_to_its_path` to
    `A_client_timeout_surfacing_as_a_cancellation_nobody_requested_ends_the_pass_without_a_path_warning`.
  - Keep its `TaskCanceledException`, and apply it with `FailEveryAddWith`.
  - Assert:
    - the same instance propagates;
    - one add attempt;
    - `Added` is empty;
    - **no** Warning.
  - Its own point, beyond T031 case 9: the pass must not filter `OperationCanceledException` on type
    alone, and must not log the timeout per path.
  - **Red, revision 1**: nothing thrown, and one Warning with the old text.

- [ ] **T033** [US1] **D3, a rewrite in the adversarial file.**
  - Rename `A_re_read_that_fails_is_logged_for_its_path_and_never_taken_for_a_retirement` to
    `A_re_read_that_fails_takes_the_add_back_and_ends_the_pass`.
  - Arrange: two live streams, none present, and `Calls = []`. `CommittedReadOverride` throws the same
    `InvalidOperationException outage` for **every** path, so the test does not depend on iteration
    order.
  - Assert:
    - the thrown exception `ShouldBeSameAs(outage)`;
    - exactly one `add …` and then one `remove …` for the **same** path, in that order, in `Calls`;
    - `Present` does not contain that path;
    - exactly one Information line
      `Reconciler removed re-added MediaMTX path {path}: its stream could not be confirmed live; the next sweep retries.`;
    - no Warning;
    - no `Reconciler re-added missing MediaMTX path` line.
  - **Red, revision 1**: nothing thrown, `Removed` empty, two adds, and one Warning.

- [ ] **T034** [US1] **A5, a rewrite in the adversarial file.**
  - Replace `Every_change_of_failure_for_the_same_path_warns_again_inside_ten_minutes`, whose premise
    of many per-path failure kinds D1 removed, with
    `A_systemic_failure_between_two_refusals_neither_warns_for_the_path_nor_re_arms_its_refusal_warning`.
  - Arrange one live stream, not present, and run three passes:
    - pass 1: a refusal (400). The pass returns.
    - pass 2: an `HttpRequestException` 503 for the same path. Assert the pass throws that instance.
    - pass 3: a refusal (400). The pass returns.
  - Assert: Warnings == 1, and exactly one Debug
    `Reconciler still cannot re-add MediaMTX path {path} (HttpRequestException 400); …`.
  - **Red, revision 1**: Warnings == 3 (400, then a changed outcome 503, then 400 again).
  - **Red, a prune-in-`finally` mutant**: Warnings == 2.

- [ ] **T035** [US1] **D3, a new fact in the race file** next to
  `A_failing_compensating_delete_is_logged_and_the_pass_continues`, which stays as it is.
  - Name: `A_take_back_that_fails_after_a_failed_re_read_warns_that_the_path_may_stay_and_rethrows_the_re_read_failure`.
  - Arrange: one live stream, not present; the re-read throws `outage`; and
    `RemoveFailure = HttpRequestException 500 deleteFailure`.
  - Assert:
    - the thrown exception `ShouldBeSameAs(outage)`, **not** `deleteFailure`;
    - one Warning, exactly
      `Reconciler failed to remove unconfirmed re-added MediaMTX path {path}; if its stream was retired the path stays until the next restart.`,
      whose `Exception` is `deleteFailure`.
  - **Red, revision 1**: nothing thrown, and no remove attempted.

- [ ] **T036** [US1] **Strengthen the weak facts the adversary listed** (red against the skeleton only;
  each must catch the mutant named).
  - In the race file:
    - `A_concurrent_provision_s_add_between_our_list_and_our_add_gives_no_exception_and_one_path`:
      - `AfterListCaptured` calls `MarkPresent(Path, "rtsp://10.0.8.7/provisioned")`;
      - assert `AlreadyRegistered == [Path]`, `SourceOf(Path) == "rtsp://10.0.8.7/provisioned"`,
        `Removed` and `Patches` empty, and `readded == 1` (D4);
      - **mutants caught**: remove-then-add, or a patch.
    - `A_retire_whose_delete_lands_after_our_add_leaves_the_path_to_that_delete`:
      - the retire's delete happens **inside** `AfterAddApplied` (`snapshot.Retire(Path)`, then
        `g.RemovePathAsync(Path, …)`), and the test makes no removal of its own after the pass;
      - assert `Present` lacks `Path`, `readded == 0`, and no Warning (our second delete of an
        already-absent path is harmless);
      - **mutant caught**: no re-read.
    - `A_retire_after_our_re_read_keeps_the_add_and_counts_it`:
      - add `snapshot.CommittedReads.ShouldBe([Path])`;
      - **mutant caught**: reading twice.
    - `A_path_that_recovers_starts_a_fresh_throttle_when_it_fails_again`:
      - run 5 passes: refused, refused, recovered, lost and refused, refused;
      - assert Warnings == 2 **and** still-failing Debug == 2;
      - **mutants caught**: no throttle (4 Warnings), and never pruning (1).
    - `A_path_that_leaves_the_database_forgets_its_throttle_state`:
      - the same five-pass shape, with "left the database" in place of "recovered";
      - assert Warnings == 2 and Debug == 2.
    - `A_repoint_between_the_database_read_and_the_add_writes_only_the_snapshot_value_and_sends_no_patch`:
      - add `Removed` empty, `Present` contains `Path`, and `readded == 1`;
      - **mutant caught**: a moved source taken for a retirement.
  - **Already covered, no change**:
    - `No_log_line_carries_the_full_source_only_its_origin`: the adversarial
      `A_stored_source_a_hand_rolled_origin_would_misread_is_logged_as_the_placeholder` closes it.
    - `An_unreadable_mediamtx_list_adds_nothing_and_propagates`: the adversarial
      `A_list_read_that_times_out_adds_nothing_and_propagates` closes it.
    - The parallel burst: the adversarial `A_burst_of_lost_paths_is_added_one_at_a_time` closes it,
      with a yielding probe.
  - **Unchanged and still valid under D1**: `A_refused_add_is_logged_with_its_path_and_the_other_missing_paths_are_still_added`,
    `A_repeated_refusal_warns_once_then_logs_debug_until_ten_minutes_pass`,
    `Two_failing_paths_give_two_warnings_because_the_throttle_is_per_path`, and every other spec 504
    fact not named here.

- [ ] **T041** [P] [US1] **Integration (a), robust (adversary risk 3).** In
  `tests/Integration.Tests/StreamDistribution/MediaMtxReconcilerIntegrationTests.cs`:
  - `CountingGateway` records, for each `AddPathAsync`, the `Lists` value at that moment. The repair
    lists once per tick before the re-add runs, so that value is the tick number.
  - (a) runs `RunSweepAsync(minimumPasses: 5)`.
  - Keep assertions 1 to 3 and their order.
  - Replace `counters.Adds.ShouldBe(1)` with:
    - `AddTicks` is not empty;
    - every tick in it is `<= AddTicks[0] + 1`;
    - `Lists >= AddTicks[0] + 3`.

    Together these say there are no adds in at least the last two ticks. One extra add in the tick
    straight after the first is tolerated: it is idempotent, and D2 says it does not happen.
  - **Expected red is unchanged**: `should contain "cam-…" but did not`, at assertion 1.

- [ ] **T042** [P] [US1] **Guard, green before and after: the repair runs first, and a runtime-list
  failure does not stop it (adversary risk 4).**
  - A new fact in `MediaMtxReconcilerIntegrationTests`:
    `Sweep_repairs_a_diverged_path_first_even_when_the_runtime_list_cannot_be_read`.
  - Changes to `CountingGateway`:
    - an optional `RuntimeListFailure` that `GetAllPathsHealthAsync` throws, for example
      `new HttpRequestException(HttpRequestError.InvalidResponse, "unreadable page")`;
    - a shared `Calls` log of `configured-list`, `repoint`, `runtime-list` and `add`.
  - Arrange:
    1. `PersistStreamAsync(camera, "rtsp://10.0.8.2/h264")`.
    2. `AddMediaMtxPathAsync(client, path, "rtsp://10.0.8.1/h264")`, so the path is diverged.
  - Run at least 2 passes.
  - Assert:
    - `ReadConfiguredSourceAsync(client, path) == "rtsp://10.0.8.2/h264"`;
    - the first `repoint` in `Calls` comes before the first `runtime-list` (true when there is none);
    - `Calls` has no `add`.
  - **Must be observed green on unchanged code.** Unchanged code never reads the runtime list. After
    the fix the re-add throws only after the repair has returned.

- [ ] **T043** [P] [US1] **Guard, green: the pinned MediaMTX runs every configured path at once (D2).**
  - Append to `tests/Integration.Tests/StreamDistribution/MediaMtxRtspGatewayIntegrationTests.cs`:
    `A_path_added_through_the_control_api_is_in_the_runtime_list_on_the_very_next_read`.
  - For 10 fresh canonical paths, with sources `rtsp://10.0.8.{n}/h264` (unreachable on purpose, so
    the paths are not ready):
    1. call the real gateway's `AddPathAsync`;
    2. then, immediately, `GetAllPathsHealthAsync()`.
  - Assert each time that the key set contains the path.
  - **Green on unchanged code.** It fails only if a MediaMTX bump introduces the "configured but not
    running" window that D2 relies on not existing. Then reopen D2, not this test.

**Run** after T030 to T043:

```sh
dotnet test tests/StreamDistribution.Infrastructure.Tests -c Release --filter "FullyQualifiedName~MediaMtxMissingPathReadd"
dotnet test tests/Integration.Tests -c Release --filter "FullyQualifiedName~MediaMtxReconcilerIntegrationTests|FullyQualifiedName~MediaMtxRtspGatewayIntegrationTests|FullyQualifiedName~MediaMtxSourceRepairLogVolumeIntegrationTests"
```

Return the verbatim output:

- every unit fact red;
- (a) red on assertion 1;
- (b), T042 and T043 green;
- every pre-existing fact green.

**Commits**, each building on its own:

- `test(stream-distribution): the re-add pass ends on a systemic failure and takes back an unconfirmed add (red)`
  — T030 to T036.
- `test(stream-distribution): pin repair-first and the pinned MediaMTX's runtime list on the real stack`
  — T041 to T043.

## Phase 2: Green (backend-engineer; may not edit, delete, skip or relax any test above)

Brief: the verbatim output from Phase 1 and Phase 1c is the target.

- [ ] **T010** [US1] `src/StreamDistribution/Infrastructure/Log.cs`: add the **six** new
  `[LoggerMessage]`s from plan §5 (rows 2 to 7), with exactly those templates and levels.
  `ReconcilerReaddedMissingPath` is reused, not duplicated.
- [ ] **T011** [US1] `src/StreamDistribution/Infrastructure/Reconciler/MediaMtxMissingPathReadd.cs`
  (the skeleton from `03c86402`; `internal sealed`, constructor `(ILogger logger, TimeProvider timeProvider)`).
  Implement plan §3 **as revised**:
  - guards with `Ensure.That(...)`;
  - the `GetAllPathsHealthAsync` read first, with nothing caught around it, then
    `ListLiveSourcesAsync`, also uncaught;
  - missing paths one at a time, in the order the snapshot returns them;
  - around the add, **only** `catch (HttpRequestException refusal) when (refusal.StatusCode == HttpStatusCode.BadRequest)`.
    Everything else propagates (D1);
  - `ConfirmAsync` and `TakeBackAsync` as in plan §3:
    - `None` → take back and continue;
    - re-read throws (not the caller's cancellation) → take back, then rethrow the **same** instance
      with `ExceptionDispatchInfo.Capture(…).Throw()` (D3);
  - the per-path `WarningRepeatGate<ReaddFailure>`, pruned **only after the loop completes** (A5);
  - sources logged only as `UrlRedaction.ToOrigin(...)`.

  House rules: `var`; collection expressions; no leading underscore; no `ConfigureAwait`; methods
  ≤ 30 LOC (advisory, ADR-0084); comments only where the reason is invisible. Two deserve one line
  each: the 400-only catch (`// spec 504 D1`) and the take-back on a failed re-read
  (`// ADR-0161; spec 504 D3`).
- [ ] **T012** [US1] `src/StreamDistribution/Infrastructure/Reconciler/MediaMtxSourceRepairSweep.cs`:
  - add the field `private readonly MediaMtxMissingPathReadd readd = new(logger, timeProvider);`;
  - in `RunPassAsync`, hoist `var snapshot = new StreamSourceSnapshot(context);`, call
    `repair.RepairAsync(gateway, snapshot, …)`, **then** `readd.ReaddAsync(gateway, snapshot, …)`,
    and then `failures.Clear()`;
  - extend the `<summary>` by one clause, saying it also re-adds a live stream's path that MediaMTX
    does not report.

  Nothing else in the file changes; the existing `catch … when (!stoppingToken.IsCancellationRequested)`
  is what turns D1's and D3's propagation into one throttled sweep Warning.

  **Commit T010-T012:** `fix(stream-distribution): the sweep re-adds a MediaMTX path that MediaMTX has lost`.

## Phase 3: Verify

- [ ] **T050** Local: `dotnet build -c Release` is clean, with no new warnings (advisory
  IDE1006/S-rules noted). Then run, all green:
  ```sh
  dotnet test tests/StreamDistribution.Infrastructure.Tests -c Release
  dotnet test tests/StreamDistribution.Application.Tests -c Release
  dotnet test tests/Architecture.Tests -c Release
  ```
  Also run `dotnet test tests/Integration.Tests -c Release --filter "Category=FixtureLogic"`, which
  confirms no composition snapshot moved.
- [ ] **T051** Integration (Docker locally, and CI as authority). T003(a) is now **green**. These pass
  **unmodified**:
  - `MediaMtxReconcilerPassCharacterisationTests` (C7);
  - every other `MediaMtxReconcilerIntegrationTests` fact, including T042;
  - `MediaMtxRtspGatewayIntegrationTests`, including T043;
  - `MediaMtxSourceRepairLogVolumeIntegrationTests` (with T002's doubles);
  - `StreamHealthTransitionTests` and `UnresolvedFabAuditRowIntegrationTests`;
  - `ProvisionRetireRaceIntegrationTests` and `RetireStreamIntegrationTests`.

  Note the per-commit build for every commit on the branch (ADR-0087).
- [ ] **T052** Phase 5 (`/verify`, plan §8). With at least 1 camera at
  `rtsp://fixture-video:8554/loop` on a wall:
  - restart a real `mediamtx` under a running stream-distribution, and record t0, t1 and t2
    **twice**;
  - **also** stop `mediamtx` for two sweep intervals, and quote the one `MediaMtxSourceRepairSweep pass failed; the next tick retries.`
    Warning, the Debug lines after it, and the absence of any per-path re-add Warning (D1).

  Put the figures in the PR as an §Availability observation, with §IV written as
  `N/A — control plane; no leg's per-frame path changes`.

## Phase 4: Review

- [ ] **T060** Run `backend-reviewer`, then `/code-review`, then `security-reviewer` together with
  `/security-review` (path lifecycle, ADR-0161). Every finding is either fixed by the engineer or
  refused in writing in the PR body.

## Dependencies

```
done: T001 ─► T002, T003, T004 ─► T005
Phase 1c:  T030 ─► T031 ─► T032 ─► T033 ─► T034 ─► T035 ─► T036 ─┐   (one owner: three files share PathReaddFakes)
           T041 [P] ─► T042 ─────────────────────────────────────┤   (MediaMtxReconcilerIntegrationTests)
           T043 [P] ─────────────────────────────────────────────┘   (MediaMtxRtspGatewayIntegrationTests)
                                                                  └─► T010 ─► T011 ─► T012 ─► T050 ─► T051 ─► T052 ─► T060
```

There are three disjoint file sets in Phase 1c:

- **T030 to T036**: the unit files and the fake. These run in sequence, because they share the fake.
- **T041 and T042**: one integration file.
- **T043**: the gateway integration file.

The three sets can run in parallel; only the two integration sets need Docker. Phase 2 is strictly
sequential, and it waits for both Phase 1c commits.

## Follow-ups for the orchestrator (not tasks of this spec)

- The boot pass's N1 (`HttpRequestException`-only catch, `MediaMtxReconciler.cs:210,244`) and N2
  (database read before MediaMTX, `:146-161`). File them as a bug, or note them on #3329. After this
  spec, their re-add consequence is bounded to one interval, and their orphan consequence is not
  bounded at all.
- **Adversary risk 5**: one unreadable `streams` row (a value object rejecting a stored path or source,
  `StreamConfiguration.cs:60,67`) makes `ListLiveSourcesAsync` throw. That blocks the repair, the
  re-add and the boot pass for every stream. This is pre-existing. Row-level tolerance across all three
  readers is its own issue.
- ADR-0153's StreamDistribution evidence row has been stale since spec 378: it says "one-shot startup
  mutators" and there is now a periodic one as well. A human should decide whether that row needs an
  amendment.
- The same stop-on-systemic rule (D1) may suit `MediaMtxSourceRepair`. In steady state it touches only
  diverged paths, so its storm is bounded by divergence, not by camera count. It is not needed for
  this fix.
