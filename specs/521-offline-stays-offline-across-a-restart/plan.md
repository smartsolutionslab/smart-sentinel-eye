# Implementation Plan: An Offline stream stays Offline across a restart

**Spec**: [spec.md](./spec.md) | **Tasks**: [tasks.md](./tasks.md) | **Issue**: #3321 | **Lane**: autonomous (ADR-0144)

## Summary

`StreamHealthWatcher` decides "declare Offline" from an in-memory window (`degradedSince`) that a restart empties. An Offline stream
with no entry is treated as newly degraded: the watcher starts a window and reports Degraded. The aggregate accepts that, so every
dead camera is announced Offline → Degraded at the first sweep after a restart, and Degraded → Offline five minutes later.

**Fix**: one branch in `ShouldDeclareOffline`. After the readiness check, an Offline stream is declared Offline without consulting
the window. That is what a running watcher already answers for it, so the restart now gives the same answer. Recovery, and every
other state, is untouched.

## Constitution and ADR check

| Rule | Status |
|---|---|
| §IV latency budget | **N/A.** The watcher is control plane: no leg's per-frame or per-event path passes through it (see §IV below). |
| §III bounded contexts, `Shared.Contracts` | StreamDistribution Infrastructure only. No contract change and no cross-context reference. |
| §II value objects (ADR-0139/0140) | No domain-model state changes. The comparison uses the existing `StreamState` value object. `PrimitiveBoundaryTests` is unaffected. |
| §VI Aspire composition root | No resource or wiring change. |
| §VII observability | No log line is added or changed. Two fewer `StreamHealthChangedV1` per dead camera per restart, and both were false. |
| §Availability, ADR-0153 (one instance; the watcher's clock is per-instance state) | Unchanged decision. The fix makes Offline independent of that per-instance clock, which is what a restart (a new instance) needs. It does not make a second replica safe, and does not claim to. |
| Spec 002 FR-004, FR-008, FR-009 (no `Offline → Degraded` edge) | This plan applies them. They are the authority, so no assumption is needed. |
| ADR-0036 (smallest change) | One `if` in one private method. No new type, field, setting or abstraction. |
| ADR-0040, ADR-0088 (domain → integration event, outbox) | Mechanism unchanged. Fewer events reach it. |
| ADR-0105 (`Ensure.That`) | No new guard. |
| ADR-0141 (`Option<T>`, NRT) | No new parameter or nullable. |
| ADR-0139 / constitution §Testing | Behaviour-changing, so **red first**. The guards are characterisation and are observed green first. |
| ADR-0103 (Aspire fixture, no Testcontainers) | No integration class is added (§Tests explains why). |
| New ADR needed? | **No.** Two related questions are recorded in spec *Out of scope* (rows 1 and 2). Neither blocks this slice, and the lane cannot write an ADR. |

## Where the change lives

**Bounded context**: StreamDistribution. **Layer**: Infrastructure (`HealthWatcher/`). Domain, Application, Api and
`Shared.Contracts` are untouched.

**File**: `src/StreamDistribution/Infrastructure/HealthWatcher/StreamHealthWatcher.cs`, method `ShouldDeclareOffline` (`:223-244`).
Insert between the Healthy/Provisioning branch (`:231-235`) and the window lookup (`:237`):

```csharp
        // Only recovery, decided above, leaves Offline; the window is in memory and a restart empties it.
        if (currentState == StreamState.Offline)
        {
            return true;
        }
```

Nothing else in the file changes, the class summary included (its stale sentence is spec *Out of scope*, row 3).
`StreamState` is a record, so `==` compares values; `From` also returns the shared instances
(`StreamState.cs:37-46`), and EF materialises through `From` (`StreamConfiguration.cs:73`).

**Entities and invariants**: none are added. The invariant this slice enforces is spec 002's: *only recovery to Healthy leaves
Offline.* The `Stream` aggregate, its four report methods and their events are unchanged.

**Messaging**: unchanged code path (`StreamRepository.cs:38-61` → `StreamHealthChangedDomainEventHandler` → outbox →
`StreamHealthChangedV1` → audit). The only difference is that the two false announcements per dead camera per restart are no longer
raised.

**Boundary rules**: no new `using` outside the file's existing namespaces. NetArchTest rules are unaffected.

## Design: the suggested fix, case by case

The issue suggests `if (currentState == StreamState.Offline) return true;`. Where it goes decides whether it is right.

**What "declare Offline" does downstream.** The handler applies the command in a fixed order: declared Offline first, then ready,
then Degraded (`ReportStreamHealthCommandHandler.cs:55-66`, pinned by `ReportStreamHealthPrecedenceCharacterisationTests`).
`ReportOffline` accepts Degraded or Offline and throws for anything else (`Stream.cs:266-269`). It raises an event only when the
previous state was not Offline (`:277`). So on an Offline stream it updates `LastError` and raises nothing. That is pinned by
`StreamTests.Report_offline_when_already_offline_updates_LastError_but_does_not_raise_an_event` (`StreamTests.cs:177`).

| Case | Today (`a022312c`) | With the branch after the readiness check | Guard |
|---|---|---|---|
| Offline before the restart, still not ready after it (the defect) | No entry → entry = now, `false` → `ReportDegraded` → **Offline → Degraded announced**. After 5 min, `true` → **Degraded → Offline announced**. | `true` → `ReportOffline` on Offline → nothing raised. `LastError` takes the observation's error, exactly as every steady-state sweep already does. | R1, R2 |
| Offline before the restart, ready on a later sweep | First sweep flips to Degraded (the defect). Then ready → `:225-229` removes the entry, `false` → `ReportHealthy` → Degraded → Healthy. | First sweep stays Offline. Then ready → `:225-229`, `false` → `ReportHealthy` → **Offline → Healthy**, the true transition. | G1 |
| Offline, ready on the first sweep after the restart | Ready → `ReportHealthy` → Offline → Healthy. | Same: readiness is checked before the new branch. | G1 covers the same branch one sweep later. |
| Healthy before the restart, not ready after | `:231-235` → entry = now, `false` → Healthy → Degraded. | Same: that branch returns before the new one. | G2 |
| Degraded before the restart, not ready after | No entry → entry = now, `false` → `ReportDegraded` on Degraded → nothing raised. The window restarts (*Out of scope*, row 1). | Same: the new branch matches Offline only. | G3 |
| Provisioning, seen for the first time, not ready | `:231-235` → Provisioning → Degraded. | Same. | G4 |
| Running watcher, no restart: Offline and not ready | The entry exists and is older than the window (it was at least 5 min old when the stream went Offline, and only readiness or Healthy/Provisioning reset it), so `true`. | `true` without the lookup. Same answer. | G5 |

**Why not elsewhere.**
- *Above the readiness check*: declared Offline beats ready in the handler, so a camera that comes back would stay Offline and be
  refused by WHEP indefinitely. Counterfactual M1.
- *"A missing entry means the window has expired"* (`return true` at `:239-240`): it fixes the Offline case too, but it declares a
  Degraded stream Offline at the first sweep after every restart, which is an early Offline and a false `Degraded → Offline`
  announcement. Counterfactual M2.
- *In the aggregate* (ignore or refuse `ReportDegraded` on Offline): a domain change with its own decision (spec *Out of scope*,
  row 2). Refusing would turn the defect into a rejected transition logged every 2 s per dead camera. Ignoring would contradict the
  aggregate's "invalid transitions throw" contract. The watcher is where the in-memory window lives, so the watcher is where its loss
  is handled.

**Per-sweep cost**: unchanged or lower. The handler was already dispatched for every stream on every sweep (`:150-152`). An Offline
stream now skips one dictionary lookup.

## §IV: no leg is touched

| Leg | Why this change is not on it |
|---|---|
| Camera → SFU | The watcher reads MediaMTX's control API (`GetAllPathsHealthAsync`, one batch call per sweep). It does not touch RTP ingest. |
| SFU → kiosk decode | WHEP admission is session setup, not a per-frame step. For a live camera (Healthy) the decision is unchanged. Only a dead camera's admission changes, from admitted with no media to refused. |
| Presentation buffer | Not touched. |
| Event → overlay state | That leg is fab events through RabbitMQ into the overlay projection. `StreamHealthChangedV1` has one consumer, audit (`IntegrationEventAuditHandler.cs:51`), and none on that path. |
| Composite + render | Not touched. |

PR line: `§IV: N/A — control-plane health watcher; no leg's per-frame or per-event path changes`.

## Tests

**Colour: red (behaviour-changing)** for R1 and R2. **Characterisation (observed green before the change, unmodified after)** for
G1-G5. Ambiguity resolves to red (ADR-0144); there is none here, because each test's colour follows from the case table above.

**One new file**: `tests/StreamDistribution.Infrastructure.Tests/HealthWatcher/StreamHealthWatcherRestartTests.cs`. There is no
csproj change. The project already references Infrastructure (and through it Application) and `StreamDistribution.Domain.Tests` (for
`StreamBuilder`).

### Harness (in the file)

It composes the real `StreamHealthWatcher`, the real `ReportStreamHealthCommandHandler` and real `Stream` aggregates. That is the
lowest level at which the defect is observable as an announcement: the watcher alone only shows the flag, and the aggregate alone
does not show the restart.

- **`MutableClock`** (`IClock`), shared by the watcher and the handler, starting at a fixed `Start`. The pattern is copied from
  `StreamHealthWatcherAbsenceHoldInvariantTests.MutableClock`.
- **`StoredStreams : IStreamRepository`** holds the real aggregates. `GetByCameraAsync` returns the stored instance. `SaveAsync` moves
  each stored stream's pending `StreamHealthChangedDomainEvent`s into `Announced` and clears them, mirroring how
  `StreamRepository.SaveAsync` dispatches and clears (`StreamRepository.cs:38-61`). So `Announced` is exactly what would have been
  published and audited. Members the handler never calls throw `NotSupportedException`.
  - Why not reuse `InMemoryStreamRepository`: it lives in `StreamDistribution.Application.Tests`, which this project does not
    reference, and it does not model the dispatch. A test-project reference for one fake is a wider change than the fake.
- **The handler** is registered scoped behind a recording decorator, `RecordingHandler(commands, inner)`, where `inner` is a real
  `ReportStreamHealthCommandHandler(repository, clock, NullLogger<…>)`. The test therefore sees each dispatched command, and the real
  handler applies it. The watcher resolves it per camera through its own scope, as in production (`:198-215`).
- **A stub gateway** reports the one stream's path as present, with a settable `IsReady` (and `LastError: "no frames"` when not
  ready). The path is always present, so the absence hold (`:139-142`) never engages.
