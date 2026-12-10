# Tasks 504: The sweep re-adds a path MediaMTX has lost

**Spec**: [spec.md](./spec.md). **Plan**: [plan.md](./plan.md). **Issue**: #3295. This is a
feature-level issue; there are no per-task issues. Board membership on Project #13 could not be read
from this session because the token lacks `read:project`. The orchestrator claimed the card at step 0
and is responsible for it.

**Revision 2 (2026-12-10).** Phases 0, 1 and 1b ran against revision 1 and are recorded as done
below, with their commits. The adversarial pass then forced four decisions (spec §5, D1 to D4). The
new **Phase 1c** brings the spec 504 tests in line with them, before any production code is written.
Phase 2 is the engineer's, and it starts only after Phase 1c is committed.

**Revision 3 (2026-12-10).** Phases 1c and 2 are done (`15fe5af4`, `35a3e048`, `9db42115`), and phase 6
reviewed the fix. Two security should-fixes and the backend findings are decided in spec §5, D5 to
D8, with the full list in spec §9. The new phases:

- **Phase 1d** (test-writer): the revision-3 tests, red against `9db42115`;
- **Phase 2b** (engineer): the code;
- **Phases 3 and 4**: run again.

**The revision-3 gate.**

- `9db42115` is the baseline, and it is green.
- Every Phase 1d fact marked **red** must be observed failing **on an assertion** against it, with the
  verbatim output quoted.
- Every fact marked **guard** must be observed green against it.
- A red-marked fact that arrives green is a stop-and-report, not an adjustment.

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

**Engineer:** `backend-engineer` (T010-T012; revision 3: T100-T102). **Test-writer:** T001-T004,
T030-T043; revision 3: T081-T092.
**Test-adversary:** T005 (done).
**Security-sensitive: yes** (path lifecycle, ADR-0161's orphan window), so phase 6 runs
`security-reviewer` alongside `backend-reviewer` and `/code-review`.

**Docker is up locally** (Docker Desktop 29.5.2, checked 2026-12-10), so the integration facts can be
run here. CI stays authoritative. Run one Aspire stack at a time: check `docker ps` first.

**Forbidden in every task:**

- Production code you may not touch: `MediaMtxReconciler.cs`, `MediaMtxSourceRepair.cs`,
  `SourceRepairFailureLog.cs`, `IRtspGateway.cs`, `MediaMtxRtspGateway*.cs`,
  `IStreamSourceSnapshot.cs` (except its doc comment, T102), `StreamSourceSnapshot.cs`,
  `MediaMtxSourceRepairOptions.cs`,
  `StreamDistributionInfrastructureModule.cs`, `IntegrationLaneOverrides.cs`, `AppHost.cs`,
  `Shared.Contracts` and every other context.
- Test code you may not touch: **any existing assertion outside spec 504's own files** (including all
  of C7), `Fakes/SourceRepairFakes.cs`, the files of spec 099 and of
  `UnresolvedFabAuditRowIntegrationTests`, and the shard filters (both integration classes used here
  are already in shard-2). Spec 504's own files are listed in plan §7 and may be rewritten **only as
  Phase 1c and Phase 1d say**. No spec 504 fact is deleted: a superseded fact is rewritten to the new
  rule. `MediaMtxSourceRepairLogVolumeIntegrationTests` is **append-only** for T090: a new fact and a
  new double, with no existing line changed.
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

## Phase 1c: Revision 2 (test-writer; production code untouched) — done (`15fe5af4`, `35a3e048`)

All names below are in `tests/StreamDistribution.Infrastructure.Tests/` unless a path says otherwise.
"Revision 1" means plan §3 as committed in `dc3b9112`: it caught every add failure per path, kept the
add on a failed re-read, and pruned throttle state at the end of every pass.

**Gate for every decision fact (T031 to T035).** Report two things for each:

