# Plan 526: A camera registered during a MediaMTX outage is healed by the sweep, not by a retry

**Spec**: [spec.md](spec.md) · **Issue**: #3314 (half 2 split to #3434) · **Phase**: 2 (Plan) · **Status**: blocked on spec §4 Q1,
drafted for **A**.

## 1. Context, layers, boundaries

- **Bounded context:** StreamDistribution only. No `Shared.Contracts` change, no cross-context reference, and nothing new for
  `BoundaryTests`.
- **Layers touched under A:** none in `src`. One new test file in `tests/StreamDistribution.Application.Tests/EventHandlers/`.
- **Domain:** no entity, value object, event or migration changes. A relies on four existing invariants, and CH1 and CH2 pin the two
  that are not pinned at handler level today:

| Invariant relied on | Where | Pinned today |
|---|---|---|
| A provision commits its row before it calls MediaMTX | `ProvisionStreamCommandHandler.cs:65-74` | Unit: `Provision_saves_the_stream_before_registering_its_path`. Against Postgres: `ProvisionedStreamSurvivesGatewayOutageTests` (Disruptive, verified by hand). |
| A redelivery onto a retired row adds nothing and removes the leftover path | `:47-55` | `A_redelivery_for_a_retired_stream_removes_its_leftover_path`, over a row retired by `stream.Retire`. **CH2** adds the same property reached through the real retire handler after a failed provision, which is the issue's interleaving. |
| A redelivery onto a live row re-adds the path at the **row's** source | `:62` to `:83` | **No.** CH1 pins it. |
| `RepointTo` applies to a `Provisioning` row and refuses only a retired one | `Stream.cs:176-196`, `:185` | Domain tests. CH1 exercises it through the handler. |
| A repoint commits its row before it PATCHes MediaMTX | `RepointStreamCommandHandler.cs` | `RepointStreamOrderCharacterisationTests:150`. *(Added at phase 6.)* |
| A retire commits the retired row before it removes the path. Otherwise an outage leaves the row live, and the sweep and the boot reconciler re-add a retired camera's path. | `RetireStreamCommandHandler.cs` | **Vacuously** (`RetireStreamCommandHandlerTests.cs:89-90`). **CH3** pins it. *(Added at phase 6.)* |

- **Messaging:** unchanged. These chains stay as they are:
  - `CameraRegisteredV1` to `ProvisionStreamCommand`
  - `CameraAddressChangedV1` to `RepointStreamCommand`
  - `CameraRetiredV1` to `RetireStreamCommand`

  The one failure rule (`RetireStreamFailurePolicy`, ADR-0182) and the default for the other two (spec 389) stay as they are.
- **§IV:** N/A, because this is control plane (spec header).

## 2. Why A needs no production change

Spec 504 is the change. Its re-add pass lists the non-retired rows (`StreamSourceSnapshot.cs:15-19`) and adds each path MediaMTX
does not report (`MediaMtxMissingPathReadd.cs:32-39`), every `MediaMtxSourceRepairOptions.Interval`, which defaults to 10 s. A
registration that fails on MediaMTX leaves exactly such a row, in `Provisioning`, with the registered source. A re-address that
fails on MediaMTX leaves the row with the new source. Spec 378's repair corrects an existing path, and spec 504's re-add corrects a
missing one. Nothing in StreamDistribution distinguishes "a provision whose add failed" from "a path MediaMTX lost", and nothing
needs to.

What A adds is evidence. CH1 and CH2 pin, at handler level, the two orderings a redelivery relies on: a manual replay today, or a
retry if Q1 later says B. Phase 5 observes the composition, the failed handler followed by the sweep, on a booted stack. That is the
only place it can be observed (spec FR-004).

## 3. Phase 4a: test design (colour: **characterisation, observed green**)

Behaviour-preserving: A changes no production code, so every test here must be **green on the unchanged tree** and must stay
unmodified. A red result is a finding to report, not a step to fix. ADR-0144 says ambiguity resolves to red, and there is none here:
no `src` file changes.

**New file:** `tests/StreamDistribution.Application.Tests/EventHandlers/CameraRegistrationRedeliveryCharacterisationTests.cs`.

Both tests run through the **real** integration-event handlers over the **real** command handlers:
- `CameraRegisteredIntegrationEventHandler` to `ProvisionStreamCommandHandler`
- `CameraAddressChangedIntegrationEventHandler` to `RepointStreamCommandHandler`
- `CameraRetiredIntegrationEventHandler` to `RetireStreamCommandHandler`