- **`SweepAsync(bool ready)`** builds the `(Camera, Path, State)` list from the stored aggregates' current state, which is what
  `PollOnceAsync`'s query reads (`:94-98`), calls `watcher.DispatchAsync`, and returns the stream's state after the sweep.
- **`Restart()`** disposes the current watcher and constructs a new `StreamHealthWatcher(scopeFactory, Clock, NullLogger)` over the
  same provider. The stored streams survive and the window does not, which is exactly what a process restart keeps and loses.
- **Seeding goes through the watcher**, not through aggregate calls, so every arrangement is on the production path:
  - `SeedOfflineAsync`: provision with `StreamBuilder`, clear the provisioned event, store, sweep not ready at `Start` (Provisioning →
    Degraded), then sweep not ready at `Start + 5 min` (Degraded → Offline).
  - `SeedHealthyAsync`: sweep ready at `Start`.
  - `SeedDegradedAsync`: sweep not ready at `Start`.

  Each seed checks its precondition state and then clears `Announced` and the recorded commands.

Comments in the file: a short *why* only, with no spec, task or issue numbers (CLAUDE.md comment rule). The class summary says what
a restart is in this harness and nothing more.

### Red: must fail on `a022312c` by assertion

| ID | Test | Arrange / act | Assert | Expected first failure on the unfixed code |
|---|---|---|---|---|
| R1 | `A_restarted_watcher_declares_a_stream_that_is_still_offline_offline_on_its_first_sweep` | `SeedOfflineAsync`. Set the clock to `T0 = Start + 10 min`, call `Restart()`, sweep not ready. | `Commands.Single().DeclareOffline.ShouldBeTrue()` | `…DeclareOffline should be True but was False` |
| R2 | `A_stream_offline_across_a_restart_is_never_announced_degraded_and_offline_again` | `SeedOfflineAsync`, `Restart()` at `T0`. Sweep not ready at `T0`, `T0+2s`, `T0+5m-2s`, `T0+5m` and `T0+5m+2s`, collecting the state after each sweep. | One `ShouldSatisfyAllConditions` with `states.ShouldBe([Offline, Offline, Offline, Offline, Offline])` and `Announced.ShouldBeEmpty()`, so the red output quotes both. | states `[Degraded, Degraded, Degraded, Offline, Offline]`, and `Announced` holds two events: `Offline → Degraded` at `T0` and `Degraded → Offline` at `T0+5m`. |

