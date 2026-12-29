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

## Latency (event arrival to overlay state, budget 200 ms)

Only the database part was measured: 20 events per insert, 50 inserts a second, for 24 seconds, while the service ran.
"With" means that it archived and removed a month of 600,001 events in that time.

| | median | p95 | p99 | slowest |
|---|---|---|---|---|
| without, 1st | 1.3 ms | 1.9 ms | 2.8 ms | 4.6 ms |
| with, 1st | 1.2 ms | 1.8 ms | 2.6 ms | 5.1 ms |
| without, 2nd | 1.3 ms | 1.9 ms | 2.4 ms | 12.6 ms |
| with, 2nd | 1.2 ms | 1.8 ms | 2.2 ms | 10.6 ms |

No difference shows.

## Not covered

- **The whole leg**, from the broker to the overlay state, during a run. It needs the booted stack.
- **The entry in the audit trail.** `A_removed_month_is_recorded_in_the_audit_trail` needs the audit database and runs
  in CI.
- **`GET /events` during a run**, which needs a token from Keycloak.
- **The target rate.** A day at 1,000 events per second has 86 million events; the largest here had about 21,600.