Shared state is one `InMemoryStreamRepository` and one `FakeRtspGateway`, plus `FixedClock` and null or capturing loggers, all from
`tests/StreamDistribution.Application.Tests/Fakes`. Messages are built as in `CameraRegisteredIntegrationEventHandlerTests`
(fab `munich`). No new fake and no change to an existing one.

`FakeRtspGateway.AddPathAsync` runs `OnAddPath` **before** it records the call, so a throwing add leaves no entry in `AddCalls`. The
assertions below rely on that and slice `AddCalls` from a count captured just before the redelivery.

| ID | Test (sentence-style, ADR-0053) | Steps | Assert |
|---|---|---|---|
| CH1 | `A_registration_redelivered_after_an_address_change_adds_the_path_at_the_changed_address` | (1) `OnAddPath` and `OnRepointPath` throw `HttpRequestException`. `CameraRegisteredV1(C, "rtsp://10.0.5.1/h264")` throws `InvalidOperationException`. (2) `CameraAddressChangedV1(C, Url: "rtsp://10.0.5.2/h264", ChangedAt later)` throws `InvalidOperationException`. (3) `OnAddPath` stops throwing. The same `CameraRegisteredV1` is handled again and does not throw. | After (1): one row, `Provisioning`, source `.1`. After (2): the row's source is `.2`. After (3): the adds made by (3) are exactly `[(cam-C, "rtsp://10.0.5.2/h264")]`. |
| CH2 | `A_registration_redelivered_after_the_camera_was_retired_adds_no_path` | (1) `OnAddPath` throws. `CameraRegisteredV1(C)` throws. (2) `CameraRetiredV1(C)` completes; `RemovePath` does not throw. (3) `OnAddPath` stops throwing. The same `CameraRegisteredV1` is handled again and does not throw. | After (2): the row is `Retired`. After (3): `AddCalls` is empty, the row is still `Retired`, and every `RemoveCalls` entry is `cam-C`. |

**Counterfactuals.** Each is a scratch edit to `src`. It is run once, its verbatim failure is recorded for the PR body, and it is
then reverted, leaving `git status` clean. It is never committed. Each must turn the named tests red **by assertion**, not by a
compile error:

| ID | Mutation | Must turn red | Shows |
|---|---|---|---|
| M1 | The existing-row branch adds at the **message's** address: pass the command's parsed `sourceUrl` (`:33`) to the add instead of `stream.SourceUrl`. | CH1 (added `.1`, expected `.2`) | CH1 pins the "row's source" property that the issue's "old URL" claim depends on. |
| M2 | Delete the retired-row branch (`:47-55`). | CH2 (one add for a retired row) | CH2 pins the "no resurrection" property. |
| M3 | Revert spec 309's order in the new-row branch (`:70-74`): add the path before `streams.Add`/`SaveAsync`, so a throwing add saves no row. | CH1 **and** CH2 | The issue's hazard reproduced. Once no row exists, the repoint and the retire become no-ops, and the redelivery provisions at `.1` (CH1) or provisions the retired camera (CH2). The safety net depends on save-first, and the tests would catch its loss. |
| M4 | In `RetireStreamFailurePolicy.Apply`, also add `OnException<InvalidOperationException>().ScheduleRetry(TimeSpan.FromMinutes(1))` on the `CameraRegisteredV1` chain. | `CameraEventFailurePolicyCharacterisationTests`: the theory for `CameraRegisteredV1` **only** (observed; the source scan stayed green) | The guard is live for a rule that matches `InvalidOperationException`, and **blind** elsewhere. The scan exempts `RetireStreamFailurePolicy.cs` as a whole file and does not match Wolverine's `[ScheduleRetry]`/`[RetryNow]`/`[RequeueOn]`/`[MoveToErrorQueueOn]`, and no pin probes `NpgsqlException`. FR-001 freezes these pins, so strengthening them is #3468. |
| M5 | In `RetireStreamCommandHandler`, move `streams.SaveAsync` below the try/catch that removes the path. | **CH3** (added at phase 6) | The retire's commit-before-remove is load-bearing under A, and today's pin (`RetireStreamCommandHandlerTests.cs:89-90`) is vacuous: `SeedAsync` has already saved, and the fake shares instances. |

**Unchanged pins, run green before and after, never edited:**
- `CameraEventFailurePolicyCharacterisationTests` (3) and `RetireStreamFailurePolicyTests` (6), in `tests/StreamDistribution.Infrastructure.Tests`.
- `ProvisionStreamCommandHandlerTests` and `CameraRegisteredIntegrationEventHandlerTests`, in `tests/StreamDistribution.Application.Tests`.
- `MediaMtxMissingPathReaddTests`, `MediaMtxMissingPathReaddRaceTests` and `MediaMtxMissingPathReaddAdversarialTests`.

