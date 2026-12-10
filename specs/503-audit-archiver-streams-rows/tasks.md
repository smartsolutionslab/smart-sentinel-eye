# Tasks: The audit chunk archiver streams rows instead of holding a chunk in memory

**Spec**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Issue**: #3298 (`agent:ready`; the orchestrator owns its Project #13
card). No per-task issues.

**Engineer**: backend-engineer. The test tasks are for the test-writer. The change is confined to AuditObservability Infrastructure.
There is **no** `Shared.Kernel`, `Shared.Contracts`, AppHost, DI, Domain, Application or migration change, so there is no
foundational task and nothing else blocks.

**Phase 4a colour: red (behaviour-changing).** It is not a refactor plus a fix, because there is no behaviour-preserving production
restructuring to split off. T002 is the characterisation step: it re-expresses spec 352's suite without the upload mechanism, and is
observed **green** on unmodified `develop` before any red test exists. T003's R1, R1b, R2, R3 and R4 must be observed **red**, and
their verbatim output is the PR's evidence. A red test arriving green is a phase-4 failure: stop and report, do not adjust it. G1 to
G3 and T004 are guards, expected green before and after.

**Never edited after T002/T003/T004 land**: the three test files and the harness. The engineer may not touch them.
`RetentionRoundtripIntegrationTests.cs` is never edited at all.

**§IV: N/A** (background retention worker).

Format: `[ID] [P?] [Story] Description`.

## Phase 1: Baseline

- [ ] **T001** [US1] On the clean branch, run
      `dotnet test tests/Architecture.Tests --filter "FullyQualifiedName~AuditChunkArchiver"` and record the pass count (10 expected).
      If anything is red, stop and report.

## Phase 2: Tests first (test-writer)

- [ ] **T002** [US1] Characterisation, observed green on `develop`.
  - Extract the harness from `tests/Architecture.Tests/Persistence/AuditChunkArchiverCharacterisationTests.cs` into
    `AuditChunkArchiverHarness.cs`, made mechanism-neutral as in plan "Step 1". That covers the shared `FakeBlobState`, a
    `BlobClient` fake and a `BlockBlobClient` fake on the exact SDK overloads the plan lists, the `GetBlockBlobClientCore` override,
    the `Stage`/`Commit` log, `Committed*`, `Pieces`, the materialization interceptor with throw-on-k, the `Tracked` hook, and
    `StorageCalls()`.
  - Re-express the ten existing tests per the plan's mapping table. No test is dropped and no asserted value changes.
  - Run on unmodified `develop`, expecting all green, and capture the **verbatim** output.
  - Commit `test(audit): …`. The commit must build on its own.
  - Depends on T001.
- [ ] **T003** [US1] Red tests and guards in `tests/Architecture.Tests/Persistence/AuditChunkArchiverStreamingTests.cs`.
  - Write R1, R1b, R2, R3, R4 and G1, G2, G3 exactly as the plan's two tables describe, with the plan's "large chunk" fixture
    (fixed-seed hex, one shared payload string).
  - Run on `develop` and capture the **verbatim** output.
  - Each R test must be red **for the reason the plan states**. Quote the reason against each failure.
  - G1 to G3 must be green.
  - Commit `test(audit): … (red until the archiver streams)`. The commit builds, and the suite stays red until T006.
  - Depends on T002.
- [ ] **T004** [P] [US1] Integration guard `tests/Integration.Tests/AuditObservability/ArchivedChunkBlobIntegrationTests.cs`, written
      as described in plan "Integration guard".
  - Seed at about −300 days. Poll on a condition with a deadline. Download through the `blobs` connection string. Assert the
    content type, `MD5(bytes) == ContentHash`, hex equal to the announced `ContentMd5`, and the seeded ids present. **Do not** assert
    order.
  - Run it against `develop` if Docker is available, expecting green. Otherwise record that it is first observed in the PR's CI.
  - Commit `test(audit): …`.
  - Depends on T001. It touches only its own file, so it is parallel with T002/T003.

## Phase 3: Fix (backend-engineer; receives T002 and T003 output as its brief and may not edit T002–T004)

- [ ] **T005** [US1] New `src/AuditObservability/Infrastructure/Archive/HashingBlockSink.cs`, as plan "The sink" describes.
  - `internal sealed`, with `HashOnly()` and `StagingTo(BlockBlobClient)`.
  - `BlockSizeBytes = 4 MiB`, MD5 through `IncrementalHash`, and MD5 transfer validation per staged block.
  - A 64-character index-derived block identifier.
  - `CompleteAsync` stages the tail and returns the MD5. Sync `Write` throws, and flush does nothing.
  - `Ensure.That` guards. No `_` fields.
  - Depends on T003.
- [ ] **T006** [US1] Rewrite `AzureBlobAuditChunkArchiver.ArchiveChunkAsync` and its helpers per plan "Flow" and "The query".
  - Get the client with `GetBlockBlobClient`, then probe first.
  - When a hashed blob exists, run the hash-only pass and compare.
  - Otherwise run one staging pass, then `CommitBlockListAsync` with content type and `ContentHash`.
  - The query is `AsNoTracking` with `OrderBy(OccurredAt).ThenBy(Id)` and `AsAsyncEnumerable`, plus the ADR-0154 why-comment.
  - `TryGetContentHashAsync(BlobBaseClient, …)`.
  - Remove `MemoryStream`, `UploadPayloadAsync` and the list-based writer.
  - Log texts, `BlobAuditRow`, serializer defaults and the object key are unchanged.
  - Trim the class `<summary>` to a why plus ADR pointers.
  - Keep methods at 30 lines or fewer where practical (ADR-0084, advisory).
  - Depends on T005.
- [ ] **T007** [US1] Run the archiver suite.
  - T002's tests must be green **unmodified**, and T003's R and G tests green.
  - Then run the plan's counterfactuals: commit in a `finally` turns G2 red, stage-then-skip turns G1 red, an unconditional hash pass
    turns G3 red, and no `AsNoTracking` turns R2 red. Revert each and re-run green.
  - Record all outputs for the PR.
  - Depends on T006.
- [ ] **T008** [P] [US1] `docs/runbooks/audit-observability.md`, §"Retention sweep fails on a single chunk": replace "the upload's
      content hash didn't match the local MD5" with the staged-block MD5 rejection, and add one line saying a failed archive leaves
      uncommitted blocks the service discards. It is a separate file, so it can run in parallel with T005–T007.
- [ ] **T009** [US1] Release build of the Infrastructure, `Architecture.Tests` and `Integration.Tests` projects (warnings as errors),
      and `dotnet format --verify-no-changes` on the same projects. Everything must be clean. Commit `fix(audit): …`, building on its
      own. Depends on T007 and T008.

## Phase 4: Verify

- [ ] **T010** [US1] Write the verification note on the PR.
  - The CI run id with `RetentionRoundtripIntegrationTests` and `ArchivedChunkBlobIntegrationTests` green (SC-003).
  - The SC-004 plan check over a compressed chunk if a local stack is available, otherwise "not observed" with the risk left open. If
    ascending needs a full sort and descending does not, switch both keys to descending (R3 accepts either) and re-run T007.
  - Depends on T009 and the PR.

## Dependencies

T001 → T002 → T003 → T005 → T006 → T007 → T009 → (PR) → T010. T004 can run any time after T001, and T008 any time before T009. There
is no foundational or shared work, so beyond those two `[P]` tasks there is nothing to fan out.
