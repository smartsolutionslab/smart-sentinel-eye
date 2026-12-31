# Plan 540: The event archive speaks S3

**Spec**: [spec.md](spec.md) · **Issue**: #3799 · **ADR**: 0213 · **Phase**: 2 · **Status**: approved by the owner on 2026-12-30

## 1. Approach

`BlobEventDayArchive` is replaced by `S3EventDayArchive` behind the same port, `IEventDayArchive`. The retention job, the
file format, the removal of months and the announcement stay as they are. Beside the content of a day stands its
completion record:

```
fab=<fab>/year=<yyyy>/month=<MM>/day=<dd>.ndjson.gz
fab=<fab>/year=<yyyy>/month=<MM>/day=<dd>.complete.json   {"events":5000,"md5":"<base64>","bytes":31744,"etag":"\"…-3\""}
```

**Writing a day**: start an upload, send parts of 8 MiB with their MD5, complete it, then write the record with the ETag
from the answer to *complete*. Any failure before that aborts the upload.

**Is a day recorded?**

| Record | Content | Answer |
|---|---|---|
| missing | any | no |
| there | missing | no |
| there | other length | no, without reading it |
| there | recorded length and ETag | yes, its number |
| there | recorded length, other ETag, or none | read the content; if its MD5 is the recorded one yes, otherwise no |

If the MD5 matches and the content has a new ETag, the record is renewed with it, so the content is read only once. The
renewal is conditional (`If-Match` on the record), so it never replaces a newer record. Content without any ETag is read
each time, until its month is removed.

The length was added after the review, on the owner's decision of 2026-12-31. VersityGW keeps the ETag of a file that was
cut off on its disk, and such a day counted as complete before. Damage that changes neither length nor ETag is not
noticed; the filesystem below the store has to find it.

## 2. What was measured

VersityGW v1.12.0 with `--fsync`, local Docker, AWSSDK.S3 4.1.100.3, 2026-12-30, one run each:

| Question | Result | Consequence |
|---|---|---|
| Content copied on disk without its extended attributes | **no ETag at all**, content intact, MD5 equal | The case D1 was decided for is real, and a missing ETag must count as "other" |
| Complete an upload of 128 MiB, 512 MiB, 1 GiB | 0.1 s, 0.7 s, 2.2 s | About 9 GB a day should take well under two minutes. Extrapolated, not measured |
| Two uploads of one object, both completed | the last one wins, whole | A record of the other content then has a wrong ETag and MD5 |
| Process killed after three parts | 24 MB stay in the hidden folder `.sgwtmp` of the bucket, no object visible | Harmless for correctness, but takes space |
| List and abort such uploads | works with full access, 403 with the limited account | The operator clears them, as ADR-0213 says |
| Lifecycle rule that clears them | **not supported** (501) | The runbook needs a command instead of a rule |
| Bucket missing | `NoSuchBucket`, also for the limited account | Create it only then |
| Create a bucket that exists | 409 `BucketAlreadyOwnedByYou` | Another process was faster: go on |
| Refused connection, unknown host | `HttpRequestException` | Unreachable |
| Server accepts and stays silent | `TimeoutException`, but **the SDK's default timeout is over 24 days** | A timeout must be set, or the job hangs and holds its lock |
| Store without a volume, on the container's own filesystem | works on Docker Desktop and on a CI machine (T002) | CI needs no volume |

## 3. Parts

| Part | Where | What |
|---|---|---|
| `S3EventDayArchive` | `Infrastructure/Retention` | Replaces `BlobEventDayArchive` |
| `S3UploadStream` | same | Collects 8 MiB, sends parts, keeps the MD5 of the whole. Completes only when told to; otherwise aborts |
| `CompletionRecord` | same | The record and its JSON |
| `EventArchiveAccess` | same | Reads the connection string and builds the client |
| `EventRetentionModule` | `Infrastructure` | Registers the client and the archive |
| `EventRetentionHostedService` | `Application/Retention` | One change: a wrong store setting is logged at startup (§4) |
| AppHost | `AppHost.cs`, `DeveloperLanePersistence.cs` | Container `object-store`, connection string |

`Aspire.Azure.Storage.Blobs` leaves EventIngestion, `AWSSDK.S3` comes in. No migration and no change to a message.

