# Tasks 537: Events older than 90 days are archived, then removed

**Spec**: [spec.md](spec.md) · **Plan**: [plan.md](plan.md) · **ADR**: 0210 · **Issue**: #3732 (feature-level, no
per-task issues) · **Status**: approved by the owner on 2026-12-29

**Lane**: supervised. **Colour**: red (new behaviour). **Security review**: yes, because event payloads of every fab
leave the database.

**Board gate**: #3732 has to be put on Project #13 by hand; this session cannot reach GitHub's project API.

**Rules for every task**
- The test task runs first and records its failure verbatim. The fix task may not edit those tests.
- A test task adds the types it needs without behaviour, so that its commit compiles. Red means a failed assertion.
- One commit per task from T001 to T009, and each builds on its own.
- Nothing is registered before T008, so no earlier state on `develop` removes anything.
- Not touched: the ingest path, the partition rollover, migrations, the audit archiver, `dead_letters`.

## Slice 1: a removed month can be announced and audited

- [x] **T001 (tests, red)** FR-005
  - Add `EventMonthArchivedV1` to `Shared.Contracts/EventIngestion`.
  - Contract test beside `WebhookIntegrationRevokedV1Tests`.
  - Audit tests: the message becomes an audit row of its fab and names month, number of events and location.
  - `DurableOutboxListTests`: the type is durable in EventIngestion.
- [x] **T002 (fix)** Audit handler and resource mapping, the durable list of EventIngestion.

## Slice 2: a day is archived (needs nothing from slice 1)

- [x] **T003 (tests, red)** FR-002, FR-003, FR-004
  - Ports `IEventMonthInventory` and `IEventDayArchive`, with fakes for the unit tests.
  - Integration, real Postgres and Azurite, new `EventDayArchiveIntegrationTests`:
    - events read back equal the stored ones field by field, characters outside ASCII included;
    - a day spanning several pages holds each event once, also where many share one `ingested_at`;
    - a blob without its number counts as missing and is replaced;
    - a write that fails halfway leaves no complete day.
  - Entry in one CI shard file.
- [x] **T004 (fix)** `BlobEventDayArchive`, and the paged read and per-day count in `PostgresEventMonthInventory`.

## Slice 3: a month is removed with its announcement (needs slices 1 and 2)

- [x] **T005 (tests, red)** FR-002, FR-005, FR-006, FR-009. New `EventMonthRemovalIntegrationTests`, with a fab and
  months of their own:
  - the partition is gone and its announcement is in the outbox;
  - a commit that fails leaves the month and announces nothing;
  - an open reader makes the drop give up, an insert in the meantime stays below 200 ms, and a later try succeeds;
  - a month already gone is not announced again;
  - a table with a similar name survives, and so does a fab with a hyphen in its name next to the removed one.
  - Entry in one CI shard file.
- [x] **T006 (fix)** Discovery of months from the partition catalog, and the drop, in `PostgresEventMonthInventory`.

## Slice 4: the service runs (needs slice 3)

- [x] **T007 (tests, red)** FR-001, FR-002, FR-004, FR-007, FR-008, FR-010. Unit tests in
  `EventIngestion.Application.Tests/Retention`:
  - the scenarios of the spec on fakes, among them: store unreachable, process stopped in between, one fab fails;
  - the boundary: 90 days and 5 minutes is past, one second less is not, for a day and for a month;
  - a differing number keeps the month and has the day written again;
  - an empty day writes nothing, an empty month goes without an announcement;
  - a run that left something undone is repeated after 5 minutes, otherwise after a day;
  - a period below `Event.MaximumAge` stops the start;
  - without a store nothing is read, written or removed, and one line says so.
- [x] **T008 (fix)** `EventRetentionHostedService`, its options and log lines, the registration without the Blob health
  check, and the AppHost reference without `WaitFor`. Edits on purpose: the composition snapshots (approved) and
  `EventIngestionRegistrationCharacterisationTests`.

## Slice 5: documents

- [x] **T009** FR-011, FR-012
  - New `docs/runbooks/event-ingestion.md`: read an archived day, start a run, a month that stays, and the first run
    after the upgrade, which removes everything past 90 days at once.
  - `docs/domain/event-ingestion.md` and `docs/domain/audit-observability.md`: retention, published and consumed event.
  - Spec 006 FR-013 (90 days) and NFR-004 (about 1.6 TB per fab and month at the target rate).
  - ADR-0155 and ADR-0207: an *Amended by: ADR-0210* line.

## Checks before a PR

- [x] **T010** Release build and format, then EventIngestion, AuditObservability, Shared.Contracts and Architecture
  tests. The four mutations of plan §5, each turning a named test red, then reverted. The integration tests run where
  Docker is available, at the latest in CI.
- [x] **T011 (phase 5)** Plan §7 on a booted stack, with the latency measured twice with and twice without a run. Write
  `verification.md`. What cannot run here is named there as open. (Done without the booted stack: the whole leg's latency
  is still open.)
- [x] **T012 (phase 6)** Code review and security review of the whole diff. Fix or record every finding. (Fixed in a red
  and a green commit of their own; plan §4 and §8 name what changed.)
- [ ] **T013 (phase 7)** Ask the owner before opening the PR against `develop`. The PR quotes the red output of T001,
  T003, T005 and T007 and names the tests edited on purpose.

## Coverage

| Requirement | Tasks |
|---|---|
| FR-001, FR-007, FR-008, FR-010 | T007, T008 |
| FR-002, FR-004 | T003 to T008 |
| FR-003 | T003, T004 |
| FR-005 | T001, T002, T005, T006 |
| FR-006, FR-009 | T005, T006 |
| FR-011, FR-012 | T009 |
