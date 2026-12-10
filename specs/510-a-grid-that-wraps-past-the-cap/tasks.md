# Tasks: A grid's cell cap cannot be bypassed by integer overflow

**Spec**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Issue**: #3311. No per-task issues. Board membership is the
orchestrator's to confirm: this session's token has no `read:project` scope.

**Engineer**: backend (`LayoutComposition.Domain` only). There is **no** Api, Application, Infrastructure, migration, contract, AppHost,
realm or frontend change.

**Phase 4a colour: red (behaviour-changing).** U1, U4, I1 and I2 must be observed failing on the unfixed code, with the output quoted
verbatim in the PR. A red test that arrives green is a phase-4 failure: stop and report, do not adjust the test. U2 is a guard, expected
green before and after.

**Never touched by the engineer**: the existing tests in `GridDimensionsTests.cs`, `LayoutTests.cs`, `LayoutGridInvariantTests.cs`,
`LayoutGuardTests.cs` and `AbsentLayoutBodyMembersAreRefusedIntegrationTests.cs`. They must pass **unmodified**. The last of these pins
the zero-dimension `detail` and the 401-before-400 order.

**§IV: N/A**, the change is on the write path and on no leg.

**Commits**: Conventional Commits, **no `Co-Authored-By` footer** (ADR-0086), never `--no-verify`. The red tests go in their own
commit (`test(layout-composition): …`) ahead of the fix (`fix(layout-composition): …`). Each commit must **build** on its own; the
red commit is expected to leave its suite failing until the fix lands (CLAUDE.md, phase-4a pairs).

Format: `[ID] [P?] [Story] Description`. There are no foundational tasks: nothing in `Shared.Kernel`, `Shared.Contracts` or `AppHost`
changes, so nothing blocks a fan-out. `[P]` marks disjoint files.

## Phase 1: Baseline

- [x] **T001** [US1] Clean tree on `fix/3311-grid-dimensions-checked`: run
      `dotnet test tests/LayoutComposition.Domain.Tests --filter "FullyQualifiedName~GridDimensionsTests|FullyQualifiedName~LayoutTests|FullyQualifiedName~LayoutGridInvariantTests"`
      and record the pass counts. If anything is already red, stop and report.

## Phase 2: Red first (test-writer)

- [x] **T002** [P] [US1] `tests/LayoutComposition.Domain.Tests/Layout/GridDimensionsTests.cs`: add
      U1 `From_rejects_a_grid_whose_cell_count_overflows_an_int`, a `[Theory]` over (65536, 65536), (46341, 46341), (2, `int.MaxValue`),
      (`int.MaxValue`, 2) and (`int.MaxValue`, `int.MaxValue`), asserting `Should.Throw<ArgumentException>`. Add the guard
      U2 `From_accepts_a_single_row_or_column_at_the_cell_cap`, a `[Theory]` over (9, 1) and (1, 9). Run it.
      _As built: U2 as a separate test duplicated `From_accepts_grids_within_the_cell_cap` once it asserted the shape, and
      S4144 refused it. So (9, 1) became a new row of that theory, which already held (1, 9). That theory is therefore extended
      by one row, not left unmodified; its existing rows are untouched._
      **Expected**: U1 red, all 5 rows (*should throw `System.ArgumentException` but did not*). U2 green. Depends on T001.
- [x] **T003** [P] [US1] `tests/LayoutComposition.Domain.Tests/Layout/LayoutTests.cs`, beside
      `ValidateGrid_rejects_an_oversized_grid_as_TooLarge`: add U4
      `ValidateGrid_rejects_a_grid_whose_cell_count_overflows_an_int_as_TooLarge`, a `[Theory]` over the same 5 pairs. Build the grid with
      `new GridDimensions(rows, cols)` and use one tile at (0, 0) from the file's existing `TileAt` helper. Assert
      `.ShouldBe(Option<GridViolation>.Some(GridViolation.TooLarge))`. Run it. **Expected**: red, all 5 rows, with an equality failure
      whose actual value is `None`. Depends on T001.
