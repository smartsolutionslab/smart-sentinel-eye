# Plan 537: Events older than 90 days are archived, then removed

**Spec**: [spec.md](spec.md) · **Issue**: #3732 · **ADR**: 0210 · **Phase**: 2 · **Status**: approved by the owner on 2026-12-29

## 1. Approach

A new background service in EventIngestion, next to the partition rollover and independent of it. Each run, for every
fab and every month that reaches past the retention period:

1. **Archive** each UTC day that is past its retention and has no complete blob yet.
2. **Remove** the month once its last day is past its retention: compare every day's recorded number of events with
   Postgres, then drop the partition and announce it in one transaction.

It runs at startup and then daily. If anything was left undone, the next run comes after 5 minutes, as in the audit
retention.

**Archiving by day, removing by month.** A day is archived as soon as it is 90 days old, while its month is still in
Postgres. This spreads the work: about half an hour a day at the target rate, instead of about 14 hours once a month.
The spec's second scenario was worded for this.

## 2. What was measured

Local Postgres 16, 3 million made-up events in one month (977 MB of rows, 804 MB of indexes), one run each:

| Question | Result |
|---|---|
| Insert of 200 events, normal | median 3.7 ms, slowest 19 ms |
| The same while another transaction blocks the drop, `lock_timeout` 100 ms | slowest 98 ms; the drop gave up after 101 ms |
| The same while the month is dropped | slowest 42 ms; the drop took 6 ms, its commit 585 ms |
| Read one day of 100,000 events in order | 0.9 s, using `ix_events_ingested` as it was then |
| Compress that day | 1.0 s, 43 MB to 10.5 MB |

The commit is slow because the files are deleted, but inserts did not wait for it.

`ix_events_ingested` has since lost its leading `fab_id` (migration `EventsReadInIngestedOrder`). A month's partition
holds one fab only, so the new index serves the same read. The integration tests run against it.

**Spec 006 NFR-004 is far too low.** It gives 85 GB per fab and month for 2.6 billion events. That is 33 bytes per
event, less than an event's identifiers and row header need. The measured size is about 620 bytes with indexes, or
**about 1.6 TB per fab and month** at the target rate. Up to five months are then about 8 TB per fab. The figure
follows from made-up events, but no realistic event fits into 33 bytes. NFR-004 is corrected with this change.

## 3. Parts

| Part | Where | What |
|---|---|---|
| `EventRetentionHostedService` | `Application/Retention` | The loop, the timer, the failure rules |
| `EventRetentionOptions` | `Application/Retention` | `EventIngestion:Retention`: period (90 days), interval (24 h). Refused at startup if the period is below `Event.MaximumAge` |
| `IEventMonthInventory` | port in `Application/Retention` | Months per fab, drop with announcement |
| `IEventDayArchive` | port in `Application/Retention` | Recorded number of a day, write a day |
| `IEventDaySource` | port in `Application/Retention` | Number of events of a day, read a day |
| `PostgresEventMonthInventory` | `Infrastructure/Retention` | Reads fab and bounds from the partition catalog, not from table names |
| `BlobEventDayArchive` | `Infrastructure/Retention` | Writes the blob |
| `EventMonthArchivedV1` | `Shared.Contracts/EventIngestion` | Fab, month start and end, number of events, container, path prefix |
| Audit | `AuditObservability` | Handler, resource mapping, coverage tests |
| AppHost | `AppHost.cs` | `eventIngestion.WithReference(auditArchiveBlobs)`, **without** `WaitFor` |

No migration, and no change to the ingest path or to the rollover.

## 4. Details that matter

- **Reading a day.** In pages by `(ingested_at, event_id)`, each its own short query. Rows of a past day do not
  change, so the pages fit together, and no transaction stays open for half an hour and holds back vacuum.
- **Writing a day.** A blob stream, then the number of events as metadata in a second call, conditional on the ETag
  just written. If the process dies in between, the number is missing and the day is written again. The SDK completes
  a blob even when the stream is closed after an error, which is why the content alone proves nothing.
- **Too few in the archive.** If a day's recorded number is below that of Postgres, the day is written again, the
  month stays and the next run checks it once more.
- **Too many in the archive.** The plan first had Postgres win here as well. But after a restore from an older backup
  the archive may hold the only copy of the missing events. So nothing is overwritten, the month stays, an error is
  logged, and a person decides (runbook). Changed during implementation.
- **Old rows are read as they are**, not through the value objects: a row that today's rules would refuse still has to
  reach the archive.