1. the verbatim failure against the skeleton;
2. the revision-1 behaviour it rejects, with the assertion that behaviour fails.

If the adversary's revision-1 reference implementation is still at hand, also run the fact against it
and quote that failure. A decision fact that revision 1 would pass is not a decision fact: report it
and do not commit it.

- [x] **T030** [US1] **Fake: `Fakes/PathReaddFakes.cs`.** Every change must leave the existing facts'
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

- [x] **T031** [US1] **D1 theory, a rewrite in `Reconciler/MediaMtxMissingPathReaddRaceTests.cs`.**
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

- [x] **T032** [US1] **D1, a rewrite in `Reconciler/MediaMtxMissingPathReaddAdversarialTests.cs`.**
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

- [x] **T033** [US1] **D3, a rewrite in the adversarial file.**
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

- [x] **T034** [US1] **A5, a rewrite in the adversarial file.**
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

- [x] **T035** [US1] **D3, a new fact in the race file** next to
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

- [x] **T036** [US1] **Strengthen the weak facts the adversary listed** (red against the skeleton only;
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

- [x] **T041** [P] [US1] **Integration (a), robust (adversary risk 3).** In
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

- [x] **T042** [P] [US1] **Guard, green before and after: the repair runs first, and a runtime-list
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

- [x] **T043** [P] [US1] **Guard, green: the pinned MediaMTX runs every configured path at once (D2).**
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

## Phase 2: Green (backend-engineer; may not edit, delete, skip or relax any test above) — done (`9db42115`)

Brief: the verbatim output from Phase 1 and Phase 1c is the target.

- [x] **T010** [US1] `src/StreamDistribution/Infrastructure/Log.cs`: add the **six** new
  `[LoggerMessage]`s from plan §5 (rows 2 to 7), with exactly those templates and levels.
  `ReconcilerReaddedMissingPath` is reused, not duplicated.
- [x] **T011** [US1] `src/StreamDistribution/Infrastructure/Reconciler/MediaMtxMissingPathReadd.cs`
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
- [x] **T012** [US1] `src/StreamDistribution/Infrastructure/Reconciler/MediaMtxSourceRepairSweep.cs`:
  - add the field `private readonly MediaMtxMissingPathReadd readd = new(logger, timeProvider);`;
  - in `RunPassAsync`, hoist `var snapshot = new StreamSourceSnapshot(context);`, call
    `repair.RepairAsync(gateway, snapshot, …)`, **then** `readd.ReaddAsync(gateway, snapshot, …)`,
    and then `failures.Clear()`;
  - extend the `<summary>` by one clause, saying it also re-adds a live stream's path that MediaMTX
    does not report.

  Nothing else in the file changes; the existing `catch … when (!stoppingToken.IsCancellationRequested)`
  is what turns D1's and D3's propagation into one throttled sweep Warning.

  **Commit T010-T012:** `fix(stream-distribution): the sweep re-adds a MediaMTX path that MediaMTX has lost`.

## Phase 1d: Revision 3 (test-writer; production code untouched; baseline `9db42115`)

File shorthand:

- **unit** = `tests/StreamDistribution.Infrastructure.Tests/Reconciler/MediaMtxMissingPathReaddTests.cs`
- **race** = `…/Reconciler/MediaMtxMissingPathReaddRaceTests.cs`
- **adversarial** = `…/Reconciler/MediaMtxMissingPathReaddAdversarialTests.cs`

Use `gateway.Calls = []` wherever a fact counts add attempts, and count entries starting with `add `.
`Refusal()` is the race file's 400 factory; add the same helper where a file lacks it. Row numbers
refer to plan §5.

**D5: a refused (path, source) waits ten minutes**

- [x] **T081** [US1] **Red, a rewrite.** unit `A_refused_add_is_logged_with_its_path_and_the_other_missing_paths_are_still_added`:
  - the expected Warning text becomes row 2,
    `Reconciler failed to re-add missing MediaMTX path {PathA}; it is retried in 10 minutes, or sooner if its source changes.`;
  - nothing else changes.
  - **Red**: Shouldly `should be "…; it is retried in 10 minutes, or sooner if its source changes." but was "…; the next sweep retries."`.
- [x] **T082** [US1] **Red, a rewrite.** unit `A_repeated_refusal_warns_once_then_logs_debug_until_ten_minutes_pass`
  becomes `A_refused_source_is_tried_once_and_warned_once_until_ten_minutes_pass`.
  1. Refuse PathA and run three passes.
  2. Assert, **first**, exactly 1 add attempt. Then Warnings == 1, and no Debug entry names PathA.
  3. `time.Advance(TimeSpan.FromMinutes(10))`, then run one pass.
  4. Assert 2 attempts and Warnings == 2.
  - **Red**: `should be 1 but was 3` (attempts).
- [x] **T083** [US1] **Guard, new.** unit `A_refused_path_is_tried_again_at_once_when_its_source_changes`.
  1. Refuse PathA with SourceA in pass 1.
  2. `snapshot.Commit(PathA, "rtsp://10.0.8.9/fixed")`, then `StopFailingAddsFor(PathA)`.
  3. Pass 2: `Added == [(PathA, "rtsp://10.0.8.9/fixed")]` and `readded == 1`.
  - **Green on `9db42115`.** It catches a window keyed on the path alone.
- [x] **T084** [US1] **Red, new: the S1 bound.** race `Two_hundred_refused_paths_cost_one_attempt_each_per_ten_minutes`.
  1. Commit 200 paths and `FailEveryAddWith(Refusal())`.
  2. Run six passes, with `time.Advance(TimeSpan.FromSeconds(10))` between them.
  3. Assert, **first**, 200 add attempts, then Warnings == 200.
  4. Advance to ten minutes after the first pass, and run one more pass: 400 attempts.
  - **Red**: `should be 200 but was 1200`.
- [x] **T085** [US1] **Red, a rewrite (A5).** adversarial
  `A_systemic_failure_between_two_refusals_neither_warns_for_the_path_nor_re_arms_its_refusal_warning`
  becomes `An_ended_pass_keeps_every_refusal_s_window`.
  1. Pass 1: Path is refused.
  2. Pass 2: `gateway.ListFailure = new HttpRequestException("unavailable", null, HttpStatusCode.ServiceUnavailable)`.
     Assert it throws that instance, then clear `ListFailure`.
  3. Pass 3: assert, **first**, exactly 1 add attempt in total, then Warnings == 1.
  - **Red**: `should be 1 but was 2`.
  - After the fix, it also catches pruning in a `finally`.
- [x] **T086** [US1] **Red, a rewrite.** adversarial `A_wall_clock_step_does_not_reopen_the_warning_for_a_path_still_failing`
  becomes `A_wall_clock_step_does_not_end_a_refusal_s_window`.
  1. Path is refused.
  2. `time.StepWallClock(TimeSpan.FromMinutes(11))`, then one pass.
  3. Assert 1 attempt, then Warnings == 1.
  - **Red**: `should be 1 but was 2`.
  - Delete `StillFailingPrefix` and `StillFailing()` once nothing uses them.
- [x] **T087** [US1] **Red, two rewrites in race.**
  - `A_path_that_recovers_starts_a_fresh_throttle_when_it_fails_again` becomes
    `A_path_whose_window_ends_and_whose_add_succeeds_starts_a_fresh_window_when_refused_again`:
    1. Pass 1: refused.
    2. Pass 2: skipped.
    3. `StopFailingAddsFor`, then `time.Advance(10 min)`.
    4. Pass 3: added.
    5. `RemovePathAsync(Path)`, then `FailAddsFor(Path, Refusal())`.
    6. Pass 4: refused.
    7. Pass 5: skipped.
    8. Assert 3 attempts, then Warnings == 2.
    - **Red**: `should be 3 but was 5`.
  - `A_path_that_leaves_the_database_forgets_its_throttle_state` becomes
    `A_path_that_leaves_the_database_forgets_its_refusal`:
    1. Pass 1: refused.
    2. Pass 2: skipped.
    3. `Retire`, then pass 3, which makes no attempt.
    4. `Commit` again.
    5. Pass 4: refused.
    6. Pass 5: skipped.
    7. Assert 2 attempts, then Warnings == 2.
    - **Red**: `should be 2 but was 4`.
  - Delete race's `StillFailing()` once it is unused.
  - Remove the duplicated Warning assertion line in `Two_failing_paths_give_two_warnings_because_the_throttle_is_per_path`.

**D6: a failed take-back is retried**

- [x] **T088** [US1] **S2, in race.**
  - **(a) Red, new.** `A_take_back_that_failed_for_a_retired_stream_is_retried_first_on_the_next_pass`.
    1. Pass 1: `AfterAddApplied` retires Path, and `RemoveFailure` is a 500. Assert `readded == 0`.
    2. Clear `RemoveFailure`, `AfterAddApplied` and `Calls`.
    3. Pass 2. Assert, **first**, that `Present` does not contain Path. Then:
       - `Calls[0] == $"remove {Path}"` and `Calls[1] == "mediamtx-list"`;
       - one Information line, exactly row 8:
         `Reconciler removed MediaMTX path {Path} whose earlier removal failed: its stream is not live.`
    4. Last, pass 1's Warning has exactly row 5's text:
       `Reconciler failed to remove re-added MediaMTX path {Path} after its stream was retired; the next sweep retries the removal.`
    - **Red**: `gateway.Present should not contain "cam-…" but did`.
  - **(b) Red, new.** `A_take_back_that_keeps_failing_ends_every_pass_before_mediamtx_is_read`.
    1. Pass 1 as in (a).
    2. Pass 2 with `RemoveFailure` still set and `Calls` cleared. Assert the thrown exception
       `ShouldBeSameAs` the delete failure, and `Calls == [$"remove {Path}"]`.
    3. Pass 3 with `RemoveFailure` cleared: `Present` lacks Path.
    - **Red**: pass 2's `Record.ExceptionAsync` is null, giving `should be same as … but was null`.
  - **(c) Guard, new.** `A_pending_take_back_whose_stream_is_live_again_is_dropped_without_a_delete`.
    1. Pass 1: `CommittedReadOverride` throws `outage`, and `RemoveFailure` is a 500. The pass throws
       `outage`, and `Present` contains Path.
    2. Clear the override and the failure (Path is still committed live), and clear `Calls`.
    3. Run passes 2 and 3.
    4. Assert there is no `remove …` in `Calls` and `Present` contains Path.
    - **Green on `9db42115`.** It catches a pending retry that deletes without re-reading.
  - **(d) Red, a rewrite.** `A_take_back_that_fails_after_a_failed_re_read_warns_that_the_path_may_stay_and_rethrows_the_re_read_failure`
    becomes `A_take_back_that_fails_after_a_failed_re_read_warns_that_the_next_sweep_retries_and_rethrows_the_re_read_failure`.
    - The expected text becomes row 7,
      `Reconciler failed to remove unconfirmed re-added MediaMTX path {Path}; the next sweep removes it unless its stream is live.`
    - **Red**: message mismatch.

**B6 and B7: names, a wait, comments**

- [x] **T089** [US1] **Guard, a rename.** race `A_retire_whose_delete_lands_after_our_add_leaves_the_path_to_that_delete`
  becomes `A_retire_whose_delete_lands_after_our_add_is_followed_by_our_own_harmless_delete`.
  - Add `gateway.Removed.ShouldBe([Path, Path])`, so that the name is what the fact checks.
  - **Green on `9db42115`.**
- [x] **T092** [US1] **Comments only.** Trim the history from the two test headers, keeping their
  why:
  - race: "Spec 504 plan §3." goes;
  - unit: "Spec 504 (#3295):" goes.

**B1: refusal state persists across ticks, on the real sweep**

- [x] **T090** [P] [US1] **Red, new, append-only.** In
  `tests/Integration.Tests/StreamDistribution/MediaMtxSourceRepairLogVolumeIntegrationTests.cs`, add
  `The_sweep_tries_a_refused_re_add_once_and_warns_once_across_ticks`, with a new double
  `AddRefusingGateway`:
  - `ListConfiguredPathSourcesAsync` returns an empty dictionary, so the repair has nothing to do;
  - `GetAllPathsHealthAsync` returns an empty dictionary and counts `RuntimeLists`;
  - `AddPathAsync` counts `Adds` and throws
    `new HttpRequestException("Response status code does not indicate success: 400 (Bad Request).", null, HttpStatusCode.BadRequest)`;
  - every other member throws `NotSupportedException`.

  Then:
  1. `SeedAsync()`, and build the sweep as `The_sweep_warns_once_for_a_patch_mediamtx_keeps_refusing`
     does (50 ms interval, `SynchronizedLogger<MediaMtxSourceRepairSweep>`).
  2. `WaitUntilAsync(() => gateway.RuntimeLists >= 4)`, then stop.
  3. Assert, **first**, `gateway.Adds.ShouldBe(1)`. Then the Warnings are exactly
     `["Reconciler failed to re-add missing MediaMTX path cam-0197a1b2-0000-7000-8000-000000000b01; it is retried in 10 minutes, or sooner if its source changes."]`.

  - **Red**: `should be 1 but was N` (N ≥ 4).
  - After the fix, it is also the B1 guard: a `MediaMtxMissingPathReadd` built per tick makes N ≥ 4
    attempts and N ≥ 4 Warnings.
- [x] **T091** [P] [US1] **Guard (B6).** In `MediaMtxReconcilerIntegrationTests`, fact (a)
  (`Sweep_re_adds_a_live_stream_s_path_that_mediamtx_lost_with_its_persisted_source`) waits on its own
  condition instead of `minimumPasses: 5`:
  ```
  counters.Lists >= 5 && (counters.AddTicks.Count == 0 || counters.Lists >= counters.AddTicks[0] + 3)
  ```
  - Bound it at 30 s as now.
  - Give `RunSweepAsync` a `Func<SweepCounters, bool>` overload; the other facts keep `minimumPasses`.
  - The assertions do not change.
  - **Green on `9db42115`.** The first clause keeps the pre-fix red at assertion 1, because without an
    add the wait still ends.

**Run** after T081 to T092:

```sh
dotnet test tests/StreamDistribution.Infrastructure.Tests -c Release --filter "FullyQualifiedName~MediaMtxMissingPathReadd"
dotnet test tests/Integration.Tests -c Release --filter "FullyQualifiedName~MediaMtxReconcilerIntegrationTests|FullyQualifiedName~MediaMtxSourceRepairLogVolumeIntegrationTests"
```

Return the verbatim output:

- red: T081, T082, T084, T085, T086, T087 (both), T088a, T088b, T088d and T090, each on the assertion
  named;
- green: T083, T088c, T089 and T091, and every other fact.

**Commits**, each building on its own:

- `test(stream-distribution): a refused re-add waits ten minutes and a failed take-back is retried (red)`
  — T081 to T089 and T092.
- `test(stream-distribution): the sweep tries a refused re-add once across ticks (red), and fact (a) waits for its first add`
  — T090 and T091.

## Phase 2b: Green, revision 3 (backend-engineer; may not edit, delete, skip or relax any test)

Brief: the verbatim Phase 1d output is the target.

- [x] **T100** [US1] `src/StreamDistribution/Infrastructure/Log.cs`, following plan §5:
  - delete `ReconcilerStillFailingToReaddMissingPath` (row 3);
  - change the templates of rows 2, 5 and 7 to the revision-3 text, exactly;
  - add row 8 as an Information `[LoggerMessage]`, for example
    `ReconcilerRemovedPendingReaddedPath(MediaMtxPath path)`.
- [x] **T101** [US1] `src/StreamDistribution/Infrastructure/Reconciler/MediaMtxMissingPathReadd.cs`,
  following plan §2 and §3 as revised:
  - **B4.** Replace the gate dictionary and `ReaddFailure` with
    `Dictionary<MediaMtxPath, Refusal> refusals` and
    `private readonly record struct Refusal(StreamSourceUrl Source, long RefusedAt)`. Drop
    `System.Globalization`.
  - **S1.** Skip a path whose recorded refusal has the same source and is under ten minutes old (strict
    `<`, monotonic). A skipped path counts as still refused for pruning. On a 400, overwrite the entry
    and log row 2.
  - **S2.** Add `HashSet<MediaMtxPath> pendingTakeBacks`.
    - `TakeBackAsync` adds the path when its delete fails, but not on the caller's cancellation.
    - `RetryPendingTakeBacksAsync` runs first in `ReaddAsync`: for each pending path, re-read once.
      `Some` drops the path. `None` deletes it, drops it and logs row 8. Nothing is caught there, so
      any failure ends the pass.
  - **B3.** Extract `ReaddOneAsync` (the skip, the add, the refusal and the confirm), so that
    `ReaddAsync` and every other method is at most 30 lines, with no S138 warning for this file.
  - Pruning of `refusals` stays after the completed loop (A5). `pendingTakeBacks` is never pruned (A6).

  House rules as in T011. One comment line is worth adding, the reason for the order in
  `ReaddAsync`: `// ADR-0161: a retired stream's leftover path goes before any path comes back`.
- [x] **T102** [US1] Comments only (B7):
  - `MediaMtxSourceRepairSweep.cs:14`: drop "Spec 378 (#2960): " from the `<summary>`;
  - `IStreamSourceSnapshot.cs:7`: the `<summary>` names both users, for example "The database reads
    the source repair and the missing-path re-add need, behind a seam so both are testable without a
    database (ADR-0103)."

  Nothing else in either file.

  **Commit T100-T102:** `fix(stream-distribution): a refused re-add waits ten minutes and a failed take-back is retried`.

## Phase 3: Verify (run again after Phase 2b)

- [x] **T050** Local: `dotnet build -c Release` is clean, with no new warnings (advisory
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

  - Revision 3 adds: every Phase 1d fact is green, and T042 and T043 are still green.

  Note the per-commit build for every commit on the branch (ADR-0087).
- [x] **T052** Phase 5 (`/verify`, plan §8). With at least 1 camera at
  `rtsp://fixture-video:8554/loop` on a wall:
  - restart a real `mediamtx` under a running stream-distribution, and record t0, t1 and t2
    **twice**;
  - **also** stop `mediamtx` for two sweep intervals, and quote the one `MediaMtxSourceRepairSweep pass failed; the next tick retries.`
    Warning, the Debug lines after it, and the absence of any per-path re-add Warning (D1);
  - **revision 3:** observe D5 once, as plan §8 describes: one camera whose source MediaMTX refuses
    gives one row-2 Warning and no second add for that path within a minute.

  Put the figures in the PR as an §Availability observation, with §IV written as
  `N/A — control plane; no leg's per-frame path changes`.

## Phase 4: Review

- [x] **T060** Run `backend-reviewer`, then `/code-review`, then `security-reviewer` together with
  `/security-review` (path lifecycle, ADR-0161). Done on `9db42115`: no blockers. Two security
  should-fixes (S1, S2) and seven backend findings (B1 to B7) led to revision 3 (spec §9).
- [x] **T061** Re-review the revision-3 diff only, with `backend-reviewer` and `security-reviewer`.
  - Every finding is either fixed or refused in writing in the PR body.
  - The PR body records the residues accepted in writing: D6's single-path delete failure, Risk 5
    holding back the pending take-backs, the source flip, D7 (#3360) and D8's log volume (spec §6).
  - It also records the out-of-scope items the security reviewer files: the WHEP hook admitting
    Retired, and `RTSP://` accepted by two validators.
- [x] **T062** [US1] **Guard, green: FR-011's re-read branch** (`cca0a0c9`, from T061). race
  `A_pending_take_back_whose_re_read_throws_ends_the_pass_and_stays_pending_for_the_next`:
  1. A take-back fails for a retired stream, so its path is pending.
  2. The next pass's re-read of that path throws. The pass rethrows that same exception, and no
     gateway call is made.
  3. With the re-read and the delete healthy again, the pass after that deletes the path.
  - **Green on `154539eb`.** A mutant that swallows the re-read failure turns it red. T088b pins the
    delete branch the same way.
  - **Must stay unmodified.**

## Dependencies

```
done: T001 ─► T002, T003, T004 ─► T005
Phase 1c:  T030 ─► T031 ─► T032 ─► T033 ─► T034 ─► T035 ─► T036 ─┐   (one owner: three files share PathReaddFakes)
           T041 [P] ─► T042 ─────────────────────────────────────┤   (MediaMtxReconcilerIntegrationTests)
           T043 [P] ─────────────────────────────────────────────┘   (MediaMtxRtspGatewayIntegrationTests)
                                                                  └─► T010 ─► T011 ─► T012 ─► (T050-T052) ─► T060
Revision 3:
Phase 1d:  T081 ─► T082 ─► T083 ─► T084 ─► T085 ─► T086 ─► T087 ─► T088 ─► T089 ─► T092 ─┐  (unit, race, adversarial: one owner)
           T090 [P] (MediaMtxSourceRepairLogVolumeIntegrationTests, append-only) ───────┤
           T091 [P] (MediaMtxReconcilerIntegrationTests) ────────────────────────────────┘
                                                                  └─► T100 ─► T101 ─► T102 ─► T050 ─► T051 ─► T052 ─► T061 ─► T062
```

Revision 3's Phase 1d has three disjoint file sets:

- **T081 to T089 and T092**: the three unit files. One owner works through them in order; they need
  no new fake.
- **T090**: the log-volume integration file.
- **T091**: the reconciler integration file.

The three sets can run in parallel, and only the two integration sets need Docker. Phase 2b waits for
both Phase 1d commits.

There are three disjoint file sets in Phase 1c:

- **T030 to T036**: the unit files and the fake. These run in sequence, because they share the fake.
- **T041 and T042**: one integration file.
- **T043**: the gateway integration file.

The three sets can run in parallel; only the two integration sets need Docker. Phase 2 is strictly
sequential, and it waits for both Phase 1c commits.

## Follow-ups for the orchestrator (not tasks of this spec)

- **Owner's call, not taken here (#3360):** `IRtspGateway.AddPathAsync` reporting "created" or
  "already existed". That would close D7, the take-back of a path the add did not create, and would
  make D4's count exact. It is a domain-port change.
- **Owner's call, not taken here:** running the pending take-back retry (D6) before the repair. Today
  one unreadable row, which fails the repair first, holds every pending take-back back (spec §6,
  Risk 5). Moving it changes the order T042 pins.
- **Optional:** a per-path catch in `RetryPendingTakeBacksAsync` that keeps the path pending, if a
  per-path delete failure is ever found (D6 residue, spec §6).
- **Security files these separately** (spec §4):
  - the WHEP hook admitting a Retired stream, which needs an ADR;
  - `RTSP://` being accepted by `RtspUrl` and `StreamSourceUrl`.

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