**Commands:**

```sh
dotnet test tests/StreamDistribution.Application.Tests -c Release --filter "FullyQualifiedName~CameraRegistrationRedeliveryCharacterisationTests"
dotnet test tests/StreamDistribution.Infrastructure.Tests -c Release --filter "FullyQualifiedName~CameraEventFailurePolicyCharacterisationTests|FullyQualifiedName~RetireStreamFailurePolicyTests|FullyQualifiedName~MediaMtxMissingPathReadd"
dotnet test tests/StreamDistribution.Application.Tests -c Release
```

**No integration test, so no shard line.** The composition needs the sweep, which the integration lane parks at about 49.7 days
(`IntegrationLaneOverrides.cs:87-101`). Stopping `mediamtx` from a test fails on the CI runner (see the remarks on
`ProvisionedStreamSurvivesGatewayOutageTests`). Scheduling and the durable inbox do not matter under A. Under B they would (§7).

## 4. Phase 4b

**N/A under A**: there is no production change. The PR body says `Phase 4b: skipped — no production change (spec 526 A)`.

## 5. Phase 6

`backend-reviewer` reviews the test file: real handlers, no new fakes, assertions that survive M1 to M3, no comment that retells
the spec (CLAUDE.md). `/code-review` runs at the lane's usual level. There is no security surface: no endpoint, scope or credential
changes.

## 6. Phase 5: verification procedure (the issue's scenario, observed)

Run on a **dev** stack (`aspire run` from `src/AppHost`), under the lane's stack lock. It must not be the E2E or integration
configuration, so the sweep runs at its 10 s default. Confirm that stream-distribution's environment carries no
`MediaMtxSourceRepair__Interval`.

1. Wait until `stream-distribution`, `mediamtx` and `camera-catalog` are healthy. Note stream-distribution's start time.
2. **Prepare the re-address variant:** register camera C2 at `rtsp://fixture-video:8554/loop` while `mediamtx` is up, and confirm
   its path exists.
3. **Stop `mediamtx`** (Aspire MCP `execute_resource_command`, stop).
4. **Register C1** at `rtsp://fixture-video:8554/loop` (`POST /cameras`, admin, 201). Record `t_reg`. In stream-distribution's
   structured logs, expect:
   - `ProvisionAttemptFailed` for C1, with the gateway-unavailable code. **This holds only for a refused connection.** If MediaMTX hangs instead, as phase 5 observed when Aspire's stop left the proxy listening, the gateway throws Polly's `TimeoutRejectedException`. The handlers catch only `HttpRequestException`, so that exception escapes unlogged. It is still dead-lettered on the first attempt, and still healed. See `verification.md` F1;
   - Wolverine's moved-to-error-queue entry for `CameraRegisteredV1`, on the **first** attempt.

   C1's row exists as `Provisioning` with the fixture source (`GET /streams`, or a read-only `select` on the stream table).
5. **Re-address C2** (`PATCH /cameras/{C2}` with the `If-Match` from a `GET`) to `rtsp://unreachable.test/h264`. Expect
   `RepointAttemptFailed` and a moved-to-error-queue entry for `CameraAddressChangedV1`. The row's source is the new address.
6. **Start `mediamtx`.** Record `t0` when it turns healthy.
7. Within one interval plus one pass of `t0`:
   - stream-distribution logs `Reconciler re-added missing MediaMTX path cam-<C1> -> rtsp://fixture-video:8554` (`t1`), and
     `cam-<C2> -> rtsp://unreachable.test` (origins only, spec 373);
   - MediaMTX's `/v3/config/paths/get/cam-<C1>` answers 200 with the fixture source, and `cam-<C2>` with the new address;
   - the health watcher reports C1 Healthy.
8. **No replay and no restart:** both dead letters are still in `wolverine-dead-letter-queue` (RabbitMQ management), so they were
   not consumed, and stream-distribution's start time is unchanged.
9. Record `t_reg`, `t0`, `t1` and `t1 − t0`, measured against the 10 s interval, with the verbatim log lines. Clean up by retiring
   C1 and C2 (`DELETE /cameras/{id}`).

**Not covered:** the kiosk tile (optional; spec 504 phase 5 covered it), R1 and R2 (out of scope), and scale.

## 7. If Q1 = B or B': the design (not built under A)

Recorded so that an answer of B makes this a revision of this plan, not a new spec.

