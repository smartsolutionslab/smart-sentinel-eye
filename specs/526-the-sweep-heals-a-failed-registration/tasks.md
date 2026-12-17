# Tasks 526: A camera registered during a MediaMTX outage is healed by the sweep, not by a retry

**Spec**: [spec.md](spec.md) · **Plan**: [plan.md](plan.md) · **Issue**: #3314 (half 2: #3434)

**Status: Q0 answered 2026-12-17: A.** *Before the answer:* every task below waited on **Q0**. The tasks are drafted for answer **A**. If the answer is B or B', plan §7 is
the design. T001 to T004 stand, and the T1xx sketch at the end follows T004.

**Colour (ADR-0144, declared at phase 3): characterisation, observed green.** A changes no production code. Every test here must be
green on the unchanged tree and must stay unmodified. Under B, the new failure rule is **red**.

**Board gate:** #3314 must be on Project #13. This session's token lacks `read:project`, so the orchestrator verifies it. #3434 is
unlabelled and needs a decision, like #3431.

Format: `[ID] [P?] [Story] Description`, followed by role, files, gate and dependencies. `[P]` means the task owns disjoint files
and may run in parallel (ADR-0109).

## Gate

- [x] **Q0** — *(answered 2026-12-17: **A**; recorded on #3314)* Owner answers spec §4 Q1 (A / B / B'), and, for B or B', the ladder values and the ADR-0088 amendment, written or waived.
  - Role: orchestrator. Comment on #3314 and apply `agent:blocked`.
  - Files: none.
  - Gate: the answer is recorded on #3314.
  - Depends on: nothing.

## Phase 4a: characterisation (test-writer)

- [x] **T001 [US1]** Capture the **unchanged pins** green on the untouched tree, **before** writing anything:
  - `CameraEventFailurePolicyCharacterisationTests` (3 methods) and `RetireStreamFailurePolicyTests` (5 methods, 6 cases);
  - `MediaMtxMissingPathReadd*` (3 classes);
  - `ProvisionStreamCommandHandlerTests` and `CameraRegisteredIntegrationEventHandlerTests`.

  The commands are in plan §3.
  - Role: test-writer.
  - Files: none (run only).
  - Gate: all green. The verbatim summary lines are kept for the PR body.
  - Depends on: Q0.
- [x] **T002 [US1]** Write **CH1** and **CH2** as plan §3 specifies.
  - Role: test-writer.
  - File: `tests/StreamDistribution.Application.Tests/EventHandlers/CameraRegistrationRedeliveryCharacterisationTests.cs` (new).
  - Use the real integration-event and command handlers for registered, address-changed and retired.
  - Use the existing `InMemoryStreamRepository`, `FakeRtspGateway` and `FixedClock`. Add no new fake and edit no existing one.
  - No comment retells the spec. A `<summary>` of at most two lines says why the file exists.
  - Gate: both tests are **observed green** on the unchanged tree, in 3 consecutive runs. The verbatim output is kept. If either is
    red, **stop and report**: an invariant in plan §1 does not hold. Do not adjust the test.
  - Depends on: T001.
- [x] **T003 [US1]** Run the **counterfactuals M1 to M4** of plan §3.
  - Role: test-writer.
  - Files: scratch edits to `src/StreamDistribution/Application/Commands/Handlers/ProvisionStreamCommandHandler.cs` (M1 to M3) and
    `src/StreamDistribution/Infrastructure/RetireStreamFailurePolicy.cs` (M4). Each is reverted after its run and **never committed**.
  - Gate:
    - M1 turns CH1 red; M2 turns CH2 red; M3 turns both red; M4 turns `CameraEventFailurePolicyCharacterisationTests` red.
    - Every failure is an assertion failure, not a compile error, and each is quoted verbatim.
    - `git status` is clean afterwards, and T001's and T002's suites are green again.
  - Depends on: T002.
- [x] **T004 [US1]** Commit the test file: `test(stream-distribution): pin that a redelivered registration follows a later retire or re-address`.
  - Role: test-writer.
  - File: the test file from T002, staged by path.
  - Gate: the Release build has no new warnings, and the T002 and T001 filters are green.
  - Depends on: T003.

## Phase 4b

- **N/A under A.** There is no production change. The PR body says `Phase 4b: skipped — no production change (spec 526 A)`.

## Phase 5: verify (orchestrator, `/verify`)

- [x] **T005 [US1]** Run plan §6 on a dev stack under the lane's stack lock: stop `mediamtx`, register C1 and re-address C2, start
  `mediamtx`, and observe both paths re-added by the sweep.
  - Role: orchestrator or verifier.
  - File: `specs/526-the-sweep-heals-a-failed-registration/verification.md` (new).
  - Gate, all observed:
    - each path is re-added within one interval plus one pass of `t0`, with its persisted source (C2 at its **new** address);
    - both registrations were dead-lettered on their first attempt;
    - the dead letters are still unconsumed;
    - stream-distribution did not restart;
    - `t_reg`, `t0`, `t1` and `t1 − t0` are recorded, with the verbatim log lines.
  - Depends on: T004.

## Phase 6: review

- [x] **T006 [P] [US1]** Review the test file against plan §5. *(done 2026-12-17. Backend review: approve, no blockers. BR-1: the M4/§8 claims were corrected, and the guard strengthening went to #3468. BR-2: added **CH3**, the retire commits before it removes, with M5 and M6 red. BR-3: R4 recorded, routed to #3329. BR-4: hanging-MediaMTX caveat added in plan §6/§7 and on #3434. BR-5 to BR-7 fixed, with CH1/CH2 and M1–M3 re-observed. BR-9 fixed. `/code-review`: CH3 and CH1 now read the state as committed (`OnSave`), with M6/M7 red. Record: `_lane/review_3314.md`.)*
  - Role: backend-reviewer, then `/code-review`.
  - Files: the test file (read-only).
  - Gate: every finding is resolved or accepted in writing.
  - Depends on: T004. Parallel with T005, since the two touch disjoint files.

## Phase 7: PR (orchestrator)

- [ ] **T007** Open a PR to `develop` (`--base develop`). The body:
  - quotes T001 and T002 green and T003's four red counterfactuals verbatim;
  - links `verification.md`;
  - states `Phase 4b: skipped`;
  - `Closes #3314`, and links #3434 for half 2 and R1.
  - Role: orchestrator.
  - Files: none.
  - Gate: CI is green.
  - Depends on: T005 and T006.

## Dependencies

```
Q0 → T001 → T002 → T003 → T004 ─┬→ T005 ─┬→ T007
                                └→ T006 ─┘
```

There is no foundational task: no Shared.Kernel, Shared.Contracts or AppHost change. Fan-out is limited to T005 ∥ T006.

## If Q0 = B or B' (sketch; follows T004, and T001 to T004 stand)

Order: seam, then red, then green, then the declared edit. Plan §7 holds the design.

- **T101** Add the seam. Add `StreamGatewayUnavailableException` (C1) and an empty `CameraEventGatewayFailurePolicy` with its
  registration method (C3/C4 shell), so that the red tests compile.
  - Role: test-writer.
  - Files: the two new `src` files.
- **T102** Write the red tests. Policy facts 1 to 3 of plan §7 go in a new
  `tests/StreamDistribution.Infrastructure.Tests/CameraEventGatewayFailurePolicyTests.cs`. Handler fact 4 goes in the two existing
  handler test files. The durable-inbox pin is fact 5. All must be observed red by assertion.
  - Role: test-writer.
- **T103** Implement C2, C3 and C4 with the owner's ladder.
  - Role: backend-engineer.
  - Files: the three handlers (two for B), the policy, and the module.
  - Gate: T102 is green, and CH1, CH2 and the T001 pins are green **unmodified**.
- **T104** Make the declared edit C5 to the source scan, and quote the before and after in the PR.
  - Role: backend-engineer.
- **T105** Extend phase 5: during the outage, the dead-letter queue stays empty for C1 and C2, and the first scheduled retry is
  logged at the ladder's first step.
  - Role: verifier.