A red test that arrives green is a phase-4 failure. Stop and report it; do not adjust it.

### Characterisation: green on `a022312c`, unmodified after the fix

| ID | Test | Arrange / act | Assert | Counterfactual it catches |
|---|---|---|---|---|
| G1 | `An_offline_stream_whose_path_is_ready_after_a_restart_recovers_to_healthy` | `SeedOfflineAsync`, `Restart()` at `T0`. Sweep not ready at `T0`, then ready at `T0+1m`. | State is `Healthy`. `Announced.Last().ToState` is `Healthy`. `Commands.Last().DeclareOffline` is `false`. | **M1**: Offline branch above the readiness check → `State should be Healthy but was Offline`. |
| G2 | `A_healthy_stream_whose_path_is_not_ready_after_a_restart_is_degraded_not_offline` | `SeedHealthyAsync`, `Restart()`, sweep not ready. | `DeclareOffline` is `false`. State is `Degraded`. `Announced` is a single `Healthy → Degraded`. | **M2′**: a missing-entry rule placed above `:231`. `ReportOffline` from Healthy throws, so the state stays Healthy. |
| G3 | `A_degraded_stream_is_not_declared_offline_by_a_restart_until_a_full_window_has_passed` | `SeedDegradedAsync`. Set the clock to `Start + 4m`, `Restart()`, sweep not ready. Then set the clock to `Start + 4m + 5m` and sweep not ready. | First sweep: `DeclareOffline` is `false`, state is `Degraded`, `Announced` is empty. Second sweep: `DeclareOffline` is `true`, state is `Offline`, `Announced` is a single `Degraded → Offline`. **No assertion in between**: when inside the window a restarted watcher may declare Offline is *Out of scope*, row 1, so a later fix for it need not edit this test. | **M2**: a missing entry treated as expired → `true` at the first sweep. **M3** as well. |
| G4 | `A_provisioning_stream_seen_for_the_first_time_and_not_ready_is_degraded` | Provision and store, with a fresh watcher and no seed sweep. Sweep not ready. | `DeclareOffline` is `false`. State is `Degraded`. `Announced` is a single `Provisioning → Degraded`. | **M2′**. |
| G5 | `Without_a_restart_a_lost_stream_stays_degraded_for_the_window_then_goes_offline_once` | `SeedHealthyAsync`, with no restart. Sweep not ready at `T1 = Start+2s`, `T1+2s`, `T1+5m-2s`, `T1+5m`, `T1+5m+2s` and `T1+10m`. | States `[Degraded, Degraded, Degraded, Offline, Offline, Offline]`. `Announced` is exactly `[Healthy → Degraded, Degraded → Offline]`. | **M3**: shortcut widened to `Offline \|\| Degraded` → Offline at `T1+2s`. |

