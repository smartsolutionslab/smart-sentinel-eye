# Tasks: The audit chunk archiver streams rows instead of holding a chunk in memory

**Spec**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Issue**: #3298 (`agent:ready`; the orchestrator owns its Project #13
card). No per-task issues.

**Engineer**: backend-engineer. The test tasks are for the test-writer. The change is confined to AuditObservability Infrastructure.
There is **no** `Shared.Kernel`, `Shared.Contracts`, AppHost, DI, Domain, Application or migration change, so there is no
foundational task and nothing else blocks.

**Phase 4a colour: red (behaviour-changing), in both rounds.** It is not a refactor plus a fix, because there is no
behaviour-preserving production restructuring to split off. A red test arriving green is a phase-4 failure: stop and report, do not
adjust it. The guards are expected green before and after.

**§IV: N/A** (background retention worker).

Format: `[ID] [P?] [Story] Description`.

## Round 1 (landed)

T001–T009 landed as `6ca51163` (T002), `b2fbc3db` (T003), `3840dd13` (T004) and `04df8b95` (T005–T009). T010 is superseded by T018.

**Never edited after they landed**: `AuditChunkArchiverCharacterisationTests.cs` and `RetentionRoundtripIntegrationTests.cs`, ever.
`AuditChunkArchiverStreamingTests.cs` and the harness are edited **only** by the test-writer in T011/T012, and only as those tasks state.

### Phase 1: Baseline

- [x] **T001** [US1] On the clean branch, run
      `dotnet test tests/Architecture.Tests --filter "FullyQualifiedName~AuditChunkArchiver"` and record the pass count (10 expected).
      If anything is red, stop and report.

### Phase 2: Tests first (test-writer)

- [x] **T002** [US1] Characterisation, observed green on `develop`.
  - Extract the harness from `tests/Architecture.Tests/Persistence/AuditChunkArchiverCharacterisationTests.cs` into
    `AuditChunkArchiverHarness.cs`, made mechanism-neutral as in plan "Round 1, step 1". That covers the shared `FakeBlobState`, a
    `BlobClient` fake and a `BlockBlobClient` fake on the exact SDK overloads the plan lists, the `GetBlockBlobClientCore` override,
    the `Stage`/`Commit` log, `Committed*`, `Pieces`, the materialization interceptor with throw-on-k, the `Tracked` hook, and
    `StorageCalls()`.
  - Re-express the ten existing tests per the plan's mapping table. No test is dropped and no asserted value changes.
  - Run on unmodified `develop`, expecting all green, and capture the **verbatim** output.
  - Commit `test(audit): …`. The commit must build on its own.
  - Depends on T001.
- [x] **T003** [US1] Red tests and guards in `tests/Architecture.Tests/Persistence/AuditChunkArchiverStreamingTests.cs`.
  - Write R1, R1b, R2, R3, R4 and G1, G2, G3 exactly as the plan's two tables describe, with the plan's "large chunk" fixture
    (fixed-seed hex, one shared payload string).
  - Run on `develop` and capture the **verbatim** output.
  - Each R test must be red **for the reason the plan states**. Quote the reason against each failure.
  - G1 to G3 must be green.
  - Commit `test(audit): … (red until the archiver streams)`. The commit builds, and the suite stays red until T006.
  - Depends on T002.
- [x] **T004** [P] [US1] Integration guard `tests/Integration.Tests/AuditObservability/ArchivedChunkBlobIntegrationTests.cs`, written
      as described in plan "Integration guard".
  - Seed at about −300 days. Poll on a condition with a deadline. Download through the `blobs` connection string. Assert the
    content type, `MD5(bytes) == ContentHash`, hex equal to the announced `ContentMd5`, and the seeded ids present. **Do not** assert
    order.
  - Run it against `develop` if Docker is available, expecting green. Otherwise record that it is first observed in the PR's CI.
  - Commit `test(audit): …`.
  - Depends on T001. It touches only its own file, so it is parallel with T002/T003.

### Phase 3: Fix (backend-engineer)

- [x] **T005** [US1] New `src/AuditObservability/Infrastructure/Archive/HashingBlockSink.cs`.
- [x] **T006** [US1] Rewrite `AzureBlobAuditChunkArchiver.ArchiveChunkAsync` and its helpers.
- [x] **T007** [US1] Archiver suite green, plus the round-1 counterfactuals.
- [x] **T008** [P] [US1] `docs/runbooks/audit-observability.md`: the staged-block MD5 wording.
- [x] **T009** [US1] Release build, `dotnet format`, and the commit `fix(audit): …` (`04df8b95`).

### Phase 4: Verify

- [x] **T010** [US1] Superseded by T018. Phase 5 round 1 ran on `04df8b95` and found the blocking sort that round 2 removes (spec,
      "Phase 5, round 1").

## Round 2 (after phase 5 and the backend review of `04df8b95`)

**What changed and why**: plan "Revision". In brief:

