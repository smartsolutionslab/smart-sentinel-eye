# Implementation Plan: The audit chunk archiver streams rows instead of holding a chunk in memory

**Spec**: [spec.md](./spec.md) | **Tasks**: [tasks.md](./tasks.md) | **Issue**: #3298 | **Lane**: autonomous (ADR-0144)

**Revision**: round 2 (2026-12-10), after phase 5 and the backend review of `04df8b95`. Round 2 makes four changes. The read loses its
`ORDER BY`. Block identifiers gain a per-attempt random prefix. The sink gains a faulted state and refuses writes once it is completed or
disposed. Risks now declare the long-held read snapshot. The rest of round 1's design stands and is in `04df8b95`.

## Summary

Before this fix, `AzureBlobAuditChunkArchiver` materialised the whole chunk. It ran a tracking `ToListAsync`, gzipped every row
into a `MemoryStream`, and copied that with `ToArray()` for the MD5. Only then did it probe the blob and upload in one call.

The fix streams the rows instead. The query is `AsNoTracking` with no `ORDER BY`, read through `AsAsyncEnumerable`. Each row goes
through `GZipStream` into a write-only sink. The sink hashes every byte and stages fixed 4 MiB blocks under identifiers unique to the
attempt. The block list is committed with `Content-MD5` only after the last row. The existence probe moves ahead of the read. When a
hashed blob already exists, a hash-only pass through the same pipeline decides `AlreadyArchived` without sending anything. Memory is
bounded by one row plus one block.

## Constitution and ADR check

| Rule | Status |
|---|---|
| ADR-0101 (archive "streams rows", upload "with Content-MD5") | Implemented as written. The 1-month chunk interval is untouched. |
| ADR-0155 (Azure Blob; idempotency on stored `ContentHash`) | Kept. The comparison is unchanged and only its input is produced by streaming. Without an order, a re-run can mismatch and re-upload, but it never matches falsely. |
| ADR-0153 (one instance per service) | **No longer relied on for block identity** (round 2). Block identifiers carry a per-attempt random prefix, so a second attempt on one key cannot replace the first one's blocks even if two instances do run. |
| ADR-0185 + `PostgresTelemetry.cs:98` (`DisableRetry = true` for every context) | Relied on. Without it EF buffers the whole query internally. `ExecutionStrategyCharacterisationTests` pins it for every context, and a one-line why-comment at the query names `PostgresTelemetry`. (Round 1 cited ADR-0154 here, wrongly: ADR-0154 is about readiness and says nothing about retry.) |
| ADR-0049 (cancellation) | The token flows into the enumeration, every `StageBlockAsync`, and the commit. |
| ADR-0105 (`Ensure.That`), ADR-0091 (no abbreviations), house style (`var`, collection expressions, no `_` fields, one parameter per line when wrapping) | Applies to the sink and to the archiver's touched lines. |
| Constitution §III (bounded contexts) | Infrastructure-only change inside AuditObservability. No `Shared.Contracts`, Application, Domain, AppHost or DI change. Round 2 adds one `InternalsVisibleTo` to the Infrastructure csproj so that `Architecture.Tests` can reach the internal sink. |
| §IV latency budget | N/A (background worker). |
| ADR-0139 / ADR-0144 colour | **Red** (behaviour-changing), in both rounds. See "Tests". |
| New ADR needed? | **No.** The read-order decision is local to this archiver. Option (c) would be a migration, not an ADR. |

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
`JsonSerializer.Serialize(BlobAuditRow.From(row))` with `WriteLineAsync` through
`await using StreamWriter writer = new(gz, leaveOpen: true)` into `GZipStream(sink, Optimal, leaveOpen: true)`, and counts the rows.
It then calls `sink.CompleteAsync(ct)` for the MD5.

- *Round 2.* `await using` disposes the writer asynchronously, so the round-1 manual flush, and its comment claiming that disposal
  is synchronous, both go.
- The serializer options, `StreamWriter` defaults, compression level and `BlobAuditRow` stay exactly as they are, because the NDJSON
  literal in the characterisation suite pins them.
- **The commit is reachable only on the success path.** On any exception the `await using` blocks still flush into the sink. On a
  read failure they may stage one more block. After a stage failure they write nothing (FR-008). In either case nothing commits.

**SDK overloads are fixed.** The test fakes override exactly these, and an engineer who uses another overload hits the mocking
base class:

- `GetBlockBlobClient(string)`, which reaches `BlobContainerClient.GetBlockBlobClientCore`.
- `GetPropertiesAsync(BlobRequestConditions, CancellationToken)` (today's overload).
- `StageBlockAsync(string, Stream, BlockBlobStageBlockOptions, CancellationToken)`. Its options set `TransferValidation = new
  UploadTransferValidationOptions { ChecksumAlgorithm = StorageChecksumAlgorithm.MD5 }`, and its content is a read-only
  `MemoryStream` over the block buffer, because the SDK requires a seekable stream.
- `CommitBlockListAsync(IEnumerable<string>, CommitBlockListOptions, CancellationToken)`, where
  `HttpHeaders = new BlobHttpHeaders { ContentType = "application/x-ndjson", ContentHash = md5 }`.

### The query (round 2: no `ORDER BY`)

```csharp
context.AuditEvents
    .AsNoTracking()
    .Where(/* today's window predicate, unchanged */)
    .AsAsyncEnumerable()
```

There is no `OrderBy`/`ThenBy`, so EF renders the same `SELECT … WHERE` that `develop` runs, and the compressed chunk streams
straight out of `ColumnarScan`. The why-comment at this query reads, in one line, as
`// PostgresTelemetry disables retry for every context; a retrying strategy would make EF buffer this whole query.`

### Read order: decision (round 2)

The order existed only so that a re-run's hash-only pass reproduces the committed bytes. Phase 5 measured what it costs. On a
compressed 2,000,003-row chunk, `ORDER BY a.occurred_at, a.audit_id` (either direction) plans a `Gather Merge -> Sort (external
merge, Disk: 180560kB)` and delivers its first row after 843 ms. The unordered read delivers its first row at 0.164 ms. The cause is
the migration's bare `timescaledb.compress`: Timescale chose `segmentby {fab_id}`, `orderby {audit_id, occurred_at DESC, …}`.

- **Chosen: (a) no `ORDER BY`.** Every archive streams from its first row. Re-run stability rests on the scan order of the
  compressed chunk, as it does on `develop`. A mismatch costs one redundant upload of a chunk that is then dropped, and it never
  produces a false `AlreadyArchived`, because equal MD5s mean equal bytes. SC-005 records whether re-runs match in practice.
- **(b) Keep the order and scope a longer command timeout. Rejected.** At ADR-0101 volume (~263 M rows, 2 M is ~0.8%) the sort
  extrapolates to ≥ ~110 s and ~24 GB of temp files on the shared server, on *every* archive, to benefit only the rare re-run. The
  30 s default would fail every archive at that size and leave the chunk for ever, which is the failure #3298 exists to remove.
- **(c) An explicit `compress_orderby` led by `occurred_at`. Deferred.** It needs a migration and recompression of existing chunks,
  which is outside this issue. File it only if SC-005 shows re-runs mismatching.
- **(d) `ORDER BY audit_id` alone, the auto-chosen orderby's leading column. Not taken.** It is untested, and it would rest on a
  segmentby/orderby that Timescale chose rather than one the migration pins. Pinning that choice is (c).

### The sink: `Infrastructure/Archive/HashingBlockSink.cs` (`internal sealed class HashingBlockSink : Stream`)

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
  block on. `Flush` and `FlushAsync` do nothing, so a flush never stages a short block mid-stream. `CanRead` and `CanSeek` are false,
  and `Length`, `Position`, `Seek` and `SetLength` throw.
- **States (round 2, FR-008).** The sink moves through four states, and the checks at the top of `WriteAsync` run in this order:

  | State | Reached by | `CanWrite` | `WriteAsync` |
  |---|---|---|---|
  | Open | Construction | true | Hashes and, in staging mode, stages. |
  | Faulted | A `StageBlockAsync` that threw. The flag is set before the exception leaves. | **true** | **No-op**: it neither hashes nor stages, and does not throw. |
  | Completed | `CompleteAsync` returned | false | Throws `NotSupportedException`. |
  | Disposed | `Dispose`/`DisposeAsync` | false | Throws `ObjectDisposedException`. |

  - A faulted sink keeps `CanWrite` true **on purpose**. It is written to only while the failure unwinds, through `StreamWriter` and
    `GZipStream` disposal. A sink that threw there, or that made a wrapping stream throw on `CanWrite`, would replace the original
    exception, which is the defect being fixed.
  - Without the flag, `GZipStream`'s dispose writes its footer into a buffer that is still full. That re-stages the failed block with
    no cancellation token (gzip's dispose passes none). The re-stage then throws, and its exception replaces the original one, so a
    cancelled stage surfaces as a `RequestFailedException`.
- **Block identifier (round 2, FR-003).** 48 raw bytes: 16 random bytes drawn once per sink from `RandomNumberGenerator.Fill`, then
  the block index as `Int64` little-endian, then zeros. Base64-encoded, that is 64 characters for every block of every attempt.
  - The fixed length keeps Azure's same-length rule against any leftover uncommitted blocks, including those from an earlier
    attempt or another writer.
  - The prefix makes every attempt's identifiers disjoint. Two attempts on one key, from a retry or from two instances, cannot
    replace each other's staged blocks, so a commit cannot join one attempt's MD5 to another attempt's bytes. azure-sdk-for-net
    moved its own partitioned uploads to random identifiers for the same reason (*from the review, not re-read here*).
  - The cost is that a retry no longer overwrites a failed attempt's leftovers. They accumulate until the next commit or for 7
    days (Risks).
  - The prefix is a nonce and not an entity identifier, so ADR-0039 (Guid v7 for identifiers) does not apply.

### Idempotency: decision and rejected alternatives

**Chosen: probe first. Run a hash-only pass only when a hashed blob exists. Otherwise run one pass straight to staging.** This
keeps today's semantics. An archive identical to what this read produces causes no upload, and a drifted one, whether in content or in
order, is replaced. The common case (no blob) reads the chunk once. A probe failure now surfaces before a potentially hours-long
read instead of after it.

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
`ArchivedChunkBlobIntegrationTests` checks the stored hash against the downloaded bytes on the real service, and phase 5 confirmed it
on a 2 M-row chunk.

## Files

| File | Change | Owner | Round |
|---|---|---|---|
| `src/AuditObservability/Infrastructure/Archive/AzureBlobAuditChunkArchiver.cs` | Flow and query above. Drop `MemoryStream`, `UploadPayloadAsync` and the list-based writer. `TryGetContentHashAsync` takes `BlobBaseClient`. Trim the class `<summary>`. | backend-engineer | 1 (`04df8b95`) |
| the same file | Drop `OrderBy`/`ThenBy`. Use `await using StreamWriter` and delete the wrong flush comment. The why-comment names `PostgresTelemetry`. Wrapped signatures and calls get one parameter per line. | backend-engineer | 2 |
| `src/AuditObservability/Infrastructure/Archive/HashingBlockSink.cs` | New. | backend-engineer | 1 (`04df8b95`) |
| the same file | Per-attempt random prefix in block identifiers, the faulted state, and the completed and disposed states with `CanWrite` (table above). | backend-engineer | 2 |
| `src/AuditObservability/Infrastructure/SmartSentinelEye.AuditObservability.Infrastructure.csproj` | `InternalsVisibleTo` `SmartSentinelEye.Architecture.Tests`, in the `AssemblyAttribute` item form of `SmartSentinelEye.AuditObservability.Application.csproj:33`. Build plumbing that the sink tests need to compile, with no behaviour. | test-writer | 2 |
| `docs/runbooks/audit-observability.md` | Round 1 changed the MD5 wording. Round 2: rewrap §"Retention sweep fails on a single chunk" to the section's width; leftover blocks are discarded at the next commit or after 7 days; the content-hash short-circuit is usual, not guaranteed; plus a new failure mode for the long-held archive read (Risks 1). | backend-engineer | 1, 2 |
| `tests/Architecture.Tests/Persistence/AuditChunkArchiverHarness.cs` | Round 1: extracted and made mechanism-neutral. Round 2, **additive only**: `StagedBlockIdentifiers`, and a failure on the first `Stage` that differs from any later one. | test-writer | 1, 2 |
| `tests/Architecture.Tests/Persistence/AuditChunkArchiverCharacterisationTests.cs` | Re-expressed over the harness in round 1. **Byte-identical in round 2.** | test-writer | 1 |
| `tests/Architecture.Tests/Persistence/AuditChunkArchiverStreamingTests.cs` | Round 1: R1 to R4 and G1 to G3. Round 2: R3 replaced, R5 and R6 added. | test-writer | 1, 2 |
| `tests/Architecture.Tests/Persistence/HashingBlockSinkTests.cs` | New: S1, S2. | test-writer | 2 |
| `tests/Integration.Tests/AuditObservability/ArchivedChunkBlobIntegrationTests.cs` | New integration guard. Unchanged in round 2. | test-writer | 1 |

`IAuditChunkArchiver`, `AuditRetentionHostedService`, DI, AppHost and `AuditArchiveOptions` are not touched. There is no
`AuditObservability.Infrastructure.Tests` project (spec 352 J3), and the existing home under `Architecture.Tests/Persistence` is reused.

## Tests

**Colour: red (behaviour-changing), in both rounds.** It is not a refactor plus a fix, because no behaviour-preserving production
restructuring exists to split off. The output contract is characterised by spec 352's suite, re-expressed in round 1 without the
upload mechanism, observed green on `develop`, and passing unmodified after `04df8b95`. It must pass unmodified after round 2 too.

### Round 1, step 1: harness made mechanism-neutral, characterisation observed green on `develop` (done: `6ca51163`)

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
| `The_rows_are_selected_for_the_chunk_window_with_a_closed_lower_and_open_upper_bound` | Whole SELECT literal and parameters | `CommandText` **starts with** today's literal, and the parameters are verbatim. (After round 2 there is no tail, so the literal matches exactly.) |
| `A_blob_whose_stored_hash_matches_is_not_uploaded_again` | Calls, `UploadedBytes` null, result | `StorageCalls()` is `[…, GetProperties, <already-archived log line>]`, no `Commit` and no `Stage`, and the result is verbatim. |
| `A_blob_whose_stored_hash_differs_is_uploaded_again` | `[^2] == "Upload"` | `StorageCalls()[^2] == "Commit"`, the `[^1]` log and `AlreadyArchived` false. |
| `A_blob_that_exists_without_a_stored_hash_is_uploaded_again` | `[^2] == "Upload"` | `StorageCalls()[^2] == "Commit"`. |
| `A_chunk_with_no_rows_uploads_an_empty_body_and_reports_zero_rows` | Body from `UploadedBytes` | The same assertions over `CommittedBytes`. |
| `A_probe_that_fails_with_anything_but_not_found_propagates_before_any_upload` | Calls equal `CallsBeforeTheProbe()` (with `SELECT`) | `StorageCalls()` is `[…, GetProperties]`, no `Commit` and no `Stage`, and the exception is verbatim. |
| `A_probe_that_fails_with_a_non_storage_exception_propagates_too` | The same | The same. |
| `An_upload_that_fails_propagates_with_no_success_log_and_no_result` | `UploadFailsWith`, calls end `Upload` | `CommitFailsWith` (thrown by either path), `StorageCalls()` ends `Commit`, no success log, and the exception is verbatim. |
| `An_archived_chunk_carries_the_payload_as_redacted_when_written` | Body from `UploadedBytes` | The same assertions over `CommittedBytes`. |

### Round 1, step 2: red on `develop` (done: `b2fbc3db`, green after `04df8b95`)

**The "large chunk" fixture.** About 1,000 rows, each carrying one shared string instance in its payload: a JSON object holding about
48 KiB of fixed-seed random hex. That is longer than deflate's 32 KiB window, so the gzipped archive (about 24 MiB or more) grows with
row count while the test holds the data once.

| ID | Test | Asserts | Red on `develop` because |
|---|---|---|---|
| R1 | `Bytes_reach_storage_before_the_last_row_is_read` | Large chunk, no blob. The first `Stage` or `Commit` entry comes before the last `row` entry. | `ToListAsync` reads every row, then one `Upload` follows. |
| R1b | `No_storage_request_carries_more_than_eight_mebibytes_and_each_block_is_md5_verified` | Large chunk. `Pieces` has at least 2 entries, each at most 8 MiB, and each staged block has MD5 validation. | One `Upload` carries the whole archive. |
| R2 | `The_chunk_is_read_without_change_tracking` | Two-row chunk. No `tracked` entry. | A tracking query raises `Tracked` per entity. |
| ~~R3~~ | ~~`The_rows_are_read_ordered_by_occurred_at_then_audit_identifier`~~ | **Withdrawn in round 2** with FR-002's ordering requirement. Replaced by R3 below. | — |
| R4 | `A_failing_probe_propagates_before_any_row_is_read` | Probe throws 500. No `SELECT` entry. | The read precedes the probe. |

**Guards.** These sit in the same file and are green on `develop` and after both rounds. They pin the design choices against plausible
wrong implementations:

| ID | Test | Asserts | Catches |
|---|---|---|---|
| G1 | `A_matching_archive_sends_nothing_to_storage` | Stored hash = MD5 of a first run's `CommittedBytes`. No `Stage`, no `Commit`, and `AlreadyArchived` true. | Stage-then-skip. |
| G2 | `A_read_that_fails_part_way_commits_nothing_and_propagates` | Large chunk, and the interceptor throws on the last row. The exception propagates, with no `Commit` and no success log. | Commit-on-dispose (`OpenWriteAsync`, or a commit in a `finally`). |
| G3 | `A_missing_blob_is_read_exactly_once` | Exactly one `SELECT`. | Always-two-pass. |

G1 still holds without an `ORDER BY`, because the harness's `DataTable` reader returns rows in one fixed order on every read.

### Round 2: red on `04df8b95`

**Harness, additive only.** No existing member changes behaviour, and the characterisation file stays byte-identical.

- `FakeBlobState.StagedBlockIdentifiers`: every identifier passed to `StageBlockAsync`, in call order, including one whose stage
  then fails.
- A failure option under which the **first** `Stage` throws one exception and every **later** `Stage` throws a different one.
  `StageFailsWith` keeps its meaning of "every stage throws this".

| ID | File | Test | Asserts | Red on `04df8b95` because |
|---|---|---|---|---|
| R3 | Streaming | `The_chunk_is_read_with_no_order_by_so_the_first_row_needs_no_sort` | The two-row chunk's `harness.Rows.CommandText` does not contain `ORDER BY`. | The query ends `ORDER BY a.occurred_at, a.audit_id`. |
| R5 | Streaming | `Two_attempts_on_one_object_key_never_stage_the_same_block_identifier` | Large chunk, no blob, archived twice on one harness (the probe answers 404 both times, so both attempts stage). The two attempts' `StagedBlockIdentifiers` are disjoint, and every identifier of both has one length. | Identifiers derive from the index alone, so attempt 2 stages exactly attempt 1's identifiers. |
| R6 | Streaming | `A_block_that_fails_to_stage_is_not_staged_again_and_its_own_exception_propagates` | Large chunk, no blob. The first `Stage` throws an `OperationCanceledException` instance, and later ones throw `RequestFailedException(500)`. The propagated exception is **that same instance**. There is exactly one `Stage` entry, no `Commit` and no success log. | Gzip's dispose writes its footer into the still-full buffer, re-staging the block. That second `Stage` throws the `RequestFailedException`, which replaces the cancellation. |
| S1 | Sink | `A_completed_sink_reports_it_cannot_write_and_rejects_a_write` | `HashOnly()`: write one byte, `CompleteAsync`. Then `CanWrite` is false, and `WriteAsync` throws `NotSupportedException`. | `CanWrite` is hard-coded true, and the write is accepted into a reset hash. |
| S2 | Sink | `A_disposed_sink_reports_it_cannot_write_and_rejects_a_write` | `HashOnly()`, then dispose. `CanWrite` is false, and `WriteAsync` throws `ObjectDisposedException`. | `CanWrite` is hard-coded true. The write already throws, by accident, from the disposed `IncrementalHash`, so the `CanWrite` assertion must come first. |

S1 and S2 need `InternalsVisibleTo` to compile; the test-writer adds it in the same commit (Files).

**Counterfactuals, run by the engineer after green and recorded in the PR.**

- Round 1:
  - A commit placed in a `finally` turns G2 red.
  - Stage-then-skip turns G1 red.
  - An unconditional hash pass turns G3 red.
  - Removing `AsNoTracking` turns R2 red.
- Round 2:
  - Restoring `OrderBy`/`ThenBy` turns R3 red.
  - Index-only identifiers turn R5 red.
  - Removing the faulted flag turns R6 red.
  - Making a faulted sink *throw*, instead of ignoring writes, also turns R6 red, because the dispose's exception replaces the
    original one.
  - Hard-coding `CanWrite => true` turns S1 and S2 red.

## Verification (phase 5)

- **Unit and build.**
  - `dotnet test tests/Architecture.Tests --filter "FullyQualifiedName~AuditChunkArchiver|FullyQualifiedName~HashingBlockSink|FullyQualifiedName~ExecutionStrategyCharacterisation"`:
    all green, with the characterisation file and the round-1 tests unmodified.
  - A Release build of `SmartSentinelEye.AuditObservability.Infrastructure`, `Architecture.Tests` and `Integration.Tests`
    (warnings as errors).
  - `dotnet format --verify-no-changes` on those projects.
- **CI integration job.** `RetentionRoundtripIntegrationTests` (unmodified) and `ArchivedChunkBlobIntegrationTests` green. Cite the
  run id.
- **SC-004, re-observed on the round-2 code.** Round 1's procedure still applies: seed a chunk, `compress_chunk`, and hold
  `ACCESS SHARE` so each drop times out and the sweep re-runs the archiver.
  - `EXPLAIN (ANALYZE, BUFFERS)` the archive query exactly as EF renders it.
  - Record that no `Sort` node is present, and record the first row's time.
- **SC-005.** Over the same compressed chunk, record whether each re-run logged "already archived … skipping upload" (ETag unchanged),
  or archived again. Either passes; report which, and the plan shape (`Gather` or not).
- **Unchanged from round 1 and not repeated**: the streaming of staged blocks, the single commit, `Content-MD5` against the
  downloaded bytes, and RSS. Round 2 does not touch the staging path's happy flow. Re-check only if the round-2 diff turns out to touch
  more than the identifier, the states and the query.

## Risks

1. **Long-held read snapshot and lock (review finding 3).** The archive is one statement whose reader stays open while every block is
   gzipped and staged. Its connection, its `AccessShareLock` on `audit_events` and the chunk, and its snapshot therefore last for
   the whole read plus upload. That is unmeasured at ADR-0101 volume, and plausibly hours: `CompressionLevel.Optimal` over ~17.6 GB of
   output, plus the upload. On `develop` they lasted only for the `ToListAsync` read.
   - **Vacuum is held back.** The snapshot pins the xmin horizon, so vacuum cannot reclaim dead rows in the audit database while it is
     held, starting with the churn-heavy `wolverine_audit` outbox and inbox tables.
   - **DDL queues, and inserts queue behind it.** Any DDL that needs `AccessExclusiveLock` on `audit_events`, such as a
     MigrationRunner migration, waits behind the reader, and every later audit insert queues behind that waiting DDL.
   - Accepted for this issue, and declared in the runbook with the diagnosis (`pg_stat_activity`: the archiver's `SELECT`, `state =
     active`, `wait_event = ClientWrite`, an old `xact_start`) and the remedy (`pg_cancel_backend`; nothing commits, and the next
     sweep retries the chunk).
   - **If it bites:** page the read by `occurred_at` windows, each window its own statement and snapshot. That needs no `ORDER BY`,
     and Timescale's per-batch min/max metadata on `occurred_at` may let each page skip batches outside its window (*unverified*). Keyset paging on `(occurred_at, audit_id)`,
     the review's suggestion, needs per-page ordering, which brings back this round's sort unless (c) lands first.
2. **Re-run stability is best-effort** (decision a). A re-run whose scan order differs re-uploads the whole chunk. A parallel plan at
   volume would make that the norm on the recovery path. Phase 5 at 2 M rows planned no `Gather` for the unordered read, and SC-005
   records the outcome. The way out is (c).
3. **Leftover uncommitted blocks accumulate** (round 2). A failed attempt's blocks are no longer overwritten by the retry. Azure discards
   them at the next commit to the blob or after 7 days, and allows at most 100,000 uncommitted blocks per blob (*documented limit, not
   re-read here*). At ~4,200 blocks per attempt (extrapolated from phase 5's 67 bytes per row), that is ~23 failed attempts in one
   week. The daily sweep alone cannot reach it, but a crash loop restarting the startup sweep can. Past the limit, staging fails with
   409 and the chunk stays put until the leftovers expire. That failure is loud, and it is not data loss.
4. **One untokened block on a read failure or shutdown.** When the read fails or is cancelled, the sink is not faulted. Gzip's dispose
   then writes its footer without a token, and if that write crosses a 4 MiB boundary it stages one block that cannot be cancelled.
   If that stage also fails, its exception replaces the original one. The window is a footer's worth of bytes at a block boundary.
   Accepted rather than adding an abort signal the review did not ask for.
5. **EF internal buffering** returns if retry is ever re-enabled. `ExecutionStrategyCharacterisationTests` fails first, and the
   why-comment names `PostgresTelemetry`.
6. **Azurite fidelity** for transactional MD5 and the commit's stored hash. The integration guard covers it, and phase 5 confirmed it.
7. **Duration.** `CompressionLevel.Optimal` over a month of rows is long and CPU-bound. That is unchanged by this fix, because the
   old code never got that far. It feeds Risk 1.
