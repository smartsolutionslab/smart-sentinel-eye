# Runbook: EventIngestion retention

Events stay in Postgres for at least 90 days. Then they go to the archive store as one file per fab and UTC day, and
leave Postgres by whole months, so an event stays up to about 121 days (ADR-0210). Refused events (`dead_letters`) are
deleted after 90 days without an archive.

## Before the first start of a version with this retention

The first run archives **and removes** every month that ended more than 90 days ago, all at once. To postpone that,
set a longer period before the upgrade, for example a year:

```
EventIngestion__Retention__Period=365.00:00:00
```

A period below 90 days stops the service at startup: ingest accepts events up to 90 days old, so a removed event sent
again would be stored a second time.

Without a store (`ConnectionStrings__event-archive`) nothing is archived or removed, and the database keeps growing. The log
says so once per start: `No event archive is configured`.

## Set up the store

This store also holds the archive of the audit trail. It must speak S3 and stand on premises.
[VersityGW](https://github.com/versity/versitygw) 1.12.0 is the one the tests run against (ADR-0213). It writes
ordinary files below a directory:

```bash
versitygw --port :7070 --cert <file> --key <file> --iam-dir /etc/versitygw \
  posix --fsync --file-perms 0600 --dir-perms 0700 /srv/archive
```

- **Give it a user of its own.** The archive holds full payloads, and without the two `perms` options every local user can
  read them past all accounts. Close `/srv/archive`, `/etc/versitygw` and the backup to others as well (`chmod 700`).
- It reads the key with full access from `ROOT_ACCESS_KEY_ID` and `ROOT_SECRET_ACCESS_KEY`. Set them from a protected
  file, for example with `EnvironmentFile=` in systemd. That key can delete the only copy of the archive.
- **Serve it over `https`.** The service also accepts `http`, and then payloads cross the network readable.
- Follow the project's security advisories. Earlier versions had serious flaws.
- **`--fsync` is required.** Without it a confirmed day can be lost in a power cut, after its month has left Postgres.
- The filesystem must support extended attributes, be redundant and be backed up. VersityGW does not replicate, and after
  the removal it holds the only copy.
- The backup should keep extended attributes (`rsync -aX`, `tar --xattrs`). A day restored without them still counts, but
  is read back completely before its month can be removed.
- `--iam-dir` holds the accounts with their secrets. Back it up as well.
- Not tried yet: a real power cut, TLS, and a restore from a backup (ADR-0213).

## Give the service access to the store

The commands below use `curl` 8, which signs S3 requests itself. Keep the keys in a file that only you can read
(`chmod 600`), here `admin.curl`:

```
user = "<access key>:<secret key>"
aws-sigv4 = "aws:amz:us-east-1:s3"
fail-with-body
silent
show-error
```

Once per deployment, with full access: create a bucket for each of the two archives, an account for each service that
can read and write in its own bucket but not delete, and one per archive for people that can only read. Create the
accounts on a machine without other users, because the new secrets are visible in the process list for a moment.
`ADMIN_ACCESS_KEY_ID` and `ADMIN_SECRET_ACCESS_KEY` hold the key with full access. The commands are for `bash`. Use
letters and digits for a secret, since `;` separates the parts of the connection string.

```bash
export STORE=https://<address of the store>
curl -K admin.curl -X PUT "$STORE/event-archive"
curl -K admin.curl -X PUT "$STORE/audit-archive"

export ADMIN_ENDPOINT_URL="$STORE"
for ACCOUNT in events reader audit audit-reader; do
  read -rsp "New secret for $ACCOUNT: " SECRET; echo
  versitygw admin create-user --access "$ACCOUNT" --secret "$SECRET" --role user
done

# Each archive, the account of its service, and the one for people.
for LINE in "event-archive events reader" "audit-archive audit audit-reader"; do
  read -r BUCKET SERVICE READER <<< "$LINE"
  curl -K admin.curl -X PUT "$STORE/$BUCKET?policy=" --data-binary @- <<EOF
{"Version": "2012-10-17", "Statement": [
  {"Effect": "Allow",
   "Principal": {"AWS": ["$SERVICE"]},
   "Action": ["s3:GetObject", "s3:PutObject", "s3:AbortMultipartUpload"],
   "Resource": ["arn:aws:s3:::$BUCKET/fab=*"]},
  {"Effect": "Allow",
   "Principal": {"AWS": ["$READER"]},
   "Action": ["s3:GetObject"],
   "Resource": ["arn:aws:s3:::$BUCKET/*"]}]}
EOF
done
```

The policy is replaced as a whole. Always send it with all accounts, or the service loses its access.

**Whoever reads `audit-archive` reads the audit trail of all fabs.** That is why it has a reader of its own.

A deployment takes two connection strings: `event-archive` for EventIngestion and `audit-archive` for
AuditObservability. They reach the services as `ConnectionStrings__event-archive` and
`ConnectionStrings__audit-archive`:

```
Endpoint=<address of the store>;AccessKey=events;SecretKey=<its secret>
Endpoint=<address of the store>;AccessKey=audit;SecretKey=<its secret>
```

If a part is missing or the address is no `http(s)` address, the service says so once at the start (`The access to the
event archive is set wrongly`, or `audit archive`) and archives and removes nothing. Correct the setting and restart the
service.

**A wrong host or key shows only when the first day or chunk is due**, which can be months later. So try both accounts
now, with their keys in `events.curl` and `audit.curl`. In its own bucket each must get 404, and in the other one 403:

```bash
curl -K events.curl -o /dev/null -w '%{http_code}\n' "$STORE/event-archive/fab%3Dnone"
curl -K audit.curl -o /dev/null -w '%{http_code}\n' "$STORE/audit-archive/fab%3Dnone"
curl -K events.curl -o /dev/null -w '%{http_code}\n' "$STORE/audit-archive/fab%3Dnone"
curl -K audit.curl -o /dev/null -w '%{http_code}\n' "$STORE/event-archive/fab%3Dnone"
```

With full access the service creates the bucket itself.

## Before you restore an older database

Stop both services from archiving first, and let them archive again only after you have compared the database with the
archives. Set a longer period for both:

```
EventIngestion__Retention__Period=3650.00:00:00
AuditObservability__Retention__RetentionWindow=3650.00:00:00
```

An older database may lack what the archive already has. The services notice only an archive with **more** entries than
the database. They do not notice it if newer entries have made up the number, or if the archive is also damaged. Then
they write it again from the database.

## Where the archive is

Bucket `event-archive`, two objects per day:

```
fab=<fab>/year=<yyyy>/month=<MM>/day=<dd>.ndjson.gz
fab=<fab>/year=<yyyy>/month=<MM>/day=<dd>.complete.json
```

- The day is that of the arrival (`IngestedAt`) in UTC. `OccurredAt` may be earlier.
- The second one is written last. It holds the number of events, and the length, the MD5 and the ETag of the first. A
  day counts as archived only with both. While its month is still in Postgres, a day without a matching record is
  written again.
- To move the archive to another store, copy both objects. The ETag may change, because the MD5 then decides.
- A day without events has neither.
- Files hold the full payloads of a fab and never expire. Who may read the store may read them. Back the store up:
  after the removal it holds the only copy.

## Read an archived day

Use the account `reader` from above, and delete the downloaded file afterwards. Write `=` in a name as `%3D`: `curl`
otherwise signs another name than the store sees, and the answer is `SignatureDoesNotMatch`.

```bash
umask 077
curl -K reader.curl -o day.ndjson.gz \
  "$STORE/event-archive/fab%3Dmunich/year%3D2026/month%3D05/day%3D17.ndjson.gz"

# One event per line.
gzip -dc day.ndjson.gz | jq 'select(.Device == "station-4")'
```

On the store's own machine the same file lies below `/srv/archive/event-archive/`.

`GET /events` and `GET /events/{id}` do not read the archive: a removed event is no longer found there.

## Start a run

A run starts with the service and then daily (`EventIngestion:Retention:Interval`). If something was left undone, the
next one comes after five minutes. To start one now, restart the `event-ingestion` resource.

A successful run logs `Archived <n> event(s) of fab <fab> from <day>` for each day and
`Removal of fab <fab>'s events of <month> (<n> event(s)): Removed` for each month. The audit trail records every
removed month that held events as `EventMonthArchivedV1`.

## A month stays although it is past its retention

Find the log line for its fab and month:

| Log line | What it means | What to do |
|---|---|---|
| `The event archive did not answer` | The store is unreachable. If it accepts connections and stays silent, this line comes only after six minutes. Ingest is not affected. | Bring the store back. |
| `Archiving or removing … failed` | Something other than a silent store. The other months are still tried. | Read the exception. The month is tried again. Status 403 means that the key is wrong or lacks a permission. |
| `Archiving or removing … failed` with a `JsonException` | The completion record of a day cannot be read. The service does not write that day again, because its file may be the only copy. | Compare the file with the database, as described below. If the database has all events, delete the record. |
| `holds <n> of <m> event(s). Writing it again` | The archive had too few events. | Nothing. If it comes back every five minutes, the store loses data. |
| `Another process is archiving events` | Two processes overlap, for example during a rollout. | Nothing. If it stays, find the session that holds the advisory lock in `pg_locks`. |
| `The lock for archiving events could not be given back` | The connection to the database broke during the run. | Nothing. |
| `is not one fab's calendar month in UTC` | The partition was created with other bounds, for example by a migration in a session outside UTC. | Its events are safe but stay. Archive and drop it by hand. |
| `: Blocked` | A query was using the month. The removal waits 100 ms at most, so that ingest is not held up. | Nothing. If it stays, find the query in `pg_stat_activity`. |
| `holds <n> event(s), the database only <m>` | See below. | Needs a decision. |

### The archive holds more events than the database

The usual cause is a database restored from a backup that is older than the archive. The archive may then be the only
copy of the missing events, so the service overwrites nothing and removes nothing. The other days and months go on.

1. Compare both, for example the identifiers in the file with those in `events` for that fab and day.
2. Copy the file under a name outside `fab=…`, and check the copy.
3. Only then delete the original. The next run archives the day again from the database and removes the month.

```bash
DAY='fab%3Dmunich/year%3D2026/month%3D05/day%3D17.ndjson.gz'
KEPT='kept/munich-2026-05-17.ndjson.gz'
curl -K admin.curl -X PUT -H "x-amz-copy-source: event-archive/$DAY" "$STORE/event-archive/$KEPT"

# Both lines must show the same checksum.
curl -K admin.curl "$STORE/event-archive/$DAY" | sha256sum
curl -K admin.curl "$STORE/event-archive/$KEPT" | sha256sum
```

VersityGW refuses to copy an object above 5 GiB this way. Copy such a file on the store's own machine instead.

Only if the copy is there and equal:

```bash
curl -K admin.curl -X DELETE "$STORE/event-archive/$DAY"
```

Keep the copy: it holds the events the database no longer has.

## Clear what a crash left behind

A day is sent in parts and becomes visible as a whole. If the service or the store dies in between, the parts stay and
take up space. They never count as a day. The service logs `could not be aborted` when it could
not clear them itself. VersityGW has no rule that clears them, so look now and then:

```bash
curl -K admin.curl "$STORE/event-archive?uploads="
```

An upload is left over if its `<Initiated>` is more than a day old. A younger one may still be running, and must stay.
Remove each one with its `<Key>` and `<UploadId>`:

```bash
curl -K admin.curl -X DELETE \
  "$STORE/event-archive/fab%3Dmunich/year%3D2026/month%3D05/day%3D17.ndjson.gz?uploadId=<UploadId>"
```
