# Verification 537: Events older than 90 days are archived, then removed

**Phase**: 5 · **Date**: 2026-12-29

## How it was observed

The EventIngestion service from the Release build ran as its own process against local Postgres 16, Azurite and
RabbitMQ. Docker is not available in this environment, so the Aspire stack did not run. Keycloak and Mosquitto were
absent. The events are made up; all months lie in 2026.

## What was observed

**A month is archived and removed.** August, 297,600 events, first start with a store:

```
Removal of fab munich's events of 2026-08 (297600 event(s)): Removed.
```

The partition `events_munich_202608` was gone. September, whose last day was not yet past, kept all its 282,401 rows,
while its expired days were already archived. Read back from the store and unpacked:

```
{ days: 31, lines: 297600, recorded: 297600, bytes: 9850062 }
{"EventIdentifier":"bb813850-…","Fab":"munich","Source":"plc","Device":"station-4","Kind":"Alarm",
 "OccurredAt":"2026-08-01T00:00:00+00:00","IngestedAt":"2026-08-01T00:00:00+00:00",
 "Payload":{"n": 0, "note": "Grüße"},"Version":0}
```

**Empty months go without an announcement**: `Removal of fab munich's events of 2026-05 (0 event(s)): Removed.`

**Without a store nothing happens**: no month was touched, and the log says once
`No event archive is configured, so events past their retention stay in the database.`

**After the review**, with the fixed version:

- With the audit service never started, the announcement of a removed month waits in the audit service's queue
  (`…EventMonthArchivedV1  1`).
- While another session holds the lock: `Another process is archiving events. This one tries again within minutes.`
- With `ConnectionStrings__blobs=not a connection string` the service answers `/alive` with 200 and logs the error.
- A day of 10,000 events of 60 KB: at most 431 MB of memory for the whole process, against 430 MB without work.

## Latency (event arrival to overlay state, budget 200 ms)

Only the database part was measured: 20 events per insert, 50 inserts a second, for 24 seconds, while the service ran.
"With" means that it archived and removed a month of 600,001 events in that time.

| | median | p95 | p99 | slowest |
|---|---|---|---|---|
| without, 1st | 1.4 ms | 2.1 ms | 2.6 ms | 6.2 ms |
| with, 1st | 1.5 ms | 2.2 ms | 4.5 ms | 55.2 ms |
| without, 2nd | 1.4 ms | 2.1 ms | 2.7 ms | 7.2 ms |
| with, 2nd | 1.5 ms | 2.3 ms | 3.1 ms | 6.4 ms |

A run costs about 0.1 ms in the median. One insert in the first run took 55 ms; the second run had none like it. The
figures were taken after the review fixes. Before them, the same measurement showed no difference.

## Not covered

- **The whole leg**, from the broker to the overlay state, during a run. It needs the booted stack.
- **The entry in the audit trail.** `A_removed_month_is_recorded_in_the_audit_trail` needs the audit database and runs
  in CI.
- **`GET /events` during a run**, which needs a token from Keycloak.
- **The target rate.** A day at 1,000 events per second has 86 million events; the largest here had about 21,600.