- [x] **T004** [P] [US1] New file `tests/Integration.Tests/LayoutComposition/OverflowingGridIsRefusedIntegrationTests.cs`, shaped like
      `AbsentLayoutBodyMembersAreRefusedIntegrationTests`:
      - I1 `A_layout_create_whose_grid_overflows_the_cell_count_is_refused_as_invalid_input`: POST 65536×65536 with one tile at (0, 0)
        on a registered Dresden camera; assert 400, `title == LAYOUT_INVALID_INPUT`, and the name absent from the listing.
      - I2 `Editing_a_draft_revision_to_a_grid_that_overflows_the_cell_count_is_refused_and_leaves_the_draft_unchanged`: create a 1×1
        draft, then `LayoutRequests.PatchAsync` with grid 2 × 2147483647 and the same tile; assert 400 `LAYOUT_INVALID_INPUT`, and that
        `GET` still shows 1×1 and the one tile.

      Stop any running AppHost, then run
      `dotnet test tests/Integration.Tests/SmartSentinelEye.Integration.Tests.csproj --filter "FullyQualifiedName~OverflowingGridIsRefused"`.
      **Expected**: I1 red (*should be `BadRequest` but was `Created`*), I2 red (*… but was `OK`*). If the local Aspire stack cannot boot,
      report that verbatim and do **not** substitute a mock. A test-project build error is not red. Depends on T001.
- [x] **T005** [US1] Hand the orchestrator the **verbatim** runner output of T002–T004. Depends on T002, T003, T004.

## Phase 3: Fix (backend-engineer; receives T005's output as its brief and may not edit, skip or relax any test)

- [x] **T006** [P] [US1] `src/LayoutComposition/Domain/Layout/GridDimensions.cs`, `From`: after the two existing `AtLeast(1)` lines and
      before the product guard, add `Ensure.That(rows).InRange(1, MaxCells);` and `Ensure.That(cols).InRange(1, MaxCells);` with the
      one-line why-comment from plan §1. Change nothing else in the file. Depends on T005.
- [x] **T007** [P] [US1] `src/LayoutComposition/Domain/Layout/Layout.cs:80`: replace `grid.Rows * grid.Cols` with
      `Math.BigMul(grid.Rows, grid.Cols)`. Change nothing else. Depends on T005.
- [x] **T008** [US1] Run the T001 filter, then the T004 command extended with `|FullyQualifiedName~AbsentLayoutBodyMembersAreRefused`.
      Everything should be green, with every pre-existing test unmodified. Run the counterfactual: revert T007 alone, confirm U4 goes
      red and U1/I1/I2 stay green, then restore and re-run green. Record both outputs for the PR. Depends on T006, T007.
- [ ] **T009** [US1] Stop any AppHost, then run `dotnet build -c Release` (Debug hides the warnings CI treats as errors) and
      `pwsh scripts/coverage-check.ps1 -Configuration Release`. Both must be clean, with Domain ≥ 90 %. Depends on T008.
      _Build clean locally; `pwsh` is not installed here, so CI's coverage gate is the authority for the percentage._

## Phase 4: Verify and close-out

- [x] **T010** [US1] `/verify`: the T008 integration run against the real Aspire stack is the end-to-end observation (HTTP → service →
      Postgres: 400, nothing written). Write the verification note with §IV: N/A. Depends on T009.
- [x] **T011** [US1] Orchestrator, at phase 7: open a follow-up issue **without** `agent:ready`, titled *"LayoutComposition:
      constrain stored grid dimensions (DB CHECK, remediation of rows written before #3311, re-validate on Publish)"*, linking
      spec 510 *Out of scope*. Then reference it in the PR body. Depends on T010.

## Dependencies

T001 → {T002, T003, T004} `[P]` → T005 → {T006, T007} `[P]` → T008 → T009 → T010 → T011.

T002, T003 and T004 own three disjoint files, and T006 and T007 own two. In this lane each phase is a single subagent, so `[P]` records
which tasks are disjoint rather than asking for a fan-out.

**Review (phase 6)**: `backend-reviewer`, then `/code-review`. `security-reviewer` is not required by `next-issue.md`'s triggers: no
auth, scope, fab-resolution, idempotency or new-endpoint change, and nothing anonymous. The defect is an authenticated DoS closed by a
domain guard. Run it only if the orchestrator wants the trust-boundary read.