### Counterfactuals (phase 4, after the fix is green; never committed)

Apply each mutant, run the class, quote the output, and revert with `git checkout -- <file>`.

| ID | Mutant | Expected |
|---|---|---|
| M1 | Move the new branch above the readiness check (`:225`). | G1 red. R1 and R2 stay green, which is why G1 exists. |
| M2 | Remove the new branch and change `:239-240` to `return true;`. | G3 red. R1 and R2 stay green, which is why G3 exists. |
| M3 | Widen the new branch to `currentState == StreamState.Offline \|\| currentState == StreamState.Degraded`. | G3 and G5 red. |

M2′ (the missing-entry rule placed above `:231`) is optional. G2 and G4 should turn red under it.

### Never modified (must pass unchanged)

- every test in `tests/StreamDistribution.Infrastructure.Tests/HealthWatcher/` (five files);
- `StreamTests`, especially `Report_offline_when_already_offline_updates_LastError_but_does_not_raise_an_event` (`:177`), the
  property the fix relies on;
- `ReportStreamHealthPrecedenceCharacterisationTests`, which is why the placement matters;
- `ReportStreamHealthCommandHandlerTests`;
- `AuthorizeWhepCommandHandlerTests`, especially `Authorize_for_an_Offline_stream_returns_StreamUnavailable` (`:218`);
- in CI: `StreamHealthTransitionTests`, `RtspTestSourceHealthTests` and `RetireHealthRaceIntegrationTests`.