## 4. Details that matter

- **Settings.** One connection string per service stays, now named `event-archive` in every mode:
  `Endpoint=https://…;AccessKey=…;SecretKey=…`. It replaces `blobs` inside the service and `event-archive-blobs` in
  publish. The old names say Blob, and `blobs` belongs to the audit archive until step two. No deployment has them set.
- **Only the configured address.** The client gets its keys explicitly and a fixed signing region. The SDK's own search
  for credentials is never used.
- **A wrong setting.** If a part is missing, the service starts and ingest works. The job logs once which part is missing
  and does not run. Today such an error appears only when the first day is due, which is 90 days after the start. The
  message never contains the value.
- **Timeouts.** Two minutes per request and two retries. Reading content for the MD5 check has no overall limit, but
  gives up after two minutes without data.
- **Unreachable** stays one exception, `EventArchiveUnreachableException`, for refused, unknown, silent and broken
  connections. A stop of the service is not one.
- **Memory.** One buffer of 8 MiB per day being written.
- **Largest day.** 10,000 parts of 8 MiB are 78 GiB, about eight times the target rate. A larger day fails with a clear
  message, and its month stays in Postgres.
- **Traces.** Asking for a missing record or object is not shown as a failed request, as today.
- **Health.** The store stays out of `/health` (ADR-0154), and there is no `WaitFor` on it (ADR-0210).

## 5. The stack

Run mode gets a container `object-store`: `versity/versitygw`, tag `v1.12.0`, `posix --fsync`, a health check, and a
development key as an overridable parameter. A developer's stack keeps its data in a volume, CI does not.

It gets that name because the audit archive moves to it in step two. The service has full access there and creates its
bucket. Publish starts no store and takes `event-archive` as a secret from the operator.

The composition snapshots of all lanes change on purpose. The lists in `AppHostStackPersistenceTests` and
`AppHostContainerImagePinTests` grow by one container.

## 6. Tests

| Test | Colour |
|---|---|
| `EventDayArchiveIntegrationTests`: seven behaviours, assertions unchanged, reaching the store through S3 | red until the archive exists |
| New: ETag changed with the same content, ETag missing, record missing, record renewed only once | red |
| New `EventArchiveStoreIntegrationTests`, with a VersityGW container of its own: killed right after the confirmation and started again; limited account; missing bucket | red |
| Unreachable, silent and cancelled (`…UnreachableTests`), path (`…LocationTests`) | red, moved to S3 |
| `S3UploadStream`: part borders, failure aborts, disposal without *complete* leaves nothing | red |
| Settings: each missing part is named, the key is not | red |
| Registration and composition snapshots | edited on purpose |

The tests that kill the store or need a second account start their own container from the image the AppHost names. The
shared stack must not lose its store in the middle of other tests, and a restart there would create an empty one.

**Seen failing against the reason for this change:** the kill test is also run once by hand against today's Blob archive
and Azurite. The PR quotes both results.

## 7. ADR and documents

- **ADR-0213 decision 5** gets the MD5 check from D1. A day with another ETag is
  written again *unless its content still has the recorded MD5*. The draft is in this change.
- `docs/runbooks/event-ingestion.md`: setting up VersityGW, the bucket, the limited account, reading a day, clearing
  leftover parts, copying an archive.
- `README.md`, `CLAUDE.md`, the constitution and the infra-engineer brief: the event archive runs on S3, the audit
  archive still on Azure Blob Storage.

## 8. Risks

| Risk | What is done |
|---|---|
| The store's image disappears, as MinIO's did | The same version is on Docker Hub and on GHCR. A move is one line |
| VersityGW without a volume behaves differently on CI | First task: one CI run with the container, before anything builds on it |
| One more container in every CI stack | Its peak was 35 MiB. Boot time is compared before and after |
| A store change in the middle of a month | The archive has to be copied first. The runbook says so |

## 9. Constitution check

- **§I on premises:** the store runs there, and the client contacts no other address.
- **§II value objects:** domain and application are not affected. The record is a storage format in Infrastructure.
- **§IV latency:** not on the path.
- **Boundaries:** no reference between contexts. The audit archiver writes its own S3 code in step two (ADR-0210).

## 10. Not covered

Real power cut, the target rate over several days, TLS, and backup with restore (ADR-0213).
