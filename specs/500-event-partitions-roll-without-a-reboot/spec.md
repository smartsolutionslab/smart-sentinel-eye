# Feature Specification: Event partitions keep rolling while event-ingestion runs

**Feature Branch**: `fix/3294-event-partition-rollover`

**Created**: 2026-12-10

**Status**: Ready for plan. No `[NEEDS CLARIFICATION]` markers remain.

**Issue**: #3294. **Lane**: autonomous (ADR-0144) phases 1-3, delegated by the orchestrator.

**Input**: "EventIngestion: monthly event partitions are created only when MigrationRunner boots, so ingestion stops two months
after the last boot" (#3294).

**Governing decisions**: ADR-0067 (MigrationRunner runs every context's migrations and exits; Api services never run *migrations*
themselves), ADR-0159 (a deployment serves several fabs; storage is divided per fab), ADR-0050 (`[LoggerMessage]` logging), ADR-0052 and
ADR-0054 (hand-written fakes; no `FakeTimeProvider`), ADR-0139 and ADR-0144 (red first). Earlier specs this one completes: spec 006 (T108
and its plan's "create next month's partition ... on a daily cron schedule — not in the request path") and spec 019 (FR-002 provisioning,
FR-004 provision-before-roll order, FR-006 nothing is ever dropped).

