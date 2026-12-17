# Spec 526: A camera registered during a MediaMTX outage is healed by the sweep, not by a retry

**Feature Branch**: `fix/3314-stream-provisioning-retry` (cut from `origin/develop` at `63000828`)

**Created**: 2026-12-14

**Status**: Q1 answered by the owner on 2026-12-17: **A, no failure policy; R2 and R3 accepted**. Phase 4 resumes. The rest of this status paragraph records the gate as it stood.

*Before the answer:* **BLOCKED at the phase-1 gate on Q1** (§4), which is an owner decision. The spec, plan and tasks are drafted for the
recommended answer, **A**. Apart from Q1, nothing needs clarification. Assumptions are marked **[ASSUMPTION]**.

**Issue**: [#3314](https://github.com/smartsolutionslab/smart-sentinel-eye/issues/3314), *StreamDistribution: CameraRegisteredV1
and CameraAddressChangedV1 have no failure policy and are unordered across their per-type queues*. It was found in the whole-system
review of `develop` at `397f8ad2` (2026-12-09). The ordering half is **split out to
[#3434](https://github.com/smartsolutionslab/smart-sentinel-eye/issues/3434)** (§2, §3).

**Lane**: autonomous (ADR-0144). **Colour under A: characterisation (observed green).** A changes nothing in `src`. It pins the two
orderings that make a redelivered registration safe, and it observes the issue's named scenario healing on a booted stack. Under B
(§4) the new failure rule would be **red** and the rest would stay characterisation.

**Governing decisions**:
- ADR-0088: one queue per message type, per module.
- ADR-0185: CameraCatalog declares all four camera lifecycle events durable (`CameraCatalogInfrastructureModule.cs:85-91`).
- ADR-0189: dead letters are kept for 14 days and can be replayed.
- ADR-0182: the scope of the one failure rule StreamDistribution has.
- ADR-0143: the MediaMTX client retries every method, so the HTTP layer already absorbs about 30 s of an outage.
- ADR-0161: a live path with no live row behind it is an exposure.
- ADR-0153: one instance, so one sweep and one listener per queue.
- ADR-0103: integration tests run on the Aspire fixture.
- ADR-0139 and ADR-0144: red first, and the lane does not decide.
- ADR-0036: the smallest change.
- Prior specs that bind:
  - 309: a provision saves its row before the gateway is called.
  - 318: a provision yields to a concurrent retire.
  - 328: Identity's retry ladder, and what it said about a second context adopting one.
  - 378: the source-repair sweep.
  - 385 §5: the ordering case is a follow-up candidate.
  - 389: these two chains keep Wolverine's default on purpose, and a test pins that.
  - 436: the retire's ladder.
  - 504: the sweep re-adds a lost path.

**New ADR needed**: **not under A.** Under B, yes or waived: spec 328's plan names "a second context adopting a retry ladder" as
the point at which ADR-0088 gains a failure-policies amendment (§4). The lane may not write it.

**Latency budget (constitution §IV): N/A for all six legs.** This is control plane: a Wolverine subscriber that provisions a
MediaMTX path, and the 10 s sweep. Nothing on the media path or the event-to-overlay path changes. The recovery bound belongs to
§Availability, not §IV: a live stream's path exists within one sweep interval of MediaMTX answering its control API (spec 504).

---

## 1. The issue's claims, checked (`develop` at `63000828`, by reading)

| # | Claim in #3314 | Verdict | Evidence |
|---|---|---|---|
| 1 | Only `RetireStreamFailurePolicy` is registered | **True** | `StreamDistributionInfrastructureModule.cs:59-63`. The policy covers the `CameraRetiredV1` chain and `DbUpdateConcurrencyException` only (`RetireStreamFailurePolicy.cs:34-40`). |
| 2 | The Registered handler throws on `RtspGatewayUnavailable` | **True** | `CameraRegisteredIntegrationEventHandler.cs:52-59` throws `InvalidOperationException` for every command failure. The gateway failure comes from the add (`ProvisionStreamCommandHandler.cs:85-89`) and from both compensations (`:120-124`, `:139-143`). AddressChanged does the same (`CameraAddressChangedIntegrationEventHandler.cs:43-54`, `RepointStreamCommandHandler.cs:65-72`). |
| 3 | With no rule, the message is dead-lettered "after Wolverine's default attempts" | **True, and sooner** | On the **first** attempt. Spec 389 §1.4 corrected the "three attempts" reading by observation. It is pinned by `CameraEventFailurePolicyCharacterisationTests.cs:61-82` and `RetireStreamFailurePolicyTests.cs:123-133`. |
| 4 | Each message type has its own queue | **True** | `WolverineDefaults.cs:123-124` names the queue `{prefix}.{eventType.FullName}`. Each queue has one listener: StreamDistribution passes no `listenerCount` (`:139-142`). |
| 5 | Retire and repoint succeed as no-ops when no stream exists | **True** | `RetireStreamCommandHandler.cs:25-29`; `RepointStreamCommandHandler.cs:34-37`, via `:120-127`. |
| 6 | "A camera registered while MediaMTX is briefly down has no stream until a manual replay or a restart" | **True at `397f8ad2`; no longer true on `develop`** | Spec 309 saves the row before the add (`ProvisionStreamCommandHandler.cs:65-74`). The row was observed durable with MediaMTX stopped (`ProvisionedStreamSurvivesGatewayOutageTests`). Spec 504 (#3295: `2f6f982f` and `52672ca8`, merged 2026-12-10) has the sweep add the path of every non-retired row MediaMTX does not report (`MediaMtxMissingPathReadd.cs:27-39`, `StreamSourceSnapshot.cs:17`), every 10 s (`MediaMtxSourceRepairOptions.cs:15`). A new row is `Provisioning` (`Stream.cs:94`), so it is non-retired. `git merge-base --is-ancestor 2f6f982f 397f8ad2` is false: the review predates 504. Spec 504 §1 row 7 names this exact case ("a dead-lettered provision leaves a saved row with no path ... this spec fixes it"), and its header lists #3314 as softened, not fixed. For AddressChanged, the row holds the new source before the PATCH (`RepointStreamCommandHandler.cs:54-59`). Spec 378 repoints an existing path to it (`MediaMtxSourceRepair.cs:45-58`), and spec 504 adds a missing path with it. |
| 7 | "If the camera is then retired or re-addressed, that later event is consumed as a no-op" | **False for the issue's own trigger; true when no row exists** | After a failure on MediaMTX the row exists. Retire retires it (`RetireStreamCommandHandler.cs:31-42`) and repoint repoints it (`Stream.RepointTo` refuses only a retired stream, `Stream.cs:185`). The no-row case is §2's half 2. |
| 8 | "Replaying Registered provisions a live path for a retired camera, or one at the old URL" | **False when the row exists; true when it does not** | For a retired row, the retired-row branch removes a leftover path and adds none (`ProvisionStreamCommandHandler.cs:47-55`, pinned by `A_redelivery_for_a_retired_stream_removes_its_leftover_path`). For a live row, the path is re-added at the **row's** source, not the message's (`:62` to `:83`, `stream.SourceUrl`). **That second property is pinned by no test today**; CH1 pins it. |
| 9 | "The source-repair sweep trusts the database and never corrects it" | **True, and wider since 504** | The wrong state of half 2 is now re-added at runtime, after any MediaMTX restart, not only at boot. |
| 10 | Spec 385 §5 records the ordering case | **True** | "A `CameraAddressChangedV1` that arrives before its `CameraRegisteredV1` ... Pre-existing ... follow-up candidate" (`specs/385-repoint-ordered-by-changed-at/spec.md:180-182`; plan `:264`). |

**Verdict.** Half 1's mechanism holds: there is no rule, and the message is dead-lettered at once. Its consequence, a camera left
dark until a replay or a restart, was closed by spec 504 for the trigger the issue names. Half 2 holds, but only when no stream row
exists when the later event arrives. That never happens after a failure on MediaMTX.

## 2. What is left, and where it goes

| # | Residual | Today | Where it goes |
|---|---|---|---|
| R1 | A registration that fails **before** its save: StreamDistribution's Postgres is unavailable or failing over. EF has no retry strategy, because the durable outbox needs `DisableRetry` (`WolverineDefaults.cs:192-195`). | Dead-lettered at once. There is no row, so no sweep can converge it, and the camera stays dark until a manual replay. | **Blocked behind #3434.** Retrying it widens the ordering window (§3). Recorded on #3434 under "What waits on this". |
| R2 | A compensation on the registration chain fails on MediaMTX. That is either the yield to a concurrent retire (`ProvisionStreamCommandHandler.cs:112-129`) or the retired-row branch (`:131-146`). | Dead-lettered at once. A live path stays behind a retired row until StreamDistribution restarts, and the boot pass removes it (`MediaMtxReconciler.cs:16-21`). The sweep never removes a path it did not add (spec 504 scope). WHEP authorize admits a retired stream's path to viewers of its fab: `AuthorizeWhepCommandHandler.cs:136` refuses only `Offline`. | **Q1.** The **same gap, by a more common route**, is on the `CameraRetiredV1` chain, which #3314 does not name: the removal fails at `RetireStreamCommandHandler.cs:44-56`, and the message is dead-lettered on its first attempt (pinned by `An_unreachable_gateway_on_a_retire_is_still_dead_lettered_on_the_first_attempt`). #3329's converge pass would also close it. |
| R3 | During a MediaMTX outage, every Registered or AddressChanged message in flight is dead-lettered into the shared `wolverine-dead-letter-queue`. | Noise, not loss. Replay is safe because the row exists and redelivery is idempotent (specs 309 and 318). The dead letters age out after 14 days (ADR-0189). | **Q1.** |
| R4 | *(Found at phase 6.)* The sweep's heal bound holds only while nothing fails persistently. Each pass is all-or-nothing: an add that fails with something other than a 400 refusal, or a pending take-back that keeps failing, ends the pass (`MediaMtxMissingPathReadd.cs:34-35,86`, `MediaMtxSourceRepairSweep.cs:71-72`). So one persistently failing path can keep every path enumerated after it dark. | Pre-existing. Under A the sweep is the only healer, so this conditions "within one interval". | **Accepted** for this slice, and routed to **#3329**, the converge-pass refactor. |
| H2 | Half 2: a retire or address change handled before the row exists is dropped. | As #3314 describes, when no row exists. | **#3434** (filed by this spec). It is a domain behaviour change with five options, each needing a decision. |

## 3. Does half 1 alone make anything worse?

Only if a rule reaches failures that happen before the save.

- **A rule matching only the MediaMTX failure fires only once the row is committed.** In the provision handler, every
  `RtspGatewayUnavailable` arises on a row that is already durable. Either this attempt saved it (`ProvisionStreamCommandHandler.cs:72`,
  then the add at `:85-89` or the yield at `:120-124`), or an earlier attempt did (the re-assert at `:62`, or the retired-row branch at
  `:139-143`). The repoint's arises after its own save (`RepointStreamCommandHandler.cs:59`, then `:65-72`). Every later event for the
  camera therefore finds the row: retire retires it, and repoint repoints it.
  When the retry runs, it takes the retired-row branch or re-adds the path at the row's source. Such a rule **does not widen** the
  ordering window. CH1 and CH2 pin the two orderings it relies on, and the counterfactual M3 (spec 309 reverted) shows they would
  catch the hazard.
- **A broader rule widens it, and that is a blocker.** A rule on any exception, on `InvalidOperationException`, or on
  `NpgsqlException` also retries R1. A retire handled between two attempts is a no-op, and the retry then provisions the retired
  camera, which spec 504's sweep keeps alive. Such a rule would also break spec 389's pin that a refused address is dead-lettered at
  once.
- **No rule (A) changes nothing.** The ordering window stays one delivery reorder, plus a manual replay of an R1 dead letter, which
  is #3434's.

## 4. Q1: the decision this spec is blocked on

**Spec 504 heals the named scenario within one sweep interval. Should StreamDistribution still add a failure policy for MediaMTX
failures on its camera-event chains? If so, on which chains, and with which ladder?**

**Why the lane cannot answer it:**

1. **No precedent value transfers.**
   - **Identity's ladder** is 1 min, 2 min, then 5 min twelve times (`WebhookIntegrationRevokedFailurePolicy.cs:78-83`). It is
     sized to a Keycloak pod restart. Its cap bounds how long a revoked client stays enabled, measured against a 3600 s token
     lifetime (spec 328 plan §3). The same plan says the values "bind nothing else" (§1 item 3).
   - **The retire's ladder** is 100 ms, 500 ms, 2 s, inline (ADR-0182). It covers a lost optimistic-concurrency race, and it stays
     in seconds because inline delays cannot be cancelled.
   - **Neither fits.** For re-adding the path, the sweep (10 s) is faster than any minute-scale ladder. A ladder's only remaining
     work is R2 and R3. Sizing it means choosing how long a retired camera's leftover path may stay viewable after MediaMTX
     recovers, which is an ops and security value.
2. **A recorded ADR trigger.** Spec 328's plan names "a **second** context adopting a retry ladder" as the point at which ADR-0088
   should gain a failure-policies amendment (§1 item 4). StreamDistribution would be that context: `grep -rn ScheduleRetry src`
   finds one call (`WebhookIntegrationRevokedFailurePolicy.cs:88`) and otherwise only comments. The lane may not write an ADR
   (ADR-0144).
3. **A recorded choice to reverse.** Spec 389 kept Wolverine's default on these two chains deliberately, and pinned it
   (`CameraEventFailurePolicyCharacterisationTests.StreamDistribution_registers_no_wolverine_failure_rule`). Spec 203's plan keeps
   the default on purpose.

**Options:**

| | Option | Covers | Costs and prerequisites |
|---|---|---|---|
| **A** | **Recommended, and drafted here.** Spec 504 is the fix, and no failure policy is added. Pin the two orderings that make a redelivery safe (CH1, CH2), observe the named scenario healing at phase 5, and close #3314 with half 2 moved to #3434. | The issue's named scenario, with evidence. A regression net for any later rule. | One test file. No `src` change, no ADR. R2 (the rare route on this chain) and R3 (noise) stay. |
| **B** | A scoped ladder for MediaMTX failures on **the two named chains**: a dedicated exception for `RtspGatewayUnavailable` only, `ScheduleRetry`, and a durable inbox for both message types. Spec 389's guard test gets a declared edit to admit the one new policy. Design in plan §7. | R2 on the registration chain, and R3. Safe for ordering (§3). | The owner chooses the ladder: mirror spec 328's values, or a value sized to MediaMTX. The ADR-0088 amendment is written by a human or explicitly waived. A pin for the durable-inbox wiring, which no test has today, Identity's included. |
| **B'** | B on **all three** camera chains. | Adds the `CameraRetiredV1` chain's MediaMTX failure, the common route to R2, which #3314 does not name. | The same prerequisites as B. `RetireStreamFailurePolicy`'s chain gains a second rule. |
| **C** | Also retry failures before the save (R1). | R1. | **Not until #3434 is decided** (§3). Listed so it is not rediscovered. |

**Recommendation: A.** The scenario the issue names no longer leaves a camera dark. A ladder would be slower than the sweep at the
one thing both do. What a ladder adds over A (R2 on a rare route, and R3) is better decided together with the Retired chain (B') or
#3329's converge pass. And B crosses an ADR trigger that this repository recorded so it would not be crossed silently.

## 5. User stories (drafted for A)

### US1 (P1): A camera registered or re-addressed during a MediaMTX outage converges without a replay, and a later redelivery cannot undo a retire or a re-address

As an **operator**: MediaMTX is unreachable while a camera is registered or re-addressed. I want the camera's stream back at its
latest address once MediaMTX answers, without anyone replaying a dead letter or restarting a service. If the camera was retired or
re-addressed in the meantime, a redelivered registration must neither revive it nor put the old address back.

**Why P1:** it is the issue's own scenario. It is the only story; #3434 carries the other half.

**Independent test (phase 5, plan §6):**
1. On a booted dev stack with the sweep at its production 10 s, stop `mediamtx`.
2. Register a camera. Its registration is dead-lettered on the first attempt.
3. Start `mediamtx`.
4. Within one sweep interval, the sweep logs the re-add and MediaMTX reports the path with the persisted source. Nothing was
   replayed, and stream-distribution did not restart.
5. A variant re-addresses a second camera during the outage, and its path comes back at the new address.

```gherkin
Feature: A registration that met a MediaMTX outage converges without a replay

  Background:
    Given StreamDistribution is running with the sweep at its production interval of 10 s
    And the CameraRegisteredV1 and CameraAddressChangedV1 chains have no failure rule of their own

  Scenario: Happy path. Registered while MediaMTX is unreachable
    Given MediaMTX does not answer its control API
    When CameraRegisteredV1 for camera C at "rtsp://10.0.5.1/h264" is handled
    Then the handler throws
    And C's stream row is committed as Provisioning with source "rtsp://10.0.5.1/h264"
    And the message is moved to the error queue on its first attempt
    When MediaMTX answers again
    Then within one sweep interval the path cam-C is added with "rtsp://10.0.5.1/h264"
    And no message was replayed and StreamDistribution did not restart

  Scenario: Conflict. Re-addressed during the outage, then the registration is redelivered
    Given C's registration failed on MediaMTX and C's row holds "rtsp://10.0.5.1/h264"
    And CameraAddressChangedV1 then moved C to "rtsp://10.0.5.2/h264" while MediaMTX was still unreachable
    When the registration is redelivered and MediaMTX answers
    Then the path is added with "rtsp://10.0.5.2/h264", which is the row's source and not the registered one

  Scenario: Conflict. Retired during the outage, then the registration is redelivered
    Given C's registration failed on MediaMTX and C's row exists
    And CameraRetiredV1 then retired C
    When the registration is redelivered and MediaMTX answers
    Then no path is added for C
    And a leftover path for C, if any, is removed

  Scenario: Bad request. A refused address is still dead-lettered on its first attempt (unchanged, spec 389)
    Given CameraRegisteredV1 carries an address StreamSourceUrl refuses
    When it is handled
    Then the handler throws, writes no row, calls no gateway, and the message is moved to the error queue on its first attempt

  Scenario: Out of scope. No stream row exists when the later event arrives
    Given C's retire is handled before any row exists for C
    Then it is acknowledged as a no-op, unchanged
    And what a later registration then does belongs to #3434
```

**Auth: N/A at this boundary.** These are RabbitMQ subscribers, not endpoints. No scope, fab check or caller identity is added or
removed. WHEP authorize and the control-API hook are untouched (ADR-0161, ADR-0171). R2's admission of a retired stream's path is
recorded in §2, not changed here.

## 6. Functional requirements (A)

- **FR-001** No production change. Both chains keep Wolverine's default, a dead letter on the first attempt, and
  `RetireStreamFailurePolicy` keeps its one rule. The pins of both stay green and are **not modified**:
  `CameraEventFailurePolicyCharacterisationTests` (3 methods) and `RetireStreamFailurePolicyTests` (5 methods, 6 cases).
- **FR-002 (CH1)** A registration that failed on MediaMTX and is redelivered after the camera's address changed re-adds the path at
  the row's (changed) source. It runs through the real integration-event handlers and command handlers.
- **FR-003 (CH2)** A registration that failed on MediaMTX and is redelivered after the camera was retired by the real retire handler
  adds no path.
- **FR-004** Phase 5 observes the composition on a booted stack: the handler fails, the row is live, and the sweep re-adds the path.
  The composition cannot be a CI test: the integration lane parks the sweep (`IntegrationLaneOverrides.cs:87-101`), and CI cannot
  stop a resource (`ProvisionedStreamSurvivesGatewayOutageTests` remarks).
- **FR-005** #3314's half 2 and R1 are carried by #3434. The PR closes #3314 and links #3434.

## 7. Out of scope

- Half 2 and R1: #3434.
- R2 on the `CameraRetiredV1` chain: Q1 option B', or #3329.
- #3329's converge pass. The sweep's interval. Any change to WHEP authorize.

## 8. Locked choices

.NET 10. xUnit, Shouldly and hand-written fakes (ADR-0052), reusing `InMemoryStreamRepository`, `FakeRtspGateway` and `FixedClock`
from `tests/StreamDistribution.Application.Tests/Fakes`. No new integration test and no shard line, because the Aspire fixture
cannot observe a parked sweep (FR-004). Wolverine's default failure handling stays as it is.

## 9. Assumptions

- **[ASSUMPTION]** "Briefly down" in the issue means unreachable for longer than the MediaMTX client's resilience budget, about
  30 s (ADR-0143). A shorter blip is absorbed inside the handler, and nothing is dead-lettered.
- **[ASSUMPTION]** #3314 is on Project #13, since the lane took it from there. This session's token lacks `read:project`, so the
  phase-3 board gate was **not re-verified** here.
