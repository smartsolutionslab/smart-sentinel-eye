# Spec 540: The event archive speaks S3

**Status**: Phase 1 approved by the owner on 2026-12-30, with D1 decided as A.
**Issue**: [#3799](https://github.com/smartsolutionslab/smart-sentinel-eye/issues/3799), first of two steps
**Lane**: supervised. **Phase 4a colour**: red (new behaviour).
**Governing decisions**: constitution §I, §Data Retention; ADR-0213, 0207, 0210, 0211, 0154; spec 537.
**Latency budget**: none. The archive is not on the event-to-overlay path, and how a month is locked and removed does
not change.

## Problem

EventIngestion archives each day of events and then removes whole months from Postgres (spec 537). From then on the
archive is the only copy. The one store this has ever run against, Azurite, lost a confirmed day in 3 of 3 runs when it
was killed right after the write. No self-hosted server for the Azure Blob protocol was found that could be recommended.

ADR-0213 therefore moves the archives to S3, with VersityGW as the store we test against. This spec does so for the
event archive. The audit archive follows in a spec of its own.

## What is already there

- `IEventDayArchive` separates the retention job from the store. The job asks for a day's recorded number of events,
  writes a day, and compares numbers before it removes a month. It does not know the protocol.
- `ArchivedEventWriter` writes the file format, gzipped NDJSON. It does not know the protocol either.
- `BlobEventDayArchive` is the only production class of EventIngestion that speaks to the store. It writes the number
  of events as metadata, last.
- Seven of the nine integration tests in `EventDayArchiveIntegrationTests` describe behaviour that any store must show.
  Two are about the access to the container.

## User stories

**US1 (P1): a confirmed day stays.** As an operator, I want the event archive on a store that keeps what it has
confirmed, so that a crash never costs events that already left Postgres.

**US2 (P1): only a complete day counts.** As an operator, I want a day to count as archived only when its content is the
content that was recorded, so that no month is removed on the strength of a broken file.

**US3 (P2): the service can reach only its own archive.** As an operator, I want to give EventIngestion an account that
can read and write its own bucket and nothing else, so that a fault in it cannot touch the audit archive.

**US4 (P2): development runs what production runs.** As a developer, I want the local stack and CI to start the same
store, so that a green test says something about production.

```gherkin
Scenario: A day is archived and read back
  Given fab munich has events on a day past its retention
  When the retention run happens
  Then the archive holds that day at the same path and in the same format as before
  And every event read back equals the stored one, field by field

Scenario: The store is killed right after a day was confirmed
  Given a day whose archiving has just been confirmed
  When the store is killed and started again
  Then the day is still complete and can be read back

Scenario: The source fails while a day is written
  Given a day that has no archive yet
  When reading its events fails halfway
  Then no content of that day is visible in the archive
  And a later run archives the day

Scenario: The process stops between the content and its completion record
  Given a day whose content is in the archive, without a completion record
  When the next retention run happens
  Then the day is archived again
  And its month was not removed in between

Scenario: Another process replaces the content
  Given a complete day
  When its content is replaced and the completion record is not
  Then the day does not count as complete

Scenario: The file of a day is cut off on the store's disk
  Given a complete day
  When its file loses its end and keeps its ETag
  Then the day does not count as complete

Scenario: The service has an account limited to its bucket
  Given an account that may read and write objects in the event bucket, and nothing else
  When the retention run happens
  Then the day is archived
  And with that account no object can be deleted, and the audit bucket can be neither read nor written

Scenario: The bucket is missing
  Given an account that may create buckets, and a store without the event bucket
  When the retention run happens
  Then the bucket is created and the day is archived

Scenario: The store is unreachable
  Given a store that does not answer
  When the retention run happens
  Then nothing is removed, the failure is logged, and ingest goes on

Scenario: The store address or its keys are missing from the setting
  Given a setting for the store that is incomplete
  When the service starts
  Then it starts and accepts events
  And the log says what is missing, without the secret key
  And nothing is removed
```

## Requirements

- **FR-001** EventIngestion writes and reads its archive through S3. It no longer uses the Azure Blob protocol.
- **FR-002** Path, file format and file content stay as spec 537 defined them.
- **FR-003** A day counts as archived only through a completion record beside the content, written after it. The record
  holds the number of events, the length and the MD5 of the content, and the ETag the store returned for it (ADR-0213).
  Content of another length does not count.
- **FR-004** Content becomes visible only once it is whole. A write that fails is aborted, so that it leaves no parts
  behind as long as the process lives.
- **FR-005** Every part is sent with its MD5, and a part the store refuses fails the day.
- **FR-006** The service uses the configured address and keys only. It never looks for credentials elsewhere and never
  contacts any other address (constitution §I).
- **FR-007** Three permissions on the event bucket are enough for the whole run: read an object, write an object, abort
  an upload. The bucket is created only when the store says it is missing.
- **FR-008** Everything spec 537 promises about an unreachable or missing store still holds. That covers its log
  messages, the freedom of ingest, and the rule that nothing is removed.
- **FR-009** The secret key appears in no log, trace or health answer.
- **FR-010** Run mode starts VersityGW at a pinned version with `--fsync`, for development, integration and end-to-end
  tests. Azurite stays for the audit archive until the second step.
- **FR-011** Publish mode still takes the access from the operator and starts no store.
- **FR-012** A missing answer to "is this day archived?" is not shown as a failed request in the traces, as today.
- **FR-013** The runbook describes how to set up VersityGW for this archive: `--fsync`, a filesystem with extended
  attributes, a backup that keeps them, the bucket, the limited account, and how to clear parts a crash left behind.
  It also describes how to read an archived day.

## Decision

**D1: what happens to a day whose content no longer has the recorded ETag?** The owner chose **A** on 2026-12-30.

ADR-0213 says that such a day is written again. That is right when the content was replaced. But an ETag can also
change without the content changing: when the archive is restored from a backup without its extended attributes, or
moved to another store. If the database was restored from an older backup as well, it may hold fewer events than the
archive. Writing the day again would then replace the only complete copy.

- **A (chosen): check the MD5 before writing again.** If the ETag differs, the service reads the content once and
  compares its MD5 with the recorded one. If they match, the day is complete. Only a real difference leads to a new
  write. It costs one read per affected day, and only then. ADR-0213 decision 5 is
  amended.
- **B: as ADR-0213 says today.** Less code. The runbook warns that extended attributes must survive a restore, and that
  a move to another store needs care.

The scenario *Another process replaces the content* stays as it is, and one is added:

```gherkin
Scenario: The archive was moved and its ETags changed
  Given a complete day whose content is unchanged but has a new ETag
  When the retention run happens
  Then the day counts as complete and is not written again
```

## What changes for users

Nothing in the console or the API. An operator gives the service an S3 address with keys instead of a Blob connection
string.

## Out of scope

- The audit archive, and removing Azurite and the Azure packages: second step of #3799.
- Moving existing archives. No production archive exists. Archives in a developer's Azurite volume are not carried
  over, and the months they came from are gone from that developer's database.
- Reading archived events in the console, an age limit for the archive, and replication (ADR-0189, ADR-0213).
- A chart or manifest that runs VersityGW in production.

## Success criteria

- Every scenario above passes as a test that was seen failing first, against real Postgres and a real VersityGW.
- The integration tests of spec 537 that describe behaviour pass with their assertions unchanged. Only how they reach
  the store changes.
- The scenario with the killed store passes in several repeated runs.
- `git grep Azure -- src/EventIngestion` finds nothing.
- One large day, about 200 MB compressed, is archived without holding it in memory. Phase 5 states the peak.

## Not proven by this spec

ADR-0213 lists what has to be tried before a first production deployment: a real power cut, the target rate over several
days, TLS, and backup and restore. This spec does not do that. It answers the fifth point, clearing leftover parts, in
the runbook.

## Assumptions

- One EventIngestion instance archives at a time. The advisory lock of spec 537 ensures it.
- The pinned VersityGW image runs on the CI machines and on Apple silicon, where it was tried.
