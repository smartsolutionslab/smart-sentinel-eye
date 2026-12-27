# Plan 535: The full lists name every revision, and carry content only where someone reads it

**Spec**: [spec.md](./spec.md), approved 2026-12-27. **Status**: Phase 2, waiting for review.

**Base**: `develop` once #3704 (`claude/bounded-lists`) has merged. It rewrites the published branch of the same two
handlers, so this work is rebased onto it and not stacked.

**Constitution and ADR check**: no context boundary is crossed, no migration, no new runtime resource, no new ADR.
Models still become DTOs through mapping methods (#3154). No latency leg is touched.

## 1. The query

`ListChainsAsync` and its overlay twin stop loading the aggregate. They project each chain with all its revisions, and
filter the content inside the projection:

```csharp
Tiles = revision.Tiles.Where(tile =>
    revision.State != LayoutRevisionState.Archived
    || revision.Number == layout.Revisions.OrderByDescending(other => other.Number).First().Number).ToList()
```

- It is one SQL statement, so a chain's version, states and content come from the same snapshot. A second query for
  the content could pair one version with another version's tiles.
- This shape ran against PostgreSQL with the real EF models in the measurement of spec §1.
- The in-memory query source of the handler tests has to order revision numbers too. `LayoutRevisionNumber` and
  `OverlayRevisionNumber` therefore implement `IComparable<T>`, as `CameraIdentifier` already does.
- After loading, the mapping applies the same rule to decide between content and `null`. It does not infer `null` from
  an empty list, which would hide a revision that lost its tiles.

## 2. The contract

| Place | Change |
|---|---|
| `LayoutDto.cs` | New `ListedLayoutDto` and `ListedLayoutRevisionDto`, the latter with nullable `Tiles` |
| `OverlayDto.cs` | New `ListedOverlayDto` and `ListedOverlayRevisionDto`, the latter with nullable `Elements` |
| `ListLayoutsResult`, `ListLayoutsResponse` and the overlay twins | `Chains` takes the listed types; `Published` stays |
| `LayoutDto`, `OverlayDto` and the single reads | Unchanged |
| `layouts.api.ts`, `overlays.api.ts` | New `ListedLayout` and `ListedOverlay` with nullable content, used by `chains` |

JSON member names and order stay as they are. A full `Layout` is assignable to `ListedLayout`, so existing console
fixtures should compile unchanged.

## 3. The console

| Reader | Change |
|---|---|
| `LayoutsPage` | Without content: no tile summary, and the button that would open that revision is unavailable |
| `OverlaysPage` | Without content: no text preview. Editing reads the chain itself and does not change |
| `useOverlayUsage` | An open revision without content in another layout gives `count: null, failed: true`, as a failed read does |

By the rule in spec §2 none of these cases can occur. The type says `null` is possible, so they are handled: the
tile view then shows no usage number, as it already does after a failed read. `chainView`, `hasRevisionIn` and `useFocusAfterAction` read only number and state and do not change.

## 4. Tests

Phase 4a is **red**. New tests, each seen failing first:

1. **Handler tests**, one set per context: a superseded revision has `null`; several drafts keep their content; a fully
   archived chain keeps only its newest; `state=Draft` and `state=Archived` follow the same rule.
2. **Integration tests** on the Aspire stack, one class per context: the list has `null` exactly for superseded
   revisions, and the single read of the same chain has all content. Each class is added to a CI shard filter.
3. **Query test** for FR-002, one per context: the SQL that EF generates for the list restricts the content by state.
   Without it, a handler that trims after loading would pass every other test.
4. **Console tests**: usage count, row and edit button for a revision without content.

One existing test changes with the contract: `List_default_maps_the_full_chain_through_the_same_layout_shape_as_get`.
It keeps comparing every field, and expects `null` tiles for the superseded revision.

## 5. Verification

Spec §9 on the Aspire stack. For SC-001 and SC-002 the measurement of spec §1 is repeated before and after in the same
run. If Docker is not available where this is built, CI runs the integration and E2E suites, and the PR says so.

## 6. Order of work

One pull request. Every commit builds:

1. Revision numbers become comparable, in both contexts.
2. Layouts: red tests, then query, contract, TypeScript type and readers.
3. Overlays: the same.

## 7. Risks

- **An unknown client outside the repository** reads old content from a list and gets `null`. The PR names this.
- **Long chains**: the newest number is looked up per revision. The unique index on chain and revision number should
  serve that lookup; the repeated measurement includes a chain of 400 revisions to check it.