- The read drops `ORDER BY` (decision a, FR-002).
- Block identifiers gain a per-attempt random prefix (review finding 1, FR-003).
- The sink gains a faulted state (finding 2, FR-008).
- The sink refuses writes once completed or disposed (FR-008).
- The long-held snapshot is declared (finding 3, plan Risks 1).

**The red reference is `04df8b95`**, not `develop`. R3's assertion flips because FR-002 flipped. That is a spec revision with its own
red observation, and not a weakened gate. The withdrawn R3 is deleted, not skipped.

### Phase 5: Tests first (test-writer)

- [ ] **T011** [US1] Extend `tests/Architecture.Tests/Persistence/AuditChunkArchiverHarness.cs`, **additive only**.
  - Add `FakeBlobState.StagedBlockIdentifiers`: every `blockId` passed to `StageBlockAsync`, in call order, recorded before the
    failure check.
  - Add a failure option under which the first `Stage` throws one exception and every later `Stage` throws another. Name it, and
    `StageFailsWith` keeps its current meaning.
  - No existing member's behaviour changes. Prove it:
    `git diff --exit-code 04df8b95 -- tests/Architecture.Tests/Persistence/AuditChunkArchiverCharacterisationTests.cs` must be
    empty.
  - `dotnet test tests/Architecture.Tests --filter "FullyQualifiedName~AuditChunkArchiver"` stays at 18 passed on `04df8b95`.
  - Commit `test(audit): …`, building on its own. Depends on nothing.
- [ ] **T012** [US1] Round-2 red tests. Run each on `04df8b95` and capture the **verbatim** output.
  - **Edits to `AuditChunkArchiverStreamingTests.cs`:**
    - **Delete** `The_rows_are_read_ordered_by_occurred_at_then_audit_identifier`.
    - **Add R3** `The_chunk_is_read_with_no_order_by_so_the_first_row_needs_no_sort`. Two-row chunk: `harness.Rows.CommandText`
      does not contain `ORDER BY`. **Red** because the query ends `ORDER BY a.occurred_at, a.audit_id`.
    - **Add R5** `Two_attempts_on_one_object_key_never_stage_the_same_block_identifier`. Large chunk, no blob, archived twice on one
      harness, split `StagedBlockIdentifiers` at the first attempt's count. Assert the two sets are disjoint and every identifier
      has one length. **Red** because identifiers derive from the index alone, so attempt 2 restages attempt 1's identifiers.
    - **Add R6** `A_block_that_fails_to_stage_is_not_staged_again_and_its_own_exception_propagates`. Large chunk, no blob. The first
      `Stage` throws one `OperationCanceledException` instance, and later ones throw `RequestFailedException(500)`. Assert:
      - the propagated exception is that same OCE instance (`ShouldBeSameAs`);
      - there is exactly one `Stage` entry;
      - there is no `Commit`;
      - there is no success log.

      **Red** because gzip's dispose re-stages the full buffer, and the second `Stage`'s `RequestFailedException` replaces the OCE.
  - **New `tests/Architecture.Tests/Persistence/HashingBlockSinkTests.cs`:**
    - **S1** `A_completed_sink_reports_it_cannot_write_and_rejects_a_write`. On a `HashOnly()` sink, write one byte, then
      `CompleteAsync`. Then `CanWrite` is false, and `WriteAsync` throws `NotSupportedException`. **Red** because `CanWrite` is
      hard-coded true.
    - **S2** `A_disposed_sink_reports_it_cannot_write_and_rejects_a_write`. Dispose a `HashOnly()` sink. Then `CanWrite` is false,
      and `WriteAsync` throws `ObjectDisposedException`. Assert `CanWrite` **first**: the write already throws, by accident, from the
      disposed `IncrementalHash`. **Red** on `CanWrite`.
  - **Same commit:** add `InternalsVisibleTo` `SmartSentinelEye.Architecture.Tests` to
    `src/AuditObservability/Infrastructure/SmartSentinelEye.AuditObservability.Infrastructure.csproj`, in the `AssemblyAttribute`
    item form of `SmartSentinelEye.AuditObservability.Application.csproj:33`. S1 and S2 do not compile without it. It is build
    plumbing, with no behaviour.
  - **Must stay green:** R1, R1b, R2, R4, G1–G3, and all ten characterisation tests. Quote each R/S failure against its stated
    reason. An R/S test arriving green, or red for another reason, means stop and report.
  - Commit `test(audit): … (red until the archiver reads unordered and the sink guards its state)`. It builds, and the suite stays
    red until T016.
  - Depends on T011.

### Phase 6: Fix (backend-engineer; receives T012's output as its brief and may not edit any test file, the harness, or the csproj attribute)

