# ADR-0211: Each service gets its own access to the archive store

**Status:** **Accepted** by the owner on 2026-12-29
**Date:** 2026-12-29
**Supersedes:** —
**Superseded by:** —
**Amended by:** ADR-0213 (accepted 2026-12-30): the store speaks S3, so an account with a bucket policy replaces the signature, for both services
**Amends:** ADR-0207 decision 1 (one connection string for the store) and ADR-0210 decision 1 (how EventIngestion
reaches it)
**Relates to:** ADR-0155, ADR-0154

## Context

Two services write to the archive store of a deployment, each to a container of its own: AuditObservability to
`audit-archive`, EventIngestion to `event-archive` (ADR-0210). Both take their access from the one connection string
that ADR-0207 asks the operator for. An operator who wants to give each service access only to its own container has no
place to put a second one.

The Blob protocol has what is needed: a shared access signature can be limited to one container and to single
operations. Tried on 2026-12-29 against Azurite with the SDK version the services use, limited to `event-archive` with
the permissions *read*, *create* and *write*:

| Operation | Result |
|---|---|
| Write a day, write it again, read its properties, set its number of events | works |
| Ask for a day that is not there | 404, as today |
| Delete a blob in `event-archive` | 403 |
| Read, overwrite or delete a blob in `audit-archive` | 403 |
| Create the container if it is absent | **403, also when the container exists** |

EventIngestion makes that last call before every write. With limited access as it is built today, it would archive
nothing.

## Decision

1. **In publish mode EventIngestion has a connection string of its own**, `event-archive-blobs`. `blobs` stays, and
   from now on belongs to AuditObservability alone.
2. **The operator limits it** to the container `event-archive` with *read*, *create* and *write*, without *delete*, and
   creates the container beforehand. The same store is fine for both.
3. **EventIngestion creates the container only when the store says it is missing**, instead of asking before every
   write. With full access nothing changes. With limited access it never needs the permission it lacks.
4. **Inside the service nothing is renamed.** It still reads `ConnectionStrings:blobs`; the AppHost maps the new input
   to that name.
5. **Run mode is unchanged**: both services use the one emulator.

## Consequences

**Positive**

- EventIngestion can neither read nor change the audit archive, and cannot delete its own archive either.
- The access of one service can be replaced or withdrawn without touching the other.

**Negative, accepted**

- One more secret per deployment, and a container the operator has to create.
- **The AppHost cannot enforce the limit.** A full connection string would be accepted. The runbook says how to limit
  it.
- **Write permission includes overwriting.** Limited access still allows a day in `event-archive` to be replaced. Only
  versioning or immutability in the store protects against that; the store is the operator's choice (ADR-0207).
- **A shared access signature expires.** Archiving then fails, every month stays in Postgres and an error is logged
  until the access is renewed. No event is lost.
- An upgraded deployment that does not set `event-archive-blobs` archives and removes nothing, and the log says so.
  No deployment exists yet that this could surprise.

**What a candidate store must do** (ADR-0207) grows by one point: limit an access to a container and to operations.

## Alternatives Considered

- **Keep one connection string and document the risk.** No work, but every deployment then gives both services access to
  both archives.
- **Two separate stores.** Possible with this decision, since the two strings may point anywhere, but not required.
- **Limit AuditObservability in the same way.** It would keep the audit service out of `event-archive`. It gains
  little, because that service already receives every ingested event and its payload over the bus. It would need the
  same change in the audit archiver. Left for later.
- **A login through Entra ID or Keycloak instead of a signature.** Entra ID is a cloud service (constitution §I), and
  the Blob protocol does not know Keycloak.

## Implementation Notes

- `AppHost.cs`: a second `AddConnectionString` in publish mode, and `WithReference(…, connectionName: "blobs")` on
  event-ingestion.
- `BlobEventDayArchive`: open the blob first; create the container and try once more on `ContainerNotFound`.
- Tests, red first: archiving with access limited to the container works (integration, Azurite); a missing container is
  still created with full access; the publish composition gives each service its own input.
- Edited on purpose: the `Publish` composition snapshot. The other lanes must stay as they are.
- `docs/runbooks/event-ingestion.md`: how to create the container and the limited access, and what an expired one looks
  like in the log.

## Checklist

- [x] Does this change a locked decision? No, the store stays as chosen, so no agent brief changes.
