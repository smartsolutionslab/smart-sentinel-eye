# ADR-0213: The production archive speaks S3, and VersityGW is the store we test against

**Status:** **Accepted** by the owner on 2026-12-30 (issue 3799). Built: events in spec 540, the audit archive in spec 541.
**Date:** 2026-12-30
**Supersedes:** ADR-0155 (the Azure Blob protocol and the Azurite emulator)
**Superseded by:** —
**Amends:** ADR-0207 decisions 2 and 3 (protocol, run mode), ADR-0210 decisions 1 and 3 (store, how a day counts as
complete), ADR-0211 decisions 1 to 5 (how access is limited)
**Relates to:** ADR-0101, ADR-0154, ADR-0189

## Context

Two services archive to an object store and then remove the rows from Postgres: AuditObservability by chunk (ADR-0101),
EventIngestion by month (ADR-0210). After the removal the store holds the only copy. A store that confirms a write and
then loses it therefore destroys data.

ADR-0207 leaves the store to the operator, requires the Azure Blob protocol and records that no product is known to
work. It says that the protocol has to be reopened if no acceptable store exists.

**None was found that speaks the Blob protocol and that we would recommend** (searched on 2026-12-29). The self-hosted
servers are emulators for development and tests, or a one-developer project. The Azure IoT Edge module is deployed
through Azure. Blob Storage on Azure Local is in public preview.

**Azurite loses writes it has confirmed.** Tried locally on 2026-12-29 with synthetic data, one container each, and
`kill -9` right after a confirmed write:

| Server | Confirmed day still there | About 200 MB, write and read | Peak memory |
|---|---|---|---|
| Azurite 3.37.0 | **0 of 3**; 1 of 1 when killed 15 s later | 11.8 s | 188 MiB |
| VersityGW v1.12.0 | 3 of 3 | 7.3 s | 32 MiB |
| VersityGW v1.12.0, `--fsync` | 1 of 1 | 11.4 s | 35 MiB |
| SeaweedFS 4.59 | 3 of 3 | 7.9 s | 525 MiB |
| RustFS 1.1.0 | 3 of 3 | 7.6 s | 86 MiB |

The Azurite run used our archive code. The S3 runs used our file format and an upload path written for the test,
because no S3 writer exists here. All S3 servers also refused damaged content, a wrong key and a conditional write whose
condition did not hold.

`kill -9` does not show what a power cut does. For that there is only the documentation: VersityGW's `--fsync` flushes
data, metadata and directory entries before it confirms, and is off by default.

**Access can be limited as ADR-0211 needs it.** Tried on 2026-12-30 against VersityGW v1.12.0 with an account of its own
and a bucket policy that allows `GetObject`, `PutObject` and `AbortMultipartUpload` on `event-archive`:

| Operation | Result |
|---|---|
| Write in parts, overwrite, abort, read properties | works |
| Ask for an object that is not there | 404 |
| Delete an object in `event-archive` | 403 |
| Read, overwrite or delete an object in `audit-archive` | 403 |
| Create a bucket, also one that exists | 403 |

## Decision

1. **Both archive writers speak S3** instead of the Azure Blob protocol, through the AWS SDK for .NET (`AWSSDK.S3`).
   They use the configured endpoint and keys only, never the SDK's search for credentials, which would look for a cloud
   service (constitution §I).
2. **The operator still supplies the store** (ADR-0207). It must be on premises, speak S3 and pass the integration tests
   of both writers.
3. **VersityGW with `--fsync` is the store we test against and recommend**, on a filesystem that is redundant and backed
   up. Without `--fsync` it is not suitable for this archive.
4. **Run mode starts the same server** in place of Azurite, pinned to a version, for developers, integration and
   end-to-end tests.
5. **An archive counts as complete only through a completion record**: a small object beside the content, written
   after it. It names the number of rows, the length and the MD5 of the content, and the ETag that the store returned
   for it. Content of another length does not count: a file cut off on the store's disk keeps its ETag. If the length
   is right but the content has another ETag now, or none, its MD5 decides: the archive is complete if it still
   matches, and is written again if not. An ETag can change without the content, for example when a backup is restored
   without extended attributes, and the archive may then be the only complete copy. This replaces the number in the
   metadata (ADR-0210) and the stored content hash (ADR-0155), because S3 cannot change metadata in place and does not
   keep the MD5 of an object written in parts.
