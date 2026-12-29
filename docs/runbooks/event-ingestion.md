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

## Give the service access to the store

A deployment takes two connection strings: `blobs` for AuditObservability and `event-archive-blobs` for EventIngestion,
which reaches the service as `ConnectionStrings__blobs` (ADR-0211). Both may point at the same store. Limit the second
one to its container, with *read*, *create* and *write* but without *delete*:

```bash
# With full access to the store, once per deployment.
az storage container create --name event-archive
az storage container generate-sas --name event-archive --permissions rcw --expiry <yyyy-mm-dd>T00:00Z --output tsv
```

The connection string is then:

```
BlobEndpoint=<address of the store>;SharedAccessSignature=<the output above>
```

Renew it before it expires. With an expired one every day fails with status 403 and all months stay in Postgres. No
event is lost, and the next run after the renewal catches up. With full access the service creates the container itself.

## Where the archive is

Container `event-archive` in the same store as the audit archive:

```
fab=<fab>/year=<yyyy>/month=<MM>/day=<dd>.ndjson.gz
```

- The day is that of the arrival (`IngestedAt`) in UTC. `OccurredAt` may be earlier.
- The metadata `events` holds the number of events. While its month is still in Postgres, a file without it is
  incomplete and is written again. Keep the metadata when files are copied to another store: without it a removed
  month's file looks incomplete although it is the only copy, and a month still in Postgres is written again.
- A day without events has no file.
- Files hold the full payloads of a fab and never expire. Who may read the store may read them. Back the store up:
  after the removal it holds the only copy.

## Read an archived day

The tools are described in [audit-observability.md](audit-observability.md#read-an-archived-ndjson-blob). For a
production store use a read-only access limited to this container, pass it in an environment variable, and delete the
downloaded file afterwards.

```bash
export AZURE_STORAGE_CONNECTION_STRING="…"
az storage blob download --container-name event-archive \
  --name "fab=munich/year=2026/month=05/day=17.ndjson.gz" --file day.ndjson.gz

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
| `Archiving or removing … failed` | An error with this month only. Others go on. | Read the exception. The month is tried again. Status 403 means that the access has expired or lacks a permission. |
| `holds <n> of <m> event(s). Writing it again` | The archive had too few events. | Nothing. If it comes back every five minutes, the store loses data. |
| `Another process is archiving events` | Two processes overlap, for example during a rollout. | Nothing. If it stays, find the session that holds the advisory lock in `pg_locks`. |
| `is not one fab's calendar month in UTC` | The partition was created with other bounds, for example by a migration in a session outside UTC. | Its events are safe but stay. Archive and drop it by hand. |
| `: Blocked` | A query was using the month. The removal waits 100 ms at most, so that ingest is not held up. | Nothing. If it stays, find the query in `pg_stat_activity`. |
| `holds <n> event(s), the database only <m>` | See below. | Needs a decision. |

### The archive holds more events than the database

The usual cause is a database restored from a backup that is older than the archive. The archive may then be the only
copy of the missing events, so the service overwrites nothing and removes nothing. The other days and months go on.

1. Compare both, for example the identifiers in the file with those in `events` for that fab and day.
2. Copy the file under a name outside `fab=…`, and check the copy.
3. Only then delete the original. The next run archives the day again from the database and removes the month.

Keep the copy: it holds the events the database no longer has.
