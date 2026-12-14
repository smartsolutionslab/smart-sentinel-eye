# Tasks: A superseded archive leaves the overlay in the reverse index

**Spec**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Issue**: #3317. No per-task issues.

**Board gate**: not verifiable from this session. `gh project item-list` was refused for a missing `read:project` scope on 2026-12-14,
and `gh issue view 3317 --json projectItems` returns `[]` under the same token. The lane picks only `agent:ready` issues from Project #13
in Todo, which is how #3317 arrived. The orchestrator confirms the card before phase 4
(`gh project item-add 13 --owner smartsolutionslab --url <issue-url>` if it is missing).

**Engineer**: backend, system-variables only. No contract, AppHost, migration, OverlayDesigner, LayoutComposition, frontend, e2e or
integration-shard change.

**Phase 4a colour: red (behaviour-changing).**

- T001 is the declarations seam. It is behaviour-preserving, and its covering tests are the existing suites.
- R1, R2, R3 and H1 must each be observed failing **on an assertion** against T001's commit, with their output quoted verbatim in the PR.
  A red caused by a compile error does not count.
- A red test that arrives green, or a guard (G1-G4, H2, H3) that arrives red, is a stop. Report it to the architect. Do not adjust the
  test.

**Never touched**: `ReverseIndexSeederHostedService.cs`, every file under `src/Shared.Contracts`, `tests/Integration.Tests/ci-shards/*`.
After T001 the engineer edits **no** test file. T001 itself edits existing tests **mechanically only** (rule in T001).

**§IV: leg touched: Event → overlay state** (spec header; plan *Latency*).

Format: `[ID] [P?] [Story] Description`. One story. **T001 is foundational and blocks everything.** T002 and T003 own disjoint files and
may run in parallel. T004-T006 are sequential.

## Phase 1: Foundational declarations (backend-engineer)

- [x] **T001** [US1] *Declarations only, behaviour-preserving.* This lets the red tests compile against the real names and fail on
      behaviour (spec 500 T001 precedent).
  - **Before editing**: run `dotnet test tests/SystemVariables.Application.Tests`, `dotnet test tests/SystemVariables.Infrastructure.Tests`
    and `dotnet test tests/Architecture.Tests`. Record each summary line verbatim. If anything is already red, stop and report.
  - `src/SystemVariables/Application/Resolution/IReverseIndex.cs`: change the two signatures exactly as plan *Where the change lives*
    item 1 gives them. `RemoveOverlay(Guid)` becomes `bool TryRemoveOverlay(Guid overlayIdentifier, int revisionNumber)`. Keep the
    two members' XML docs true of T001's behaviour; T004 writes the contract.
  - `src/SystemVariables/Infrastructure/Resolution/InMemoryReverseIndex.cs`: `UpsertOverlayReferences` takes `revisionNumber` and does
    not use it yet. `TryRemoveOverlay` keeps `RemoveOverlay`'s body unchanged and returns `true`. No new field yet.
  - `OverlayRevisionPublishedV3Handler.cs`: pass the deconstructed `revisionNumber`.
  - `OverlayRevisionArchivedV1Handler.cs`: `var (overlay, revisionNumber, _, _, _) = message;` then
    `reverseIndex.TryRemoveOverlay(overlay, revisionNumber);` and today's `ReverseIndexDroppedOverlay(overlay)`. The result is ignored
    until T004.
  - **Mechanical test edits, and nothing else.**
    - Every existing `UpsertOverlayReferences(x, labels)` becomes `UpsertOverlayReferences(x, 1, labels)`.
    - Every `RemoveOverlay(x)` becomes `TryRemoveOverlay(x, 1)`.
    - The three test doubles take the new signatures:
      - `tests/SystemVariables.Application.Tests/Fakes/InMemoryReverseIndex.cs`: ignores the revision, and `TryRemoveOverlay` returns
        `true` after today's body. Add one sentence to its summary: it ignores the revision because the rule is tested against the
        shipped index.
      - `ListedReverseIndex` in `tests/SystemVariables.Application.Tests/Support/FanOutCharacterisationSupport.cs`.
      - `RecordingReverseIndex` in `tests/SystemVariables.Infrastructure.Tests/Resolution/ReverseIndexSeederBranchCharacterisationTests.cs`.
    - Files with call sites: `InMemoryReverseIndexTests.cs`, `ReverseIndexSeederHostedServiceTests.cs`,
      `OverlayRevisionArchivedV1HandlerTests.cs`, `SystemVariableValueRequestedV1HandlerTests.cs`,
      `VariableArchivedDomainEventHandlerTests.cs`, `VariableValueChangedDomainEventHandlerTests.cs`,
      `VariableValueChangedPreCommitTests.cs`, `GetOverlaySnapshotQueryHandlerTests.cs`,
      `SystemVariablesDtoMappingCharacterisationTests.cs`.
    - Re-find them with
      `grep -rn "UpsertOverlayReferences(\|RemoveOverlay(" tests --include='*.cs'`. **No assertion, expected value, test name or
      arrangement changes.**
  - **Gate**: `dotnet build -c Release` is clean. The three suites report the **same** totals as before, all passing. Quote before and
    after verbatim. `dotnet format --verify-no-changes` on the touched projects.
  - **Commit**: `refactor(system-variables): the reverse index takes the revision its overlay events name`. It must build on its own.

