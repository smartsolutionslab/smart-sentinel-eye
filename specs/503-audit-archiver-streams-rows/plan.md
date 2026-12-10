# Implementation Plan: The audit chunk archiver streams rows instead of holding a chunk in memory

**Spec**: [spec.md](./spec.md) | **Tasks**: [tasks.md](./tasks.md) | **Issue**: #3298 | **Lane**: autonomous (ADR-0144)

## Summary

Today `AzureBlobAuditChunkArchiver` materialises the whole chunk. It runs a tracking `ToListAsync`, gzips every row into a
`MemoryStream`, and copies that with `ToArray()` for the MD5. Only then does it probe the blob and upload in one call.

The fix streams the rows instead: `AsNoTracking`, `ORDER BY occurred_at, audit_id`, then `AsAsyncEnumerable`. Each row goes through
`GZipStream` into a write-only sink. The sink hashes every byte and stages fixed 4 MiB blocks, and the block list is committed with
`Content-MD5` only after the last row. The existence probe moves ahead of the read. When a hashed blob already exists, a hash-only
pass through the same pipeline decides `AlreadyArchived` without sending anything. Memory is bounded by one row plus one block.

## Constitution and ADR check

| Rule | Status |
|---|---|
| ADR-0101 (archive "streams rows", upload "with Content-MD5") | Implemented as written. The 1-month chunk interval is untouched. |
| ADR-0155 (Azure Blob; idempotency on stored `ContentHash`) | Kept. The comparison is unchanged and only its input is produced by streaming. |
| ADR-0153 (one instance per service) | Relied on. There is no concurrent writer to an object key, so block identifiers can be derived from the index. |
| ADR-0154 / `PostgresTelemetry` (`DisableRetry = true`) | Relied on. Without it EF buffers the whole query internally. A one-line why-comment at the query names the trap. |
| ADR-0049 (cancellation) | The token flows into the enumeration, every `StageBlockAsync`, and the commit. |
| ADR-0105 (`Ensure.That`), ADR-0091 (no abbreviations), house style (`var`, collection expressions, no `_` fields) | Applies to the new sink. |
| Constitution §III (bounded contexts) | Infrastructure-only change inside AuditObservability. No `Shared.Contracts`, Application, Domain, AppHost or DI change. |
| §IV latency budget | N/A (background worker). |
| ADR-0139 / ADR-0144 colour | **Red** (behaviour-changing). See "Tests". |
| New ADR needed? | **No.** |

## Design

### Flow (`AzureBlobAuditChunkArchiver.ArchiveChunkAsync`)

```csharp
var blob = container.GetBlockBlobClient(objectKey);              // Azure.Storage.Blobs.Specialized
var storedHash = await TryGetContentHashAsync(blob, cancellationToken);   // probe FIRST (#1808 suppression kept)
if (storedHash is not null)
{
    await using var hashOnly = HashingBlockSink.HashOnly();
    var existing = await WriteChunkAsync(chunk, hashOnly, cancellationToken);
    if (existing.Md5.AsSpan().SequenceEqual(storedHash))
    {
        logger.ChunkAlreadyArchived(...);                         // text unchanged
        return new ChunkArchiveResult(objectKey, hex(existing.Md5), existing.RowCount, AlreadyArchived: true);
    }
}
await using var sink = HashingBlockSink.StagingTo(blob);
var archived = await WriteChunkAsync(chunk, sink, cancellationToken);
await blob.CommitBlockListAsync(sink.BlockIdentifiers, commitOptions /* ContentType + ContentHash = archived.Md5 */, cancellationToken);
logger.ArchivedAuditChunk(...);                                   // text unchanged
return new ChunkArchiveResult(objectKey, hex(archived.Md5), archived.RowCount, AlreadyArchived: false);
```

`WriteChunkAsync(chunk, sink, ct)` opens its own context from the factory and enumerates the query below. For each row it writes
`JsonSerializer.Serialize(BlobAuditRow.From(row))` with `WriteLineAsync` through `StreamWriter` → `GZipStream(sink, Optimal,
leaveOpen: true)` and counts the rows, then calls `sink.CompleteAsync(ct)` for the MD5. The serializer options, `StreamWriter`
defaults, compression level and `BlobAuditRow` stay exactly as today, because the NDJSON literal in the characterisation suite pins
them. **The commit is reachable only on the success path.** On any exception the `await using` blocks still flush the gzip footer
into the sink, and may stage one more block, but nothing commits.

