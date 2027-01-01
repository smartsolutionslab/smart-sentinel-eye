# Spec 541: The audit archive speaks S3

**Status**: Phase 1 approved by the owner on 2027-01-01, with D1 = A and D2 = A. FR-014 and FR-015 were added with the
plan.
**Issue**: [#3799](https://github.com/smartsolutionslab/smart-sentinel-eye/issues/3799), second of two steps. Closes it.
**Lane**: supervised. **Phase 4a colour**: red (new behaviour).
**Governing decisions**: constitution §I, §Data Retention; ADR-0213, 0101, 0154, 0184, 0207, 0211; specs 009 and 540.
**Latency budget**: none. The archive is not on the event-to-overlay path.

## Problem

AuditObservability archives each chunk of audit rows past 90 days and then drops it from Postgres. From then on the
archive is the only copy of that part of the audit trail. It still speaks the Azure Blob protocol, and the only store it
has ever run against is Azurite, which lost writes it had confirmed (ADR-0213).

The event archive moved to S3 with spec 540. Until the audit archive follows, every development and CI stack starts two
stores, a deployment would need two kinds of store, and the Azure packages stay.

## What is already there

- `IAuditChunkArchiver` separates the retention job from the store. The job archives a chunk, announces it, locks it,
  compares its number of rows with the archived number, and drops it only if they match. None of that knows the
  protocol.
- `AzureBlobAuditChunkArchiver` does three things: it reads the rows, writes the file format, and speaks to the store.
- `HashingBlockSink` uploads in blocks and hashes the whole.
- Spec 540 built the same for S3 in EventIngestion: the upload in parts, the completion record, the reading of the
  setting, and telling an unreachable store from other failures. About 400 lines, tested against a real VersityGW.

## User stories

**US1 (P1): an archived chunk stays.** As an operator, I want the audit archive on a store that keeps what it has
confirmed, so that a crash never costs audit rows that already left Postgres.

**US2 (P1): only a complete chunk counts.** As an operator, I want a chunk to be dropped only when its archive is the
content that was recorded.

**US3 (P2): the service can reach only its own archive.** As an operator, I want to give AuditObservability an account
for its own bucket and nothing else, so that neither service can touch the other's archive.

**US4 (P2): one store, one protocol.** As a developer and as an operator, I want to run one kind of store.

```gherkin
Scenario: A chunk is archived, announced and dropped
  Given a chunk of audit rows past its retention
  When the retention run happens
  Then the archive holds it at the same path and in the same format as before
  And the announcement names that path and the MD5 of that content
  And the chunk is gone from Postgres

Scenario: The store is killed right after a chunk was confirmed
  Given a chunk whose archiving has just been confirmed
  When the store is killed and started again
  Then the chunk is still complete and can be read back

Scenario: Reading the rows fails halfway
  Given a chunk that has no archive yet
  When reading its rows fails halfway
  Then no content of that chunk is visible in the archive, and the chunk stays in Postgres

Scenario: The process stops between the content and its completion record
  Given a chunk whose content is in the archive, without a completion record
  When the next run happens
  Then the chunk is archived again before it is dropped

Scenario: The file of a chunk is cut off on the store's disk
  Given an archived chunk that is still in Postgres
  When its file loses its end and the next run happens
  Then the chunk is archived again before it is dropped

Scenario: A chunk is already archived
  Given a chunk whose archive is complete and equals its rows
  When the next run happens
  Then nothing is uploaded, and the chunk is dropped

Scenario: Archived rows were changed in place before the drop
  Given an archived chunk that is still in Postgres, and a migration that redacted some of its rows
  When the next run happens
  Then the chunk is archived again with the redacted rows

Scenario: The service has an account limited to its bucket
  Given an account that may read and write objects in the audit bucket, and nothing else
  When the retention run happens
  Then the chunk is archived
  And with that account no object can be deleted, and the event bucket can be neither read nor written

Scenario: The store is unreachable, or stays silent
  When the retention run happens
  Then nothing is dropped, the failure is logged once for the run, the next run follows after five minutes
  And audit rows are still recorded meanwhile

Scenario: Two processes run at the same time
  Given one process that is archiving
  When a second one starts a run
  Then the second archives and drops nothing, and tries again after five minutes

Scenario: The setting for the store is missing or incomplete
  When the service starts
  Then it starts and records audit rows
  And the log says what is missing, without the secret key
  And nothing is dropped
```

## Requirements

- **FR-001** AuditObservability writes and reads its archive through S3. It no longer uses the Azure Blob protocol.
- **FR-002** Path, file format and file content stay. `AuditChunkArchivedV1` keeps its fields and their meaning.
- **FR-003** A chunk counts as archived only through a completion record beside the content, written after it, with the
  number of rows, the length and the MD5 of the content, and its ETag. The rules are those of ADR-0213 decision 5.
- **FR-004** A chunk whose archive is complete is uploaded again only if its rows give another content. The comparison
  by content stays, because a redaction changes rows without changing their number (ADR-0184).
- **FR-005** Content becomes visible only once it is whole. A failed write is aborted. Every part carries its MD5.
- **FR-006** The service uses the configured address and keys only (constitution §I). The secret key appears in no log,
  trace or health answer.
- **FR-007** Reading and writing objects and aborting an upload, in its own bucket, are enough for the whole run. The
  bucket is created only when the store says it is missing.
- **FR-008** The service starts and records audit rows without a reachable store or a usable setting. This is new: in
  run mode it waits for the store today.
- **FR-009** The setting is a connection string of its own, `audit-archive`, in the form spec 540 introduced. It
  replaces `blobs`.
- **FR-010** Run mode starts one store, VersityGW, for both archives. Publish starts none and takes both settings from
  the operator.
- **FR-011** Azurite and the Azure packages leave the repository.
- **FR-012** A missing answer to "is this chunk archived?" is not shown as a failed request in the traces, as today.
- **FR-013** The runbook for the audit trail describes the account, the bucket, and how to read an archived chunk. What
  it shares with the event archive is described once.
- **FR-014** One process at a time archives and drops. Otherwise a second one, during a rollout, could write an older
  reading of a chunk over the archive after the first has dropped the chunk, and a row that arrived in between would be
  lost.
- **FR-015** An archive with more rows than its chunk is never overwritten (D2).

## Decisions

The owner chose **A** for both on 2027-01-01.

**D1: where does the S3 code live that both services need?** The two contexts may not refer to each other.

- **A (chosen): a small shared project for both**, next to `Shared.Kernel`. The code of spec 540 moves there
  unchanged in behaviour, with its tests. Each service keeps its own rows, file format and paths. A fix for how a
  complete archive is recognised then counts for both. Price: one more project, and spec 540's code is touched again.
- **B: a copy in AuditObservability.** The services stay fully independent. Price: about 400 lines twice, and every
  later fix to be made twice, in code whose mistakes destroy the only copy.

Putting it into `ServiceDefaults` is no option: every service would carry the AWS SDK.

**D2: what happens when the archive holds more rows than the database?** This can come from an older database backup:
the chunk is back, without the rows that arrived after the backup. Today the service sees another content and
overwrites the fuller archive.

- **A (chosen): keep both and say so**, as the event archive does. The chunk stays in Postgres, each run logs a
  warning with both numbers, and the runbook says how to settle it.
- **B: overwrite, as today.** Less to do, but rows that exist only in the archive are lost.

```gherkin
Scenario: The archive holds more rows than the database
  Given a complete archive of a chunk with more rows than the chunk has
  When the retention run happens
  Then the archive is unchanged, the chunk stays in Postgres, and the log names both numbers
```

## What changes for users

Nothing in the console or the API. An operator gives the service an S3 address with keys instead of a Blob connection
string.

## Out of scope

- Moving existing archives. No production archive exists. Archives in a developer's Azurite volume are not carried over.
- How chunks are found, locked and dropped, and the 90 days.
- An age limit for the archive, reading it in the console, and replication (ADR-0189, ADR-0213).
- A chart or manifest that runs VersityGW in production.

## Success criteria

- Every scenario above passes as a test, new behaviour seen failing first, against real TimescaleDB and VersityGW.
- The tests that describe behaviour of the archiver today keep their assertions. Only how they reach the store changes.
- The tests of spec 540 pass with their assertions unchanged after the move.
- Outside ADRs, older specs and agent skills, `git grep -i azurite` and `git grep -i "azure.*blob"` find nothing.
- The running service is observed archiving and dropping a chunk, with the store stopped on the way, as in spec 540.

## Not proven by this spec

A power cut, TLS, backup and restore, and the target rate over several days (ADR-0213). They have to be tried before a
first production deployment.

## Assumptions

- The pinned VersityGW image runs wherever spec 540 already runs it.