**New ADR needed**: **No.** A month partition is time-indexed storage beneath a table whose schema the EventIngestion migrations own, under
the naming contract spec 019 fixes, created `IF NOT EXISTS`. It is not a schema migration in ADR-0067's sense, and services already issue
startup DDL (Wolverine message storage, recorded in ADR-0067's own addendum). The daily schedule was decided in spec 006's *plan*, not in an
ADR, and it was never built. Plan, "Constitution and ADR check", has the full argument.

**Latency budget (§IV): leg touched: Event → overlay state (≤ 200 ms).** The defect stops that leg completing at all, for every fab, from the
first day of the month after next following the last MigrationRunner run: no event reaches `events` or `FabEventIngestedV1`. The fix adds no
work per event. A pass that actually creates a month partition takes PostgreSQL's ACCESS EXCLUSIVE lock on that fab's `events_<fab>` parent
for one `CREATE` of an empty table, once per fab per month, two months before that month is used. Reasoned, not measured. No §IV figure is
re-measured.

## The issue's premises, checked (2026-12-10, `develop` at `397f8ad2`)

| # | Claim in #3294 | Verdict | Evidence |
|---|---|---|---|
| 1 | The rollover creates the current and the next month | **True** | `EventPartitionRolloverMigrator.cs:53-54`, `NextTwoMonths` at `:124`. |
| 2 | It is registered only in the one-shot MigrationRunner | **True** | `MigrationRunner/Program.cs:69`. `EventIngestionPersistenceModule.cs:34-41` explains why services cannot construct it: it needs the realm's fab list. |
| 3 | The class comment promises a nightly CronJob and none exists | **True** | `EventPartitionRolloverMigrator.cs:13-14`. `deploy/helm/` holds only the Mosquitto chart; the AppHost has no scheduler. Spec 006 T108 is ticked, but only the boot run was delivered. |
| 4 | There is no DEFAULT partition | **True** | No `DEFAULT` partition DDL anywhere under `src/`. |
| 5 | HTTP ingest answers 503 `EVENT_FAB_NOT_PROVISIONED` | **True** | `CatalogFabStorageReadiness` counts a fab ready only if `events_<fab>_<yyyyMM of now>` exists; `EventsEndpoints.Writes.cs:259`. |
| 6 | MQTT inserts fail with 23514, are retried, then dead-lettered | **Accepted, not re-run** | Consistent with `CatalogFabStorageReadiness.cs`'s own note that a fab partition with no month beneath it "still raises 23514". |
| 7 | A stack booted in December stops storing on 1 February | **True by arithmetic** | A December boot creates 202612 and 202701. Nothing creates 202702. |

## User Scenarios & Testing

### User Story 1: Event storage stays ahead of the calendar for as long as event-ingestion runs (Priority: P1)

A fab's stack runs for months without a restart. Events from every fab that has storage keep being stored every day of every month, and
nobody has to re-run MigrationRunner.

**Why this priority**: this story is the whole defect. One story, one slice.

**Independent test**: Unit level: the hosted service, driven by a hand-written virtual clock, runs a pass when it starts and another every
24 h, and a failed pass neither stops the host nor stops the next pass. A pure statement builder yields this month and the next two. End to
end (phase 5): on the dev stack, drop an empty future month partition, restart **only** event-ingestion, and watch the partition come back
with no MigrationRunner run.

**Acceptance scenarios**

```gherkin
Scenario: the service rolls on its own schedule (happy path)
  Given event-ingestion starts at instant T
  When it starts
  Then a rollover pass runs for instant T
  And after each further 24 hours another pass runs, for the instant at which it runs

Scenario: a pass ensures this month and the next two
  Given the fab partition events_munich and the instant 2026-12-10T12:00:00Z
  When a pass runs
  Then events_munich_202612, events_munich_202701 and events_munich_202702 exist
  And each covers [first day of its month, first day of the next month)

Scenario: the year turns inside the horizon
  Given the instant 2026-11-30T23:59:59Z
  When a pass runs
  Then the months ensured are 202611, 202612 and 202701

Scenario: months that already exist are left alone (conflict analogue)
  Given all three month partitions already exist because MigrationRunner ran at boot
  When the service's pass runs
  Then nothing is created, dropped, detached or truncated, and the pass succeeds

Scenario: a failing pass does not take ingestion down (failure)
  Given Postgres refuses a pass
  When the pass runs
  Then the failure is logged at Error with its exception
  And event-ingestion keeps running
  And the next daily pass still runs

Scenario: no fab partitions exist yet (bad-request analogue)
  Given the catalog holds no fab partition under events
  When a pass runs
  Then it logs that there is nothing to roll and creates nothing

Scenario: MigrationRunner's boot pass keeps its order (must not regress)
  Given a fab that exists only in the realm
  When MigrationRunner runs
  Then the fab's partition is provisioned before its months are rolled
  And the fab has this month and the next two
```

*Auth*: N/A. No endpoint, route, scope or token is added. The pass uses event-ingestion's existing `event-ingestion-db` connection, which
already issues DDL at startup.

*Startup*: the service's start must not wait for the first pass to reach Postgres.

### Edge cases

- **Service down across a month boundary.** Every start runs a pass, and so does every MigrationRunner boot.
- **Restarts more often than daily.** Every start runs a pass, so frequent restarts cannot starve the schedule.
- **Passes failing persistently.** If the last good pass ran in month M, storage exists until the end of M+2. The daily Error line is the
  signal. No alert or metric is added (out of scope).
- **A fab added to the realm while the stack runs.** It still gets its `events_<fab>` partition only from MigrationRunner (spec 019). The
  service rolls months only for fab partitions already in the catalog. This is unchanged and out of scope, and it is recorded here so nobody
  takes it as covered.
- **Two passes at once (accepted residual).** event-ingestion waits for MigrationRunner to finish (`GateOnMigrations`, AppHost), so the
  runner and a service never overlap. The only concurrent case is several service replicas starting together: `CREATE TABLE IF NOT EXISTS`
  is not safe against that race, and the loser fails on a unique violation in the catalog. It needs a boot on which a month is actually
  new plus a millisecond-wide overlap, and the winner has done the work; the loser logs a spurious error and retries the next day. If the
  race is ever observed, the follow-up is to serialise passes with an advisory lock.
- **Lock waits.** The DDL runs in one transaction per fab with `SET LOCAL lock_timeout = '100ms'`: an open transaction on a fab must not make
  the DDL queue, because a queued DDL lock blocks every later insert on that fab (event-to-overlay leg, constitution IV). The value stays
  under the 200 ms event-to-overlay-state leg, because the DDL's wait blocks that fab's inserts. The fab fails
  fast, the other fabs are still rolled, and the pass reports the failure.
- **Existing partitions and time zone (residual).** Existing partitions were created with zone-less bounds, so they match the new `+00`
  bounds only where the server's TimeZone is UTC. Every existing event-ingestion database is a UTC container (`SHOW TimeZone` is UTC,
  source: configuration file) and no production deployment exists. A non-UTC server must be set to UTC before first boot.
