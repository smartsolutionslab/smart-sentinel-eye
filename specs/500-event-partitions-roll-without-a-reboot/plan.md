# Implementation Plan: Event partitions keep rolling while event-ingestion runs

**Spec**: [spec.md](./spec.md) | **Tasks**: [tasks.md](./tasks.md) | **Issue**: #3294

## Summary

Only MigrationRunner rolls the monthly partitions, and it runs once and exits. The planned nightly re-run (spec 006 plan: "MigrationRunner
(ADR-0067) on a daily cron schedule") was never built, and nothing exists to schedule it on. The fix:

1. Move the month-rolling half of `EventPartitionRolloverMigrator` into a shared `EventPartitionRollover`.
2. Run it from a new hosted service in event-ingestion, once at start and then daily.
3. Keep MigrationRunner calling it at boot, after provisioning.
4. Widen the horizon from two months to three.

## Constitution and ADR check

| Rule | Status |
|---|---|
| ADR-0067 (MigrationRunner; "Api services never run migrations themselves") | **Respected.** ADR-0067 is about EF schema migrations, which have ordered history and race when services start in parallel. A month partition changes no schema. It is time-indexed storage beneath `events_<fab>`, whose shape the EventIngestion migrations own, named by the contract spec 019 fixes and created `IF NOT EXISTS`. Services already run startup DDL for Wolverine's message storage, and ADR-0067's own addendum records that. The schema stays MigrationRunner's, and the runner keeps its boot pass. |
| Spec 006 plan, "daily cron schedule in MigrationRunner" | **Superseded at plan level.** It was a plan decision, not an ADR, and ADR-0067 says nothing about partitions or schedules. The daily cadence is kept; only the host changes. |
| ADR-0159 / spec 019 | Provision-then-roll order is kept in the runner. Provisioning stays out of the service, because it needs the realm and the realm belongs to Identity (`EventIngestionPersistenceModule.cs:34-41`). |
| §III bounded contexts | No cross-context reference. No `Shared.Contracts` change. |
| §IV latency | Event → overlay state. See the spec header. |
| §VII observability | A failed pass is logged at Error through `[LoggerMessage]` (ADR-0050). No metric is added (out of scope). |
| ADR-0052 / ADR-0054 | The test uses a hand-written `ManualTimeProvider` copy and the existing `RecordingLogger`. No `FakeTimeProvider` and no Moq. |
| ADR-0105 / ADR-0049 | `Ensure.That` guards on public entry points. `CancellationToken` is the last parameter. |
| ADR-0139 / ADR-0144 | Behaviour-changing, so red first. Moving the roll step is not a separate refactor: it has no purpose apart from this fix, and existing tests cover what it must preserve (plan "Tests: guards"). |
| New ADR needed? | **No.** |

## Where the change lives

All production changes are in `src/EventIngestion/Infrastructure/`. `MigrationRunner/Program.cs` does not change: its registration at `:69`
stays, and the migrator's new dependency resolves from the persistence module the runner already composes.

1. **New: `Persistence/EventPartitionRollover.cs`.** A sealed singleton. Primary constructor:
   `(IDbContextFactory<EventIngestionDbContext> contexts, ILogger<EventPartitionRollover> logger)`.
   - `public Task RollAsync(DateTimeOffset now, CancellationToken cancellationToken)` creates its own context and runs the discovery query
     (`DiscoverFabPartitionsAsync`, moved unchanged from the migrator). It logs `NoFabPartitions` when the query finds none. Otherwise it
     executes each statement for each fab partition and logs `EnsuredPartition` with today's message and arguments. The S2077 suppression
     and its provenance comment move with the loop.
   - `public static IReadOnlyList<string> BuildMonthlyPartitionDdl(string fabPartition, DateTimeOffset now)` returns three statements in
     month order: the UTC month of `now` and the two after it. The bounds are UTC instants with an explicit `+00` offset, so the text differs from the earlier zone-less bounds (spec: residual on time zones). Precedent:
     `FabPartitionProvisioner.BuildPartitionDdl`, "the statement as a value so a test can assert on it".
   - The horizon is a private constant, not a configuration knob.
   - `now` is a parameter and not an injected clock. That way MigrationRunner, which registers no `TimeProvider`, needs no new
     registration, and each caller states which instant it is rolling for.
2. **Changed: `Persistence/EventPartitionRolloverMigrator.cs`.** The constructor takes `EventPartitionRollover`. Discovery, the loop,
   `NextTwoMonths` and the now-unused logger go. `RunAsync` provisions on its own context, as today, then calls
   `rollover.RollAsync(DateTimeOffset.UtcNow, cancellationToken)`. It reads the same wall clock as today, and the migrator has no unit
   test. The comment about provision-before-roll order stays. The class summary is rewritten: boot pass only, with the recurring pass in
   `EventPartitionRolloverHostedService`. No spec or task numbers in the new comment text (CLAUDE.md comment rule).
3. **New: `Persistence/EventPartitionRolloverHostedService.cs`.** A `BackgroundService` with the same shape as
   `OrphanedClientSweepHostedService`:
   - `internal static readonly TimeSpan TickInterval = TimeSpan.FromDays(1)`.
   - `ExecuteAsync` calls `await Task.Yield()` first (FR-005). It then creates a `PeriodicTimer(TickInterval, timeProvider)`, runs the
     startup pass, and runs one pass per tick.
   - `RunOnceSafelyAsync` rethrows `OperationCanceledException` and logs any other exception with `EventPartitionRolloverFailed` (FR-004).
   - Cancellation at shutdown ends the loop quietly.
   - Each pass calls `roll(timeProvider.GetUtcNow(), stoppingToken)`.
   - Test seam: the public constructor is
     `(EventPartitionRollover rollover, TimeProvider timeProvider, ILogger<EventPartitionRolloverHostedService> logger)` and delegates to
     an **internal** constructor `(Func<DateTimeOffset, CancellationToken, Task> roll, TimeProvider timeProvider, ILogger logger)`.
     Precedent: `CatalogFabStorageReadiness`'s internal delegate constructor in this project, with `InternalsVisibleTo` already set. The
     plain `ILogger` lets the existing `RecordingLogger` fake be used.
   - No scope is created. The rollover is a singleton over a singleton `IDbContextFactory`.
4. **Changed: `EventIngestionPersistenceModule.cs`.** Register `EventPartitionRollover` as a singleton immediately after
   `FabPartitionProvisioner`. Rewrite the "NOT registered here" comment: the roll step is registered here because both hosts need it, and
   the migrator is not, because it needs the realm.
5. **Changed: `EventIngestionInfrastructureModule.cs`.** In `AddPersistence`, after `EnrichPostgresDbContext`, add
   `builder.Services.AddHostedService<EventPartitionRolloverHostedService>()`. It goes here and **not** in the persistence module, because
   MigrationRunner composes that module (FR-006).
6. **Changed: `Log.cs`.** Add `EventPartitionRolloverFailed(Exception)` at Error. The message states the consequence: the pass is retried
   the next day, and partitions that already exist keep storing until they run out. `NoFabPartitions` and `EnsuredPartition` are unchanged.

`CatalogFabStorageReadiness` and `FabPartitionProvisioner` do not change.

## Rejected alternatives

- **A k8s CronJob that re-runs MigrationRunner nightly (the class comment's claim).** There is no chart or manifest to put it in:
  `deploy/helm/` holds only Mosquitto, and the Aspire k8s publisher has never been run. Dev and CI run on Aspire, which has no scheduler. The
  defect would stay in every environment that exists, and every night would re-run all nine EF migrators.
- **A long-running MigrationRunner.** ADR-0067's worker "exits with status 0", and under E2E the services wait for it to complete.
- **Creating the month lazily on 23514.** That puts DDL on the request path, which spec 006's plan ruled out. It would take an ACCESS
  EXCLUSIVE lock under ingest load. It also would never fire on HTTP, because readiness answers 503 before any insert.
- **A per-fab DEFAULT partition.** Once the DEFAULT holds a row for month M, PostgreSQL refuses to create month M's partition, because the
  new range would cover rows that sit in the default. The safety net would turn a recoverable outage into one that needs rows moved by hand.
  It would also make `CatalogFabStorageReadiness`'s "this month exists" signal stop meaning "can store".
- **Provisioning new fabs from the service as well.** That needs `IProvisionedFabSource`, which reads the Keycloak realm, and only
  MigrationRunner may compose it.
- **Hourly ticks.** They would be cheap, but against a three-month horizon a 24 h tick is ample, and the issue asks for daily.
- **An advisory lock to serialise passes.** Deferred. See the spec's accepted residual.
- **An interface over the rollover, only for the test.** The delegate seam is this project's precedent.

## Tests

**Red (behaviour-changing).** Each test compiles against T001's declarations and fails on behaviour.

- **R1, `tests/Architecture.Tests/Persistence/EventIngestionRegistrationCharacterisationTests.cs`.** In `ExpectedRegistrations`, insert two
  lines directly after `"Singleton FabPartitionProvisioner -> FabPartitionProvisioner"`:
  `"Singleton EventPartitionRollover -> EventPartitionRollover"` and
  `"Singleton IHostedService -> EventPartitionRolloverHostedService"`.
  - Red because neither is registered after T001.
  - This is the one existing test whose expectation changes, and it changes on purpose. The test-writer edits it; the engineer may not.
  - No database needed. It inspects the registration list only.
- **R2, new `tests/EventIngestion.Infrastructure.Tests/EventPartitionRolloverHostedServiceTests.cs`.**
  - Setup: the internal constructor, a delegate that records each instant it is given, a `ManualTimeProvider` and the existing
    `RecordingLogger`. Copy `tests/Identity.Infrastructure.Tests/Fakes/ManualTimeProvider.cs` into this project's `Fakes/`, adjusting only
    the namespace: it already handles periodic timers and `WaitForPendingTimersAsync`, and test projects do not share code.
  - Facts:
    - *Runs_a_pass_at_start_and_another_every_24_hours*: one pass for T0; then `Advance(24 h)` gives a pass for T0+24 h, and again for
      T0+48 h.
    - *Runs_no_second_pass_before_a_day_has_passed*: `Advance(23 h)` still gives one pass.
    - *A_failed_pass_is_logged_at_error_and_the_next_day_still_runs*: the first call throws, an Error entry appears, and `Advance(24 h)`
      gives a second call.
    - *StartAsync_returns_while_the_first_pass_is_still_running*: the delegate never completes, and `StartAsync` still finishes within 2 s.
    - *Stopping_during_a_pass_ends_quietly*: the delegate waits on its token, `StopAsync` completes, and no Error entry is logged.
  - The 24 h figures are written into the test rather than read from `TickInterval`, so a change to the production value fails the test
    instead of moving the assertion with it (the same choice `OrphanedClientSweepHostedServiceTests` makes).
  - Red on `NotImplementedException` from T001's `ExecuteAsync`.
- **R3, new `tests/EventIngestion.Infrastructure.Tests/EventPartitionRolloverDdlTests.cs`.** Pure tests: no database, no clock.
  - *Ensures_this_month_and_the_two_after*: `("events_munich", 2026-12-10T12:00Z)` returns exactly three statements, equal to the full
    expected strings for 202612, 202701 and 202702.
  - Theory *The_months_follow_the_utc_calendar*:
    - `2026-11-30T23:59:59Z` gives 202611, 202612 and 202701, with the last statement's bounds `'2027-01-01'` to `'2027-02-01'`.
    - `2027-02-01T00:30:00+01:00` gives 202701, 202702 and 202703, because that instant is still January in UTC.
  - *Quotes_a_kebab_style_fab_partition*: `"events_munich-north"` produces `"events_munich-north_202612"` and
    `PARTITION OF "events_munich-north"`.
  - *Issues_only_create_if_not_exists*: every statement starts `CREATE TABLE IF NOT EXISTS`, and none contains `DROP`, `DETACH` or
    `TRUNCATE` (FR-003).
  - Red on `NotImplementedException`.
- **R4 (Aspire fixture), `tests/Integration.Tests/EventIngestion/FabPartitionProvisioningIntegrationTests.cs`.** New fact
  *A_provisioned_fab_has_storage_two_months_ahead*: `events_berlin_<M+2>` exists, checked with the class's existing
  `MonthlyPartitionsAsync`.
  - Red today, because the runner creates only two months.
  - The class is already in `ci-shards/shard-1.filter`, so the filter does not change.
  - It needs the full stack: one stack per machine, and the AppHost must be stopped first. If no local stack can boot, the red evidence is
    R1-R3 and R4 is observed green in CI.

**Guards (green before and after, unmodified):**

- `FabPartitionProvisionerTests`
- `CatalogFabStorageReadinessTests`
- `MigrationRunner.Tests/PersistenceCompositionCharacterisationTests`: the runner's composition gains no hosted service, health check or
  telemetry.
- `MigrationRunTests`
- The existing facts of `FabPartitionProvisioningIntegrationTests`, including *A_newly_provisioned_fab_has_this_month_and_next*. That one
  is the safety net for moving the roll step: it proves the runner still provisions, then rolls, against real Postgres.
- `FabStorageRefusalIntegrationTests`
- `FabPartitionRemovalIntegrationTests`

**Counterfactuals, recorded in the PR:**

- Set `TickInterval` to 2 days: R2's first fact goes red. Revert.
- Set the horizon back to two months: R3 goes red. Revert.

## Verification (phase 5)

- Release build (analyzers are errors), `dotnet format --verify-no-changes` on the touched projects, then
  `dotnet test tests/EventIngestion.Infrastructure.Tests tests/Architecture.Tests tests/MigrationRunner.Tests`.
- Live dev stack (stop it before any build, MSB3027):
  1. After start, event-ingestion's structured logs contain `Ensured partition events_<fab>_<M+2>` with category
     `EventPartitionRollover`.
  2. `DROP TABLE "events_berlin_<M+2>"` (empty, future) on `event-ingestion-db`. Restart **only** the event-ingestion resource. Within a
     minute the table exists again, and the new `Ensured partition` line comes from event-ingestion, not from the migrations resource
     (SC-002).
  3. The 24 h tick cannot be observed live. R2 is the evidence for it, and the note says so.
- §IV: no figure re-measured. The change adds no per-event work.

## Risks

- **Concurrent passes.** Only between service replicas, since services wait on MigrationRunner. The accepted residual in spec "Edge cases".
- **A Postgres outage longer than the horizon.** No scheduler can fix that.
- **Log volume.** `EnsuredPartition` (Information) now logs three lines per fab per day from the service, as well as at each boot. Accepted:
  it is low volume, and it is the line phase 5 reads.
- **Startup pass on a brand-new dev volume.** It can run before EventIngestion's EF migration creates `events`. Discovery then finds
  nothing, `NoFabPartitions` is logged, and the runner rolls. Harmless.
