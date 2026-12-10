# Tasks: A failed retention pass must not stop the audit service

**Spec**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Issue**: #3305. No per-task issues. The board gate (on Project #13) rests
on the orchestrator's selection from the board. It was not re-read here, because this agent's token lacks `read:project`.

**Engineer**: backend (AuditObservability Application layer only). No contract, AppHost, migration, frontend or e2e change.

**Phase 4a colour: red (behaviour-changing).** T004 must show R1, R2 and R3 failing on unfixed code, for the reasons in plan *Tests*,
quoted verbatim in the PR. A red test that arrives green is a phase-4 failure: stop and report it, do not adjust it. G1 and G2 are guards,
expected green both before and after.

**Never touched**: `src/AuditObservability/Infrastructure/Archive/AzureBlobAuditChunkArchiver.cs`, any `HashingBlockSink.cs` and
`docs/runbooks/audit-observability.md` (#3298 is editing them). Also `src/ServiceDefaults/Idempotency/*` and
`src/Identity/**` (out-of-scope siblings), and `src/EventIngestion/**` (#3299). The existing assertions in
`AuditRetentionHostedServiceTests.cs` must pass **unmodified**.

**§IV: N/A.**

Format: `[ID] [P?] [Story] Description`. One story, strictly sequential except for the two disjoint fake files in T002/T003. No
foundational work and nothing to fan out.

## Phase 1: Baseline

- [ ] **T001** [US1] On the branch with a clean tree, run `dotnet test tests/AuditObservability.Application.Tests` and record the pass count.
      If anything is already red, stop and report it.

## Phase 2: Red first (test-writer; writes tests and fakes only)

- [ ] **T002** [P] [US1] Add `tests/AuditObservability.Application.Tests/Fakes/CapturingLogger.cs`, a copy of
      `tests/CameraCatalog.Application.Tests/Fakes/CapturingLogger.cs` (namespace adjusted). Depends on T001.
- [ ] **T003** [P] [US1] In `tests/AuditObservability.Application.Tests/Fakes/FakeAuditChunkArchiver.cs`, extend `FakeAuditChunkInventory`
      with `ListingAttempts`, `FailNextListing` (`Exception?`, thrown **after** `await Task.Yield()`, then cleared), and a
      block-until-cancelled listing mode. Existing members and behaviour stay unchanged. Depends on T001.
- [ ] **T004** [US1] Create `tests/AuditObservability.Application.Tests/Retention/AuditRetentionFailedPassTests.cs` with R1, R2, R3, G1 and
      G2 exactly as plan *Tests* names and specifies. Use the host harness (`Host.CreateEmptyApplicationBuilder`, about 20 ms tick,
      condition waits with a deadline of about 5 s) and a test-local `TransientDatabaseFailure : DbException`. Run the project's tests and
      capture the **verbatim output**: R1, R2 and R3 red for the stated reasons, G1 and G2 green, every pre-existing test green. A
      compile error or an exception out of `StartAsync` is not the red. Depends on T002 and T003.
- [ ] **T005** [US1] Commit the tests alone (`test(audit): …`). The commit builds, and its red is the evidence. Depends on T004.

## Phase 3: Fix (backend-engineer; receives T004's output as its brief and may not edit T002-T004)

- [ ] **T006** [US1] In `src/AuditObservability/Application/Log.cs`, add `RetentionSweepFailed(this ILogger logger, Exception exception)`
      at Error, using the message from plan *Where the change lives*. Depends on T005.
- [ ] **T007** [US1] In `src/AuditObservability/Application/Retention/AuditRetentionHostedService.cs`, add the private `RunOnceSafelyAsync`
      (two-catch form, plan item 2) and call it from both passes in `ExecuteAsync`. Add `when (stoppingToken.IsCancellationRequested)`
      to the outer catch and `when (cancellationToken.IsCancellationRequested)` to `ArchiveAndDropAsync`'s OCE catch, and trim that
      catch's comment to the why that still holds. Comments are a short why only, with no spec, task or issue numbers. Depends on T006.
- [ ] **T008** [US1] Run `dotnet test tests/AuditObservability.Application.Tests`: R1-R3 green, G1-G2 green, every pre-existing test green
      and unmodified. Then the counterfactual (SC-002): delete the wrapper's `when (...)`, confirm R2 goes red, revert, and re-run green.
      Keep both outputs for the PR. Depends on T007.
- [ ] **T009** [US1] `dotnet build -c Release`, clean with no new warnings, and `dotnet format --verify-no-changes` on the two touched
      projects. Commit the fix (`fix(audit): …`), building on its own. No `--no-verify`, no `Co-Authored-By`. Depends on T008.

## Phase 4: Verify

- [ ] **T010** [US1] Phase 5 per plan *Verification*: the unit run, plus the optional end-to-end Postgres-pause procedure if /verify takes
      it. CI's integration job must show `NeutralFabRetentionRowIntegrationTests` and `DropChunkIdentityIntegrationTests` green and
      unmodified. Depends on T009 and the PR.

## Dependencies

T001 → (T002 ∥ T003) → T004 → T005 → T006 → T007 → T008 → T009 → (PR) → T010.
