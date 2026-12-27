# Spec 535: The full lists name every revision, and carry content only where someone reads it

**Created**: 2026-12-27

**Status**: Phases 1 and 2 approved on 2026-12-27: [plan.md](./plan.md), [tasks.md](./tasks.md).

**Input**: The console's full layout and overlay lists carry every revision with all its tiles or elements. Heiko chose
on 2026-12-27 to leave that content out for superseded revisions and to keep the revisions themselves in the list.

**Lane**: supervised (ADR-0037). **Phase 4a colour**: red, the answer of two endpoints changes.

**Governing decisions**: ADR-0121 (a fully archived chain is edited from its newest revision), ADR-0113 (the list
carries each chain's version), ADR-0139 (new behaviour starts red). No new ADR is needed.

**Latency budget (constitution §IV)**: no leg is affected. Neither full list is on the event-to-overlay path.

## 1. The problem, as measured

50 chains of 40 revisions, 9 tiles or 8 text elements each, local PostgreSQL, at `14d9e00b`. Handler plus
serialisation, without gateway or network. Times varied between runs, so the ratios matter more than the figures.

| List | Size today | Median today | Size, content left out | Median, left out in the query | Median, left out after loading |
|---|---|---|---|---|---|
| Layouts | 3451 KiB | 147-155 ms | 732 KiB | 68-104 ms | 129-138 ms |
| Overlays | 3142 KiB | 203 ms | 680 KiB | 102 ms | 198-228 ms |

Leaving the content out after loading saves bytes and hardly any time. The query must not read it.

## 2. The rule

A revision in a full list carries its content when it is **not Archived**, or when it has the **highest revision
number of its chain**. Every other revision is **superseded**: it is listed with all its other fields, and its
content is `null`.

- All open drafts keep their content, because a chain can hold several.
- "Highest number" and not "newest archived": beside a live revision or a draft, nobody reads the newest archived one.
- `null` means "not sent". An empty list would claim that the revision has no tiles.

## 3. Who reads the full lists

| Reader | What it reads | Effect |
|---|---|---|
| `LayoutsPage`, `OverlaysPage` rows (`chainView`) | State of every revision; content of the live, draft or newest one | None |
| State filter (`hasRevisionIn`) | State of every revision | None, every revision stays listed |
| `useFocusAfterAction` | Number and state of the revision acted on | None |
| `useOverlayUsage` | Tiles of Draft and Published revisions | None, Archived ones never counted |
| `ScenarioSimulator` seeding | State of revision 1; tiles of the published revision | None |
| E2E overlay specs | Elements of a new chain's only revision | None, it is the newest |

Editors and kiosks read single chains. Clients outside this repository cannot be seen from here.

## 4. User stories

### US1: The layout list without superseded tiles (P1)

An operator opens Layouts and sees the same rows, filters and actions as before, from a smaller answer.

```gherkin
Scenario: a superseded revision is listed without its tiles
  Given a layout with revision 1 Archived, 2 Published and 3 Draft
  When the full list is read
  Then all three revisions are listed with number, state, grid and timestamps
  And revision 1 has tiles null, and revisions 2 and 3 have their tiles

Scenario: several open drafts all keep their tiles
  Given a layout with two Draft revisions and none Published
  When the full list is read
  Then both drafts have their tiles

Scenario: a fully archived layout can still be edited
  Given a layout whose every revision is Archived
  When the full list is read
  Then only the highest-numbered revision has its tiles
  And "Edit (new draft)" opens the designer with them

Scenario: the filters find what they found before
  Given a layout with a Published revision and a superseded one
  When the operator filters by Archived
  Then the layout is shown

Scenario: the usage count does not change
  Given an overlay used in Draft, Published and Archived revisions of other layouts
  When the tile view shows how many tiles use it
  Then the number is the one shown before this change

Scenario: another fab's layouts stay hidden
  Given an operator who holds only one fab
  When they read the full list
  Then only that fab's layouts are listed, as before
```

### US2: The overlay list without superseded elements (P2)

The same rule for `GET /overlays`, with `elements` in place of `tiles`. The first three scenarios and the filter
scenario of US1 apply. Overlays carry no fab.

## 5. Requirements

- **FR-001**: `GET /layouts` and `GET /overlays`, without `state` or with `state=Draft` or `state=Archived`, follow §2.
- **FR-002**: The database query does not read the content of superseded revisions.
- **FR-003**: `GET /layouts/{id}` and `GET /overlays/{id}` still answer every revision with its content, and their
  types keep that content non-nullable.
- **FR-004**: The lists have their own revision types in C# and TypeScript with nullable content, so the compiler makes
  every list reader handle `null`. The OpenAPI document shows it.
- **FR-005**: If an open revision unexpectedly arrives without content, the usage count shows no number rather than one
  that is too low, and a row action does not open the designer with an empty grid.
- **FR-006**: `state=Published`, ordering, versions, fab scoping, scopes and status codes do not change.

## 6. What changes for API clients

- A client that reads a superseded revision's content from a list now gets `null` and must read the single chain.
- A console tab still running the old code keeps working: from reading its source, it never touches that content.
- `List_default_maps_the_full_chain_through_the_same_layout_shape_as_get` pins equal content in list and single read.
  Its expectation for superseded revisions changes with the contract. No other existing assertion is expected to.

## 7. Success criteria

- **SC-001**: For the data set in §1, each full list is at most a quarter of its size today.
- **SC-002**: The median query time for that data set is lower than today's, measured in the same run.
- **SC-003**: The existing console and E2E tests for both pages pass without edits to their assertions.

## 8. Out of scope

- `state=Published` listings: done on `claude/bounded-lists`, which edits the same two handlers. This work is rebased
  on it once it has merged.
- Paging, server-side filters and response compression. The number of chains stays unbounded (#3339).
- The single-chain reads, which kiosks use and which still carry the whole history.

## 9. Independent end-to-end check

1. On the Aspire stack, publish a layout three times and open one more draft.
2. `GET /layouts`: revisions 1 and 2 have `tiles: null`, 3 and 4 have tiles. `GET /layouts/{id}`: all four have tiles.
3. In the console, filter by Archived, open "Edit draft", and read the usage count in the tile view.
4. Archive every revision, then use "Edit (new draft)": the designer opens with the last revision's tiles.
5. Repeat steps 1, 2 and 4 for an overlay.