6. **Content goes up in parts, each with its MD5.** A failed source aborts the upload, so incomplete content never
   becomes visible.
7. **Each service has an account limited to its own bucket**, with the three permissions above and without *delete*. The
   operator creates the buckets. This now covers AuditObservability too, which ADR-0211 left for later.
8. **Unchanged:** the paths and the file format, archive before removal, the comparison of counts before a month is
   dropped, and that ingest works without a store.
9. **What both services need to speak to the store lives in one project, `Shared.ArchiveStore`.** It knows objects and
   completion records, no events and no audit rows. Only the Infrastructure of the two services refers to it, so no
   other service carries the SDK. ADR-0044 keeps `Shared.Kernel` to language-level types, so it does not fit there.
   Two copies would mean that a fault in recognising a complete archive has to be found and fixed twice.
10. **An archive that holds more than the database is not overwritten**, for audit rows as for events. It happens after
    an older database backup was restored. Both stay, a warning names the numbers, and a person decides.
11. **One process at a time archives**, for audit rows as for events, through an advisory lock in the database.

## Consequences

**Positive**

- Development, CI and production use one protocol and can use one server. What CI tests is what runs.
- There is a store that has been tried for the case that matters most here: a crash right after the confirmation.
- Several products speak S3, so the operator can change the store without a change to our code.
- VersityGW stores ordinary files. An archived day can be read without any tool of ours or of the store.
- An account does not expire on its own, unlike the signature of ADR-0211.

**Negative, accepted**

- Both writers, their tests, the AppHost wiring and two runbooks change.
- **VersityGW does not replicate.** Redundancy and backup come from the filesystem below it and are the operator's duty.
- **It keeps object metadata in extended attributes.** The filesystem must support them and the backup must keep them.
- **The AppHost cannot enforce `--fsync`, on premises, or the limits of an account.** The runbook states them.
- **A crash during an upload leaves parts behind** that take up space. The operator has to clear them.
- Permission to write still includes overwriting, as in ADR-0211.
- Archives in existing development volumes are not carried over. No production archive exists.

**Not tried yet, and to be settled before a first production deployment**

- a real power cut with `--fsync`;
- the target rate of about 9 GB per fab and day (ADR-0210) over several days;
- TLS, and backup and restore;
- how parts left behind are cleared.

## Alternatives Considered

- **Azurite in production.** Rejected: it lost confirmed writes in 3 of 3 runs, and Microsoft does not support it there.
- **Azurite in development, S3 in production.** Rejected: two protocols mean two writers, and CI would not test the one
  that runs.
- **SeaweedFS.** Passed every check and can replicate across servers. It needs more memory and brings more parts to
  operate. The choice for an operator who needs replication in the store itself.
- **RustFS.** Passed every check and flushes by default. The project is young: its repository dates from November 2023.
- **Garage and Ceph.** Not tried. Garage is under the AGPL; Ceph is heavy for one archive.
- **MinIO.** Its project is archived and its images are gone (ADR-0155).
- **Plain files on a mounted volume, without an object store.** Not tried. It saves a server, but both services would
  need the same volume on whichever node they run, access per service would depend on file permissions, and flushing and
  atomic replacement would be ours to write.

## Implementation Notes

- Two steps that can ship separately: EventIngestion first, AuditObservability second. Until the second has landed, run
  mode starts both servers. Azurite and the Azure packages leave with it.
- One connection string per service stays (`blobs`, `event-archive-blobs`). Its content becomes endpoint, access key and
  secret key. Whether the names change is for the plan.
- Red first: a completion record whose ETag no longer matches does not count; a source that fails halfway leaves nothing
  visible; an account limited to its bucket can archive.
- `ArchiveObjectKey` in `AuditChunkArchivedV1` keeps its meaning.
- An S3 upload has at most 10,000 parts, so the part size limits the size of one archive. 8 MiB allows about 78 GiB.
- Edited on purpose: the `Publish` composition snapshot and those of the lanes that start the store.
- Changed with acceptance: the status lines of ADR-0155, 0207, 0210 and 0211, the constitution (1.17.0), the stack
  tables in `CLAUDE.md` and `README.md`, and the infra-engineer brief. They say that Azure Blob Storage is still what
  runs. The step that removes it corrects them, the two runbooks and the quickstart in `README.md`.

## Checklist

- [x] Does this change a locked decision? Yes, the object store. `.claude/agents/infra-engineer.md` changes in the same
      change (ADR-0201).
