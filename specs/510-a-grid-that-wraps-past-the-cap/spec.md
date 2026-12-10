# Feature Specification: A grid's cell cap cannot be bypassed by integer overflow

**Feature Branch**: `fix/3311-grid-dimensions-checked`

**Created**: 2026-12-10

**Status**: Ready for plan. No `[NEEDS CLARIFICATION]` markers remain.

**Issue**: #3311. **Lane**: autonomous (ADR-0144), `agent:ready`. Board membership could not be read from this session's token
(no `read:project` scope); the orchestrator's claim step owns it.

**Input**: "LayoutComposition: GridDimensions.From multiplies in unchecked int, so the 9-cell cap can be bypassed" (#3311).

**Governing decisions**: ADR-0156 §1 (the wall is capped at `MaxCells = 9`), ADR-0112 §2 (the grid invariants and their single source of
truth), ADR-0038 / ADR-0046 / ADR-0066 (hand-written value objects, `.From(...)` as the only validating factory), ADR-0105 (`Ensure.That`
guards throw `ArgumentException`), ADR-0047 / ADR-0089 (a bad request is a 400 problem, not a 500), ADR-0139 (red first). No new ADR is
needed: the fix enforces a cap ADR-0156 already decided, with the guard ADR-0105 already prescribes.

**Latency budget (§IV): N/A.** No code on any of the six legs changes. `GridDimensions.From` and `Layout.ValidateGrid` run once per
layout write request, which is not on the event-to-overlay path. (A stored overflowing grid breaks *Composite + render* outright on the
kiosk; this spec stops that state from being created, it does not touch the renderer.)

## The issue's premises, checked (2026-12-10, `origin/develop` at `5a8ce77e`)

| # | Claim in #3311 | Verdict | Evidence |
|---|---|---|---|
| 1 | `Ensure.That(rows * cols).Satisfies(cells => cells <= MaxCells)` overflows | **True** | `GridDimensions.cs:41`. No project sets `CheckForOverflowUnderflow` (searched every `.props`, `.csproj`, `.targets`), so `int * int` wraps silently. 65536×65536 → `0`; 46341×46341 → `-2147479015`; 2×`int.MaxValue` → `-2`; `int.MaxValue`×`int.MaxValue` → `1`. Every one is `<= 9`, so the guard passes. |
| 2 | No per-dimension upper bound | **True** | `GridDimensions.cs:39-40`: only `AtLeast(1)` per dimension. |
| 3 | No DB CHECK | **True** | `LayoutConfiguration.cs:148-152` maps `grid_rows`/`grid_cols` as required integers, no check constraint; `20260604123200_MultiTileLayouts.cs:46-58` adds them as plain `integer`; no later migration constrains them. |
| 4 | The same expression is in `Layout.cs:80` | **True** | `grid.Rows * grid.Cols > GridDimensions.MaxCells` wraps the same way. It is the aggregate's backstop for a grid built **without** `From`: the record's positional constructor is public (`GridDimensions.cs:23`) and EF materialises the owned type without calling `From`. |
| 5 | The layout persists and publishes | **True (by reading)** | `POST /layouts` → `BoundaryParse.TryParse(ParseCreateLayout)` (`LayoutEndpoints.Commands.cs:39-46`, `:69-70`) → `LayoutRequestParsing.ParseGrid` → `GridDimensions.From` (`LayoutRequestParsing.cs:13`) accepts. The handler's `ValidateGrid` (`Layout.cs:71-99`) then finds no violation for one 1×1 tile at (0,0): not empty, the wrapped product is not `> 9`, `Contains` is true (`GridDimensions.cs:68-71`), no overlap. `CreateDraft`'s backstop `RequireValidGrid` calls the same method. `PATCH /layouts/{id}/revisions/{n}` takes the same path through `ParseDraftEdit` (`LayoutEndpoints.Commands.cs:325-328`). `Layout.Publish` (`Layout.cs:222-238`) re-validates nothing. |
| 6 | Every kiosk that opens it freezes in `buildGridItems` | **True (by reading; not run)** | `useLayoutData.ts:12` → `wallGrid.ts:91-105` iterates `rows × cols`, allocating one item per uncovered cell. An overflowing product is at least 2³¹ by definition, so every grid this bug admits means ≥ 2.1 × 10⁹ iterations and allocations. `LayoutGrid.tsx:150-151` also emits `repeat(N, …)` with the raw dimensions. |

**Found beyond the issue's wording**

- **The operator console freezes too.** Editing such a layout opens the designer with the baseline's dimensions (`LayoutsPage.tsx:124`),
  and `gridDesignerModel.ts:75-81` (`buildCells`) builds a dense `rows × cols` array.
- **Who can reach it: an authenticated writer, within their own fabs; not anonymous.** Both endpoints `RequireAuthorization(sse.layouts.write)`
  (`LayoutEndpoints.cs:53-54`, `:133-134`). The realm grants that scope to the `management-web`, `scenario-simulator` and the two
  integration-test clients (`smart-sentinel-eye-realm.json:153`, `:386`, `:269`, `:308`). The create path also requires write
  authorization on the target fab (`LayoutCompositionFabResolution.ResolveWriteFabAsync`, `LayoutEndpoints.Commands.cs:50`). The
  console's own form cannot produce the input, because its Zod schema bounds each dimension to 1..3 (`layouts.schema.ts:51-54`). A
  hand-crafted request with a console token can. **Impact**: denial of service against every kiosk showing that layout in a fab the
  caller may write, and against any operator who opens it in the designer. No confidentiality or cross-fab effect.
- **Every other path that builds a `GridDimensions`.** ScenarioSimulator seeds go through the same HTTP endpoints
  (`LayoutCompositionClient.cs:53`, `:158`), so they reach `From`. Migrations: only `MultiTileLayouts` writes the columns, backfilling
  existing rows to 1×1 (`:44-58`). No seed SQL writes them. EF rehydration bypasses `From` (row 4). `LayoutRevisionPublishedV2` carries
  `GridRows`/`GridCols` (`LayoutRevisionPublishedDomainEventHandler.cs:44-45`); its only .NET consumer is the audit handler
  (`IntegrationEventAuditHandler.cs:47`), which does not iterate them.
- **The issue's suggested `InRange(1, MaxCells)` cannot simply *replace* `AtLeast(1)`.** That would change the 400 `detail` for a zero
  dimension from `rows must be >= 1; got 0. (Parameter 'rows')`, which `A_zero_row_grid_keeps_its_existing_refusal_detail`
  (`AbsentLayoutBodyMembersAreRefusedIntegrationTests.cs:143-163`) pins character for character. The upper bound is **added after**
  the existing lower bounds instead (plan).
- **`checked(rows * cols)` would turn the bug into a 500.** It throws `OverflowException`, and `BoundaryParse` catches only
  `ArgumentException` (`BoundaryParse.cs:34`). Rejected (plan).

**How the error surfaces today**: a cap breach that does not wrap (e.g. 4×3) throws `ArgumentException` from `From`. `BoundaryParse`
maps it to `400`, `title: LAYOUT_INVALID_INPUT`, `detail` = the exception message (`BoundaryParse.cs:34-41`). This happens before fab
resolution and before any write, and on `PATCH` before the `If-Match` check. A wrapping breach answers `201` / `200` today. After the
fix it answers the same `400 LAYOUT_INVALID_INPUT` as any other cap breach. No new error code.

**Existing data**: a bad grid **can** already be stored. Nothing has refused one since the grid columns were introduced. Remediating
stored rows is **out of scope, as a follow-up** (see *Out of scope*). Reason: no production deployment exists (ADR-0118), and CI's
LayoutComposition database is reset per test class.

## User Scenarios & Testing

### User Story 1 — A grid whose cell count wraps `int` is refused like any other oversized grid (Priority: P1)

A caller with `sse.layouts.write` cannot create or edit a layout revision whose grid holds more than nine cells. This holds however
large the dimensions are, including dimensions whose `int` product wraps to a value of nine or less.

**Why this priority**: it is the whole defect. One story, one slice.

**Independent test**: domain unit tests call `GridDimensions.From` and `Layout.ValidateGrid` with the wrapping pairs. End to end,
integration tests against the real Aspire stack (ADR-0103) `POST` and `PATCH` an overflowing grid and assert `400 LAYOUT_INVALID_INPUT`
with nothing written.

**Acceptance scenarios**

```gherkin
Scenario: the issue's overflowing grid is refused on create (bad request)
  Given an operator authorized to write layouts in fab "dresden"
  When they POST /layouts with grid rows 65536, cols 65536 and one tile at (0,0)
  Then the response is 400 with title "LAYOUT_INVALID_INPUT"
  And no layout with that name exists

Scenario Outline: every wrapping pair is refused by the value object (bad request)
  When GridDimensions.From(<rows>, <cols>) is called
  Then it throws ArgumentException
  Examples:
    | rows       | cols       | int product today |
    | 65536      | 65536      | 0                 |
    | 46341      | 46341      | -2147479015       |
    | 2          | 2147483647 | -2                |
    | 2147483647 | 2          | -2                |
    | 2147483647 | 2147483647 | 1                 |

Scenario: an edit to an overflowing grid is refused and leaves the draft as it was (bad request)
  Given a Draft revision 1 with a 1x1 grid and one tile
  When the operator PATCHes revision 1 with grid rows 2, cols 2147483647 and the same tile
  Then the response is 400 with title "LAYOUT_INVALID_INPUT"
  And revision 1 still has a 1x1 grid and its one tile

Scenario: the aggregate's backstop refuses an overflowing grid built without From
  Given a grid constructed directly as GridDimensions(65536, 65536)
  When Layout.ValidateGrid is called with it and one tile at (0,0)
  Then it reports GridViolation.TooLarge

Scenario: grids at the cap are still accepted (happy path, must not regress)
  When GridDimensions.From is called with 1x9, 9x1 or 3x3
  Then it returns that grid

Scenario: an in-range breach keeps its cell-cap refusal (must not regress)
  When GridDimensions.From(4, 3) is called
  Then it throws ArgumentException whose message is "rows * cols: a grid may not exceed 9 cells. (Parameter 'rows * cols')"

Scenario: a zero dimension keeps its exact refusal (must not regress)
  When an operator POSTs /layouts with grid rows 0, cols 2
  Then the response is 400 with detail "rows must be >= 1; got 0. (Parameter 'rows')"

Scenario: an anonymous caller is challenged before the body is validated (auth, must not regress)
  When an anonymous caller POSTs /layouts with an overflowing grid
  Then the response is 401, not 400
```

*Auth*: unchanged. `RequireAuthorization` runs ahead of the handler, so body validation cannot precede it. The existing
`An_anonymous_caller_omitting_the_grid_is_challenged_not_validated` pins that order on this endpoint. No new auth test.

*Conflict*: N/A. No version or concurrency semantics change. On `PATCH` the body is parsed before the `If-Match` check (spec 240
FR-004), so an overflowing grid with a stale version answers 400 like any malformed body does today.

### Edge cases

- **A single dimension above the cap whose product does not wrap** (10×1, 1×10). Refused today by the product guard, and refused after
  by the new per-dimension bound. Only the `detail` text differs (FR-005).
- **A dimension above the cap with the other dimension at zero** (65536×0). The lower-bound guards still run first, so it reads
  `cols must be >= 1; got 0.` as today.
- **Negative dimensions built through the public constructor** reach `ValidateGrid` without `From`. With at least one tile, the result
  is `TooLarge` when the true (64-bit) product exceeds the cap, as for (-4, -3) today and (-65536, -65536) after the fix (it was
  `OutOfBounds` when the product wrapped to a small number), and `OutOfBounds` otherwise, as for (-1, -1) and (-1, 3). Not part of
  this defect.
- **An `Idempotency-Key` sent with an overflowing body** is not recorded. Unchanged: validation runs before
  `IdempotentRequest.ExecuteCreateAsync`.

## Requirements

- **FR-001** `GridDimensions.From` MUST throw `ArgumentException` for any `rows` or `cols` above `MaxCells`. The check MUST run before
  the cell count is computed.
- **FR-002** `Layout.ValidateGrid` MUST report `GridViolation.TooLarge` for any grid whose true cell count exceeds `MaxCells`, including
  one whose `int` product wraps.
- **FR-003** `POST /layouts` and `PATCH /layouts/{id}/revisions/{n}` MUST answer `400`, `title: LAYOUT_INVALID_INPUT`, for an overflowing
  grid. Nothing may be written. Where the check runs relative to authentication, fab resolution, `If-Match` and idempotency stays as it
  is.
- **FR-004** Unchanged behaviour:
  - every grid accepted today whose true cell count is ≤ 9 stays accepted;
  - every lower-bound refusal keeps its `detail` text;
  - every refusal where both dimensions are in `[1, 9]` keeps `rows * cols: a grid may not exceed 9 cells. (Parameter 'rows * cols')`.
- **FR-005** One intended `detail` change, status and title unchanged. An input with a dimension above 9 (already refused when its
  product did not wrap) now reads `rows must be in [1, 9]; got N. (Parameter 'rows')`, or the same with `cols`.
- **FR-006** No change to `MaxCells` / `MaxTiles`, request or response DTOs, `Shared.Contracts`, the EF mapping, migrations, or either
  frontend.
- **FR-007** The new-behaviour tests MUST be observed failing on the unfixed code, and their output quoted in the PR (ADR-0139).

## Success criteria

- **SC-001** The new domain tests are red before the fix and green after. `GridDimensionsTests`, `LayoutTests` and
  `LayoutGridInvariantTests` pass **unmodified**.
- **SC-002** The new integration tests are red before the fix (`Created` / `OK` where `BadRequest` is expected) and green after.
  `AbsentLayoutBodyMembersAreRefusedIntegrationTests` passes **unmodified**.
- **SC-003** The Domain coverage gate (≥ 90 %, ADR-0065) holds.

## Out of scope (follow-up recommended, not `agent:ready`)

- **Remediating stored rows, and a DB `CHECK` on `layout_revisions` grid columns** (`grid_rows BETWEEN 1 AND 9 AND grid_cols BETWEEN 1 AND
  9 AND grid_rows * grid_cols <= 9`). Precedent exists (`20261005105722_AddOverlayElementKindAndColour.cs:134-161`). The constraint
  would fail to apply on any database already holding a bad row, so it ships with a decision about such rows (archive, clamp or
  delete). That decision belongs to the product, not to a bug fix. Today the only databases that could hold one are developer volumes.
- **`Layout.Publish` re-validating a stored Draft's grid.** It does not today. That is only relevant if stored bad rows exist, which
  makes it part of the same follow-up.
- **Making `GridDimensions`' positional constructor non-public.** EF and `Revision.NewDraft` use it, and tests use it deliberately to
  reach the backstop. That is a larger change, and it is why FR-002 exists.
- **Defensive caps in the kiosk's `buildGridItems` or the console's `buildCells`.** Defence in depth for the frontend; a separate
  frontend issue if wanted.
- **The console's per-dimension bound of 1..3 against the backend's 1..9.** A 1×9 grid is accepted by the API but cannot be made in the
  UI. That is existing product behaviour and not this defect.