**SDK overloads are fixed.** The test fakes override exactly these, and an engineer who uses another overload hits the mocking
base class:

- `GetBlockBlobClient(string)`, which reaches `BlobContainerClient.GetBlockBlobClientCore`.
- `GetPropertiesAsync(BlobRequestConditions, CancellationToken)` (today's overload).
- `StageBlockAsync(string, Stream, BlockBlobStageBlockOptions, CancellationToken)`. Its options set `TransferValidation = new
  UploadTransferValidationOptions { ChecksumAlgorithm = StorageChecksumAlgorithm.MD5 }`, and its content is a read-only
  `MemoryStream` over the block buffer, because the SDK requires a seekable stream.
- `CommitBlockListAsync(IEnumerable<string>, CommitBlockListOptions, CancellationToken)`, where
  `HttpHeaders = new BlobHttpHeaders { ContentType = "application/x-ndjson", ContentHash = md5 }`.

### The query

```csharp
context.AuditEvents
    .AsNoTracking()
    .Where(/* today's window predicate, unchanged */)
    .OrderBy(auditEvent => auditEvent.OccurredAt)
    .ThenBy(auditEvent => auditEvent.Id)
    .AsAsyncEnumerable()
```

Order by the mapped properties directly, with no implicit conversion in the lambda, so EF renders
`ORDER BY a.occurred_at, a.audit_id`. Together they are the primary key (`AuditEventConfiguration.cs:36`), so the order is total.
Ascending (chronological) is the default. Phase 5 may switch both to descending on plan evidence (see "Verification"), and R3 accepts
either direction. The why-comment at this query: `// ADR-0154: retry is disabled; a retrying strategy would make EF buffer this
whole query`.

### The sink: `Infrastructure/Archive/HashingBlockSink.cs` (new, `internal sealed class HashingBlockSink : Stream`)

- Two factories. `HashOnly()` hashes and discards, with no buffer. `StagingTo(BlockBlobClient blob)` hashes and stages, with one
  `byte[BlockSizeBytes]` buffer.
- `public const int BlockSizeBytes = 4 * 1024 * 1024`. At 50,000 blocks that is about 195 GiB per archive. FR-003 caps the block size
  at 8 MiB, and R1b asserts that cap rather than the constant.
- `WriteAsync(ReadOnlyMemory<byte>, CancellationToken)` and `WriteAsync(byte[], int, int, CancellationToken)` do two things. They
  append to an `IncrementalHash` (MD5, with the same `CA5351`/`S4790` justification as today). In staging mode they also fill the
  buffer and stage it whenever it is full.
- `CompleteAsync(CancellationToken)` stages the partial tail and returns the MD5. `BlockIdentifiers` lists the staged identifiers in
  order.
- Sync `Write` throws `NotSupportedException`: the pipeline is async end to end, and a sync call is a defect to find rather than
  block on. `Flush` and `FlushAsync` do nothing, so a flush never stages a short block mid-stream. `CanWrite` is true, `CanRead` and
  `CanSeek` are false, and `Length`, `Position`, `Seek` and `SetLength` throw.
- **Block identifier.** 48 raw bytes with the block index as `Int64` little-endian in the first 8 and zeros after, base64-encoded to
  64 characters. This is the scheme the SDK uses for its own partitioned uploads (*assumed from the SDK source, not re-read here*).
  It has a fixed length, so Azure's same-length rule holds against any leftover uncommitted blocks. It is derived from the index, so
  a re-run replaces earlier uncommitted blocks instead of adding to them, which is safe under ADR-0153.

### Idempotency: decision and rejected alternatives

**Chosen: probe first. Run a hash-only pass only when a hashed blob exists. Otherwise run one pass straight to staging.** This
preserves today's semantics exactly: an archive identical to what would be written causes no upload, and a drifted one is replaced.
The common case (no blob) reads the chunk once. A probe failure now surfaces before a potentially hours-long read instead of after.

- **`OpenWriteAsync` (the issue's suggestion). Rejected.** Headers are fixed when the stream opens, before the MD5 is known. Setting
  the hash afterwards takes a second, non-atomic call. The write stream also commits on dispose, including after an exception, so a
  failed read can publish a truncated blob. Combined with a hash computed up front, a truncated blob would carry the full content's
  MD5, the next run would read it as `AlreadyArchived`, and the sweep would drop a chunk whose archive is incomplete.
- **Always hash first, then upload (two passes every time). Rejected.** It doubles a full read of a compressed chunk on every archive.
  It also needs both passes to see one snapshot, which means a long `REPEATABLE READ` transaction.
- **Stage, then compare and skip only the commit. Rejected.** On the crash-recovery path, the one idempotency exists for, it re-sends
  the whole chunk, up to tens of GiB, only to discard it.
- **"A blob exists, so it is archived" (existence or metadata only). Rejected.** Rows that land in an archived-but-not-dropped chunk
  would be dropped without ever being archived. The hash comparison is what prevents that.

**Contract nuance, declared.** Today, for an archive below the SDK's single-shot threshold, `Put Blob` makes the service verify the
whole-body `Content-MD5`. After the change, each block's MD5 is service-verified, and the whole-blob `Content-MD5` is computed by the
client from exactly the staged bytes and stored at commit (`Put Block List` does not re-verify it). At the volumes this issue concerns,
today's code would already have gone through the SDK's block path above that threshold, so this is not a regression where it matters.
`ArchivedChunkBlobIntegrationTests` checks the stored hash against the downloaded bytes on the real service.

## Files

| File | Change | Owner |
|---|---|---|
| `src/AuditObservability/Infrastructure/Archive/AzureBlobAuditChunkArchiver.cs` | Flow and query above. Drop `MemoryStream`, `UploadPayloadAsync` and `WriteNdjsonAsync(MemoryStream, List<>)`. `TryGetContentHashAsync` takes `BlobBaseClient`. Trim the class `<summary>` to a why plus ADR pointers. Leave the #1808 comment's substance alone. | backend-engineer |
| `src/AuditObservability/Infrastructure/Archive/HashingBlockSink.cs` | New. | backend-engineer |
| `docs/runbooks/audit-observability.md` (§"Retention sweep fails on a single chunk") | "the upload's content hash didn't match the local MD5" becomes "a staged block's MD5 was rejected". Add one line saying a failed archive leaves uncommitted blocks that the service discards. | backend-engineer |
| `tests/Architecture.Tests/Persistence/AuditChunkArchiverHarness.cs` | New: the harness extracted and made mechanism-neutral. | test-writer |
| `tests/Architecture.Tests/Persistence/AuditChunkArchiverCharacterisationTests.cs` | Re-expressed over the harness (table below). | test-writer |
| `tests/Architecture.Tests/Persistence/AuditChunkArchiverStreamingTests.cs` | New: R1 to R4 and G1 to G3. | test-writer |
| `tests/Integration.Tests/AuditObservability/ArchivedChunkBlobIntegrationTests.cs` | New integration guard. | test-writer |

`IAuditChunkArchiver`, `AuditRetentionHostedService`, DI, AppHost and `AuditArchiveOptions` are not touched. There is no
`AuditObservability.Infrastructure.Tests` project (spec 352 J3), and the existing home under `Architecture.Tests/Persistence` is reused.

## Tests

**Colour: red (behaviour-changing).** It is not a refactor plus a fix, because no behaviour-preserving production restructuring exists
to split off. The output contract is already characterised: spec 352's suite is green on `develop`. That suite also pins the
*mechanism* (`UploadAsync`, and the read happening before the probe), and no streaming design can keep that mechanism. So step 1
re-expresses the suite without the mechanism and observes it green on unmodified `develop` **before** any red test exists. It must then
pass unmodified after the fix. Step 2 adds the red tests.

### Step 1: harness made mechanism-neutral, characterisation observed green on `develop`

`AuditChunkArchiverHarness.cs` moves the existing fakes, interceptors and `Build` out of the characterisation file, with these changes:

- **Shared blob state.** One `FakeBlobState` is shared by `FakeBlobClient : BlobClient` (overrides `GetPropertiesAsync` and
  `UploadAsync(Stream, BlobUploadOptions, CancellationToken)`) and `FakeBlockBlobClient : BlockBlobClient` (overrides
  `GetPropertiesAsync`, `StageBlockAsync` and `CommitBlockListAsync`, using the overloads above).
- **Container fake.** `FakeContainerClient` overrides both `GetBlobClient` and `GetBlockBlobClientCore`, and both log `Blob(<key>)`.
- **What the state records.**
  - Call log: `Stage` per block, with the bytes copied during the call and its `TransferValidation.ChecksumAlgorithm`, and `Commit`
    for either `UploadAsync` or `CommitBlockListAsync`.
  - `CommittedBytes`, `CommittedContentType` and `CommittedContentHash`, taken from the upload body or from the staged blocks
    concatenated in commit-list order.
  - `Pieces`: the byte count and validation algorithm of every call that carried archive bytes.
  - Failure injection: `ProbeFailsWith`, `StageFailsWith` and `CommitFailsWith`.
- **EF hooks.**
  - An `IMaterializationInterceptor` logs `row` for each `AuditEvent` instance, and can be told to throw on the *k*-th one.
  - The context factory subscribes `ChangeTracker.Tracked` and logs `tracked`.
- **`StorageCalls()`.** The call log with the `SELECT`, `Stage`, `row` and `tracked` entries removed.

**Mapping.** The asserted values carry over. Only which recorded entries are compared changes, and nothing is dropped:

| Existing test | Pins today | Re-expressed (green on `develop` and after) |
|---|---|---|
| `A_missing_blob_is_uploaded_with_the_ndjson_body_the_content_type_and_the_md5` | Exact call list including `SELECT` and `Upload` | `StorageCalls()` is `[GetBlobContainerClient(audit-archive-under-test), CreateIfNotExists, Blob(<key>), GetProperties, Commit, <archived log line>]`. Content type, NDJSON literal, `CommittedContentHash == MD5(CommittedBytes)` and the result are verbatim. |
| `The_rows_are_selected_for_the_chunk_window_with_a_closed_lower_and_open_upper_bound` | Whole SELECT literal and parameters | `CommandText` **starts with** today's literal, and the parameters are verbatim. The `ORDER BY` tail is R3's. |
| `A_blob_whose_stored_hash_matches_is_not_uploaded_again` | Calls, `UploadedBytes` null, result | `StorageCalls()` is `[…, GetProperties, <already-archived log line>]`, no `Commit` and no `Stage`, and the result is verbatim. |
| `A_blob_whose_stored_hash_differs_is_uploaded_again` | `[^2] == "Upload"` | `StorageCalls()[^2] == "Commit"`, the `[^1]` log and `AlreadyArchived` false. |
| `A_blob_that_exists_without_a_stored_hash_is_uploaded_again` | `[^2] == "Upload"` | `StorageCalls()[^2] == "Commit"`. |
| `A_chunk_with_no_rows_uploads_an_empty_body_and_reports_zero_rows` | Body from `UploadedBytes` | The same assertions over `CommittedBytes`. |
| `A_probe_that_fails_with_anything_but_not_found_propagates_before_any_upload` | Calls equal `CallsBeforeTheProbe()` (with `SELECT`) | `StorageCalls()` is `[…, GetProperties]`, no `Commit` and no `Stage`, and the exception is verbatim. |
| `A_probe_that_fails_with_a_non_storage_exception_propagates_too` | The same | The same. |
| `An_upload_that_fails_propagates_with_no_success_log_and_no_result` | `UploadFailsWith`, calls end `Upload` | `CommitFailsWith` (thrown by either path), `StorageCalls()` ends `Commit`, no success log, and the exception is verbatim. |
| `An_archived_chunk_carries_the_payload_as_redacted_when_written` | Body from `UploadedBytes` | The same assertions over `CommittedBytes`. |

### Step 2: red (`AuditChunkArchiverStreamingTests.cs`)

**The "large chunk" fixture.** About 1,000 rows, each carrying one shared string instance in its payload: a JSON object holding about
48 KiB of fixed-seed random hex. That is longer than deflate's 32 KiB window, so the gzipped archive (about 24 MiB or more) grows with
row count while the test holds the data once.

| ID | Test | Asserts | Red today because |
|---|---|---|---|
| R1 | `Bytes_reach_storage_before_the_last_row_is_read` | Large chunk, no blob. The first `Stage` or `Commit` entry comes before the last `row` entry. | `ToListAsync` reads every row, then one `Upload` follows. |
| R1b | `No_storage_request_carries_more_than_eight_mebibytes_and_each_block_is_md5_verified` | Large chunk. `Pieces` has at least 2 entries, each at most 8 MiB, and each staged block has MD5 validation. | One `Upload` carries the whole archive. |
| R2 | `The_chunk_is_read_without_change_tracking` | Two-row chunk. No `tracked` entry. | A tracking query raises `Tracked` per entity. |
| R3 | `The_rows_are_read_ordered_by_occurred_at_then_audit_identifier` | `CommandText` matches `\nORDER BY a\.occurred_at( DESC)?, a\.audit_id( DESC)?$`. | There is no `ORDER BY`. |
| R4 | `A_failing_probe_propagates_before_any_row_is_read` | Probe throws 500. No `SELECT` entry. | The read precedes the probe. |

**Guards.** These sit in the same file and are green on `develop` and after. They pin the design choices against plausible wrong
implementations:

| ID | Test | Asserts | Catches |
|---|---|---|---|
| G1 | `A_matching_archive_sends_nothing_to_storage` | Stored hash = MD5 of a first run's `CommittedBytes`. No `Stage`, no `Commit`, and `AlreadyArchived` true. | Stage-then-skip. |
| G2 | `A_read_that_fails_part_way_commits_nothing_and_propagates` | Large chunk, and the interceptor throws on the last row. The exception propagates, with no `Commit` and no success log. | Commit-on-dispose (`OpenWriteAsync`, or a commit in a `finally`). |
| G3 | `A_missing_blob_is_read_exactly_once` | Exactly one `SELECT`. | Always-two-pass. |

**Integration guard: `ArchivedChunkBlobIntegrationTests`.** Aspire (TimescaleDB, Azurite and RabbitMQ), `[Collection(AspireCollection.Name)]`.

- **Seed.** Three rows at about −300 days, seconds apart, with known audit ids. That month is not used by the −400, −200 and −120 day
  siblings, which is spec 217's G3 chunk-collision rule.
- **Wait.** Poll on a condition with a deadline (ADR-0150) until there is an `AuditChunkArchivedV1` whose range covers the moment and
  the seeded rows are gone.
- **Read the blob.** `BlobServiceClient` from `aspire.App.GetConnectionStringAsync("blobs")`. The container is the stack's
  `AuditArchive:ContainerName` (check `IntegrationLaneOverrides`). Download the announced `ArchiveObjectKey`.
- **Assert.**
  - `ContentType`.
  - `ContentHash == MD5(downloaded bytes)`.
  - Its lowercase hex equals the announcement's `ContentMd5`.
  - The gunzipped lines contain the three seeded `AuditIdentifier` values.
- **No order assertion.** Order is not reliable on `develop` at this level, and R3 pins it.

It is green on `develop` and after. It is the only test that exercises Azurite's handling of `Put Block` MD5 and
`x-ms-blob-content-md5` on `Put Block List`.

**Counterfactuals.** The engineer runs these after green and records them in the PR:

- A commit placed in a `finally` turns G2 red.
- Stage-then-skip turns G1 red.
- An unconditional hash pass turns G3 red.
- Removing `AsNoTracking` turns R2 red.

## Verification (phase 5)

- **Unit and build.**
  - `dotnet test tests/Architecture.Tests --filter "FullyQualifiedName~AuditChunkArchiver"`: all green, with step-1 tests unmodified.
  - A Release build of `SmartSentinelEye.AuditObservability.Infrastructure`, `Architecture.Tests` and `Integration.Tests`
    (warnings as errors).
  - `dotnet format --verify-no-changes` on those projects.
- **CI integration job.** `RetentionRoundtripIntegrationTests` (unmodified) and `ArchivedChunkBlobIntegrationTests` green. Cite the
  run id.
- **SC-004, plan over a compressed chunk.** Only if a local stack is running. In run mode the sweep fires at startup and then daily, so
  a row seeded afterwards stays put.
  1. Seed an aged row.
  2. Compress its chunk with `SELECT compress_chunk(c) FROM show_chunks('audit_events', older_than => INTERVAL '90 days') c`.
  3. `EXPLAIN` the archive query for that chunk's bounds.
  4. Record whether a full `Sort` sits above `DecompressChunk`. An `Incremental Sort` is fine.

  If ascending needs a full sort and descending does not, switch both keys to descending (R3 allows it). Without a local stack, record
  "not observed" in the PR and leave the risk open.

## Risks

1. **Time to first row.** If the ordered read of a compressed chunk needs a full sort, no row arrives until the sort finishes. At
   ADR-0101 volume that could exceed Npgsql's command timeout (default 30 s; nothing sets it for this context). This is unmeasured,
   which is what SC-004 is for. Mitigations that need no spec change: descending order, or a timeout scoped to this one command.
   Neither is added pre-emptively.
2. **EF internal buffering** returns if retry is ever re-enabled for this context. The why-comment flags it, and no test guards it
   (the harness has no retry).
3. **Azurite fidelity** for transactional MD5 and the commit's stored hash. The integration guard covers it.
4. **The block-identifier scheme** is assumed from the SDK. It is self-consistent for every blob this code writes, so being wrong
   matters only against SDK-written uncommitted leftovers.
5. **Duration.** `CompressionLevel.Optimal` over a month of rows is long and CPU-bound. That is unchanged by this fix, because the
   old code never got that far.
