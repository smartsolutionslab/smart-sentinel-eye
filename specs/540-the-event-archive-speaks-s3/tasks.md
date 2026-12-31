# Tasks 540: The event archive speaks S3

**Spec**: [spec.md](spec.md) · **Plan**: [plan.md](plan.md) · **ADR**: 0213 · **Issue**: #3799 (feature-level, no
per-task issues; stays open for the audit archive) · **Status**: approved by the owner on 2026-12-31

**Lane**: supervised. **Colour**: red (new behaviour). **Security review**: yes, because the service gets new
credentials and the archive holds the event payloads of every fab.

**Board gate**: #3799 has to be put on Project #13 by hand; this session cannot reach GitHub's project API.

**Rules for every task**
- The test task runs first and records its failure verbatim. The fix task may not edit those tests.
- A test task adds the types it needs without behaviour, so that its commit compiles. Red means a failed assertion.
- One commit per task from T001 to T010, and each builds on its own.
- The service keeps writing to Azurite until T009 switches it. No commit before that changes what runs.
- Not touched: the ingest path, how a month is locked and removed, `ArchivedEventWriter`, the messages, migrations, the
  audit archiver, `dead_letters`.

## Slice 1: the store runs in the stack

- [x] **T001** FR-010
  - `AppHost.cs`: container `object-store` in run mode, pinned to `v1.12.0`, `posix --fsync`, health check, development
    key as an overridable parameter. A volume in the developer lane only.
  - Edited on purpose: the run-mode composition snapshots, the lists in `AppHostStackPersistenceTests`, and the counts in
    `AppHostContainerImagePinTests`.
  - An integration test writes an object in parts to the store of the stack and reads it back with its ETag. Entry in one
    CI shard file.
- [x] **T002 (gate)** The test of T001 passes on a CI machine, in a draft PR. If the store does not work there without a
  volume, the stack gets one, and the plan is corrected before T003. Boot time is compared with a run before the change.
  (Passed without a volume in run 53002533222. The eight stack jobs took 5045 s together, against 5466 s in the last run
  of `develop`: no slower.)

## Slice 2: content goes up whole or not at all

- [x] **T003 (tests, red)** FR-004, FR-005. Unit tests for `S3UploadStream` in `EventIngestion.Infrastructure.Tests`,
  against a recording fake of the client:
  - parts of 8 MiB and a smaller last one, each with its MD5; the MD5 of the whole is right;
  - *complete* is sent only when asked for;
  - a refused part, a failing source and a disposal without *complete* abort the upload;
  - more than 10,000 parts fail with a message that names the limit.
- [x] **T004 (fix)** `S3UploadStream`. `AWSSDK.S3` comes into `Directory.Packages.props` with T003.

## Slice 3: a day is archived and recognised (needs slices 1 and 2)

- [x] **T005 (tests, red)** FR-001 to FR-004, FR-007, FR-008, FR-012
  - `EventDayArchiveIntegrationTests` reaches the store through S3. Its seven behaviours keep their assertions. The two
    tests about access move to the new class below.
  - New there: an unchanged content with another ETag counts and its record is renewed once; replaced content does not
    count; a missing record does not count; a renewal does not replace a newer record.
  - New `EventArchiveStoreIntegrationTests` with a VersityGW container of its own, from the image the AppHost names:
    - killed right after the confirmation and started again, the day is complete and readable, five times in a row;
    - content copied on disk without extended attributes still counts;
    - an account limited to three permissions archives a day, cannot delete, and cannot reach another bucket;
    - a missing bucket is created.
  - Unit tests for path and unreachable store, moved from Blob to S3: refused, silent, cancelled.
  - The kill test runs once by hand against `BlobEventDayArchive` and Azurite. Its output is kept for the PR.
  - Entry in one CI shard file.
- [x] **T006 (fix)** `S3EventDayArchive` and `CompletionRecord`.

## Slice 4: the service uses it (needs slice 3)

- [x] **T007 (tests, red)** FR-006, FR-008, FR-009, FR-011
  - `EventArchiveAccess`: each missing part of the setting is named, and no message contains the secret key. The client
    uses the configured keys and address and has the timeouts of plan §4.
  - `EventRetentionHostedServiceTests`: with a wrong setting one line at startup says so, nothing is read, written or
    removed, and the host keeps running.
  - `AppHostStackPersistenceTests`: publish takes `event-archive` as a secret and starts no store.
- [x] **T008 (fix)** `EventArchiveAccess`, and the log line and check in `EventRetentionHostedService`.
- [x] **T009 (switch)** `EventRetentionModule` registers the S3 archive, the AppHost passes `event-archive`, and
  `BlobEventDayArchive`, its tests and the Azure package leave EventIngestion. Edited on purpose:
  `EventIngestionRegistrationCharacterisationTests` and all composition snapshots. The publish test of T007 turns green
  here, not in T008.

## Slice 5: documents

- [x] **T010** FR-013
  - `docs/runbooks/event-ingestion.md`: VersityGW with `--fsync`, filesystem and backup, bucket, limited account, reading
    a day, clearing leftover parts, copying an archive. Every command is run once against a local VersityGW.
  - `README.md`, `CLAUDE.md`, the constitution and the infra-engineer brief: events on S3, audit still on Azure Blob
    Storage.

## Checks before the PR is ready

- [x] **T011** Release build and format; the EventIngestion, Architecture and Integration tests. Four deliberate faults,
  each turning a named test red, then reverted: skip the MD5 check, let an upload complete after a refused
  part, ignore the ETag, leave out the abort. (Planned instead of the second: write the record before *complete*. No test
  can see that fault, because such a record names an MD5 that the visible content does not have, so the day does not
  count. The order is a second safeguard.) `git grep Azure -- src/EventIngestion` finds nothing.
- [x] **T012 (phase 5)** On a booted stack: a month past its retention is archived, removed and shown in the audit trail.
  A day of about 200 MB compressed, with the peak memory. The store stopped during a run, and ingest going on. Write
  `verification.md`, with open points named. (Done on a CI machine by a test that stays, `EventRetentionThroughAnOutageTests`.
  The large day was measured against a store of its own.)
- [x] **T013 (phase 6)** Code review and security review of the whole diff. Fix or record every finding.
- [x] **T014 (phase 7)** Mark the PR ready and ask the owner before merging. It quotes the red output of T003, T005 and
  T007 and the kill test against Azurite, and names the tests edited on purpose.

## Coverage

| Requirement | Tasks |
|---|---|
| FR-001, FR-002, FR-003 | T005, T006 |
| FR-004, FR-005 | T003 to T006 |
| FR-006, FR-009 | T007, T008 |
| FR-007, FR-012 | T005, T006 |
| FR-008 | T005 to T008 |
| FR-010 | T001, T002 |
| FR-011 | T007, T009 |
| FR-013 | T010 |

## Needed on the machine that builds

- the .NET SDK 11.0.101 (`global.json`);
- Docker, and enough free disk space for the build and the stack's images.