| # | File | Change |
|---|---|---|
| C1 | `src/StreamDistribution/Application/EventHandlers/StreamGatewayUnavailableException.cs` (new) | `public sealed class StreamGatewayUnavailableException : InvalidOperationException`, whose message is **verbatim** today's (`"<Command> failed for camera {camera}: {code}"`). Deriving from `InvalidOperationException` keeps `On_command_failure_throws_so_Wolverine_redelivers` and spec 389's theory true **unmodified**. This mirrors spec 328's C1. |
| C2 | `CameraRegisteredIntegrationEventHandler.cs:52-59` and `CameraAddressChangedIntegrationEventHandler.cs:43-54` (B' adds `CameraRetiredIntegrationEventHandler.cs:44-54`) | Throw C1 **only** when `result.Error` is `…StreamError.RtspGatewayUnavailable`. Any other failure, `InvalidRtspSource` included, keeps throwing a plain `InvalidOperationException`. *(Phase 5 caveat: a hanging MediaMTX surfaces as Polly's `TimeoutRejectedException` or `BrokenCircuitException`, which never becomes `RtspGatewayUnavailable`. A ladder keyed on it would miss that outage unless the handlers' catch widens.)* |
| C3 | `src/StreamDistribution/Infrastructure/CameraEventGatewayFailurePolicy.cs` (new) | `IHandlerPolicy`. For the chains of `CameraRegisteredV1` and `CameraAddressChangedV1` (B' adds `CameraRetiredV1`): `OnException<StreamGatewayUnavailableException>().ScheduleRetry(<owner's ladder>)`, then Wolverine's default `MoveToErrorQueue`. Never `RetryWithCooldown`: inline delays at minute scale hold the queue's single listener and block shutdown (spec 328 plan §2). |
| C4 | `StreamDistributionInfrastructureModule.cs:59-63` | Pass `durableInboxMessageTypes: [typeof(CameraRegisteredV1), typeof(CameraAddressChangedV1)]` (B' adds `CameraRetiredV1`). On an Inline listener a `ScheduleRetry` leaves the delivery unacknowledged for the whole ladder (`WolverineDefaults.cs:159-178`). Register C3 through a named `ConfigureMessageHandling(WolverineOptions)`, as Identity does, so the policy test calls the real registration. |
| C5 | `CameraEventFailurePolicyCharacterisationTests.cs:84-112` | **Declared edit:** the source scan admits C3's file and its registration. The theory at `:61-82` stays unmodified, because a plain `InvalidOperationException` is still dead-lettered on its first attempt. |

**Red tests under B** (`tests/StreamDistribution.Infrastructure.Tests`, shaped like `RetireStreamFailurePolicyTests` and
`WebhookIntegrationRevokedFailurePolicyTests`):

1. On each chain, `StreamGatewayUnavailableException` gives a scheduled retry for each step of the ladder, with the delays written
   as **literals**; after the last step it gives `MoveToErrorQueue`.
2. On each chain, a plain `InvalidOperationException` (a refused address) and a `DbUpdateConcurrencyException` are still dead-lettered
   on attempt 1.
3. No other discovered chain gains a rule. The `CameraRetiredV1` chain's `DbUpdateConcurrencyException` ladder is unchanged.
4. In `tests/StreamDistribution.Application.Tests`: the handler throws C1 on `RtspGatewayUnavailable`, and a plain
   `InvalidOperationException` on `InvalidRtspSource`.
5. A pin for C4's durable-inbox wiring. **No test pins `durableInboxMessageTypes` today, Identity's included.** Two candidates: a
   source scan, as in spec 389, or an Aspire-fixture check that the two listeners run in Durable mode. The latter needs a line in
   `tests/Integration.Tests/ci-shards/shard-N.filter`.

CH1 and CH2 stay green and unmodified under B. They are the ordering net that spec §3 says the policy relies on.

## 8. Risks

| Risk | Treatment |
|---|---|
| Under A, the sweep is the only mechanism, so disabling or parking it in production would silently reopen half 1. | Existing: the interval is validated at startup (1 s to about 49.7 days, `StreamDistributionInfrastructureModule.cs:270-279`), and spec 504's pins cover the re-add. Phase 5 records the figure. Nothing further is added under A (ADR-0036). |
| R2 stays open on both the registration chain and the retire chain. | Spec §2 records it and spec §4 puts it to the owner as B or B'. #3329 is the alternative route. |
| A later contributor reads "no failure policy" as an oversight and adds a broad rule. | FR-001's pins catch a rule that matches `InvalidOperationException` (M4). They miss an attribute, an `NpgsqlException` rule, and a rule inside `RetireStreamFailurePolicy.cs`; that strengthening is #3468. Spec §3 says why a broad rule is a blocker. |
| CH1 or CH2 is red on the unchanged tree. | Then an invariant this plan relies on does not hold. Stop and report it; do not adjust the test (ADR-0144, characterisation). |