- **Empty days** get no blob. An empty month is dropped without an announcement, with a log line.
- **Dropping.** One transaction: `SET LOCAL lock_timeout = '50ms'`, check that the partition still exists, publish,
  `DROP TABLE`, commit. The counts are taken before it, so the lock is held only briefly. The timeout counts for each lock, and the drop takes two, the
  fab's table and the month's: 100 ms together (FR-006). Wolverine's outbox
  commits a transaction that is already open (read in version 6.68.4), and a test holds that. A lock timeout arrives as
  a plain `PostgresException`; EF 11 no longer wraps it.
- **No late rows.** `ingested_at` is the server's clock at arrival, and a delivery is retried for five minutes. A
  month that ended 90 days ago gains none.
- **Boundary.** A day or month counts as past only 5 minutes after its 90 days, because ingest accepts events dated
  up to 5 minutes ahead (`Event.MaximumFutureSkew`). An event sent again after its removal is then always too old.
- **Reading row by row.** With payloads of up to 64 KB a page as a list could take hundreds of megabytes.
- **The audit queue** is bound from the publisher's side as well. The outbox only guarantees delivery to the exchange,
  and an exchange without a queue drops the message. The first run may come before the new audit version has started.
- **Partitions that are not calendar months** are skipped with a log line that names them.
- **Failures.** One failed day keeps its month and goes on with the next fab. An unreachable store ends the run after
  one log line.
- **Health.** The Blob client's own health check is switched off (ADR-0154), as in AuditObservability.
- **No store configured.** The service logs it once and does nothing.

## 5. Tests

**Red first, unit** (`EventIngestion.Application.Tests/Retention`, with fakes): every scenario of the spec that needs
no database, the boundary to the minute, the startup refusal, empty days and months, no store.

**Red first, integration, real Postgres and Azurite**
- Events read back from the archive equal the stored ones, field by field, including payloads with characters outside
  ASCII.
- A blob without its number is written again. A blob with too low a number keeps
  the month and is replaced.
- An open reader on the partition: the drop gives up, an insert in the meantime stays below 200 ms, a later run
  removes the month.
- The announcement and the drop share their fate: a failing commit leaves the month and announces nothing.
- The audit trail holds the removed month.
- `events` partitions only: a table with a similar name survives.

The tests use a fab and months of their own, as the stack is shared. New test classes need an entry in the CI shard
lists.

**Mutation checks before the PR:** skip the comparison, write the number before the content, remove the lock timeout,
publish outside the transaction. Each must turn a named test red.

**Existing tests that change on purpose:**
- The AppHost composition snapshots gain the Blob reference on event-ingestion. Their own rule is to revert the change
  instead of editing them; the owner approved this change on 2026-12-29.
- `EventIngestionRegistrationCharacterisationTests` lists every registration and gains the new ones.

## 6. Commits

Each builds alone, and each behaviour is a red test commit followed by its fix.

1. The contract and its audit entry.
2. Archiving a day.
3. Removing a month with its announcement.
4. The service, its options and the AppHost reference.
5. Runbook, `docs/domain/event-ingestion.md`, spec 006 FR-013 and NFR-004.

Until commit 4 nothing runs, so no intermediate state deletes anything.

## 7. Phase 5

On a booted stack: insert events for a past month, start a run, read a day from the store, see the month gone, the
audit entry present and `GET /events` still answering. Measure event to overlay state twice during a run and twice
without one. If the stack cannot run in the working environment, CI covers the integration tests, and the latency
measurement is reported as open.

## 8. Risks

- **The first run after the upgrade deletes data.** On an existing system it archives and removes everything past 90
  days at once. The runbook says so, and that a longer period in the configuration delays it.
- **CPU next to ingest.** Compression takes about one core for half an hour a day at the target rate, in the same
  process as the 200 ms leg. Phase 5 measures it. If it shows, the run is slowed down or moved.
- **A store that loses blobs later.** Not detectable after the drop (ADR-0210).
- **Two instances.** ADR-0153 allows one, but during a rollout the old and the new process can overlap. One could then
  rewrite a day while the other removes its month. A session advisory lock lets only one run at a time. Each write also
  marks its content, so a day another process replaced is never recorded as complete.
- **A blocked month is counted again** every five minutes for as long as a query holds it. Accepted, because a query on
  a past month is rare and short.

## 9. Constitution and ADR check

- §I: no cloud service; the store is the operator's (ADR-0207).
- §II: the ports use `FabIdentifier`; no primitive reaches a domain model.
- §III: contexts meet only in `Shared.Contracts`.
- §IV: event → overlay state. Bounded by the 100 ms lock timeout, measured in phase 5.
- §Data Retention: implemented for the event log.
- ADR-0185: the announcement type is listed as durable.

## 10. Found on the way, not part of this

`ux_events_fab_eventid` has exactly the columns of the primary key. It rejects nothing the primary key does not
reject, and at the target rate costs about 165 GB per fab and month. Dropping it would be a change of its own.
