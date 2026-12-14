# Tasks: Value-request dedup rows expire after seven days

**Spec**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Issue**: #3318. No per-task issues (CLAUDE.md, Phase-3 row). The
board gate (#3318 on Project #13) rests on the orchestrator's selection from the board. It was not re-read here, because this agent's
token lacks `read:project`.

**Engineer**: backend, SystemVariables Infrastructure only. No contract, AppHost, migration, frontend or e2e change.

**Phase 4a colour: red (behaviour-changing).**
- T007 must show R1, R2, R3 and R4 failing on the shell for the reasons in plan *Tests*, quoted verbatim in the PR. A red test that
  arrives green is a phase-4 failure: stop and report it, and do not adjust it.
- G1 is a guard and is expected green both before and after. Its ability to fail is shown by mutant M1 at T012.

**Declared edit to an existing assertion**: `SystemVariablesRegistrationCharacterisationTests.ExpectedRegistrations` gains exactly one line
(R4, T006). This is the registration being added, so it is not a weakened gate. No other existing assertion changes.

**Never touched**:
- `src/SystemVariables/Application/**`, including `IVariableValueRequestDedupStore.cs` and `SystemVariableValueRequestedV1Handler.cs`.
- The SQL in `VariableValueRequestDedupStore.cs` (only its comment at `:14-15` changes; #3315 edits the rest).
- Every migration, `src/Shared.Contracts/**`, `src/ServiceDefaults/**` and `src/LayoutComposition/**`.

**Must pass unmodified**: `VariableValueRequestDedupStoreIntegrationTests`, `SystemVariableValueRequestedV1HandlerTests`,
`ValueRequestRefusalOrderCharacterisationTests`, `IdempotencyReservationSweepRegistrationTests`, and every other existing test.

**§IV**: Event → overlay state, through the shared table only. No code on the path changes (plan, *§IV*).

**Parallelism**: one context and no foundational work. Nothing fans out across agents. Inside phase 4a, T003–T006 own disjoint files and
are `[P]`. In 4b, T011 is `[P]` with T010.

Format: `[ID] [P?] [Story] Description — role. Depends on …`

## Phase 1: Baseline

- [x] **T001** [US1] Baseline. Work on a clean tree at the branch tip.
  - Run `dotnet build -c Release`.
  - Run `dotnet test tests/SystemVariables.Infrastructure.Tests` and `dotnet test tests/Architecture.Tests`, and record the pass counts.
  - If anything is already red, stop and report it.
  - Role: test-writer. Depends on: none.

## Phase 2: The shell (the one place 4a and 4b interleave, as spec 201's T014)

- [x] **T002** [US1] Create `src/SystemVariables/Infrastructure/Persistence/VariableValueRequestDedupSweepHostedService.cs` with
  **declarations only**:
  - the primary constructor `(IServiceScopeFactory, TimeProvider, ILogger<…>)`;
  - `public const int BatchSize = 1_000;`;
  - `public Task RunOnceAsync(CancellationToken cancellationToken) => Task.CompletedTask;`;
  - an `ExecuteAsync` that returns `Task.CompletedTask`.

  Do not register it, and add no log methods. Gate: `dotnet build -c Release` is clean.
  Role: backend-engineer. Depends on: T001.

## Phase 3: Red first (test-writer; tests only)

- [x] **T003** [P] [US1] Create `tests/Integration.Tests/SystemVariables/VariableValueRequestDedupSweepIntegrationTests.cs`
  (`[Collection(AspireCollection.Name)]`) with R1, R2 and G1 exactly as plan *Tests* specifies.
  - Helpers: `CreateSweepAsync` (mirroring `StaleIdempotencyReservationIntegrationTests.cs:593-607`), `BackdateAsync(fab, name, causing,
    age)`, `CountAsync(fab, name, causing)`, `CountByNameAsync(name)`, and `SeedExpiredAsync(name, count, age)` using `generate_series`.
  - R1 and G1 reserve through `VariableValueRequestDedupStore`. R2 inserts `BatchSize + 1` rows, reading `BatchSize` from the class.
  - Write the 7-day window as a literal in the test.
  - Role: test-writer. Depends on: T002.
- [x] **T004** [P] [US1] Append
  `|FullyQualifiedName~SmartSentinelEye.Integration.Tests.SystemVariables.VariableValueRequestDedupSweepIntegrationTests.` to
  `tests/Integration.Tests/ci-shards/shard-1.filter`. The file stays one line.
  Role: test-writer. Depends on: T001 (the class name is fixed by the plan).
- [x] **T005** [P] [US1] Create `tests/SystemVariables.Infrastructure.Tests/Persistence/VariableValueRequestDedupSweepFailureTests.cs`
  with R3:
  - a `ServiceCollection` whose `SystemVariablesDbContext` uses
    `Host=127.0.0.1;Port=1;Database=unused;Username=unused;Password=unused`;
  - the existing `Fakes/CapturingLogger<T>` and `TimeProvider.System`;
  - `StartAsync`, then a condition wait of about 5 s for a Warning entry with a non-null exception;
  - then assert `ExecuteTask` is not completed, `StopAsync` returns, and there is no entry at Error or above.

  Role: test-writer. Depends on: T002.
- [x] **T006** [P] [US1] In `tests/Architecture.Tests/Persistence/SystemVariablesRegistrationCharacterisationTests.cs`, insert
  `"Singleton IHostedService -> VariableValueRequestDedupSweepHostedService",` into `ExpectedRegistrations` immediately after
  `"Scoped SystemVariableValueRequestedV1Handler -> SystemVariableValueRequestedV1Handler",`. Change nothing else in the file (R4).
  Role: test-writer. Depends on: T001.
- [x] **T007** [US1] Run the red set and capture the **verbatim output**:
  - `dotnet test tests/Architecture.Tests --filter "FullyQualifiedName~SystemVariablesRegistrationCharacterisationTests"`
  - `dotnet test tests/SystemVariables.Infrastructure.Tests`
  - `dotnet test tests/Integration.Tests --filter "FullyQualifiedName~VariableValueRequestDedup"`. This boots the Aspire stack, so take the
    lane's stack lock. The filter also runs the existing `VariableValueRequestDedupStoreIntegrationTests`, which must stay green.

  The expected result is plan *Tests*' "On the shell" column:
  - R1: `should be 0 but was 1`;
  - R2: `should be 0 but was 1001`;
  - R3: no Warning within the deadline;
  - R4: a list mismatch naming the new line;
  - G1 and every pre-existing test green.

  A compile error, or an exception out of `StartAsync`, is not a red. Save the output for the PR body.
  Role: test-writer. Depends on: T003, T004, T005, T006.

## Phase 4: Green (backend-engineer; tests are read-only from here)

- [x] **T008** [US1] `src/SystemVariables/Infrastructure/Log.cs`: add `SweptExpiredValueRequestDedupRows(int count)` at Information and
  `ValueRequestDedupSweepFailed(Exception exception)` at Warning, with the messages in plan §2.
  Role: backend-engineer. Depends on: T007.
- [x] **T009** [US1] Fill in `VariableValueRequestDedupSweepHostedService.cs` per plan §1:
  - the private `Retention` (7 days) and `TickInterval` (1 hour);
  - `DeleteExpiredBatchSql` exactly as the plan gives it;
  - `ExecuteAsync`: a startup pass, then a `PeriodicTimer` on the injected `TimeProvider`, and an outer catch filtered on
    `stoppingToken.IsCancellationRequested`;
  - `RunOnceSafelyAsync` in the two-catch form, with the OCE catch filtered on the pass's token;
  - `RunOnceAsync`: `Ensure.That` guards, one scope, the batch loop until a batch is short, and one Information line when the total is
    non-zero;
  - three comments of one line each (plan §1), with no spec or issue numbers in the source.

  Role: backend-engineer. Depends on: T008.
- [x] **T010** [US1] `SystemVariablesInfrastructureModule.AddValueRequestBridge` (`:131-134`): append
  `.AddHostedService<VariableValueRequestDedupSweepHostedService>()` as the last link of the chain.
  Role: backend-engineer. Depends on: T009.
- [x] **T011** [P] [US1] `VariableValueRequestDedupStore.cs:14-15`: replace the "future 7-day-TTL cleanup worker" sentence with
  `<see cref="VariableValueRequestDedupSweepHostedService"/> ages rows out by <c>seen_at</c>.` Change no other line.
  Role: backend-engineer. Depends on: T009.
- [x] **T012** [US1] Run green and the mutants.
  - Run T007's three commands: everything green, with every pre-existing test unmodified.
  - Then apply each mutant **locally**, run its test, record the output and revert:
    - **M1**: drop `WHERE seen_at < NOW() - {0}` from the subquery → G1 red;
    - **M2**: call `RunOnceAsync` directly in `ExecuteAsync`, bypassing the wrapper → R3 red;
    - **M3**: replace the `do … while` with a single batch → R2 red (`was 1`).
  - Finally run `dotnet build -c Release` (clean) and `dotnet format --verify-no-changes` on the two touched `src` projects and the
    three touched test projects. Confirm `git diff` touches only the files named in T002–T011.

  Role: backend-engineer. Depends on: T010, T011.

## Phase 5: Verify

- [ ] **T013** [US1] Run plan *Verification* steps 1–8 against the booted AppHost, under the lane's stack lock. Write
  `specs/522-dedup-rows-expire-after-seven-days/verification.md` containing:
  - the seeded counts before and after;
  - the logged N;
  - the `EXPLAIN (ANALYZE, BUFFERS)` plan and its time;
  - the fresh row from the rule-driven set.

  Latency: cite the leg as Event → overlay state, shared table only. Claim no leg figure.
  Role: verify. Depends on: T012.

## Phase 6: QA

- [ ] **T014** [US1] `backend-reviewer` over the full diff. Focus:
  - both `OperationCanceledException` catches are filtered on our own token;
  - the SQL compares against `NOW()`, not an application timestamp;
  - the loop terminates when a batch is short;
  - no options class and no configuration key;
  - the registration is inside `AddValueRequestBridge`;
  - R4 is the only edit to an existing test;
  - the store's SQL and the interface are untouched;
  - comments are a one-line why.

  `/security-review` does not apply: no trust boundary, endpoint, token or secret is touched.
  Role: backend-reviewer. Depends on: T013.

## Phase 7: PR

- [ ] **T015** Open the PR with `gh pr create --base develop`. The body carries:
  - the verbatim T007 red output and the T012 mutant outputs;
  - the phase-5 figures;
  - §IV: Event → overlay state, shared table, the `EXPLAIN` figure;
  - `Closes #3318`;
  - the follow-ups for the lane coordinator to file: **F1** (should spec 007's window be at least 14 days? G-replay, a human's
    decision) and **F2** (a comment on #3103: G-3103);
  - notes that #3315's merge surface is one comment line in the store, and that #3334 can fold this sweep in.

  Role: orchestrator. Depends on: T014.