## Phase 2: Red first (test-writer; depends on T001)

- [x] **T002** [P] [US1] Append **R1-R3 and G1-G4** to `tests/SystemVariables.Infrastructure.Tests/Resolution/InMemoryReverseIndexTests.cs`,
      exactly as plan *Tests → Index level* specifies.
  - Put them under a new section comment `// ---- an archive names its revision ----`.
  - Reuse `Label(...)`. Keep the assertion order the plan gives, so the first failure is the one named.
  - No spec, task or issue numbers in the file.
- [x] **T003** [P] [US1] Create `tests/SystemVariables.Infrastructure.Tests/Resolution/OverlayRevisionEventOrderTests.cs` with **H1-H3**,
      exactly as plan *Tests → Handler level* specifies.
  - Use the real handlers, one shipped `InMemoryReverseIndex`, and `NullLogger<T>.Instance`.
  - Build the messages the way `OverlayRevisionPublishedV3HandlerTests` does.
  - No spec, task or issue numbers in the file.
- [ ] **T002/T003 run and hand-off**: `dotnet test tests/SystemVariables.Infrastructure.Tests`. Return the output **verbatim**.
  - **Expected**: R1, R2, R3 and H1 red on the assertion named in the plan's *On T001* column. G1-G4, H2 and H3 green. Every
    pre-existing test as after T001.
  - Any other colour is a stop (header).
  - **Commit**: `test(system-variables): a superseded archive must leave the overlay in the reverse index`. It builds; its red is the
    evidence. That output is the engineer's brief for T004.

## Phase 3: Fix (backend-engineer; receives the T002/T003 output as its brief; may edit no test file)

- [x] **T004** [US1] Implement plan *Where the change lives* item 1's XML docs and items 2, 4 and 5. Item 1's signatures and item 3
      landed in T001.
  - **`InMemoryReverseIndex.cs`**:
    - `publishedRevisionByOverlay`, read and written only under `gate`, with one why-comment citing ADR-0088.
    - `UpsertOverlayReferences` records the revision: last arrival wins, never the maximum.
    - `TryRemoveOverlay` returns `false` and changes nothing when a **different** revision is held. Otherwise it does today's removal,
      forgets the revision, and returns `true`.
    - The comparison and the write share one `lock (gate)`.
  - **`OverlayRevisionArchivedV1Handler.cs`**: on `false`, log the new line and return. Otherwise log the drop as today. Trim the class
    `<summary>` to what stays true.
  - **`Log.cs`**: one `[LoggerMessage]` at `Information` (FR-006).
  - Comments are a short *why* only, with no spec, task or issue numbers.
  - **Commit**: `fix(system-variables): an archive of a superseded revision leaves the overlay in the reverse index`. Depends on T002 and
    T003.
- [x] **T005** [US1] **Gates.**
  - `dotnet build -c Release` is clean.
  - `dotnet test` for `tests/SystemVariables.Application.Tests`, `tests/SystemVariables.Infrastructure.Tests` and `tests/Architecture.Tests`
    is all green: R1-R3 and H1 now green; G1-G4, H2, H3 and every pre-existing test green and unmodified since T001.
  - `dotnet format --verify-no-changes`.
  - The coverage gates (Application ≥ 80 %) hold.
  - **Counterfactuals.** Apply each of plan *C1-C7* to the fixed code, run the Infrastructure suite, confirm exactly the listed tests go
    red, and revert. Record each summary verbatim for the PR. Nothing from a counterfactual is committed. Depends on T004.

## Phase 4: Verify (verifier; phase 5, via `/verify`)

- [x] **T006** [US1] Run plan *Verification (phase 5)* steps 1-11 on the branch head, including the `develop` counterfactual (step 8),
      the genuine archive (step 9) and `NFR_VariableResolutionLatencyTests` (step 10). Depends on T005.
  - The verification note quotes, for the branch and for `develop`:
    - the snapshot status and body;
    - the presence or absence of the new `Information` line;
    - the presence or absence of the `Pushed ResolvedOverlayTextChanged to 1 overlays` line;
    - and, for the branch, the NFR figure.
  - Record whether step 4's own deliveries arrived reordered.
  - Delete `verify-520-capture`, and stop only the processes this run started.

## After phase 4 (orchestrator, not tasks here)

- **Phase 6**: `backend-reviewer`. Ask it to check three things specifically:
  - FR-004 atomicity, which is not testable;
  - that R1 is recorded as the accepted trade-off it is;
  - that T001's test edits are mechanical only.
- **Phase 7**: a PR to `develop` carrying the T002/T003 red output, the T005 counterfactual table, the T006 note, and §IV's leg and figure.

## Dependencies

T001 → (T002 ∥ T003) → T004 → T005 → T006. Nothing outside system-variables, so nothing else to fan out.
