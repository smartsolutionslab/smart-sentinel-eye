# Runbook: AuditObservability

Spec 009 introduces the **AuditObservability** bounded context:
a bus-fed audit trail of every `*V1` integration event with hot
search in a TimescaleDB hypertable and a daily cold archive in an
S3 store past the 90-day retention boundary (ADR-0213). This
runbook is the operational reference for the on-call rotation.

The same store holds the archive of events. Setting it up, the
accounts and the connection string `audit-archive` are described in
[the runbook for events](event-ingestion.md#set-up-the-store).
Without that setting nothing is archived or dropped, and the
database keeps growing. The log says so once per start: `No audit
archive is configured`. Audit rows are recorded either way.

## Where data lives

- **Hot tier (last 90 days)**: PostgreSQL database
  `audit-db` on the shared `postgres` server (Aspire resource
  name `postgres`, image `timescale/timescaledb-ha:pg17-oss`).
  Single hypertable `audit_events` partitioned on
  `occurred_at` with a 1-month chunk interval. Native
  TimescaleDB column compression kicks in for chunks older
  than 30 days.
- **Cold tier (older than 90 days)**: bucket `audit-archive` in the
  S3 store (Aspire resource name `object-store`). Two objects per
  Timescale chunk, both below `fab=_unscoped/year=YYYY/month=MM/`:
  - `chunk-<chunkId>.ndjson.gz`, the rows as gzipped NDJSON;
  - `chunk-<chunkId>.complete.json`, written last. It holds the number
    of rows (under the name `events`), and the length, the MD5 and the
    ETag of the first. A chunk counts as archived only with both.
  - One chunk holds the rows of all fabs, so an account that can read
    the bucket reads the audit trail of every fab.
  - After the drop the store holds the only copy. Back it up.
- **Retention note on camera URLs (ADR-0184)**: chunks archived before the
  first applied run of the URL redaction step (the dry run rewrites nothing), and dead-lettered
  `CameraRegisteredV1` / `CameraAddressChangedV1` / `CameraRetiredV1` bodies,
  still hold full camera URLs. The step does not rewrite them. Archived chunks are kept
  indefinitely, with no credential-driven retention (ADR-0189), and dead letters
  age out after 14 days (see "Dead letters and the outbox backlog").
  The outgoing table of `wolverine_camera_catalog` also holds such a body
  until it is delivered (ADR-0185); it holds nothing the `cameras` row does
  not, and the step does not touch it.

## Redact stored camera URLs (ADR-0184)

The MigrationRunner runs the URL redaction step after the EF migrations on
every start. It reduces the camera URLs that audit rows stored before spec 377
to their origin, in place.

First-run procedure:

1. Deploy. The step runs as a dry run: it changes nothing and logs one line
   with `Examined`, `RegisteredCount`, `AddressChangedCount`, `RetiredCount` and the
   oldest and newest `occurred_at`. Read it in the `migrations` logs. No URL is ever
   logged.
2. Set the AppHost parameter `AuditUrlRedactionApply` to `true` and redeploy.
   Do this promptly after reading the dry-run count: chunks archived between
   the dry-run deploy and the applied deploy keep their full URLs. The value
   must be exactly `true` or `false`. Anything else fails to bind, which fails
   the `migrations` job and, through `GateOnMigrations`, every service that
   waits on it; it is not treated as a dry run.
3. The applied run is **irreversible**: it rewrites each row on its own
   commit, so an interrupted run leaves finished rows finished and the next
   run resumes. It logs `CountBefore`, `Rewritten` and `CountAfter`;
   `CountAfter` should be `0`. The log also lists the rewritten event
   identifiers, but an OTLP attribute length limit can truncate that list:
   `Rewritten` is the reconciliation field, not the list.

`schema_version = 2` on an `audit_events` row means the step rewrote it: its
camera URLs were reduced to their origin and `payload_size_bytes` was lowered
to match. New rows keep the current schema version and are redacted at capture.

If a dead-lettered `CameraRegisteredV1`, `CameraAddressChangedV1` or
`CameraRetiredV1` message turns up, resolve its cause and purge it rather than leaving it parked: its
body holds the full address.

## Dead letters and the outbox backlog (ADR-0189)

Two things can pile up behind Wolverine, and they are treated oppositely.

**A dead letter is kept 14 days, then deleted.** A message Wolverine gave up on
is kept in two places and both age out after 14 days
(`WolverineDefaults.DeadLetterRetention`, 1,209,600,000 ms):

- **Postgres**: the `wolverine_dead_letters` table of the owning context's
  `wolverine_*` schema. The durability agent deletes rows past their `expires`
  column.
- **RabbitMQ**: the shared `wolverine-dead-letter-queue`, through the policy
  `wolverine-dead-letter-age-out` (a `message-ttl` policy, never a queue
  argument). The AppHost applies it through the management API on every boot,
  so a persistent dev container needs no `docker rm` to pick it up. A mounted
  `definitions.json` was tried and rejected: on `4-management-alpine`
  image it stops the broker creating its default user.

A dead letter is gone after 14 days whether or not anyone looked. Triage and
replay inside that window. Dead-lettered `CameraRegisteredV1` /
`CameraAddressChangedV1` / `CameraRetiredV1` bodies hold full camera URLs, so the window also
bounds how long they are retained.

**Limits of the broker TTL.**

- Dead letters that arrived **before** the policy was first applied are not
  known to be covered by the TTL. That the policy reaches messages already in
  the queue is not recorded as observed, so treat any older message as
  needing a manual purge.
- RabbitMQ applies only the single highest-priority user policy that matches a
  queue. A future policy with a higher priority matching
  `wolverine-dead-letter-queue` (a catch-all pattern, for example) overrides
  `wolverine-dead-letter-age-out`, and the TTL silently stops applying.

**What the `dead-letters` check means.** `/health` reports `dead-letters`
Degraded when `wolverine-dead-letter-queue` holds at least one message. It is
never Unhealthy (the queue is shared, so failing readiness would drain every
replica), and it reports Healthy when the broker cannot be reached. Degraded
means a message exhausted its retries and is waiting for a person; the log line
and the check's data carry the queue name and depth. The check clears when the
queue is empty.

**Inspect before it expires.**

1. Depth and age: RabbitMQ management UI, queue `wolverine-dead-letter-queue`,
   or `GET /api/queues/%2F/wolverine-dead-letter-queue`. The Postgres side
   (**UNVERIFIED**: the table and column names below have not been run against
   a booted table; check them against the schema first):
   `SELECT id, message_type, received_at, expires, exception_type, exception_message FROM wolverine_<context>.wolverine_dead_letters ORDER BY received_at;`
2. Read the exception to decide whether the cause is fixed. Do not replay into
   a handler that still fails.
3. Replay. **UNVERIFIED**: the Postgres path below has not been run against a
   booted table. In Postgres, set `replayable = true` on the rows and the
   durability agent should re-enqueue them (the `replayable` path itself is
   untested). On the broker, to read a message use the management UI's *Get
   messages* with *Ack mode: Nack message requeue true*. **Every other ack mode
   removes the message from the queue**, including *Nack message requeue
   false*, which deletes it. Republish through the owning service rather than
   moving raw messages between queues.
4. Purge what you will not replay. A body holding a camera URL is better purged
   than parked.

**An outbox backlog is drained, never expired.** A Degraded
`outbox-<prefix>` check means committed messages have not been delivered. They
are the record of a business change: fix the broker or the handler and let the
backlog drain. Nothing ages them out, and nothing here may be used to delete
them.

**A queue that does not keep up is logged.** Every service measures the queues it
listens to every 15 seconds, as the metric `sse.queue.depth`. With 1,000 messages
or more waiting at two measurements in a row it logs `Queue <name> is not keeping
up`, and repeats that every five minutes until `Queue <name> has caught up`.
Nothing is lost while messages wait, but their effect is late: on the variable
service, 1,000 messages are about five seconds. Look for a slow database or a
sudden rush of events first. `Queue depths are not readable` means that the broker
did not answer, so a backlog would go unnoticed. A service that stands still with
fewer than 1,000 messages waiting is not reported.

**One-time check on first production deploy (ADR-0189 Decision 3).** Confirm
that no archived cold-tier chunk in `audit-archive` predates the first applied
run of the URL redaction step; a chunk archived earlier still holds full camera
URLs and no sweep removes it.

## Inspect hot tier

Open a `psql` against the `audit-db` connection string from
the Aspire dashboard and:

```sql
-- Chunks in the hypertable, oldest first.
SELECT chunk_name, range_start, range_end,
       pg_size_pretty(total_bytes) AS size,
       is_compressed
FROM timescaledb_information.chunks
WHERE hypertable_name = 'audit_events'
ORDER BY range_start ASC;

-- Storage breakdown.
SELECT hypertable_size('audit_events');

-- Most-recent rows.
SELECT occurred_at, event_kind, fab_id, actor_identifier
FROM audit_events
ORDER BY occurred_at DESC
LIMIT 20;
```

## Trigger the retention worker manually

The `AuditRetentionHostedService` runs once on startup + then
on a 24 h timer (`AuditObservability:Retention:TickInterval`).
After a failure it comes back after five minutes, then after
twice as long each time, at most after an hour.
To force a sweep without restarting the process:

1. Open the Aspire dashboard → `audit-observability` resource
   → `Logs`.
2. Restart the resource (`Stop` → `Start`). The hosted service
   re-runs `RunOnceAsync` on every boot.
3. Tail the logs for `Retention sweep at ...` lines — one per
   tick — and `Archived chunk <id> (<n> rows) to <key>` per
   chunk processed.

For a unit-style trigger from code (debugging only), the
`AuditRetentionHostedService.RunOnceAsync(CancellationToken)`
method is `public` and safe to call from a hook.

## Read an archived chunk

Use the account `audit-reader` from
[the runbook for events](event-ingestion.md#give-the-service-access-to-the-store),
with its key in a file `audit-reader.curl`, and delete the downloaded file afterwards. Write `=` in a name as
`%3D`: `curl` otherwise signs another name than the store sees, and
the answer is `SignatureDoesNotMatch`.

The names of the chunks archived in the last months are in the audit
trail itself:

```sql
SELECT payload ->> 'ArchiveObjectKey' AS key, payload ->> 'OccurredFrom' AS since,
       payload ->> 'RowCount' AS row_count, payload ->> 'ContentMd5' AS md5
FROM audit_events
WHERE event_kind = 'AuditChunkArchivedV1'
ORDER BY occurred_at DESC;
```

These rows are archived as well, so for older ones ask the store, which
answers in XML with up to 1,000 names:

```bash
curl -K admin.curl "$STORE/audit-archive?list-type=2&prefix=fab%3D_unscoped%2Fyear%3D2026%2F"
```

```bash
umask 077
CHUNK='fab%3D_unscoped/year%3D2026/month%3D02/chunk-<id>.ndjson.gz'
curl -K audit-reader.curl -o chunk.ndjson.gz "$STORE/audit-archive/$CHUNK"

# One row per line: the payload and the indexed metadata.
gzip -dc chunk.ndjson.gz | jq .
```

On the store's own machine the same file lies below
`/srv/archive/audit-archive/`.

## Common failure modes

### Retention sweep fails on a single chunk

The worker logs `Failed to archive chunk <id>; leaving it in
place for the next sweep.` It tries again after five minutes, later
once an hour. Each time it goes through all expired chunks. Read the
exception:

- **The store did not answer** (`The audit archive did not answer`):
  the sweep ends there, because the other chunks would wait for the
  same store. If the store accepts connections and stays silent, this
  takes about six minutes. Bring the store back. Recording goes on.
- **Status 403**: the key is wrong or lacks a permission.
- **A `JsonException`**: the completion record cannot be read. The
  chunk is not written again, because its file may be the only copy.
  Compare the file with the database. If the database has all rows,
  delete the record. If not, go on as described below for an archive
  that holds more rows.
- **`Another process replaced …`**: two processes archived the chunk at
  the same time. The newer archive stays. Nothing to do.
- **Anything else** concerns this chunk only. The sweep goes on with
  the next one.

An upload that fails is aborted. What a crash leaves behind is cleared
[as for events](event-ingestion.md#clear-what-a-crash-left-behind),
in the bucket `audit-archive`.

If a chunk is already archived, the worker reads its rows once more
and compares the MD5. If it is equal, nothing is uploaded. If not, the
chunk is uploaded again, unless the archive holds more rows (see
below).

`Another process is archiving audit rows` needs no action: two
processes overlap, for example during a rollout. If it stays, find the
session that holds the advisory lock in `pg_locks`. Nor does `The lock
for archiving audit rows could not be given back`.

### The archive holds more rows than the database

`The archive of audit chunk <id> at <key> holds <n> rows, the database
<m>` usually means that the database was restored from a backup that is
older than the archive. The archive may then be the only copy of the
missing rows, so the worker neither overwrites it nor drops the chunk.
It compares only the numbers. So
[before you restore a database](event-ingestion.md#before-you-restore-an-older-database),
stop the worker.

1. Download the archive as described above and compare it with the
   database, for example by `EventIdentifier`.
2. Copy the object under a name outside `fab=…`, and check the copy.
3. Only then delete the original. The next sweep archives the chunk
   again from the database and drops it.

```bash
CHUNK='fab%3D_unscoped/year%3D2026/month%3D02/chunk-<id>.ndjson.gz'
KEPT='kept/chunk-<id>.ndjson.gz'
curl -K admin.curl -X PUT -H "x-amz-copy-source: audit-archive/$CHUNK" "$STORE/audit-archive/$KEPT"

# Both lines must show the same checksum.
curl -K admin.curl "$STORE/audit-archive/$CHUNK" | sha256sum
curl -K admin.curl "$STORE/audit-archive/$KEPT" | sha256sum
```

VersityGW refuses to copy an object above 5 GiB this way. Copy such a
file on the store's own machine instead. Only if the copy is there and
equal:

```bash
curl -K admin.curl -X DELETE "$STORE/audit-archive/$CHUNK"
```

Keep the copy: it holds the rows the database no longer has.

### After a failed archive of an older version

Before #2425 was fixed, this retry was not actually possible:
`DropChunkAsync` called `drop_chunks` with only an upper bound
(`older_than`), so dropping any *later* chunk also dropped every
un-archived chunk older than it. A chunk left in place by a
failed archive could therefore be silently destroyed by the very
next chunk's successful drop — with nothing in the log to tell
the difference, since the logged count was always `-1` regardless
of how many chunks were actually removed. The fix bounds the drop
to the chunk's own range (`older_than` **and** `newer_than`) and
logs the dropped chunk's name, so the retry described above is
now genuinely what happens. If you are diagnosing an incident from
before this fix landed, treat "the chunk will retry" as false for
that incident — check whether an older, un-archived chunk's data
was lost when a subsequent chunk was dropped.

### A chunk is archived but kept

Before the drop, the worker locks the chunk against inserts and
compares its row count with the count it archived. It drops the chunk
only when they match, and logs a warning when it keeps it:

- `Audit chunk <id> holds <n> rows but <m> were archived`: a late row
  arrived after the archive read. The next sweep archives the chunk
  again under the same key, with the late row in it, and announces the
  new MD5. The later announcement is the one that matches the archive.
- `Audit chunk <id> is in use and could not be locked in time`: an
  insert, a compression job or a long read held the chunk for more than
  two seconds. The next sweep tries again.

One warning needs no action. The same chunk warning on every sweep
does: look in `pg_locks` for what holds it, or for a source that keeps
sending old events.

### Vacuum held back or a migration waiting while an archive runs

One archive statement holds its snapshot and an `AccessShareLock`
on `audit_events` for the whole read and upload, so autovacuum
cannot clean past it and a migration needing a stronger lock
queues behind it.

Diagnose in `pg_stat_activity`: the archiver's
`SELECT … FROM audit_events` with `state = active`,
`wait_event = ClientWrite` and an old `xact_start`.

Remedy: `SELECT pg_cancel_backend(<pid>);`. Nothing commits, and
the worker tries the chunk again after five minutes. If a migration
needs longer, stop the service until it is done.

Two things lengthen the hold. When an archive exists and its MD5
differs from the chunk's, the chunk is read twice (once for the MD5,
then for the upload),
which roughly doubles the time the snapshot and lock are held. The
archive also holds two pooled connections (of `MaxPoolSize` 20) for
the whole read and upload, one of them for the lock.

The store checks the MD5 of every part. The worker computes the MD5 of
the whole from the bytes it sends and writes it to the completion
record.

### `DropChunkAsync` drops more than one chunk

The worker logs `Dropping audit chunk <id> removed <N>
TimescaleDB chunks instead of exactly one` at Error. The drop has
already committed by the time this logs — there is nothing to
roll back. It means the chunk's own `[OccurredFrom, OccurredUntil)`
window stopped isolating a single chunk, which today can only
happen if `audit_events` gained a second (space) partitioning
dimension, since same-dimension chunk ranges never overlap.
Check `timescaledb_information.chunks` for `audit_events` and
compare against `information_schema` / `timescaledb_information.dimensions`
for an unexpected `add_dimension`. The named extra chunks were
dropped without being archived first — treat their data as gone
from both the hypertable and the archive, and restore from a
database backup if it's needed.

### `migrations` fails in AuditObservability after the migrations applied

The URL redaction step failed, or `AuditUrlRedactionApply` held a value that
is not `true` or `false` (that fails the bind). Set `AuditUrlRedactionApply`
to `false`, redeploy, and investigate. Rows already rewritten stay
rewritten; the next applied run resumes with the rest.

### `event_identifier` collisions

Every `*V1` carries a globally-unique identifier; the audit
unique index absorbs replays silently
(`INSERT ... ON CONFLICT DO NOTHING`). If you see a sudden
drop in audit volume, check Wolverine for a poison-letter
loop instead — the table will simply have one row per unique
event, not two.

### Hypertable grows past expected size

The retention worker hasn't been running, has no archive (see the top
of this page), or keeps a chunk (see above). Confirm via:

```sql
SELECT MAX(occurred_at) FROM audit_events;
SELECT MIN(occurred_at) FROM audit_events;
```

If `MIN(occurred_at)` is significantly older than 90 days,
the worker has been silent or failing. Pull
`audit-observability` logs in the Aspire dashboard and look
for `No audit archive is configured`, `set wrongly`, `Failed to
archive chunk` and `Retention sweep failed`. A sweep with nothing to
do logs only at Debug.

## Performance targets

- **Ingest latency**: ≤ 50 ms p99 from RabbitMQ deliver-ack to
  row committed under sustained 100 ev/s
  (spec 009 NFR-001).
- **Search latency**: `GET /audit?since=<24h>` returns the
  first 50 rows in ≤ 200 ms p99 on warm hot tier (NFR-002).
- **Per-resource timeline**: ≤ 100 ms p99 (NFR-002).
- **Audit lag during subscriber downtime**: ≤ 5 min before the
  oldest in-flight bus message blocks (NFR-004; depends on
  RabbitMQ persistence retention).
