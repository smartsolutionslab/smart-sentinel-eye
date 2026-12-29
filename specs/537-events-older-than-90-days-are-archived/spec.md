# Spec 537: Events older than 90 days are archived, then removed

**Status**: Phase 1 approved by the owner on 2026-12-28. Two points changed while planning (see *Changed in phase 2*).
**Issue**: [#3732](https://github.com/smartsolutionslab/smart-sentinel-eye/issues/3732)
**Lane**: supervised. **Phase 4a colour**: red (new behaviour).
**Governing decisions**: constitution §I, §Data Retention; ADR-0210, 0073, 0101, 0153, 0155, 0185, 0207; specs 006, 009.
**Latency budget**: the event → overlay state leg (200 ms) must not get slower. The job locks the table ingest writes to.

## Problem

The constitution keeps the event log "90 days hot in Postgres, then archived". Nothing archives or removes a stored
event, so `events` grows without limit. At the target rate that is about 1.6 TB per fab and month with indexes
(measured, see `plan.md` §2; spec 006 NFR-004 says 85 GB, which cannot be right). Spec 006 deferred the job to spec 007, which became Automation.

## What is already there

- `events` is partitioned by fab, and below that by calendar month (UTC) of `ingested_at`. A past month gains no rows.
- AuditObservability runs the same job for its own table: archive, announce, drop. It writes gzipped NDJSON to the
  Blob store and compares a content hash before it trusts an existing archive.
- Ingest refuses an event whose `occurredAt` is more than 90 days old or more than 5 minutes ahead.

## User stories

**US1 (P1): the database stops growing.** As an operator of a fab, I want events past their retention period to leave
Postgres on their own, so that the disk does not fill up.

**US2 (P1): nothing is lost on the way out.** As an operator, I want an event to leave Postgres only after its archive
is proven complete, so that a failed run never costs data.

**US3 (P2): I can see what was removed.** As an auditor, I want every archived month in the audit trail with its fab,
period, number of events and location, so that I can find an old event again.

```gherkin
Scenario: A month past its retention is archived and removed
  Given fab munich has events in a month that ended more than 90 days ago
  When the retention run happens
  Then the archive holds every event of that month
  And the month is gone from Postgres
  And the audit trail names the fab, the month, the number of events and the archive location

Scenario: A month still inside its retention stays in Postgres
  Given fab munich has events in a month that ended 89 days ago
  When the retention run happens
  Then every event of that month is still in Postgres
  And only its days older than 90 days have been archived

Scenario: The archive store is unreachable
  Given a month past its retention, and an archive store that does not answer
  When the retention run happens
  Then the month is still in Postgres
  And the failure is logged with the fab and the month
  And a later run archives and removes it

Scenario: The archive does not hold every event
  Given a month past its retention, and an archive holding fewer events than the month
  When the retention run happens
  Then the month is still in Postgres

Scenario: The process stops between archiving and removing
  Given a month whose archive is complete but which is still in Postgres
  When the next retention run happens
  Then the month is removed
  And the archive holds each event once

Scenario: One fab fails
  Given months past their retention in fabs munich and dresden, and munich's archive fails
  When the retention run happens
  Then dresden's month is archived and removed

Scenario: Events keep arriving during the run
  Given a month past its retention, and an open transaction that blocks its removal
  When the retention run tries to remove it
  Then it gives up instead of making arriving events wait
  And a later run removes the month

Scenario: A removed event is delivered again
  Given an event whose month was removed
  When its source sends the same event again
  Then it is refused as too old and is not stored a second time
```

## Requirements

- **FR-001** A daily run finds, per fab, each month whose end lies further back than the retention period plus the 5
  minutes ingest accepts ahead of time. It also runs at startup, so a restart catches up.
- **FR-002** Such a month is archived first and removed second. Its days may be archived one by one as each passes
  its retention. The month is removed only after the archive has been shown to
  hold every event of the month.
- **FR-003** The archive keeps every stored field of an event, including its payload, so the event can be read without
  Postgres.
- **FR-004** Repeating a run is safe at every point it can be interrupted. A complete archive is not written twice,
  and an incomplete one is never taken for complete.
- **FR-005** Each archived month is announced once per archive through a versioned integration event and recorded in the
  audit trail. After a restart a second announcement is allowed; a missing one is not.
- **FR-006** Removing a month never makes ingest wait longer than the partition rollover may today (100 ms). If the
  lock is not free, the run gives up and tries again later.
- **FR-007** A failure in one month or one fab does not stop the others, and a failed run does not stop the service.
- **FR-008** The retention period is configurable and defaults to 90 days. The service refuses to start with a period
  shorter than the greatest age ingest accepts. Otherwise a removed event could be delivered again and stored as new.
- **FR-009** Months are removed only for partitions of `events`. No other table is touched.
- **FR-010** If no archive store is configured, nothing is removed, and the service says so in its log.
- **FR-011** Spec 006 FR-013 is amended to 90 days, and NFR-004 to the period actually kept.
- **FR-012** A runbook describes how to read an archived month, how to start a run by hand and what to do when a month
  stays in place.

## What changes for users

`GET /events` and `GET /events/{eventId}` no longer find an event whose month was removed. The list just ends earlier,
and the single event answers 404, as for one that never existed.

## Decisions

The owner decided on 2026-12-28:

- **D1, where the archive goes:** the Blob store AuditObservability already uses, in a container of its own. This
  gives EventIngestion a new dependency, so the plan brings a short ADR. ADR-0207 still applies: no production store
  has been chosen, and a deployment without one removes nothing (FR-010).
- **D2, how long the archive is kept:** indefinitely for now, as for the audit archive (ADR-0189). It grows without
  limit, on cheaper storage. A period is decided separately, once a real month's compressed size is known.
- **D3, precision:** whole months. Events stay between 90 and about 121 days, so up to five months are in Postgres at
  once. The 90 days are a minimum, not an upper limit.
- **D4, refused events:** `dead_letters` gets an issue of its own,
  [#3733](https://github.com/smartsolutionslab/smart-sentinel-eye/issues/3733). It has been delivered since: refused
  events are deleted after 90 days, events held for review stay.

## Changed in phase 2

- **A month is archived day by day**, each day as it turns 90 days old, instead of all at once when the month ends.
  It is still removed as a whole. The second scenario and FR-002 were adjusted.
- **The size was corrected** from 85 GB to about 1.6 TB per fab and month. D3 was decided on the old figure: whole
  months keep up to one month more than single days would, which is up to 1.6 TB per fab at the target rate. The owner
  confirmed whole months on 2026-12-29, knowing this.

## Out of scope

- Reading archived events in the console, and restoring them into Postgres.
- Deleting from the archive (D2), and `dead_letters` (D4, #3733).
- The 180 days for variable changes and the audit log's own period (the constitution says 365 days, spec 009 uses 90).
- Choosing the production object store (ADR-0207).

## Success criteria

- Every scenario above passes as a test that was seen failing first.
- Archiving, removal and the lock behaviour are proven against real Postgres and a real Blob store, not only fakes.
- For one test month, the events read back from the archive equal the events that were in Postgres, field by field.
- Phase 5 cites the event → overlay state leg measured during a run, next to a measurement without one.

## Assumptions

- One EventIngestion instance runs at a time (ADR-0153), so two runs never overlap.
