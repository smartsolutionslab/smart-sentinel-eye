# Spec 536: A camera event that arrives before its stream is remembered

**Status**: Phase 1 approved by the owner on 2026-12-27.
**Issue**: [#3434](https://github.com/smartsolutionslab/smart-sentinel-eye/issues/3434)
**Lane**: supervised. **Phase 4a colour**: red (behaviour changes).
**Governing decisions**: ADR-0208, ADR-0073, 0088, 0182, 0185, 0196; specs 309, 318, 385, 403, 504, 526.
**Latency budget**: N/A for all six legs; control plane only.

## Problem

A retirement or address change handled before the camera's stream row exists is dropped. A registration handled later
creates a live stream for a retired camera, or one at the old address, and the sweep keeps it alive.

## User stories

**US1 (P1): a retired camera stays retired.** As an operator, when I retire a camera, it must not stream again,
whatever order StreamDistribution receives the events in.

**US2 (P2): a corrected address stays corrected.** As an operator, when I correct a camera's address, its stream must
use the new address, whatever order the events arrive in.

```gherkin
Scenario: Retired before registered
  Given no stream row exists for camera C
  When C's retirement is handled, and then its registration
  Then C's stream is Retired
  And MediaMTX has no path for C

Scenario: Re-addressed before registered
  Given no stream row exists for camera C
  When C's change from address A to B is handled, and then its registration at A
  Then C's stream is live at B
  And MediaMTX has C's path at B within one sweep interval

Scenario: Re-addressed, then retired, then registered
  Given no stream row exists for camera C
  When the address change, the retirement and the registration are handled in that order
  Then C's stream is Retired

Scenario: Retired, then re-addressed, then registered
  Given no stream row exists for camera C
  When the retirement, the address change and the registration are handled in that order
  Then C's stream is Retired

Scenario: Two address changes in the wrong order, both before the registration
  Given no stream row exists for camera C
  When the newer change is handled, then the older one, then the registration
  Then C's stream is live at the newer address

Scenario: The registration inserts the row first
  Given C's retirement and registration are handled at the same time
  And the registration's insert commits first
  When the retirement's insert is rejected by the unique index
  Then the retirement is retried and C's stream is Retired

Scenario: A retirement without an address
  Given a retirement published before this change, and no stream row for C
  When it is handled
  Then it is acknowledged, creates no row, and is logged, as today
```

## Requirements

- **FR-001** A retirement that carries an address and finds no row saves one stream in state Retired.
- **FR-002** An address change that finds no row saves one live stream at the new address, with the change's time and
  camera version. The sweep adds its MediaMTX path; the handler does not.
- **FR-003** `CameraRetiredV1` carries the camera's address in an optional `Url`. CameraCatalog always fills it.
- **FR-004** The audit payload stores that `Url` as its origin only.
- **FR-005** On the retirement and address-change chains, a unique violation on `streams` is retried on the existing
  ladder. Every other failure behaves as today, and the registration chain keeps no retry.
- **FR-006** A retirement without an address, or with one StreamDistribution refuses, creates no row. It is
  acknowledged and logged.
- **FR-007** Behaviour with an existing row is unchanged.

## Tests that change on purpose

These pin the behaviour this spec replaces, or the exact set of failure rules or redacted fields:

- `RepointStreamCommandHandlerTests.A_camera_with_no_stream_is_a_success_with_nothing_repointed`
- `RepointStreamOrderCharacterisationTests.A_camera_with_no_stream_is_a_success_with_nothing_saved_and_the_absence_logged`
- `CameraAddressChangedVersionOrderingAdversarialTests.A_versioned_change_for_a_camera_without_a_stream_succeeds_and_saves_nothing`
- `CameraEventFailurePolicyCharacterisationTests.A_policy_file_holds_its_own_rule_and_no_other`
- `AuditPayloadRedactionCoverageTests.The_redacted_url_fields_are_exactly_the_camera_addresses` (found while
  implementing: its exact list gains `CameraRetiredV1.Url`)

`RetireStreamCommandHandlerTests.A_camera_with_no_stream_is_a_success_with_nothing_retired` keeps its meaning for a
retirement without an address.

## Out of scope

- Retrying a registration that failed before its save (spec 526, R1). This spec unblocks it.
- Repairing rows that are already wrong.
- An ordered queue, and a reconcile against CameraCatalog.

## Success criteria

- Every scenario above passes as a test that was seen failing first, where today's behaviour differs.
- The lost insert is proven against real Postgres, not only against a fake.
- Phase 5 shows both story orders on a booted stack.

## Assumptions

- Phase 5 can force the order, for example by replaying a registration. The plan settles how.
