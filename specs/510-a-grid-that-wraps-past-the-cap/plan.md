# Implementation Plan: A grid's cell cap cannot be bypassed by integer overflow

**Spec**: [spec.md](./spec.md) | **Tasks**: [tasks.md](./tasks.md) | **Issue**: #3311 | **Lane**: autonomous (ADR-0144)

## Summary

`GridDimensions.From` and its aggregate backstop `Layout.ValidateGrid` compare `rows * cols` to `MaxCells` in unchecked `int`, so any
pair whose product wraps to ≤ 9 passes both checks. Fix: bound each dimension to `[1, MaxCells]` in `From` before the product is computed,
and compute the backstop's product in 64 bits. Two production lines in two files, both in `LayoutComposition.Domain`.

## Constitution and ADR check

| Rule | Status |
|---|---|
| §II value objects / ADR-0038, ADR-0046, ADR-0066 | `From` stays the only validating factory. No new members and no new state on `GridDimensions`, so `PrimitiveBoundaryTests` is untouched. |
| ADR-0105 (`Ensure.That`) | The new guard is `Ensure.That(x).InRange(...)`, an existing primitive (`Ensure.cs:229-237`). It throws `ArgumentException`, which is what `BoundaryParse` maps to 400. |
| ADR-0047 / ADR-0089 (errors) | The refusal reuses `400 LAYOUT_INVALID_INPUT` through `BoundaryParse`. No new error type or code. |
| ADR-0112 §2 / ADR-0156 §1 (grid invariants, cap = 9) | Enforced, not changed. `MaxCells` and `MaxTiles` are untouched. |
| §III bounded contexts / `Shared.Contracts` | Nothing outside `LayoutComposition.Domain`. No contract change. |
| §IV latency budget | N/A. A write-path check, on no leg. |
| ADR-0139 / §Testing | Behaviour-changing: **red first**. |
| ADR-0144 lane limits | No ADR, no constitution change, no gate weakened. Existing tests pass unmodified. |
| **New ADR needed?** | **No.** |

## Where the change lives

**1. `src/LayoutComposition/Domain/Layout/GridDimensions.cs`, `From` (lines 37-45).** Add two upper-bound guards **after** the
existing lower-bound guards and **before** the product guard. Leave every other line alone:

```csharp
public static GridDimensions From(int rows, int cols)
{
    Ensure.That(rows).AtLeast(1);
    Ensure.That(cols).AtLeast(1);
    // Bounding each side first keeps rows * cols from wrapping past the cap.
    Ensure.That(rows).InRange(1, MaxCells);
    Ensure.That(cols).InRange(1, MaxCells);
    Ensure.That(rows * cols).Satisfies(
        cells => cells <= MaxCells,
        $"a grid may not exceed {MaxCells} cells.");
    return new(rows, cols);
}
```

- **Why `AtLeast(1)` stays.** It looks redundant beside `InRange(1, …)`, but its message is the zero-dimension 400 `detail` that
  `A_zero_row_grid_keeps_its_existing_refusal_detail` pins character for character. Running it first keeps every lower-bound refusal's
  text and order exactly as today, including the 65536×0 case.
- **Why the product guard stays.** With both sides in `[1, 9]` the product is at most 81 and cannot wrap. It still refuses 4×3 and
  2×5 with today's message (FR-004).
- **Bound = `MaxCells`, not 3.** The console's Zod schema uses 1..3, but the API accepts 1×9 today (`From_accepts_grids_within_the_cell_cap`
  includes `(1, 9)`). Copying 3 would be a regression. Test U2 guards against it.
- The comment is the one-line *why* CLAUDE.md allows: the ordering constraint is not visible from the code. No spec or issue number goes
  in the source.

**2. `src/LayoutComposition/Domain/Layout/Layout.cs:80`, `ValidateGrid`.** Replace `grid.Rows * grid.Cols` with
`Math.BigMul(grid.Rows, grid.Cols)`, which returns a `long`. No other change on the line.

- The backstop sees grids that never went through `From`: the public positional constructor, and EF materialisation. So it cannot rely
  on `From`'s per-dimension bound. It needs the true product.
- `Math.BigMul` says "multiply without overflow" in the name, so it needs no comment. A cast would be easy to misread.
- It is a predicate with no message, so nothing user-visible moves.

**Not touched**: `LayoutRequestParsing`, the endpoints, `BoundaryParse`, the EF mapping, migrations, `Shared.Contracts`, both frontends.
Both endpoints already route the grid through `From` inside `BoundaryParse`, so they need no validation of their own.

## Rejected alternatives

- **`checked(rows * cols)`**. Throws `OverflowException`. `BoundaryParse` catches only `ArgumentException` (`BoundaryParse.cs:34`), so
  the overflow would become an unhandled 500. That is worse than today's silent accept, and against ADR-0047.
- **Widening the product in `From` (`(long)rows * cols`)**. `Ensure.That` has no `long` overload (`Ensure.cs:16-62`: `string`, `T`,
  `Guid`, `int`, `decimal`), so it would bind to the generic object chain or convert to `decimal`. It would also change the parameter
  name in **every** cap-breach `detail` to `(long)rows * cols`. The per-dimension bound changes the text only for inputs with a
  dimension above 9.
