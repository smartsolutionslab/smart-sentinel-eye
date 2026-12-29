# Runbook: EventIngestion retention

Events stay in Postgres for at least 90 days. Then they go to the archive store as one file per fab and UTC day, and
leave Postgres by whole months, so an event stays up to about 121 days (ADR-0210). Refused events (`dead_letters`) are
deleted after 90 days without an archive.

## Before the first start of a version with this retention

The first run archives **and removes** every month that ended more than 90 days ago, all at once. To postpone that,
set a longer period before the upgrade, for example a year:

```
EventIngestion__Retention__Period=365.00:00:00
```

A period below 90 days stops the service at startup: ingest accepts events up to 90 days old, so a removed event sent
again would be stored a second time.

Without a store (`ConnectionStrings__blobs`) nothing is archived or removed, and the database keeps growing. The log
says so once per start: `No event archive is configured`.

## Where the archive is

Container `event-archive` in the same store as the audit archive:

```
fab=<fab>/year=<yyyy>/month=<MM>/day=<dd>.ndjson.gz
```

- The day is that of the arrival (`IngestedAt`) in UTC. `OccurredAt` may be earlier.
- The metadata `events` holds the number of events. A file without it is incomplete and is written again.
- A day without events has no file.
- Files hold the full payloads of a fab and never expire. Who may read the store may read them. Back the store up:
  after the removal it holds the only copy.

## Read an archived day

Tools and the connection string `$CONN` are described in
[audit-observability.md](audit-observability.md#read-an-archived-ndjson-blob).

```bash
az storage blob download --container-name event-archive \
  --name "fab=munich/year=2026/month=05/day=17.ndjson.gz" \
  --file day.ndjson.gz --connection-string "$CONN"

# One event per line.
zcat day.ndjson.gz | jq 'select(.Device == "station-4")'
```

`GET /events` and `GET /events/{id}` do not read the archive: a removed event is no longer found there.

## Start a run

A run starts with the service and then daily (`EventIngestion:Retention:Interval`). If something was left undone, the
next one comes after five minutes. To start one now, restart the `event-ingestion` resource.

A successful run logs `Archived <n> event(s) of fab <fab> from <day>` for each day and
`Removal of fab <fab>'s events of <month> (<n> event(s)): Removed` for each month. The audit trail records every
removed month that held events as `EventMonthArchivedV1`.

## A month stays although it is past its retention

Find the log line for its fab and month:

| Log line | What it means | What to do |
|---|---|---|
| `The event archive did not answer` | The store is unreachable. Ingest is not affected. | Bring the store back. |
| `Archiving or removing … failed` | An error with this month only. Others go on. | Read the exception. The month is tried again. |
| `holds <n> of <m> event(s). Writing it again` | The archive had too few events. | Nothing. If it comes back every five minutes, the store loses data. |
| `: Blocked` | A query was using the month. The removal waits 100 ms at most, so that ingest is not held up. | Nothing. If it stays, find the query in `pg_stat_activity`. |
| `holds <n> event(s), the database only <m>` | See below. | Needs a decision. |

### The archive holds more events than the database

The usual cause is a database restored from a backup that is older than the archive. The archive may then be the only
copy of the missing events, so the service overwrites nothing and removes nothing. The other days and months go on.

1. Compare both, for example the identifiers in the file with those in `events` for that fab and day.
2. Copy the file under a name outside `fab=…`, and check the copy.
3. Only then delete the original. The next run archives the day again from the database and removes the month.

Keep the copy: it holds the events the database no longer has.