- [ ] **T013** [US1] `src/AuditObservability/Infrastructure/Archive/HashingBlockSink.cs`, per plan "The sink".
  - **Block identifier**: 48 raw bytes, made of 16 bytes from `RandomNumberGenerator.Fill` drawn once per sink, then the index as
    `Int64` little-endian, then zeros. Base64 to 64 characters. The prefix is a field set in the constructor of a staging sink.
  - **Faulted**: when `StageBlockAsync` throws, set the flag before the exception leaves. While faulted, `WriteAsync` returns at once,
    with no hash and no stage, and does not throw. `CanWrite` stays **true** (plan: a throwing faulted sink re-creates the bug).
  - **Completed**: after `CompleteAsync` returns, `CanWrite` is false and `WriteAsync` throws `NotSupportedException`.
  - **Disposed**: `CanWrite` is false and `WriteAsync` throws `ObjectDisposedException` (`ObjectDisposedException.ThrowIf`).
  - Check order at the top of `WriteAsync`: disposed, then completed, then faulted.
  - Wrapped signatures and calls put one parameter per line.
  - Depends on T012.
- [ ] **T014** [US1] `src/AuditObservability/Infrastructure/Archive/AzureBlobAuditChunkArchiver.cs`.
  - Remove `.OrderBy(auditEvent => auditEvent.OccurredAt)` and `.ThenBy(auditEvent => auditEvent.Id)`.
  - Replace `StreamWriter writer = new(gz, leaveOpen: true)` and its manual-flush arrangement with
    `await using StreamWriter writer = new(gz, leaveOpen: true);`.
  - **Delete** the comment "The writer is flushed, not disposed: StreamWriter disposes synchronously, which the sink forbids". It is
    wrong.
  - The why-comment at the query names `PostgresTelemetry`, for example
    `// PostgresTelemetry disables retry for every context; a retrying strategy would make EF buffer this whole query.`
  - One parameter per line wherever a signature or call wraps: the `ArchiveChunkAsync` and `WriteChunkAsync` signatures, and any
    `ChunkArchiveResult` construction that does not fit on one line.
  - Nothing else changes: probe order, log texts, `BlobAuditRow`, serializer defaults, the object key, and the #1808 comment.
  - Depends on T013.
- [ ] **T015** [P] [US1] `docs/runbooks/audit-observability.md`.
  - In §"Retention sweep fails on a single chunk", rewrap the paragraph to the section's existing width; line 222 overruns it today.
  - Reword the leftover-blocks clause: "a failed archive leaves uncommitted blocks behind; Azure discards them at the next commit
    to that blob, or after seven days".
  - Soften "archiver is idempotent (existing-blob content-hash match short-circuits)". The match usually short-circuits. If the
    scan returned rows in another order, the chunk is uploaded once more, which is harmless.
  - Add one failure mode for plan Risk 1, "Vacuum held back or a migration waiting while an archive runs":
    - **diagnose** in `pg_stat_activity`: the archiver's `SELECT … FROM audit_events`, `state = active`,
      `wait_event = ClientWrite`, an old `xact_start`;
    - **cause**: one statement holds its snapshot and `AccessShareLock` for the whole read and upload;
    - **remedy**: `pg_cancel_backend(<pid>)`. Nothing commits, and the next sweep retries the chunk.
  - It is a separate file, so it can run in parallel with T013/T014.
- [ ] **T016** [US1] Run
      `dotnet test tests/Architecture.Tests --filter "FullyQualifiedName~AuditChunkArchiver|FullyQualifiedName~HashingBlockSink|FullyQualifiedName~ExecutionStrategyCharacterisation"`.
  - All green. T012's tests are unmodified. The characterisation file is byte-identical to `04df8b95`.
  - Then run the round-2 counterfactuals from the plan, reverting each and re-running green:
    - restored `OrderBy`/`ThenBy` turns R3 red;
    - index-only identifiers turn R5 red;
    - no faulted flag turns R6 red;
    - a faulted sink that throws turns R6 red;
    - `CanWrite => true` turns S1 and S2 red.
  - Record every output for the PR.
  - Depends on T014.
- [ ] **T017** [US1] Release build of the Infrastructure, `Architecture.Tests` and `Integration.Tests` projects (warnings as errors),
      and `dotnet format --verify-no-changes` on the same projects.
  - Everything must be clean.
  - Commit `fix(audit): …`, building on its own.
  - Depends on T015 and T016.

### Phase 7: Verify

- [ ] **T018** [US1] Verification note on the PR, per plan "Verification".
  - **SC-003**: the CI run id, with `RetentionRoundtripIntegrationTests` and `ArchivedChunkBlobIntegrationTests` green.
  - **SC-004**: `EXPLAIN (ANALYZE, BUFFERS)` of the query as EF renders it, over a compressed chunk. Record that it has no `Sort`
    node, and its first-row time.
  - **SC-005**: whether re-runs on that chunk reported `AlreadyArchived` (ETag unchanged), and whether the plan had a `Gather`.
  - If SC-005 shows a mismatch, file the `compress_orderby` follow-up (plan "Read order: decision", option c) and link it.
  - Depends on T017 and the PR.

## Dependencies

Round 1 is landed.

Round 2: T011 → T012 → T013 → T014 → T016 → T017 → (PR) → T018. T015 can run any time before T017.

Every round-2 test task edits the streaming test file or the harness, and every fix task edits the sink or the archiver, so only the
runbook (T015) runs in parallel. There is no foundational work to fan out.
