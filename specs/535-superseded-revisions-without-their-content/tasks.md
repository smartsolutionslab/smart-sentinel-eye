# Tasks 535: The full lists name every revision, and carry content only where someone reads it

**Spec**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Issue**: part of the umbrella #3339, which stays
open. This session cannot read or change Project #13, so the board is not checked.

**Phase 4a colour**: red. Every red test is quoted in the PR with its failure. A red test that arrives green stops the
work. Existing assertions stay as they are, except the one named in plan §4.

**No change** to: the single reads, `state=Published`, the kiosk, the simulator, migrations, ADRs, analyzers.

| ID | Story | Description | Depends on |
|---|---|---|---|
| T001 | both | `LayoutRevisionNumber` and `OverlayRevisionNumber` implement `IComparable<T>`, with domain tests | |
| T002 | US1 | Red: `ListLayoutsSupersededContentTests` (handler), `ListLayoutsQuerySqlTests` (generated SQL), changed expectation in `LayoutDtoMappingCharacterisationTests` | T001 |
| T003 | US1 | `ListedLayoutDto`, mapping, projection in `ListLayoutsQueryHandler`, response type | T002 |
| T004 | US1 | Red: `useOverlayUsage` and `LayoutsPage` for a revision without tiles | |
| T005 | US1 | `ListedLayout` in `layouts.api.ts`; `useOverlayUsage` and `LayoutsPage` handle `null` | T004 |
| T006 | US1 | `SupersededLayoutContentIntegrationTests`, added to a CI shard | T003 |
| T007 | US2 | Red: `ListOverlaysSupersededContentTests`, `ListOverlaysQuerySqlTests` | T001 |
| T008 | US2 | `ListedOverlayDto`, mapping, projection in `ListOverlaysQueryHandler`, response type | T007 |
| T009 | US2 | Red, then green: `OverlaysPage` for a revision without elements; `ListedOverlay` in `overlays.api.ts` | |
| T010 | US2 | `SupersededOverlayContentIntegrationTests`, added to a CI shard | T008 |
| T011 | both | Measure before and after in one run, with a chain of 400 revisions; spec §9 as far as the environment allows | T003, T008 |
| T012 | both | Code review, findings resolved; full unit, architecture and console suites | all |
| T013 | both | Pull request, after Heiko's OK | T012 |
