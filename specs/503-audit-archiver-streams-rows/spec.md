# Feature Specification: The audit chunk archiver streams rows instead of holding a chunk in memory

**Feature Branch**: `fix/3298-audit-archiver-streams-rows`

**Created**: 2026-12-10

**Status**: Ready for plan. No `[NEEDS CLARIFICATION]` markers remain.

**Issue**: #3298 (`bug`, `agent:ready`). **Lane**: autonomous (ADR-0144).

**Input**: "AuditObservability: the chunk archiver loads a whole chunk into memory before upload" (#3298).

**Governing decisions**: ADR-0101 (TimescaleDB hot tier, 1-month chunks; its implementation notes say the archive step "streams rows
out as NDJSON" and uploads "with Content-MD5"), ADR-0155 (Azure Blob Storage via Azurite; idempotency compares the blob's stored
`ContentHash`), ADR-0153 (one instance per service, so no concurrent archiver), ADR-0154/`PostgresTelemetry` (EF retry disabled for
this context), ADR-0049 (cancellation), ADR-0139 + ADR-0144 (red first). **No new ADR is needed**: the fix implements what ADR-0101
already says the archive step does, and keeps ADR-0155's idempotency check. The issue's "consider shorter chunk intervals" would
amend ADR-0101's chunk interval; it is out of scope and, after this fix, not needed for memory.

**Latency budget (§IV): N/A.** The retention sweep is a daily background worker in AuditObservability, not on the
event-to-overlay path. (Shared-server load from the new `ORDER BY` is a risk in the plan, not a leg.)

## The issue's premises, checked (2026-12-10, `origin/develop` at `397f8ad2`)

| # | Claim in #3298 | Verdict | Evidence |
|---|---|---|---|
| 1 | Every row of the chunk is read with a tracking `ToListAsync` | **True** | `AzureBlobAuditChunkArchiver.cs:55-57`: no `AsNoTracking`, so every entity also sits in the change tracker. |
| 2 | Rows go into a `MemoryStream`, then `ToArray()` copies it again for the MD5 | **True** | `:59-64`. The compressed payload is held twice, on top of the materialised rows. |
| 3 | ADR-0101 sizes for ~100 ev/s and says the archive step "streams rows" | **True** | ADR-0101 Context (100 ev/s) and Implementation Notes step 1. At 100 ev/s a 1-month chunk is ~263 M rows. |
| 4 | The archiver exhausts memory or hits the 2 GiB `MemoryStream` limit | **True** (by reading, not measured) | `MemoryStream` capacity is bounded by the maximum array length. No figure at ADR-0101 volume exists. |
| 5 | The sweep runs at startup, so an OOM-kill is a crash loop; a caught managed exception leaves the chunk for ever | **True** | `AuditRetentionHostedService.cs:47` runs a sweep at startup; `:174-180` catches, logs and leaves the chunk; the next sweep retries the same chunk and fails the same way. |
| 6 | Suggested fix: stream via `AsNoTracking().AsAsyncEnumerable()` + `ORDER BY` through `GZipStream` into `BlockBlobClient.OpenWriteAsync`, hashing incrementally | **Adopted except `OpenWriteAsync`** | `OpenWriteAsync` takes the blob's headers when it opens, before the MD5 exists, and commits whatever was written when its stream is disposed, so an exception mid-stream can still commit a partial blob. The plan stages blocks and commits them explicitly instead (plan, "Rejected alternatives"). |
| 7 | (not in the issue) `AsAsyncEnumerable` alone streams | **True only because retry is off** | EF Core buffers a whole result set internally when a retrying execution strategy is configured. `PostgresTelemetry.EnrichPostgresDbContext` sets `DisableRetry = true` for this context (`PostgresTelemetry.cs:98`), so streaming holds. If that setting changes, this fix quietly stops working. The plan records this. |

## User Scenarios & Testing

### User Story 1: An aged chunk of any size is archived in bounded memory (Priority: P1)

The retention worker archives a chunk past the retention boundary and holds no more than one row and one upload block in memory,
however many rows the chunk has. What it writes to storage, what it reports, and when it lets the sweep drop the chunk do not change.

**Why this priority**: it is the whole defect, so it ships as one story in one slice.

**Independent test**: `AuditChunkArchiverStreamingTests` (unit, no Azure, no database) runs the real archiver against a chunk whose
compressed archive spans several blocks. It shows that bytes reach storage before the last row is read, that no storage call carries
more than one block, that no row is tracked, and that rows are ordered. The re-expressed characterisation suite shows the output
contract unchanged. End to end, `RetentionRoundtripIntegrationTests` (unmodified) and the new `ArchivedChunkBlobIntegrationTests`
pass against real TimescaleDB and Azurite in CI.

**Acceptance scenarios**

```gherkin
Scenario: an aged chunk with no archive yet is streamed and committed (happy path)
  Given an aged chunk whose gzipped NDJSON spans several blocks
  And no blob exists at the chunk's object key
  When the archiver archives the chunk
  Then bytes reach storage before the last row has been read
  And no single storage request carries more than 8 MiB of the archive
  And the chunk's rows are read once, without change tracking, ordered by occurred_at then audit_id
  And the blob becomes visible at the object key only through one commit, made after the last row was written
  And the committed blob is gzipped NDJSON with one line per row, in the format archived today
  And its Content-Type is application/x-ndjson and its Content-MD5 is the MD5 of exactly the committed bytes
  And the result carries the object key, that MD5 as lowercase hex, the row count, and AlreadyArchived false

Scenario: a re-run finds the identical archive already in place (conflict: idempotent re-run)
  Given a blob at the object key whose stored Content-MD5 equals the MD5 of the chunk's archive bytes
  When the archiver runs for the chunk again
  Then nothing is staged and nothing is committed
  And the result reports AlreadyArchived true, that MD5 and the row count

Scenario: a re-run finds a different or unhashed archive in place (conflict: content drifted)
  Given a blob at the object key whose stored Content-MD5 differs from the chunk's archive bytes, or is absent
  When the archiver runs for the chunk
  Then the chunk is staged and committed again, and the result reports AlreadyArchived false

Scenario: the existence probe fails (bad-request analogue)
  Given the storage probe fails with anything other than 404
  When the archiver runs
  Then the failure propagates before any row is read, and nothing is staged or committed

Scenario: reading rows fails part way through
  Given some blocks of the archive have already been staged
  When reading the next row fails
  Then the failure propagates and nothing is committed
  And whatever was at the object key before is unchanged, so the sweep keeps the chunk for the next run

Scenario: storage refuses a block or the commit
  When staging a block or committing the block list fails
  Then the failure propagates and no success is logged, so the sweep does not drop the chunk
```

*Auth*: N/A. A background worker with no endpoint. The storage credential comes from the Aspire `blobs` connection, unchanged.

### Edge cases

- **Empty chunk.** Gzip still emits a header and footer. One small block is committed, the body decompresses to an empty string, and
  `RowCount` is 0. This is today's behaviour and is already characterised.
- **Late rows in a chunk archived but not yet dropped** (a crash between upload and drop, then rows arriving with an old `occurred_at`).
  The re-run's MD5 differs, so the chunk is archived again. This is why idempotency cannot be "the blob exists" alone, because that
  would drop rows that were never archived (plan, "Rejected alternatives").
- **A chunk archived by the old code and not dropped.** Its row order was arbitrary, so its MD5 may differ, and it is archived once
  more. This is harmless.
- **Uncommitted blocks left by a failed run.** The service discards them at the next commit, or after 7 days. Block identifiers are
  derived from the block index and have a fixed length, so a re-run replaces them instead of adding to them, and never breaks Azure's
  rule that all of a blob's block identifiers have the same length.
- **Size ceiling.** A block blob holds at most 50,000 blocks, which at 4 MiB per block is about 195 GiB of gzipped NDJSON per chunk.
  The ADR-0101 estimate, ~263 M rows, compresses well below that. A larger archive fails the commit loudly and the chunk is kept.
- **Shutdown mid-archive.** `OperationCanceledException` propagates and nothing is committed (the hosted service rethrows it today).
- **Two archivers on one chunk.** Excluded by ADR-0153 (one instance per service).

## Requirements

- **FR-001** The archiver MUST read the chunk's rows as a stream, with no change tracking, and write each row into the gzip stream as
  it is read. Its memory MUST be bounded by one row plus one block of output, whatever the number of rows in the chunk.
- **FR-002** Rows MUST be read in a total, deterministic order: `occurred_at`, then `audit_id`. Together they are the primary key, so
  identical rows always produce identical archive bytes.
- **FR-003** The archive MUST be sent as fixed-size staged blocks of at most 8 MiB (the plan fixes 4 MiB). It MUST become visible at
  the object key only through one block-list commit, made after the last row was written. A failure at any earlier point MUST leave
  the object key's existing content, or its absence, unchanged.
- **FR-004** The commit MUST set `Content-Type: application/x-ndjson`, and `Content-MD5` to the MD5 of exactly the committed bytes, in
  commit order. Each staged block MUST carry a transactional MD5 that the service verifies.
- **FR-005 (idempotency)** The archiver MUST probe the blob's stored content hash **before** reading rows. A probe failure other than
  404 MUST propagate before any row is read.
  - If a blob exists with a stored hash, the chunk MUST first be streamed through the same pipeline into a hash-only sink that sends
    nothing. If the MD5s are equal, the result is `AlreadyArchived` and nothing is staged or committed. If they differ, one staging
    pass and a commit follow.
  - If there is no blob, or the blob has no stored hash, the chunk MUST be read exactly once, straight into staging.
- **FR-006 (preserved contract)** The following are unchanged: the container and object key, the NDJSON line format (twelve fields,
  nulls written), gzip, the `ChunkArchiveResult` fields and their meaning, the two log lines and their text, propagation of every
  failure, the `IAuditChunkArchiver` interface, DI registration, and `AuditChunkArchivedV1`. The archiver still returns only once the
  blob holds the content or its stored hash matched (spec 352 J5a).
- **FR-007** The red tests MUST be observed failing on unfixed `develop` and quoted in the PR (ADR-0139). The characterisation suite
  MUST be observed green on `develop` before any production change, and MUST pass **unmodified** after the fix.

## Success criteria

- **SC-001** R1 to R4 in the plan are red on `develop`, each for its stated reason, and green after the fix.
- **SC-002** The re-expressed characterisation suite and the guards (G1 to G3) are green on `develop` and green after the fix, with
  no assertion edited.
- **SC-003** In the PR's CI integration job, `RetentionRoundtripIntegrationTests` (unmodified) and `ArchivedChunkBlobIntegrationTests`
  pass against TimescaleDB and Azurite.
- **SC-004** The verification note says whether the archive query's plan over a compressed chunk contains a blocking full `Sort`
  (plan, "Verification"), or that it was not observed.

## Out of scope

- Shorter chunk intervals (an ADR-0101 amendment). They are not needed once memory no longer depends on chunk size.
- Measuring memory or duration at ADR-0101 volume. The bound is structural and asserted by R1/R2, not measured.
- Any change to the retention sweep, `drop_chunks`, `AuditChunkArchivedV1`, or the object-key template.
- *Observed, not this issue's.* Constitution "Data Retention" says audit is "365 days hot … then archived to MinIO". The code and
  ADR-0101 use 90 days, and ADR-0155 replaced MinIO. This is a record drift for a separate issue.
