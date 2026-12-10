# Feature Specification: The audit chunk archiver streams rows instead of holding a chunk in memory

**Feature Branch**: `fix/3298-audit-archiver-streams-rows`

**Created**: 2026-12-10

**Status**: Revised after phase 5 (round 2, 2026-12-10). FR-002 now forbids an `ORDER BY`; FR-003 and FR-008 add the backend
review's block-identifier and sink-state rules; SC-004 carries the phase-5 evidence. No `[NEEDS CLARIFICATION]` markers remain.

**Issue**: #3298 (`bug`, `agent:ready`). **Lane**: autonomous (ADR-0144).

**Input**: "AuditObservability: the chunk archiver loads a whole chunk into memory before upload" (#3298).

**Governing decisions**: ADR-0101 (TimescaleDB hot tier, 1-month chunks; its implementation notes say the archive step "streams rows
out as NDJSON" and uploads "with Content-MD5"), ADR-0155 (Azure Blob Storage via Azurite; idempotency compares the blob's stored
`ContentHash`), ADR-0153 (one instance per service; no longer relied on for block identity, see FR-003), ADR-0185 and
`PostgresTelemetry.cs:98` (no context has a retrying execution strategy; `ExecutionStrategyCharacterisationTests` pins it for every
context), ADR-0049 (cancellation), ADR-0139 + ADR-0144 (red first). **No new ADR is needed**: the fix implements what ADR-0101
already says the archive step does, and keeps ADR-0155's idempotency check. The issue's "consider shorter chunk intervals" would
amend ADR-0101's chunk interval; it is out of scope and, after this fix, not needed for memory.

**Latency budget (§IV): N/A.** The retention sweep is a daily background worker in AuditObservability, not on the
event-to-overlay path. (The read's long-held snapshot on the shared Postgres server is a risk in the plan, not a leg.)

## The issue's premises, checked (2026-12-10, `origin/develop` at `397f8ad2`)

| # | Claim in #3298 | Verdict | Evidence |
|---|---|---|---|
| 1 | Every row of the chunk is read with a tracking `ToListAsync` | **True** | `AzureBlobAuditChunkArchiver.cs:55-57`: no `AsNoTracking`, so every entity also sits in the change tracker. |
| 2 | Rows go into a `MemoryStream`, then `ToArray()` copies it again for the MD5 | **True** | `:59-64`. The compressed payload is held twice, on top of the materialised rows. |
| 3 | ADR-0101 sizes for ~100 ev/s and says the archive step "streams rows" | **True** | ADR-0101 Context (100 ev/s) and Implementation Notes step 1. At 100 ev/s a 1-month chunk is ~263 M rows. |
| 4 | The archiver exhausts memory or hits the 2 GiB `MemoryStream` limit | **True** (by reading, not measured) | `MemoryStream` capacity is bounded by the maximum array length. No figure at ADR-0101 volume exists. |
| 5 | The sweep runs at startup, so an OOM-kill is a crash loop; a caught managed exception leaves the chunk for ever | **True** | `AuditRetentionHostedService.cs:47` runs a sweep at startup; `:174-180` catches, logs and leaves the chunk; the next sweep retries the same chunk and fails the same way. |
| 6 | Suggested fix: stream via `AsNoTracking().AsAsyncEnumerable()` + `ORDER BY` through `GZipStream` into `BlockBlobClient.OpenWriteAsync`, hashing incrementally | **Adopted except `OpenWriteAsync` and `ORDER BY`** | `OpenWriteAsync` takes the blob's headers when it opens, before the MD5 exists, and commits whatever was written when its stream is disposed, so an exception mid-stream can still commit a partial blob; the plan stages blocks and commits them explicitly instead. `ORDER BY` was adopted in round 1 and dropped after phase 5 measured a full sort before the first row (FR-002, "Phase 5, round 1"). |
| 7 | (not in the issue) `AsAsyncEnumerable` alone streams | **True only because retry is off** | EF Core buffers a whole result set internally when a retrying execution strategy is configured. `PostgresTelemetry.EnrichPostgresDbContext` sets `DisableRetry = true` for every context (`PostgresTelemetry.cs:98`), and `ExecutionStrategyCharacterisationTests` fails if that changes. |

## Phase 5, round 1, and what it changed

Observed on TimescaleDB 2.27.1 and Azurite against `04df8b95`, over a compressed chunk of 2,000,003 rows:

- Everything the round-1 spec asked for held: blocks reached storage while the `SELECT` was still active, one commit, the stored
  `Content-MD5` equalled the MD5 of the downloaded 133,894,238 bytes, seven re-runs wrote nothing, and process RSS stayed at 73–160 MiB.
- **SC-004 found a blocking sort.** `ORDER BY a.occurred_at, a.audit_id` planned as `Gather Merge -> Sort (external merge, Disk:
  180560kB) -> ColumnarScan`, so the first row came after 843 ms. Descending order has the same shape. The unordered query `develop`
  runs planned as `ColumnarScan (actual time=0.164..374.592)`. The cause is that the migration sets no `compress_orderby`, so
  Timescale chose `segmentby {fab_id}`, `orderby {audit_id, occurred_at DESC, …}`, which no order led by `occurred_at` can use.
- At ADR-0101 volume (~263 M rows, 2 M is about 0.8% of it) a linear extrapolation puts the first row at ~110 s or later, behind
  ~24 GB of temp files on the shared server, and past the context's 30 s command timeout. At that point every archive fails and
  the chunk stays for ever, which is the failure this issue exists to remove.

**Decision: drop the `ORDER BY` (option a).** The order bought only one thing: a re-run's hash comparison stays stable. A mismatch
costs one redundant upload and never a false `AlreadyArchived`, because a match requires identical bytes. The ordered read charged
every archive for a benefit that only the rare re-run sees. Re-run stability now rests on the scan order of the compressed chunk,
as it does on `develop`. A longer command timeout (option b) would keep the tens-of-GB disk sort on every run. An explicit
`compress_orderby` led by `occurred_at` (option c) needs a migration and recompression, which is outside this issue; it is a
follow-up only if SC-005 shows that re-runs actually mismatch.

## User Scenarios & Testing

### User Story 1: An aged chunk of any size is archived in bounded memory (Priority: P1)

The retention worker archives a chunk past the retention boundary and holds no more than one row and one upload block in memory,
however many rows the chunk has. What it writes to storage, what it reports, and when it lets the sweep drop the chunk do not change.

**Why this priority**: it is the whole defect, so it ships as one story in one slice.

**Independent test**: `AuditChunkArchiverStreamingTests` (unit, no Azure, no database) runs the real archiver against a chunk whose
compressed archive spans several blocks. It shows that bytes reach storage before the last row is read, that no storage call carries
more than one block, that no row is tracked, and that the read carries no `ORDER BY`. It also shows that two attempts on one key
never share a block identifier, and that a failed block's own exception propagates without the block being staged again.
`HashingBlockSinkTests` shows that the sink refuses writes once it is completed or disposed. The re-expressed characterisation
suite shows that the output contract is unchanged. End to end, `RetentionRoundtripIntegrationTests` (unmodified) and
`ArchivedChunkBlobIntegrationTests` pass against real TimescaleDB and Azurite in CI.

**Acceptance scenarios**

```gherkin
Scenario: an aged chunk with no archive yet is streamed and committed (happy path)
  Given an aged chunk whose gzipped NDJSON spans several blocks
  And no blob exists at the chunk's object key
  When the archiver archives the chunk
  Then bytes reach storage before the last row has been read
  And no single storage request carries more than 8 MiB of the archive
  And the chunk's rows are read once, without change tracking and without an ORDER BY
  And the blob becomes visible at the object key only through one commit, made after the last row was written
  And the committed blob is gzipped NDJSON with one line per row, in the format archived today
  And its Content-Type is application/x-ndjson and its Content-MD5 is the MD5 of exactly the committed bytes
  And the result carries the object key, that MD5 as lowercase hex, the row count, and AlreadyArchived false

Scenario: a re-run finds the identical archive already in place (conflict: idempotent re-run)
  Given a blob at the object key whose stored Content-MD5 equals the MD5 of the archive bytes this read produces
  When the archiver runs for the chunk again
  Then nothing is staged and nothing is committed
  And the result reports AlreadyArchived true, that MD5 and the row count

Scenario: a re-run finds a different or unhashed archive in place (conflict: content or order drifted)
  Given a blob at the object key whose stored Content-MD5 is absent, or differs from the archive bytes this read produces
    because rows were added or the scan returned them in another order
  When the archiver runs for the chunk
  Then the chunk is staged and committed again, and the result reports AlreadyArchived false

Scenario: an earlier attempt on the same object key left blocks behind (conflict: concurrent or abandoned attempt)
  Given another attempt on the object key has staged blocks and not committed them
  When the archiver archives the chunk
  Then none of the block identifiers it stages is one the other attempt staged
  And every block identifier it stages has the same length as the other attempt's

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
  Then that failure propagates as itself, so a cancelled stage still surfaces as an OperationCanceledException
  And no block is staged after the failed one
  And no success is logged, so the sweep does not drop the chunk
```

*Auth*: N/A. A background worker with no endpoint. The storage credential comes from the Aspire `blobs` connection, unchanged.

### Edge cases

- **Empty chunk.** Gzip still emits a header and footer. One small block is committed, the body decompresses to an empty string, and
  `RowCount` is 0. This is today's behaviour and is already characterised.
- **Late rows in a chunk archived but not yet dropped** (a crash between upload and drop, then rows arriving with an old `occurred_at`).
  The re-run's MD5 differs, so the chunk is archived again. This is why idempotency cannot be "the blob exists" alone, because that
  would drop rows that were never archived (plan, "Rejected alternatives").
- **A re-run whose rows come back in another order.** This covers a blob archived by the old code, or a scan whose order changed,
  for example a parallel plan at volume. The MD5 differs and the chunk is archived once more. This is harmless, and is the cost FR-002
  accepts.
- **Uncommitted blocks left by a failed attempt.** Each attempt stages under its own random prefix, so a retry adds blocks beside the
  leftovers instead of replacing them. All identifiers have one fixed length, so Azure's same-length rule holds. The service discards
  the leftovers at the next commit to the blob, or after 7 days. The limit of 100,000 uncommitted blocks per blob (*Azure's
  documented limit, not re-read here*) is reached only after ~23 failed attempts within one week at ADR-0101's estimate (plan, Risks).
- **Size ceiling.** A block blob holds at most 50,000 blocks, which at 4 MiB per block is about 195 GiB of gzipped NDJSON per chunk.
  Phase 5 wrote 67 bytes per row. At that rate the ADR-0101 estimate of ~263 M rows is ~17.6 GB, or ~4,200 blocks. A larger archive
  fails the commit loudly and the chunk is kept.
- **Shutdown mid-archive.** `OperationCanceledException` propagates as itself and nothing is committed (FR-008); the hosted service
  rethrows it. A read cancelled between blocks may still let gzip's footer stage one more block (plan, Risks).
- **Two archivers on one chunk.** ADR-0153 excludes this, but it can still happen: two stacks pointed at one storage account, or
  an overlapping rollout. Each commit lists only its own attempt's blocks, so the blob holds one attempt's archive whole, and never
  a mix that still carries a valid-looking MD5. The later commit may instead fail, because the earlier commit discarded the
  uncommitted blocks it named (*Azure's documented Put Block List behaviour, not re-read here*). That failure is loud, and the chunk
  is kept for the next sweep.

## Requirements

- **FR-001** The archiver MUST read the chunk's rows as a stream, with no change tracking, and write each row into the gzip stream as
  it is read. Its memory MUST be bounded by one row plus one block of output, whatever the number of rows in the chunk.
- **FR-002** *(revised after phase 5)* The chunk's rows MUST be read with **no `ORDER BY`**, so that the first row needs no sort.
  The archive's row order is the order the scan returns, and it is not part of the contract. A re-run that sees another order computes
  another MD5 and archives again. That is a redundant upload and never a false `AlreadyArchived`, because a match requires identical
  bytes.
- **FR-003** The archive MUST be sent as fixed-size staged blocks of at most 8 MiB (the plan fixes 4 MiB). It MUST become visible at
  the object key only through one block-list commit, made after the last row was written. A failure at any earlier point MUST leave
  the object key's existing content, or its absence, unchanged. *(Added in round 2.)* Block identifiers MUST be unique to the attempt,
  made of a random per-attempt prefix plus the block index, and MUST all have one fixed length. Two attempts on one object key then
  never stage, replace or commit each other's blocks.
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
- **FR-007** The red tests MUST be observed failing and quoted in the PR (ADR-0139): round 1's on unfixed `develop`, round 2's on
  `04df8b95`. The characterisation suite MUST be observed green on `develop` before any production change, and MUST pass
  **unmodified** after each round.
- **FR-008** *(added in round 2)* Once staging a block fails, the sink MUST treat every later write as a no-op. Disposing the gzip
  pipeline while that failure unwinds then stages nothing and throws nothing, so the original exception is the one that propagates.
  Once the sink is completed or disposed, it MUST report `CanWrite` false and MUST reject a write.

## Success criteria

- **SC-001** Round 1: R1 to R4 in the plan are red on `develop`, each for its stated reason, and green after `04df8b95`. Round 2:
  R3 (revised), R5, R6, S1 and S2 are red on `04df8b95`, each for its stated reason, and green after the round-2 fix.
- **SC-002** The re-expressed characterisation suite and the guards (G1 to G3) are green before and after each round, with no
  assertion edited.
- **SC-003** In the PR's CI integration job, `RetentionRoundtripIntegrationTests` (unmodified) and `ArchivedChunkBlobIntegrationTests`
  pass against TimescaleDB and Azurite.
- **SC-004** *(observed in round 1; re-observed on the round-2 code)* `EXPLAIN (ANALYZE)` of the archive query over a compressed
  chunk contains no `Sort` node, and its first row arrives in milliseconds. Round 1 measured the ordered query at a 843 ms external
  merge sort (Disk: 180560kB) before the first row of a 2,000,003-row chunk, against 0.164 ms for the unordered query.
- **SC-005** *(added in round 2; recorded, not gated)* The verification note re-runs the archiver on the same compressed chunk and
  records whether it reported `AlreadyArchived`. Either outcome passes. A mismatch is the evidence that would open the
  `compress_orderby` follow-up.

## Out of scope

- Shorter chunk intervals (an ADR-0101 amendment). They are not needed once memory no longer depends on chunk size.
- Measuring memory or duration at ADR-0101 volume. The bound is structural and asserted by R1/R2, not measured.
- Any change to the retention sweep, `drop_chunks`, `AuditChunkArchivedV1`, or the object-key template.
- An explicit `compress_orderby` for `audit_events` (option c). It needs a migration and recompression, and is filed only if SC-005
  shows re-runs mismatching.
- Paging the archive read to shorten its snapshot (plan, Risks). This is a mitigation if the long-held snapshot bites, not part of
  this fix.
- *Observed, not this issue's.* Constitution "Data Retention" says audit is "365 days hot … then archived to MinIO". The code and
  ADR-0101 use 90 days, and ADR-0155 replaced MinIO. This is a record drift for a separate issue.
