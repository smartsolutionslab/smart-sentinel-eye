# Plan 541: The audit archive speaks S3

**Spec**: [spec.md](spec.md) · **Issue**: #3799 · **ADR**: 0213 (amended here) · **Phase**: 2 · **Status**: approved by the owner on 2027-01-01

## 1. Approach

Four steps, each shippable on its own commit range and in this order:

1. The S3 code of spec 540 moves from EventIngestion into `Shared.ArchiveStore`. Behaviour stays.
2. AuditObservability gets `S3AuditChunkArchiver` behind the same port, `IAuditChunkArchiver`.
3. The retention job gets the lock, and learns that a chunk can be kept for a person.
4. The switch: registration, AppHost, and Azure leaves the repository.

Beside the content of a chunk stands its completion record, as with events:

```
fab=_unscoped/year=<yyyy>/month=<MM>/chunk-<id>.ndjson.gz
fab=_unscoped/year=<yyyy>/month=<MM>/chunk-<id>.complete.json   {"events":5000,"md5":"…","bytes":31744,"etag":"…"}
```

**What a run does with a chunk**

| Archive | Rows of the chunk | What happens |
|---|---|---|
| none, or not complete | any | write, announce, drop |
| complete, same content | | announce if this process has not yet, drop |
| complete, other content | as many or more rows than recorded | write again, announce, drop |
| complete, other content | fewer rows than recorded | keep both, log a warning, no announcement, no drop |

To compare, the rows are read and hashed without an upload, as today. A change of the .NET runtime can change the
compressed bytes of the same rows. The chunk is then written once more, which is harmless.

## 2. Parts

| Part | Where | What |
|---|---|---|
| `Shared.ArchiveStore` | new project, `src/` | References the S3 SDK, OpenTelemetry (to keep the question out of the traces) and `Shared.Kernel` |
| `ArchiveBucket` | there | One bucket. Finds the record of a complete object, writes an object with its record. From `S3EventDayArchive` |
| `S3UploadStream`, `CompletionRecord`, `ArchiveStoreRequest` | there | Moved |
| `ArchiveStoreAccess` | there | `EventArchiveAccess`, with the name of the connection string as an argument |
| `ArchiveStoreUnreachableException` | there | Each service turns it into the exception of its own Application layer, which must not know the SDK |
| `S3EventDayArchive` | EventIngestion | Keeps paths and rows, and calls `ArchiveBucket` |
| `S3AuditChunkArchiver` | AuditObservability | Replaces `AzureBlobAuditChunkArchiver` and `HashingBlockSink` |
| `IAuditChunkArchiver` | its Application | Returns `Option<ChunkArchiveResult>`; none means kept for a person |
| `IAuditRetentionLock` | its Application | As `IEventRetentionLock`, with a lock name of its own |
| `AuditRetentionHostedService` | its Application | Takes the lock for a run; checks the store's setting once at the start |
| AppHost | `AppHost.cs` | `audit-archive` from the same `object-store`; no wait for a store |

The field `events` of the record keeps its name for both. Objects written since spec 540 stay valid.

`AuditArchiveOptions` goes: the bucket `audit-archive` and the path become constants. Nothing sets another value.

## 3. Details that matter

- **Unreachable.** The job recognises it by a `SocketException` today. A silent store ends in a timeout without one, so
  every chunk would wait six minutes in turn. The new exception ends the run at the first chunk.
- **The lock** is held by a connection of its own for the whole run. The drop opens another one, as today, so the
  service needs one more of its 20 connections. If another process holds it, the run counts as unfinished and the next
  one follows after five minutes.
- **A process that lost the lock** without noticing could finish its upload after another one had archived and dropped
  the chunk (found in the review, and reproduced). So a writer first asks for the version of the content, and the store
  replaces only that version (`If-Match`, `If-None-Match`). The same now holds for events. An operator's store that
  ignores these conditions leaves the small gap open.
