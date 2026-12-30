# ADR-0207: A published deployment takes its object store from the operator

**Status:** **Accepted** by the owner on 2026-12-27, on #3676.
**Date:** 2026-12-27
**Supersedes:** —
**Superseded by:** —
**Amended by:** ADR-0210 (accepted 2026-12-29): the store also holds the event archive, so its backup and access control cover that too; ADR-0211 (accepted 2026-12-29): each service gets a connection string of its own; ADR-0213 (accepted 2026-12-30): the store speaks S3 instead of the Blob protocol, and run mode starts VersityGW
**Amends:** ADR-0155 (how the publish composition wires the object store)

## Context

ADR-0155 chose Azure Blob Storage for AuditObservability's cold archive, with
the Azurite emulator, and left the production store open. It states that
`RunAsEmulator()` applies in every execution mode, `aspire publish` included,
so no Azure account is ever provisioned.

That is not what Aspire does (#3435). In publish mode `RunAsEmulator()` has no
effect: the manifest carries `Microsoft.Storage/storageAccounts` Bicep with SKU
`Standard_GRS`, plus a role-assignment module. A deployment built from it would
put the audit archive in a cloud account, against constitution §I (on-prem
first, no cloud database, no outbound internet dependency). Nothing deploys the
publish composition today (#1015).

## Decision

1. **Publish mode provisions no object store.** The AppHost declares `blobs` as
   a connection string supplied from outside (`AddConnectionString("blobs")`).
   The manifest carries it as a secret input.
2. **The operator of a deployment chooses the store** it points to. It must be
   on premises and speak the Azure Blob protocol.
3. **Run mode is unchanged**: developer, end-to-end and integration stacks keep
   the Azurite emulator. Consumers still read `ConnectionStrings:blobs`.

## Consequences

- The publish output no longer contains Azure resources, and audit-observability
  no longer receives the `BLOBS_URI` variable that pointed at the account.
- Deploying now needs one more secret. The deployment also owns the store's
  availability, capacity, backup, replication and TLS. The publish composition
  carries no health check for it.
- **The AppHost cannot enforce "on premises".** A connection string for a cloud
  account would be accepted. Constitution §I binds the operator here.

What remains open, and is **not** settled by this ADR:

- **Which store actually runs on premises.** The only Blob-protocol server this
  repository has run is Azurite, which ADR-0155 records as not supported by
  Microsoft as a production data store. The other products ADR-0155 evaluated
  were rejected or speak S3, which this code does not. No other candidate has
  been tried, so no deployment has a store that is known to work.
- **What a candidate must do**, as far as the archiver uses the protocol: create
  a container if it is absent, read blob properties including the stored MD5,
  stage blocks and validate each block's transactional MD5, commit a block list
  with headers, and answer 404 for a missing blob. Whole-blob integrity rests on
  that block validation, so a candidate has to be tested for it, not assumed.
- **If no acceptable store exists**, the protocol choice of ADR-0155 has to be
  reopened (for example an S3 archiver behind `IAuditChunkArchiver`).

## Alternatives Considered

- **Keep provisioning the Azure account.** Rejected: it contradicts
  constitution §I.
- **Run the Azurite container in publish too** (`AddContainer`, or a
  self-hosted equivalent). Rejected as the default: it would ship an emulator as
  the production store of an audit archive kept indefinitely. An operator can
  still point the connection string at one, knowing that.
- **Choose a product now.** Rejected: none has been evaluated.
- **Leave it until #1015.** Rejected: the first manifest used for a deployment
  would provision the cloud account.

## Implementation Notes

`src/AppHost/AppHost.cs` branches on run mode. The `Publish` composition
snapshot and `AppHostStackPersistenceTests` pin that publish composes no Azure
resource. The value is supplied as `ConnectionStrings:blobs`. No publish-based
deployment has been run.
