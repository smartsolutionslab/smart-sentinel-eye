# Feature Specification: A republish keeps the kiosk on its layout

**Feature Branch**: `fix/3306-kiosk-republish`

**Created**: 2026-12-14

**Status**: Ready for plan. No `[NEEDS CLARIFICATION]` markers remain. Assumptions are marked **A1–A6**.
**Revision 2 (2026-12-14)**: A3 is **closed**, not accepted. Revision 1 let a frame's re-read be answered by a read that started before the
frame, and that read could predate the commit. A re-read folded into such a read is now issued once more after it (FR-010). It is decided by
request identity, not by comparing clocks (A1). Two US1 scenarios, FR-003's wording, FR-010, R12, R13 and two counterfactuals are new. M4
now also ends with the leave, as its original did.

**Issue**: #3306. **Lane**: autonomous (ADR-0144), `agent:ready`. #3408 was closed as its duplicate and adds the late-broker-copy angle.
#3401 (each layout frame arrives twice, accepted by spec 515) is related.

**Input**: "kiosk-web: republishing a layout leaves a wall on the old revision and throws a cell kiosk back to the picker" (#3306).

**Governing decisions**: ADR-0152 (SignalR is the real-time transport, and `/hubs/layouts` sends the layout frames). ADR-0112 §3 as applied
at `apps/shared/src/realtime/layoutHub.ts:5-10`: the frame is lean and carries no tile set, so a consumer re-reads. ADR-0088: per-module
queue isolation, so `Archived` and `Published` travel on separate queues and can reorder. Spec 515 makes both frames follow the commit and
records that their order is not guaranteed (`LayoutRevisionArchivedV1Handler.cs:11`). ADR-0185: the durable outbox's broker copy, which
can arrive late after a broker outage (#3401). ADR-0075 (RTK Query is the read path). Spec 003 FR-004: a Published revision
*"remains live until the new draft is published"*. Spec 003 FR-011: archive to force-disconnect in ≤ 1 s at p95. Spec 003 FR-012:
reconcile on reconnect. Spec 263 PD-6: a wall whose showing layout is unpublished shows the placeholder and does not leave. Spec 502
(the re-read ladder and its held-data rule, FR-005). ADR-0139 and ADR-0144 (red first, characterisation).

**No new ADR is needed.** The kiosk starts consuming the lean frame the way ADR-0112 §3 intends and the picker already does
(`PickerPage.tsx:27-35` re-reads on either frame). No transport, contract, routing or server decision is made.

**Latency budget (§IV): N/A.** A layout frame follows an operator's command, not an event arriving. Spec 003 classifies this path as
*"an operator-action latency (≤ 1 s), not the 800 ms event-to-overlay budget"* (`specs/003-layout-composition/plan.md:75`). None of
§IV's six legs is touched. The overlay handlers, the media path, the presentation buffer and composite-and-render are unchanged. The
overlay frames share the hub connection, but their handlers are not edited. The path's own SLO is spec 003 FR-011. The fix adds one
`GET /layouts/{id}` between an `Archived` frame and a cell kiosk leaving. `plan.md`, *Latency*, costs it.

## The issue's claim, checked (`332d22ff`, by reading, nothing run)

| # | Claim | Verdict | Evidence |
|---|---|---|---|
| 1 | `LayoutGrid` registers only `onArchived` | **True** | `LayoutGrid.tsx:93-106` passes `onArchived`, the four overlay handlers and `onReconnected`. There is no `onPublished`. |
| 2 | It matches on the layout identifier alone | **True** | `:97` compares `message.layout === layoutIdentifier`. `revisionNumber` is never read. |
| 3 | It never refetches on a frame | **True** | `refetch` is called only on reconnect (`:104`) and by the ladder (`useLayoutData.ts:26`), which runs only when there is no data. |
| 4 | A republish raises `Archived(N)` then `Published(N+1)` | **True; the wire order is not guaranteed** | `Layout.cs:222-238` raises the archive at `:233` and the publish at `:235`. Since spec 515 the two frames are relayed from two local queues after the commit, in either order (`LayoutRevisionArchivedV1Handler.cs:11`). #3401 observed each frame twice: `Published(2)` ×2 at 104 ms, `Archived(1)` ×2 at 118 and 119 ms. |
| 5 | A cell kiosk goes to the picker | **True, in either order** | `CellPage.tsx:12` passes no `onUnavailable`, so `handleUnavailable` runs `navigate('/', { replace: true })` (`LayoutGrid.tsx:66-72`) on the republish's `Archived(N)`. A late broker copy of `Archived(N)` ejects the kiosk again after someone reopens the layout (#3408). |
| 6 | A wall keeps the old revision | **True, and also on a real archive** | `WallPage.tsx:76` (`stayOnWall`, passed at `:181`) swallows the frame, and nothing re-reads. The wall keeps rendering revision N's tile set until a hub reconnect (`LayoutGrid.tsx:102-105`) or a reload. A real archive does the same: the wall keeps the archived grid. PD-6's placeholder (`LayoutGrid.tsx:124-137`) appears only after some re-read finds no Published revision. |
| 7 | The tests fire archive frames without a `revisionNumber` | **True** | `{ layout: 'cam-1' } as never` at `LayoutGridUnavailable.test.tsx:104,116,181` and `LayoutGridLive.test.tsx:92,97`. No test fires `onPublished` at `LayoutGrid`. |
| 8 | `useOverlayHubHandlers` already does the revision check | **True, but it does not transfer** | `useOverlayHubHandlers.ts:133` records each overlay's last Published revision by arrival. `:143-144` drop an archive that names a different revision. If no Published frame has been seen, an archive is taken as genuine. For an overlay that is a flag the following `Published` clears (`:137`). For a cell kiosk it is a `navigate` that unmounts the grid, so no later frame can undo it, and the domain order `Archived(N)` → `Published(N+1)` would still eject. #3408's sketch ("leave only when the archived revision is the one shown") fails for the same reason: in a republish, the archived revision **is** the one shown. |
| 9 | What a frame carries | **Lean** | Published: `layout, revisionNumber, name, publishedAt`. Archived: `layout, revisionNumber, archivedAt`. Built at `SignalRLayoutLifecycleBroadcaster.cs:28-32,47-50` from the relays' notifications. The TS types at `layoutHub.ts:11-22` match. There is no `fab`, because frames are addressed to the fab group, and no tile set. **A frame cannot tell a republish's archive from a withdrawal. Only the server's current state can.** |

**Verdict: the claim holds in full.** Row 6 adds a second wall defect the issue does not name: a really archived layout also stays on the
wall instead of the placeholder PD-6 promises.

## User Scenarios & Testing

### User Story 1 — A republish keeps a kiosk on its layout and shows the new revision (Priority: P1)

An operator adds a tile to a layout and republishes it. Every kiosk showing that layout stays on it and shows the new tile set, whether
it is a cell kiosk at `/layouts/:id` or a wall at `/walls/:id`. A cell kiosk goes to the picker, and a wall shows its placeholder, only
when a read of the layout finds no Published revision.

**Why this priority**: this is the issue's defect. A cell kiosk on the floor goes to the picker and stays there until someone taps it. A
wall silently shows a layout the operator has replaced.

**Independent test**: `plan.md`, *Tests*, R1–R7, R12 and R13 (component tests, hub and query mocked), and the end-to-end procedure
below.

```gherkin
Feature: A kiosk re-reads a layout when a frame names it, and the read decides

  Background:
    Given layout L in fab munich, whose revision 1 is Published with one tile
    And a kiosk signed in for fab munich and connected to /hubs/layouts

  Scenario: a cell kiosk stays through a republish when the archive frame comes first (happy path)
    Given the kiosk shows L at /layouts/L
    When an operator publishes revision 2 of L with two tiles
    And the kiosk receives LayoutRevisionArchived(L, 1) and then LayoutRevisionPublished(L, 2)
    Then the kiosk re-reads L
    And it is still at /layouts/L
    And it shows revision 2's two tiles

  Scenario: a cell kiosk stays when the publish frame comes first
    Given the kiosk shows L at /layouts/L
    When the kiosk receives LayoutRevisionPublished(L, 2) and then LayoutRevisionArchived(L, 1)
    Then it is still at /layouts/L and shows revision 2

  Scenario: every frame arrives twice, and a copy of the archive frame arrives after revision 2 is shown (conflict, #3401/#3408)
    Given the kiosk shows L at /layouts/L
    When the kiosk receives Published(L, 2), Archived(L, 1), Published(L, 2), and later Archived(L, 1)
    Then it is still at /layouts/L and shows revision 2
    And no frame costs more than one re-read

  Scenario: a read already in flight when the frame arrives does not answer the frame (conflict, revision 2)
    Given the kiosk shows revision 1 of L at /layouts/L
    And a read of L is in flight that started before the republish committed, such as a reconnect re-read or a ladder retry
    When the kiosk receives LayoutRevisionPublished(L, 2)
    And the in-flight read answers with revision 1 still Published
    Then the kiosk re-reads L once more
    And it shows revision 2's two tiles

  Scenario: a kiosk that has left the layout does not re-read it (revision 2)
    Given a frame's re-read was folded into a read already in flight
    When the kiosk unmounts the layout before that read answers, because a cell navigated away or a wall changed scene
    Then the kiosk issues no further re-read

  Scenario: a wall shows the republished revision
    Given wall W, named "Line 3 rotation", shows L
    When the kiosk receives LayoutRevisionPublished(L, 2)
    Then the wall re-reads L
    And it shows revision 2's tile set under the heading "Line 3 rotation"

  Scenario: a withdrawn layout still takes a cell kiosk to the picker
    Given the kiosk shows L at /layouts/L
    When an operator archives revision 1 of L
    And the kiosk receives LayoutRevisionArchived(L, 1)
    Then the kiosk re-reads L
    And it does not leave before that read answers
    And, because the read finds no Published revision, it replaces the history entry with the picker
    And it does so within 1 s at p95 of the archive command completing (spec 003 FR-011)

  Scenario: a revert takes a cell kiosk off too
    Given the kiosk shows L at /layouts/L
    When an operator reverts revision 1 of L to Draft
    And the kiosk receives LayoutRevisionArchived(L, 1)
    Then the kiosk re-reads L, finds no Published revision, and replaces the history entry with the picker

  Scenario: an archive frame for a revision the kiosk is not showing still triggers a re-read
    Given the kiosk shows revision 1 of L and missed LayoutRevisionPublished(L, 2)
    When an operator archives revision 2 of L
    And the kiosk receives LayoutRevisionArchived(L, 2)
    Then the kiosk re-reads L, finds no Published revision, and replaces the history entry with the picker

  Scenario: a withdrawn layout on a wall shows the placeholder, and the wall stays (PD-6)
    Given wall W, named "Line 3 rotation", shows L
    When the kiosk receives LayoutRevisionArchived(L, 1)
    And the re-read finds no Published revision
    Then the wall shows "Layout is no longer available." under the heading "Line 3 rotation"
    And it offers no way back to the picker and does not navigate

  Scenario: a frame for another layout is ignored (bad request)
    Given the kiosk shows L
    When the kiosk receives LayoutRevisionPublished(M, 4) and LayoutRevisionArchived(M, 3) for another layout M
    Then the kiosk does not re-read and does not leave

  Scenario: another fab's republish reaches no kiosk of this fab (auth)
    Given layout K in fab dresden
    When an operator republishes K
    Then the munich kiosk receives no frame for K and does nothing
    # Unchanged by this spec: the hub sends each frame to the fab group of the layout (ADR-0152, spec 017 FR-008), and the re-read is
    # the existing GET /layouts/{id} with the kiosk's own token.
```

### User Story 2 — A re-read that a frame asked for, and that fails, is retried until it answers (Priority: P1)

If the re-read a frame triggers fails while the grid is on screen, the kiosk keeps the grid, as spec 502 decided. It then retries on spec
502's ladder until a read answers, and that answer decides as in US1.

**Why this priority, and why in the same slice**: US1 alone makes a cell kiosk's departure from a withdrawn layout depend on one `GET`.
Today the kiosk leaves on the frame with no read at all. Since #3297 (spec 502), a refetch that fails while data is held keeps the grid
and starts no retry (spec 502 FR-005). So US1 without US2 would leave a withdrawn layout on a cell kiosk until the next hub reconnect,
which on a healthy hub may be weeks. That would be a regression against spec 003 FR-011, which the issue's own comment asks the fix to
avoid. The two stories ship in one PR.

**Independent test**: `plan.md`, *Tests*, R8–R11 (fake timers), and step 6 of the end-to-end procedure.

```gherkin
Feature: A frame's re-read is retried until it answers

  Background:
    Given a cell kiosk showing layout L, whose revision 1 is Published

  Scenario: the re-read fails, and the grid stays while the kiosk retries (happy path of the failure mode)
    When the kiosk receives LayoutRevisionArchived(L, 1)
    And its re-read of L fails with HTTP 502
    Then it keeps the grid and its tiles on screen
    And it re-reads L after 0, 2, 5, 10 and 30 s (each ±20 %), then every 30 s
    And it logs "[resilience] query failed→retrying" with query "layout" and identifier L, once

  Scenario: a retried read finds the layout withdrawn
    When a retried re-read answers with no Published revision
    Then the kiosk replaces the history entry with the picker
    And it re-reads no more

  Scenario: a retried read finds the layout still published (conflict: it was a republish)
    When a retried re-read answers with revision 2 Published
    Then the kiosk shows revision 2 and re-reads no more
    And it logs "[resilience] query retrying→recovered" with query "layout" and identifier L, once

  Scenario: a later failure after the frame's re-read has answered is not retried (scope)
    Given the frame's re-read has answered
    When a later background refetch fails while the grid is held
    Then no ladder retry is scheduled, as spec 502 FR-005 decided

  Scenario: a re-read refused with 401, 403 or 404 is retried like any other failure (bad request / auth)
    When the frame's re-read fails with HTTP 403
    Then the kiosk keeps the grid and retries on the same ladder (spec 502 A-1)
```

### Edge cases (decided)

- **Frame order.** Any order gives the same result, because every frame for this layout asks for a re-read and the re-read decides.
- **A frame that arrives while a read is in flight (revision 2, closes A3).** RTK Query 2.14 does not start a second request for a cache
  key whose request is pending. It folds the refetch into the running request and resolves it with that request's answer (**A1**). That
  request started before the frame arrived, so it may predate the frame's commit. Left alone, its fulfilment would answer the frame: the
  kiosk would keep the old tile set or stay on a withdrawn layout, and nothing would retry. So a folded re-read is **issued once more
  after the read it was folded into**, and US2's debt stays owed until that later read answers (FR-010). Until then the kiosk shows the
  folded read's answer. That answer is a state that really committed, such as an archive that committed before the republish. So a cell
  that leaves on "no Published revision" in that window leaves on a state that existed, which FR-011 requires.
- **Duplicate frames and the late broker copy (#3401, #3408).** Each frame causes at most one request: its own, or the single re-issue
  after the read it was folded into. The re-issue is a plain refetch, so it does not cascade.
  - **A typical republish costs 2–3 `GET`s per kiosk showing the layout, up from 1 in revision 1.** The second frame usually lands
    within the first frame's `GET` (#3401: 104 ms and 118 ms), so it is folded and re-read once more. The kiosk cannot know that both
    frames come from one commit.
  - **The worst case stays 4**: 2 frames × 2 copies.
  - **No latency is added on the common path.** The first answer already follows the commit, so the new revision renders, or the cell
    leaves, on it. The re-issue only confirms.
  - A publish is an operator action. Spec 011 SC-005's ceiling of 30 requests a minute per kiosk is for an outage, and this is far below it.
  - **No debounce and no revision filter.** `plan.md`, *Design*, gives the reasons.
- **A frame during the first load.** Its re-read folds into the initial load and is issued once more after it.
- **A republish followed quickly by an archive**, or the reverse. Each frame re-reads, and the last answer decides.
- **A republish that swaps the camera in an existing cell.** The tile updates in place. `useCameraStream` reads `currentData`, so the
  previous camera's stream is not kept (spec 157 FR-001). Relied on, not changed.
- **A wall is not remounted by a republish.** `WallPage` keys `LayoutGrid` on the layout identifier (`WallPage.tsx:180`), which a
  republish does not change. Tile keys are the origin `row:col` (`wallGrid.ts:31-32`), so an unchanged tile keeps its WebRTC session.
- **A re-read answered 401, 403 or 404.** Retried like any failure (spec 502 A-1), while the held grid stays.

## Requirements

- **FR-001** On a `LayoutRevisionArchived` or `LayoutRevisionPublished` frame whose `layout` equals the layout `LayoutGrid` renders, the
  kiosk re-reads that layout. It does not navigate or call `onUnavailable` on the frame itself.
- **FR-002** Only a read of the layout decides whether it is unavailable. The existing effect at `LayoutGrid.tsx:108-112` does this, and is
  unchanged: when the layout is loaded, the read has no error, and there is no Published revision, the kiosk calls `onUnavailable` or, if
  none was given, runs `navigate('/', { replace: true })`.
- **FR-003** A frame's `revisionNumber`, its order relative to the other frame, and its repetition do not change what the kiosk does.
  Every frame for this layout asks for one re-read, and only a read that started after the frame arrived can answer it (FR-010).
- **FR-004** A frame that names another layout does nothing.
- **FR-005** If the re-read a frame asked for fails while the grid is held, the kiosk keeps the grid (spec 502 FR-001, unchanged). It
  retries on spec 502's ladder (0/2/5/10/30 s, ±20 %, unbounded) until a read answers, and then FR-002 decides. The ladder's existing
  `failed→retrying` and `retrying→recovered` lines report this with `query: 'layout'`.
- **FR-006** Once the frame's re-read has answered, a held grid in error is again not retried (spec 502 FR-005, unchanged). The reconnect
  re-read keeps its current behaviour.
- **FR-007** A wall gets FR-001 to FR-006 through `LayoutGrid` without any change to `WallPage.tsx`. Its `onUnavailable` stays a no-op, so
  an unavailable layout shows the placeholder under the wall's name (PD-6).
- **FR-008** None of the following changes: `layoutHub.ts`, `useLayoutLifecycle`, `useOverlayHubHandlers`, `PickerPage`, `WallPage.tsx`,
  `CellPage.tsx`, any server code, `Shared.Contracts`, `management-web`, or the e2e suite.
- **FR-009** Every new-behaviour test is observed failing on unfixed code, and the failure is quoted in the PR (ADR-0139). Four existing
  tests assert the defect itself. Phase 4a rewrites them rather than deleting them, and each is observed red on unfixed code (**A6**). No
  fix commit touches a test file.
- **FR-010** (revision 2) If RTK answers a frame's re-read with a request other than the one the re-read dispatched, the kiosk does two
  things. It issues one more refetch once that answer arrives, and it keeps US2's debt owed until a later fulfilment. The case is
  detected by request identity, comparing the refetch's own `requestId` with the `requestId` of the state its promise resolves with. It
  is never detected by comparing timestamps. A kiosk whose `LayoutGrid` has unmounted issues no such refetch. The re-issue is a plain
  refetch and is not checked again, so a frame costs at most one extra request.

## Success criteria

- **SC-001** The red tests in `plan.md`, *Tests*, fail on `332d22ff` for the stated reasons and pass after the fix. The guards pass both
  before and after.
- **SC-002** Every test that `plan.md`, *Must pass unmodified*, names passes without an edit.
- **SC-003** Each counterfactual in `plan.md`, *Counterfactuals*, turns its named test red, and the PR quotes the output.
- **SC-004** For `@smart-sentinel-eye/kiosk-web`: `vitest run`, `eslint src --max-warnings 0` and `tsc --noEmit` are clean, and
  `prettier --check` passes on the touched files.
- **SC-005** Phase 5 runs the end-to-end procedure below on a live stack and records what was seen, including the time from the archive
  frame to the picker. If the stack cannot be run, the note says so in those words.

## End-to-end procedure (phase 5)

On the Aspire stack. Use the stack that is running and never stop one you did not start (one stack per machine).

1. In `management-web`, create layout L with one tile, publish revision 1, and create wall W ("Line 3 rotation") with L as its only scene.
2. Open `kiosk-web` in two tabs: tab A at `/layouts/L` and tab B at `/walls/W`. Open DevTools Network and Console in tab A.
3. **US1, republish.** Branch a draft from L, add a second tile and publish it as revision 2. Expected: tab A stays at `/layouts/L` and
   shows two tiles, and tab B shows two tiles under "Line 3 rotation". Tab A's Network panel shows `GET …/layouts/L` after the frames.
   Record how many.
4. **US1, withdrawal.** Archive revision 2. Expected: tab A is on the picker, and tab B shows "Layout is no longer available." under
   "Line 3 rotation" with no Back button. Record the time from the frame to the navigation in tab A, from the Network timing of the
   re-read plus the frame's arrival in the WS panel.
5. Publish revision 3 of L to restore it, and reopen `/layouts/L` in tab A.
6. **US2.** In tab A, block the request URL of `GET …/layouts/L` (not `/hubs/layouts`), then archive revision 3. Expected: tab A keeps the
   grid, and its console shows `[resilience] query failed→retrying` with `query: 'layout'`. Unblock. Within one ladder step tab A is on
   the picker, and the console shows `retrying→recovered`.

The component tests carry the regression guard. No e2e spec is added: `plan.md`, *Rejected alternatives*, gives the reasons.

## Assumptions

- **A1** All of the following was **verified by reading** the installed 2.14.0 source. It was read from another worktree's
  `node_modules`, because this worktree has none installed.
  - RTK Query does not start a refetch for a cache key whose request is pending (`buildThunks.ts:1021-1023`, "Don't retry a request
    that's currently in-flight").
  - Such a refetch still returns an object carrying **its own** `requestId` (`buildInitiate.ts:450-457,481`). Its promise resolves with
    the state after the running request (`:465-477`), and that state's `requestId` is the running request's.
  - RTK uses exactly that identity test itself: `skippedSynchronously = stateAfter.requestId !== requestId` (`:457`).
  - The hook's `refetch()` returns this object (`buildHooks.ts:2002`).
  - After unmount, the hook clears its promise (`:1557-1560`, `:1969-1972`), and `refetch()` throws "Cannot refetch a query that has not
    been started yet" (`:1981-1983`). That is why FR-010 needs the mounted guard.
  - `startedTimeStamp` is on the query state, but it is `Date.now()` (`buildThunks.ts:402`), an epoch clock. FR-010 does not use it
    (`plan.md`, *Rejected alternatives*).
- **A2** The query result's `fulfilledTimeStamp` moves only when a request is fulfilled. A rejected request keeps the earlier `data` and
  `fulfilledTimeStamp` and sets only `status` and `error`. **Verified by reading** `buildSlice.ts:452-467` (2.14.0). US2's
  "answered" signal rests on this (`plan.md`, *Design*).
- **A3** (revision 2: **closed**, no longer an assumption). Revision 1 accepted that a frame's re-read could be answered by a read
  started before the frame. FR-010 removes that. What it costs is recorded under *Edge cases*: one more `GET` per folded frame, which is
  the common case for a republish's second frame. That is more often than the rare case first estimated, but the bound is unchanged.
- **A4** A `GET /layouts/{id}` through the gateway fits comfortably inside what FR-011 leaves after the push. Spec 515 measured the push
  at 24-111 ms warm, so about 890 ms remains. **Not measured**. SC-005 records the figure if a stack is available.
- **A5** Board membership of #3306 on Project #13 could not be read, because this agent's token lacks `read:project`. The lane's
  `agent:ready` selection stands in for it, as in specs 504, 509 and 515.
- **A6** Four existing tests assert the defect: `LayoutGridUnavailable.test.tsx:97`, `:111` and `:173`, and `LayoutGridLive.test.tsx:87`.
  Each makes a kiosk leave on an archive frame while its layout is still Published. They are declared here, so that phase 4 does not
  read their rewrite as weakening a gate (ADR-0144). Each keeps its subject (which frame, which caller) and asserts the new outcome.
  None is deleted. **Each keeps its original intent wherever that intent is still true.** A withdrawn layout still leaves, or still
  reaches the callback, now after the re-read answers. `plan.md`, *Rewritten tests*, gives the exact replacements. Accepted by the
  coordinator for revision 2.

## Out of scope (recorded, not fixed)

- **The reconnect re-read that fails while data is held** (spec 502's recorded residual): a layout republished or archived during an
  outage, whose reconnect re-read fails, stays as it was until the next reconnect. This spec's mechanism closes it if `onReconnected`'s
  `refetch()` goes through the same owed re-read. That is a one-line change, but it changes spec 003 FR-012's path and spec 502 FR-005's
  scope. **Follow-up issue.**
- **Spec 003 FR-011's kiosk half has never been measured end to end.** `SignalRRevocationIntegrationTests` measures archive to push on
  the server. Nothing measures archive to a cell kiosk on the picker, and this spec adds a `GET` to that path. **Follow-up**, for a human
  to decide whether it belongs in the e2e suite.
- **#3401's decision** (remove one of the two copies). Unchanged. This spec makes the kiosk indifferent to it.