- **`InRange(1, MaxCells)` replacing `AtLeast(1)`** (the issue's literal suggestion). It breaks the spec-240 pin on the zero-dimension
  detail (spec, "Found beyond the issue's wording").
- **Making the positional constructor private**. EF, `Revision.NewDraft` and the existing backstop tests depend on it. That is larger
  than the defect, and the `ValidateGrid` fix covers the same ground.

## Tests

All test names are sentence-style (ADR-0053). Builders and helpers are reused, not invented.

### Red (new behaviour), observed failing on the unfixed code

| ID | File | Test | Input | Expected red reason |
|---|---|---|---|---|
| U1 | `tests/LayoutComposition.Domain.Tests/Layout/GridDimensionsTests.cs` | `From_rejects_a_grid_whose_cell_count_overflows_an_int` (`[Theory]`) | (65536, 65536), (46341, 46341), (2, `int.MaxValue`), (`int.MaxValue`, 2), (`int.MaxValue`, `int.MaxValue`) | Shouldly: `GridDimensions.From(rows, cols)` *should throw `System.ArgumentException` but did not*, for all 5 rows. |
| U4 | `tests/LayoutComposition.Domain.Tests/Layout/LayoutTests.cs`, beside `ValidateGrid_rejects_an_oversized_grid_as_TooLarge` | `ValidateGrid_rejects_a_grid_whose_cell_count_overflows_an_int_as_TooLarge` (`[Theory]`) | Same 5 pairs, built with `new GridDimensions(rows, cols)` as the neighbouring test does; one tile at (0, 0). Assert `ShouldBe(Option<GridViolation>.Some(GridViolation.TooLarge))`. `Option<T>` is `IEquatable` (`Option.cs:9`, `:42-43`); do not call `.Value` on a `None`, because that throws instead of failing an assertion. | Shouldly equality failure: expected `Some(TooLarge)`, actual `None`, for all 5 rows. |
| I1 | `tests/Integration.Tests/LayoutComposition/OverflowingGridIsRefusedIntegrationTests.cs` (new) | `A_layout_create_whose_grid_overflows_the_cell_count_is_refused_as_invalid_input` | `POST /layouts` as `op-dresden`, grid 65536×65536, one tile at (0, 0) on a camera from `LayoutRequests.RegisterCameraAsync(aspire, "dresden")`. Assert `400`, `title == LAYOUT_INVALID_INPUT`, and the name absent from the listing. | `refused.StatusCode` *should be `BadRequest` but was `Created`*. |
| I2 | same new file | `Editing_a_draft_revision_to_a_grid_that_overflows_the_cell_count_is_refused_and_leaves_the_draft_unchanged` | Create a 1×1 draft with one tile, then `LayoutRequests.PatchAsync(…, "revisions/1", grid 2 × 2147483647, same tile)`. Assert `400` `LAYOUT_INVALID_INPUT`, then `GET` shows `gridRows == 1`, `gridCols == 1` and the one tile. | *should be `BadRequest` but was `OK`*. |

I1 and I2 mirror `AbsentLayoutBodyMembersAreRefusedIntegrationTests`: `[Collection(AspireCollection.Name)]`,
`ResetLayoutCompositionAsync` in `InitializeAsync`, and the same Dresden client, draft-creation and listing helpers, copied as private
helpers the way that file does. They are a new class because the existing one is about *absent* members.

### Guards, green before and after

| ID | File | Test | Purpose |
|---|---|---|---|
| U2 | `GridDimensionsTests.cs` | `From_accepts_a_single_row_or_column_at_the_cell_cap` (`[Theory]` (9, 1), (1, 9)) | Pins the per-dimension bound to `MaxCells`, not the console's 3. |

**Must pass unmodified** (the engineer may not edit them): every existing test in `GridDimensionsTests`, `LayoutTests`,
`LayoutGridInvariantTests`, `LayoutGuardTests` and `AbsentLayoutBodyMembersAreRefusedIntegrationTests`. That file holds
`A_zero_row_grid_keeps_its_existing_refusal_detail` and `An_anonymous_caller_omitting_the_grid_is_challenged_not_validated`.
`From_rejects_an_invalid_grid`'s `(10, 1)` case asserts only `ArgumentException`, so the FR-005 text change does not touch it.

**Counterfactual** (cheap, recorded in the PR): with the fix in place, revert only the `Layout.cs` line, and U4 goes red while U1, I1
and I2 stay green. That proves the backstop line carries its own weight. Restore it.

**test-adversary**: optional. The issue is a missing-validation defect, and U1/U4 already cover the adversarial pairs: zero wrap,
negative wrap, `int.MaxValue` on each side, and wrap-to-one. If the orchestrator runs it, scope it to `From` / `ValidateGrid` inputs
and do not let it widen into the out-of-scope items.

## Verification (phase 5)

- Domain and architecture: `pwsh scripts/coverage-check.ps1 -Configuration Release`. That covers the Release build (analyzers as
  errors) and the Domain ≥ 90 % gate.
- Integration, on the real Aspire stack, AppHost stopped first:
  `dotnet test tests/Integration.Tests/SmartSentinelEye.Integration.Tests.csproj --filter "FullyQualifiedName~OverflowingGridIsRefused|FullyQualifiedName~AbsentLayoutBodyMembersAreRefused"`.
  This is the end-to-end observation: a real HTTP request against the real service and database answers 400, and nothing is written.
- §IV: N/A, no figure to measure.

## Risks

- **FR-005 text change.** Clients that match on `detail` for a dimension above 9 see new wording. Status and title are unchanged. The
  console cannot send such input (Zod bounds 1..3), and no test or client in the repo matches that text. A search of `src`, `tests`,
  `apps` and `e2e` for `may not exceed` finds only the console's own client-side Zod message (`layouts.schema.ts:70`), which is not
  compared to a server `detail`.
- **Stored bad rows** stay possible on any database that took one before the fix. Accepted: there is no production deployment
  (ADR-0118). The follow-up in spec *Out of scope* owns remediation and the DB `CHECK`.
- **Reviewer reads `AtLeast(1)` + `InRange(1, …)` as redundant.** The one-line why-comment and this plan answer it. Collapsing them
  breaks the spec-240 pin.
