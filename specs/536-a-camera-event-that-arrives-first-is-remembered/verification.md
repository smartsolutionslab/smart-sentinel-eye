# Verification 536

**Date**: 2026-12-27. **Result**: the defect was reproduced on `develop` (`06967917`) and is gone with this change.

## How it was observed

The full Aspire stack was booted through the integration fixture. A throwaway test published the camera events straight
to StreamDistribution's own queues, then read the `streams` row and MediaMTX's path configuration. The same test ran on
`develop` and on this branch. It is not committed.

Three things differed from the normal stack:

- **MQTT broker:** the stock `eclipse-mosquitto` image without this repository's JWT plugin, because its image could not
  be built here. No camera event passes through it.
- **Keycloak:** pulled from Docker Hub instead of quay.io, with the digest `AppHost.cs` records.
- **Sweep:** set to its production interval of 10 s. The integration lane normally parks it.

## What was seen

The retired camera was registered at `rtsp://10.9.0.1/old`. The re-addressed one moved from there to
`rtsp://10.9.0.2/new`. "Live" means any state but Retired; no camera exists at these addresses, so live rows read Degraded.

| Step | `develop` | This change |
|---|---|---|
| Early events handled, no registration yet | no rows | retired: Retired, no path. moved: live at `new`, path at `new` |
| Registration handled | retired: **live at `old`**, path present. moved: **live at `old`** | retired: Retired, no path. moved: live at `new` |
| MediaMTX restarted, one sweep later | both paths back at `old` | retired: no path. moved: path at `new` |
| 150 registrations and retirements sent together | **150 live** | 150 Retired |
| 150 registrations and address changes sent together | **150 at `old`** | 150 at `new` |

The branch was run twice with the same end states. After the first run the dead-letter queue held one message, after the
second none. The first run did not record which message it was; a registration that lost the insert would leave exactly
that (ADR-0208, Consequences).

## Real Postgres

`ProvisionRetireRaceIntegrationTests` forces the lost insert twice. Postgres refuses it with 23505 on `streams`, and a
second attempt acts on the registration's row. A third test checks that an early retirement is
already Retired in the database when it is first committed. Its 8 tests passed, and so did 57 tests of the StreamDistribution,
CameraCatalog and AuditObservability classes nearest to the change.

## Mutation checks

Each was made by hand, turned the named tests red, and was reverted.

| Mutation | Red |
|---|---|
| The early row is not retired | `A_camera_retired_before_its_registration_arrives_never_gets_a_live_stream` and two more |
| The early row is saved live, then retired | `A_retirement_that_arrives_first_is_committed_as_retired_and_the_registration_adds_no_path` |
| The early address change records no version | `Of_two_early_address_changes_the_newer_one_wins_whichever_arrives_first` and one more |
| The 23505 rule is dropped | `A_lost_insert_is_retried_after_100_ms_500_ms_and_2_s_then_dead_lettered` and three more tests |

## Not checked

- The retry of a lost insert was not caught in the act on the running stack. The policy tests and the Postgres tests
  cover its two halves separately.
- The rest of the integration suite and the e2e tests. CI runs them.