- **Boot pass on a held lock (residual).** The migrator's boot pass now fails rather than waits on a held lock. Harmless while services
  are gated on MigrationRunner; a future rolling deploy must revisit it.
- **Replicas racing (accepted).** Replicas racing on `CREATE TABLE IF NOT EXISTS` stay accepted (no `WithReplicas`).
- **Bounds.** Written as explicit UTC instants (`'yyyy-MM-01 00:00:00+00'`), so the session time zone cannot move a bound.
- **Clock.** A month is the UTC calendar month of the pass's instant. An instant with a non-zero offset is normalised to UTC first.

## Requirements

- **FR-001** event-ingestion MUST run a rollover pass when it starts and every 24 hours after that, for as long as it runs. A pass covers
  every fab partition the catalog holds under `events` (same discovery as today).
- **FR-002** Every pass, from the service or from MigrationRunner, MUST ensure the partitions for the UTC month of the pass's instant and
  for the two months after it. The statement is
  `CREATE TABLE IF NOT EXISTS "<fab partition>_<yyyyMM>" PARTITION OF "<fab partition>" FOR VALUES FROM ('<yyyy-MM-01 00:00:00+00>') TO ('<next month yyyy-MM-01 00:00:00+00>');`
- **FR-003** A pass MUST NOT issue `DROP`, `DETACH` or `TRUNCATE` (spec 019 FR-006).
- **FR-004** A failed pass MUST be logged at Error with its exception. It MUST NOT stop the host and MUST NOT stop later passes. Cancellation
  at shutdown is not a failure and logs nothing.
- **FR-005** The hosted service's `StartAsync` MUST return without waiting for the first pass.
- **FR-006** MigrationRunner MUST keep its boot pass in spec 019's order: provision every realm fab, then roll. The hosted service MUST NOT
  be registered in MigrationRunner's composition. That process composes only the persistence path and exits (ADR-0067;
  `Program.cs:71-75` relies on it registering no hosted service).
- **FR-007** The migrator's class summary MUST stop claiming a CronJob and MUST say where the recurring pass runs. The persistence module's
  registration comment MUST match what is registered.
- **FR-008** The red tests MUST be observed failing on unfixed code, and their output MUST be quoted in the PR (ADR-0139).

## Success criteria

- **SC-001** The new tests are red before the fix and green after it. Every test that plan "Tests: guards" lists passes unmodified.
- **SC-002** Phase 5, on the dev stack: drop the empty `events_berlin_<M+2>` partition and restart only event-ingestion. Within one minute
  the partition exists again, and the `Ensured partition` line for it comes from event-ingestion's log, not from the migrations resource.
- **SC-003** CI is green, including `FabPartitionProvisioningIntegrationTests` (integration shard 1) with its new fact.

## Out of scope

- A per-fab DEFAULT partition. Rejected; plan, "Rejected alternatives", gives the reason. The issue marked it optional.
- Provisioning new fabs from the service. That needs the realm, which belongs to Identity (spec 019).
- Serialising concurrent passes (the accepted residual above).
- Alerting, a metric or a dashboard for pass failures or remaining horizon.
- Retention or archival of old months (spec 007). The bounds carry an explicit `+00` offset, so the session `TimeZone` no longer affects them.
- A k8s CronJob or Helm chart. There is nothing to deploy one to.