- **Known limit.** "More rows" is a number. After a restore of an older database, newer rows can make up the number, and
  an archive that is damaged as well counts as none. The runbook says to stop archiving before such a restore.
- **A wrong or missing setting.** The service starts, logs once what is wrong, and does not archive.
- **At the start of a stack** the store may not be up yet. A run only asks the store when a chunk is due, and a failed
  run is repeated after five minutes, or after three seconds in the integration stack. The integration tests wait for
  the store before they create old chunks.
- **Empty chunks** keep their complete, empty gzip file (issue 3345).
- **Size.** 10,000 parts of 8 MiB are 78 GiB compressed for one chunk of a month.
- **Traces.** Asking for the record stays out of the traces; the upload stays in, as today.
- **Announcement.** `ContentMd5` stays hexadecimal there. The record holds Base64, as for events.

## 4. Tests

| Test | Colour |
|---|---|
| The tests of spec 540, after the move: unit tests of the moved parts go to `Shared.ArchiveStore.Tests`, all others stay. Only names and namespaces change | characterisation, green before and after |
| New architecture test: `Shared.ArchiveStore` refers to no context, and only the two Infrastructure projects refer to it | green once the project exists; shown to fail with a forbidden reference |
| `AuditChunkArchiverCharacterisationTests` and `…StreamingTests`: assertions stay, the fake speaks S3 instead of Blob | see below |
| Against a VersityGW of its own: killed right after the confirmation; file cut off; missing record; limited account; missing bucket | red |
| More rows in the archive than in the database: archive unchanged, chunk kept, nothing announced | red |
| A second process while one archives: nothing is touched. The lock itself against the real database | red |
| A silent store ends the run at the first chunk; a wrong setting is logged once and audit rows are still recorded | red |
| Publish takes `blobs` no longer, but `audit-archive` as a secret; run mode starts one store | red |
| `RetentionRoundtrip…`, `ArchivedChunkBlob…`, `DropChunkIdentityIntegrationTests`: assertions stay, access over S3 | green after the switch |
| The running service loses the store during a run, then archives and drops (nightly, as `EventRetentionThroughAnOutageTests`) | phase 5 |

Edited on purpose, because they name what goes: `HashingBlockSinkTests` (removed, its cases are in
`S3UploadStreamTests`), two tests about block identifiers and staging, the health check guards that look for "blob" and
"azure" (they look for the new store as well), the composition snapshots, and the lists of resources. Any other changed
assertion stops the work.

**Coverage.** The new project gets no gate, as no Infrastructure has one (ADR-0065): most of it is proven against a real
store in the integration tests. `Shared.Kernel` and `Shared.Contracts` keep theirs.

## 5. Documents

- **ADR-0213** gets decisions 9 to 11: the shared project, the fuller archive, one process at a time. The draft is in
  this change. Its status, and that of ADR-0155, 0207 and 0211, say *built* once the switch is in.
- The constitution (text on the state only), `CLAUDE.md`, `README.md`, `CONTRIBUTING.md` and the infra-engineer brief:
  one store, no Azurite.
- `docs/runbooks/audit-observability.md`: reading a chunk, failures, more rows in the archive than in the database.
  Setting up the store and the accounts stays in the runbook for events and is linked.

## 6. Checked against the rules

- Constitution §I: only the configured address and keys. §III: the new project holds nothing of a domain, and no context
  refers to another. §IV: no leg affected.
- No migration, no new field in a message, no change to how a chunk is found, locked or dropped.
- **Breaking for a deployment:** `audit-archive` replaces `blobs`. No deployment exists.

## 7. Risks

| Risk | Answer |
|---|---|
| The move damages the event archive | Step 1 is a range of its own, green before step 2, with the store tests and the nightly outage test run on it |
| The CI selection does not know the new project | Checked first; an unknown path runs everything today |
| A developer's old chunks in Azurite | Not carried over, as the spec says. Their rows have already left that database |