### Why no integration test

The defect needs a process restart. Inside the shared `AspireFixture` that means restarting the `stream-distribution` resource,
which:
- every StreamDistribution class in the collection depends on;
- would need `[Trait("Category", "Disruptive")]`, which CI excludes because restarting a resource through Aspire fails on the runner
  (`.github/workflows/ci.yml:392-395`);
- would first have to wait more than 5 minutes for a stream to reach Offline.

So it would not run in CI and would add nothing the unit class lacks. The unit class reproduces the restart exactly, a new watcher
over the same stored streams, through the real watcher, handler and aggregate. Phase 5 observes it on the real stack. **No
`tests/Integration.Tests` class is added, so no `ci-shards/shard-N.filter` line is needed.**

## Verification (phase 5)

On the Aspire stack, one stack at a time (`docker ps` first, and the lane's stack lock). Boot with the anonymous dashboard flag,
and mint tokens from Aspire's proxied Keycloak endpoint (`.claude/commands/verify.md`).

1. Register a dead camera D: `POST /cameras {"name":"verify-521-dead","rtspUrl":"rtsp://10.0.6.1/h264"}` on `camera-catalog`. That
   is the unroutable address `StreamHealthTransitionTests` uses (`:81`). Optionally, register a control camera H at
   `rtsp://fixture-video:8554/loop`.
2. Poll `GET /streams?cameraIdentifiers=D` on `stream-distribution` every 2 s. It should show Provisioning → Degraded within about
   15 s, then Offline about 5 minutes later. Alternatively, run `select state, last_error from streams where camera_id = 'D'` on
   `stream-distribution-db`.
3. Wait 30 s after Offline. Then record the audit count N0 on `audit-db`:
   `select count(*) from audit_events where event_kind like '%StreamHealthChanged%' and payload::text ilike '%D%'`. Read one row first
   to confirm the `event_kind` spelling.
4. Restart `stream-distribution`, through the dashboard's Restart or the Aspire MCP `execute_resource_command`. Record T_restart as
   the timestamp of `StreamHealthWatcher started (poll every 00:00:02).` (`Log.cs:115`).
5. From T_restart to T_restart + 5 min 30 s, poll D's state every 2 s and log `timestamp state`. **Expected: `Offline` on every line.**
   H, if registered, stays `Healthy`.
6. Within the first 4 minutes, trigger one WHEP POST for `cam-D` against MediaMTX with the bearer token. Read the `stream-distribution`
   trace of `POST /streams/authorize` in the Aspire dashboard. **Expected: 403**, which is `WHEP_STREAM_UNAVAILABLE`. MediaMTX
   reports any hook refusal to its caller as 401, so read the hook's status, not MediaMTX's.
7. After step 5, re-count the audit rows. **Expected: N0, with no new row for D.**
8. **Compare against `develop`**: repeat steps 1-7 on `origin/develop` (a throwaway worktree, or the commit before the fix), one stack
   at a time. **Expected on develop**: Degraded within one or two sweeps of T_restart, Degraded until about T_restart + 5:00-5:02,
   then Offline. N0 + 2 audit rows (`Offline → Degraded`, then `Degraded → Offline`). Authorize answers 200 during the window.

The note quotes the two state logs (the transitions with timestamps, or the unbroken Offline run), both audit counts, and both
authorize statuses. §IV: `N/A — control-plane health watcher`. Not covered: a Degraded stream across a restart (*Out of scope*,
row 1), and what MediaMTX delivers after admitting a session (spec A2).

## Risks

- **A stream that is Offline in the row but has a live source on the first sweep** recovers on that sweep: readiness is checked
  first. This is G1's branch.
- **Single replica assumed** (ADR-0153). With two watchers, one could have moved the stream between another's read and its dispatch.
  `ReportOffline` from Healthy would then throw and the handler would refuse, where `ReportDegraded` would have applied. This is not a
  supported topology and the slice does not change that. It is recorded only so nobody reads this fix as making a second replica safe.
