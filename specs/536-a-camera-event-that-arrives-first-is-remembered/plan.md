# Plan 536: A camera event that arrives before its stream is remembered

**Spec**: [spec.md](spec.md) · **Issue**: #3434 · **ADR**: 0208 · **Phase**: 2 · **Status**: approved by the owner on 2026-12-27

## 1. Approach

Three slices, in this order. Each has its own red tests.

1. **The retirement says where the camera was.** `CameraRetiredV1` gains `string? Url = null`. CameraCatalog fills it,
   and the audit copy keeps only the origin.
2. **An early event creates the row.** The retire and re-point handlers add a stream when they find none.
3. **A lost insert is retried.** Both failure policies also match a unique violation on `streams`.

Slice 2 without slice 3 would dead-letter a retirement that loses the insert, so they ship in one PR.

**No migration.** The columns and the unique index `ux_streams_camera_id` exist. **No change to the `Stream`
aggregate**: `Provision`, `Retire` and `RepointTo` already do what is needed. **No change to the registration handler
or its chain.**

## 2. Slice 1: contract, catalogue, audit

| File | Change |
|---|---|
| `src/Shared.Contracts/CameraCatalog/CameraRetiredV1.cs` | Optional `Url`, last, default null (as `CameraAddressChangedV1.PreviousVersion`) |
| `src/CameraCatalog/Domain/Camera/Events/CameraRetiredDomainEvent.cs`, `Camera.cs` | The event carries the camera's `RtspUrl` |
| `src/CameraCatalog/Application/EventHandlers/CameraRetiredDomainEventHandler.cs` | Passes it on |
| `src/AuditObservability/Application/EventHandlers/AuditPayloadRedaction.cs` | Registers `CameraRetiredV1.Url`; `Origin` already accepts null |
| `src/AuditObservability/Infrastructure/Redaction/AuditUrlRedactionStep.cs`, `Infrastructure/Log.cs` | The dry-run line also counts the new kind |
| `docs/runbooks/audit-observability.md` | Names the third event whose dead letter holds a full address |

`StoredCameraUrlRewrite` derives its event kinds from the audit register, so ADR-0184's stored-row step will also look
at `CameraRetiredV1` rows. New rows already hold the origin, and old ones have no address, so it changes none.

`AuditPayloadRedactionCoverageTests` fails the build if the new field is not classified.

## 3. Slice 2: the handlers

**`RetireStreamCommand`** gains fab, optional source address and the retiring operator. When no row exists:

1. No address, or one `StreamSourceUrl` refuses: log and acknowledge, as today.
2. Otherwise `Stream.Provision(...)`, `Retire(clock)`, `Add`, then the existing save and path removal. MediaMTX answers
   404 for a path it never had, and the gateway already accepts that.

**`RepointStreamCommand`** gains fab and the changing operator. When no row exists: `Stream.Provision(...)` at the new
address, `RepointTo(...)` to record the time and camera version, `Add`, save, and return. It does not call MediaMTX.

**Why the sweep adds the path, not the handler.** An add must be followed by the check for a concurrent retirement
that spec 318 built into registration. The sweep already does this for a missing path, within 10 s. The cost is a
delay of up to one interval, only for an early address change.

The integration-event handlers pass the new fields. `Log.cs` gets one line per new outcome, with the address as its
origin only.

**Order matrix with no row at the start** (R registration, A address change, T retirement):

| Order | End state |
|---|---|
| T, R | Retired |
| A, R | Live at the new address |
| A, T, R | Retired |
| T, A, R | Retired; the change is skipped, as for any retired stream |
| A2, A1, R | Live at A2; the older A1 is refused by version |

## 4. Slice 3: the lost insert

Both policies add one rule on the existing ladder of 100 ms, 500 ms and 2 s. It matches `DbUpdateException` whose inner
`PostgresException` has SQLSTATE 23505 and table `streams`. Matching the exception type alone would retry unrelated
save failures. The predicate is shared by the two policies.

| First to insert | Loser | Result |
|---|---|---|
| Registration | Retirement | Retried: loads the row, retires it, removes the path |
| Registration | Address change | Retried: loads the row, re-points it |
| Address change | Retirement | Retried: loads the row, retires it |
| Retirement | Address change | Retried: skipped, the stream is retired |
| Retirement or address change | Registration | Dead-lettered; the row already holds the newer state |

The last row leaves one harmless dead letter (ADR-0208, Consequences).

## 5. Tests

**Unit, red first**
- `CameraRetirementTests` and the CameraCatalog handler test: the retirement carries the address.
- Audit handler test: the stored `Url` is an origin; a message without one stores null.
- New `CameraEventBeforeRegistrationTests` in `StreamDistribution.Application.Tests/EventHandlers`: the matrix in §3,
  through the real event handlers, on the in-memory repository.
- Retirement without an address, and with a refused one: no row, one log line. The first is green today and stays so.
- `RetireStreamFailurePolicyTests` and `RepointStreamFailurePolicyTests`: a unique violation on `streams` is retried on
  the ladder; one on another table is not.

**Integration, real Postgres.** Three tests in the existing `ProvisionRetireRaceIntegrationTests`, so no CI shard file
changes. A registration commits between the other handler's load and its insert. The first attempt fails with 23505 on
`streams`; a second attempt on a fresh context reaches the right state. One test for the retirement, one for the
address change. The third checks that an early retirement is committed as Retired (added in review).

**Edited on purpose:** the five tests the spec names.

**Red evidence and commits.** Each slice is a test commit followed by its fix (ADR-0139). Every commit must compile, so
new fields and command parameters are added, unused, in the test commit. The failure must be an assertion, not a
compile error.

**Mutation checks before the PR:** remove `Retire` from the new branch, remove the version recording, and drop the
23505 rule. Each must turn a named test red.

## 6. Phase 5

On a booted stack, publish the events for an unknown camera straight to the broker in the wrong order: retirement then
registration, and address change then registration. Read the row and MediaMTX's path list, then restart MediaMTX and
read them again after one sweep. Expected: no path for the retired camera, and the new address for the other.

If the stack cannot run in the working environment, that is reported as not checked, not replaced by a unit test.

## 7. Risks

- **Rolling deploy.** Old messages have no `Url` and behave as today. An old consumer ignores the field.
- **An old retirement followed by an address change.** Found in the security review. If no row exists, a retirement
  without a usable `Url` is dropped, and an address change handled after it now creates a live row by itself. Before
  this change the late registration was needed too. It takes messages from before the deploy, or an address
  StreamDistribution refuses. Draining the `CameraRetiredV1` and `CameraAddressChangedV1` queues, and checking their
  dead letters, before StreamDistribution is upgraded avoids the first case.
- **Old rows with a password in the address.** Such a camera's retirement now carries it on the bus, as
  `CameraAddressChangedV1.PreviousUrl` already does. StreamDistribution refuses that address, so nothing is gained.
- **A camera that never had a stream** can now get one from an address change. Its fab comes from the event (ADR-0208).
- **Wolverine wraps the save in its own transaction.** The integration tests call the handlers directly, as the
  existing race tests do. The policy tests cover the retry rule separately. Only phase 5 sees the parts together, and
  it does not force the lost insert.

## 8. Constitution and ADR check

- §II: no primitive on a domain model; the domain event carries `RtspUrl`.
- §III: contexts still meet only in `Shared.Contracts`.
- §IV: N/A, control plane.
- ADR-0141: the absent address is `Option<...>` on the command.
- ADR-0185 decision 4: the address in the outbox is already in the `cameras` table of the same database.
- Agent briefs: none names these events (ADR-0201).
