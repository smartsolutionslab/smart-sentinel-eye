# Tasks 541: The audit archive speaks S3

**Spec**: [spec.md](spec.md) · **Plan**: [plan.md](plan.md) · **ADR**: 0213 · **Issue**: #3799 (feature-level, no
per-task issues; the last PR closes it) · **Status**: approved by the owner on 2027-01-01

**Lane**: supervised. **Colour**: slice 1 is behaviour-preserving (green before and after), all others are red.
**Security review**: yes, because the service gets new credentials and the archive is part of the audit trail.

**Board gate**: #3799 has to be put on Project #13 by hand; this session cannot reach GitHub's project API.

**Rules for every task**
- The test task runs first and records its output verbatim. The task after it may not edit those tests.
- A test task adds the types it needs without behaviour, so that its commit compiles. Red means a failed assertion.
- One commit per task from T001 to T012, and each builds on its own.
- The audit service keeps writing to Azurite until T010 switches it. No commit before that changes what it runs.
- Not touched: how audit rows are recorded, how a chunk is found, locked and dropped, `AuditChunkArchivedV1`,
  migrations, `ArchivedEventWriter`, how events are kept and removed.

## Slice 1: the S3 code gets a project of its own

- [x] **T001 (characterisation, green)** FR-003. The tests that must survive the move are run and their output is kept:
  `EventIngestion.Infrastructure.Tests` and `EventArchiveStoreIntegrationTests`. Missing today and added here, as unit
  tests against a fake client: what `S3EventDayArchive` asks the store, and in which order, when it finds and when it
  writes a day.
- [x] **T002 (move)** D1. Projects `src/Shared.ArchiveStore` and `tests/Shared.ArchiveStore.Tests`, in the solution and
  known to the CI selection. `S3UploadStream`, `CompletionRecord`, `ArchiveStoreRequest` and the access move, and
  `ArchiveStore` is taken out of `S3EventDayArchive`. The unit tests of the moved parts move along. Only names and
  namespaces in tests change.
- [x] **T003** An architecture test: the new project refers to no context, and only the Infrastructure of EventIngestion
  and AuditObservability refers to it. Shown to fail with a forbidden reference, then reverted.
- [x] **T004 (gate)** A PR of its own. The full CI is green on T003, and the nightly outage test passes on it, started
  by hand. Merged before slices 2 to 5 follow in a second PR.

## Slice 2: a chunk is archived over S3 (needs slice 1)

- [x] **T005 (tests, red)** FR-001 to FR-005, FR-007, FR-012, FR-015
  - `AuditChunkArchiverCharacterisationTests` and `…StreamingTests` are captured green over Blob and stay until T010,
    because that is what runs until then. Beside them come the same cases against an S3 fake, with the same assertions
    about content, path, order of reading, hashes, failures and cancellation. Cases about block identifiers have no
    counterpart, because S3 numbers its parts per upload.
  - New: an archive with more rows than the chunk stays untouched, and the result says that the chunk is kept. An
    archive of as many rows with another content is written again (redaction).
  - New `AuditArchiveStoreIntegrationTests` with a VersityGW of its own: killed right after the confirmation, five times
    in a row; file cut off; record missing; account limited to its bucket; missing bucket created. Entry in one CI
    shard file.
- [x] **T006 (fix)** `S3AuditChunkArchiver`. `IAuditChunkArchiver` returns `Option<ChunkArchiveResult>`; the Blob
  archiver always gives a result until it goes.

## Slice 3: the retention job (needs slice 2)

- [x] **T007 (tests, red)** FR-006, FR-008, FR-014, FR-015. Unit tests for `AuditRetentionHostedService`:
  - a chunk kept for a person is neither announced nor dropped, and the others go on;
  - another process holds the lock: nothing is listed, archived or dropped, and a run follows after five minutes;
  - the lock is given back after a failed run too;
  - a silent store ends the run at the first chunk and is logged once;
  - with a missing or wrong setting one line at the start says so, nothing is archived, and the host keeps running.

  Integration test: two sessions on the real database cannot both hold the lock, and it is free once the first ends.
- [x] **T008 (fix)** `IAuditRetentionLock` with its Postgres implementation, the kept chunk, the unreachable exception
  and the check at the start.

## Slice 4: the switch, and Azure leaves (needs slice 3)

- [x] **T009 (tests, red)** FR-008 to FR-011
  - `AppHostStackPersistenceTests`: publish takes `audit-archive` as a secret and no `blobs`; run mode starts
    `object-store` and no `storage`; `audit-observability` waits for no store.
  - `RetentionRoundtrip…`, `ArchivedChunkBlob…` and `DropChunkIdentityIntegrationTests` reach the archive over S3 and
    wait for the store before they create old chunks. Assertions stay.
  - The health check guards also look for the new store.
- [x] **T010 (switch)** Registration, AppHost, and removal of `AzureBlobAuditChunkArchiver`, `HashingBlockSink`,
  their tests, `AuditArchiveOptions`, the Azurite persistence and both Azure packages. Edited on purpose: the
  composition snapshots, the lists of resources and images, `BoundaryTests` (the forbidden package is now the AWS SDK).

## Slice 5: documents and the nightly test

- [x] **T011** FR-013
  - `docs/runbooks/audit-observability.md`: read a chunk, failures, an archive with more rows than the database. Every
    command is run once against a local VersityGW. Setup and accounts stay in the runbook for events, with the second
    bucket added there.
  - Status of ADR-0155, 0207, 0211 and 0213; the constitution (text on the state only), `CLAUDE.md`, `README.md`,
    `CONTRIBUTING.md`, the infra-engineer brief.
- [x] **T012** Category `Disruptive`: the running audit service loses the store during a run, records audit rows
  meanwhile, and archives, announces and drops the chunk once the store is back.

## Checks before the PR is ready

- [x] **T013** Release build and format; the unit, Architecture and container tests. Deliberate faults, each turning a
  named test red, then reverted: overwrite the fuller archive, run without the lock, announce a kept chunk, drop without
  a complete archive. Outside ADRs, older specs and agent skills, `git grep -i azurite` and `git grep -i "azure.*blob"`
  find nothing.
- [x] **T014 (phase 5)** The test of T012 on the stack of a CI machine, started by hand on the branch, with the
  service's own log. `verification.md`, with open points named.
- [x] **T015 (phase 6)** Code review and security review of the whole diff. Fix or record every finding.
- [ ] **T016 (phase 7)** Mark the PR ready and ask the owner before merging. It quotes the output of T001, T005, T007 and
  T009, names the tests edited on purpose, and closes #3799.

## Coverage

| Requirement | Tasks |
|---|---|
| FR-001 to FR-005, FR-007, FR-012 | T005, T006 |
| FR-003, for events | T001 to T004 |
| FR-006, FR-008 | T007 to T010 |
| FR-009 to FR-011 | T009, T010, T013 |
| FR-013 | T011 |
| FR-014 | T007, T008 |
| FR-015 | T005 to T008 |

## Needed on the machine that builds

- the .NET SDK 11.0.101 (`global.json`);
- Docker for the tests with a store of their own. The whole stack runs on CI only, because the disk is nearly full.
