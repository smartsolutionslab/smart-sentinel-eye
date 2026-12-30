# ADR-0210: Ingested events are archived to the Blob store and leave Postgres by the month

**Status:** **Accepted** by the owner on 2026-12-29 (issue 3732)
**Date:** 2026-12-28
**Supersedes:** —
**Superseded by:** —
**Amended by:** ADR-0211 (accepted 2026-12-29): EventIngestion has access of its own, limited to `event-archive`; ADR-0213 (accepted 2026-12-30): the store speaks S3, and a completion record replaces the number in the metadata
**Amends:** ADR-0155 and ADR-0207 (a second service writes to the object store they describe)
**Relates to:** ADR-0101, ADR-0153, ADR-0154, ADR-0185, ADR-0189; specs 006 and 537

## Context

The constitution keeps the event log 90 days in Postgres, "then archived". Nothing does either (#3732). `events` is
partitioned by fab and by calendar month, so a month can be dropped as a whole.

EventIngestion has no object store today. AuditObservability has one: a Blob store, Azurite in development, supplied
by the operator in a deployment (ADR-0207). No production store has been chosen.

The owner decided on 2026-12-28 that the archive goes to that store, is kept indefinitely for now, and that whole
months are removed.

## Decision

1. **EventIngestion writes its archive to the same Blob store**, in a container of its own, `event-archive`. It keeps
   its own writer. No code or container is shared with AuditObservability.
2. **The archive unit is one fab and one UTC day**, as gzipped NDJSON:
   `fab=<fab>/year=<yyyy>/month=<MM>/day=<dd>.ndjson.gz`.
3. **A blob counts as complete only when it carries its number of events as metadata.** That number is written last,
   after the content. A blob without it is written again.
4. **The removal unit is one fab and one month.** A month is dropped only when every day's recorded number equals the
   number of rows Postgres holds for that day.
5. **The drop and its announcement share one transaction.** `EventMonthArchivedV1` goes through the durable outbox
   (ADR-0185), so a month is never gone without a record, and never recorded without being gone.
6. **The store is optional for ingest.** EventIngestion starts, stays ready and accepts events without it. Without a
   configured store nothing is archived or dropped.
7. **The archive has no age-out**, as the audit archive has none (ADR-0189). A period needs its own decision.

## Consequences

**Positive**

- The database stops growing, and an interrupted run costs at most one day's work.
- An operator can fetch a single day of a single fab without any tool of ours.
- The archiving load is spread over the days instead of arriving once a month.

**Negative, accepted**

- **The archive grows without limit.** At the target rate of 1,000 events per second a fab adds roughly 9 GB a day,
  measured on made-up events of about 430 bytes each.
- **Events stay up to about 121 days**, because a month leaves as a whole.
- **The archive holds every payload.** Access to the store is access to the events of every fab. The console's fab
  scoping does not apply there; the operator's access control on the store does.
- **A lost archive is a lost archive.** Once a month is dropped, the store is the only copy. Its backup is the
  operator's duty (ADR-0207).
- **One more thing a store must be able to do**: set metadata on an existing blob under a condition.

**Still open:** which store runs on premises (ADR-0207). Until one is chosen, a deployment keeps every event.

## Alternatives Considered

- **Drop without an archive.** Contradicts the constitution.
- **An archive through AuditObservability.** It would send every event across the bus a second time and give one
  context the other's data.
- **A shared archiver library.** The audit archiver works on Timescale chunks, hashes the whole content to recognise
  an existing archive and compares counts under a lock, because late rows can still arrive there. None of that is
  needed for a past month of `events`. What remains in common is small.
- **One blob per month.** At the target rate a single file of about 270 GB, started over after every interruption.
  With the audit archiver's 4 MiB blocks it would also exceed the 50,000 blocks a blob may have.
- **Smaller partitions, so that days can be dropped.** Meets 90 days more exactly and saves disk, but changes how
  every existing fab's storage is laid out. The owner chose whole months.
- **`DETACH PARTITION CONCURRENTLY` instead of `DROP`.** Takes a weaker lock, but cannot run in a transaction, so the
  announcement could not share its fate, and a crash leaves a half-detached table to clean up.

## Checklist

- [x] Does this change a locked decision? No. The Blob store and Postgres are already chosen, so no agent brief
      changes.
