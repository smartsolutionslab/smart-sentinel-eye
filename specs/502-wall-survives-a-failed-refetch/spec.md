# Feature Specification: A kiosk keeps its wall through a failed refetch, and retries a load that left it nothing

**Feature Branch**: `fix/3297-kiosk-wall-survives-refetch-error`

**Created**: 2026-12-10

**Status**: Ready for plan. No `[NEEDS CLARIFICATION]` markers remain; one explicit assumption (A-1) is recorded for review.

**Issue**: #3297. **Lane**: autonomous (ADR-0144). Numbered 502, not 500: #3294 and #3296 were being specified concurrently and take the
numbers before it in issue order.

**Input**: "kiosk-web: one failed background refetch replaces a rendered wall with 'Layout is no longer available'" (#3297).

**Governing decisions**: ADR-0075 (RTK Query; a query keeps its last good `data` through a failed refetch, which is what makes rendering
through an error possible), ADR-0133 (a failure that can resolve by itself must resolve unattended; a wall must not wait for a person),
ADR-0143 (only idempotent methods are retried; every request retried here is a `GET`), ADR-0139 and ADR-0144 (red first). Spec 011
(frontend 24/7 resilience): FR-006's unbounded jittered ladder supplies the retry cadence, FR-017's `[resilience]` log line covers the new retry,
SC-005's request budget bounds it. **No new ADR**: the fix applies decisions already made to two call sites that missed them.

**Latency budget (§IV): N/A.** The change runs when a layout or wall `GET` fails or succeeds, not on the event-to-overlay path: no hub frame,
overlay-state update or composite does any new work. Keeping the grid mounted through an error avoids tearing down and re-negotiating every
WebRTC session; that is availability, not a budget leg.

**Scope guard**: #3306 (republish handling in `LayoutGrid`'s `onArchived`/`onPublished`) is a separate issue and is not touched here.

## The issue's premises, checked (2026-12-10, `origin/develop` at `397f8ad2`, by reading)

| # | Claim in #3297 | Verdict | Evidence |
|---|---|---|---|
| 1 | `LayoutGrid` shows the unavailable screen on any `error`, even with `data` | **True** | `LayoutGrid.tsx:124`, `error !== undefined \|\| …` |
| 2 | That unmounts every WebRTC session | **True** | The branch returns `<FullScreen>`, so every `Tile` unmounts and its WHEP session closes in its own effect cleanup |
| 3 | `WallPage.tsx:151-157` already renders from `data` through an error | **True** | `if (data === undefined)` gates the fallback; `error` is not read |
| 4 | The only refetch trigger is hub `onReconnected` | **True for `LayoutGrid`** | `LayoutGrid.tsx:102-105`; kiosk-web installs no `setupListeners` and no polling, and the gateway base query retries only a 401, once, after a silent renewal |
| 5 | Nothing retries afterwards | **True** for both `getLayout` and `getWall` | No timer, poll or retry anywhere on either query |
| 6 | At boot with the gateway down, `getLayout`/`getWall` are never retried | **Partly false** | Each is re-read **once** when the hub first connects: `layoutHub.ts:264-268` fires `onReconnected` on the first success after a failed start, and `WallPage` refetches on every `connected`. The hub and the REST endpoints share the LayoutComposition process but not its readiness (the hub handshake needs no database), so that one re-read can fail; if it does, nothing retries. Premise 5 is the defect. |
| 7 | The 502 arrives exactly in the reconnect window | **Plausible, not observed** | Reported in the issue and not reproduced here; the fix does not depend on it |

## User Scenarios & Testing

### User Story 1 — A rendered wall survives a failed background refetch (Priority: P1)

A kiosk is showing a layout. The hub reconnects after a backend restart and the kiosk re-reads the layout; that read fails. The wall keeps
showing the layout it already has, with every tile and its video still mounted.

**Why this priority**: it is the confirmed defect, and the one that blanks a wall that was working.

**Independent test**: a kiosk-web component test renders `LayoutGrid` with a Published layout, re-renders it with the same `data` plus an
`error`, and asserts the grid and the very same tile element are still in the document. Live: see "End-to-end procedure".

**Acceptance scenarios**

```gherkin
Scenario: a refetch that fails with a server error leaves the rendered grid in place
  Given a kiosk rendering a layout whose Published revision has two tiles
  When a background refetch of that layout fails with HTTP 502 and the query keeps its last data
  Then the grid and both tiles stay mounted, the same elements as before the failure
  And "Layout is no longer available." is not shown
  And the kiosk does not leave the layout (onUnavailable is not called, no navigation)

Scenario: a refetch that later succeeds renders the new answer (conflict: the newer revision wins)
  Given a kiosk that kept its grid through a failed refetch
  When the next refetch succeeds with a different Published revision
  Then the grid renders the new revision

Scenario: cached data with no Published revision still shows the fallback (must not regress)
  Given the query holds a layout with no Published revision, and an error
  Then "Layout is no longer available." is shown
  And the kiosk does not leave the layout while the error stands

Scenario: a refetch refused as 401 or 403 leaves the grid in place (auth)
  Given a kiosk rendering a layout
  When a background refetch fails with HTTP 403
  Then the grid stays mounted
  And each tile's own stream authorization still decides whether its video plays

Scenario: a refetch answered 404 leaves the grid in place (bad request)
  Given a kiosk rendering a layout
  When a background refetch fails with HTTP 404
  Then the grid stays mounted
```

*Why the auth and 404 cases keep the grid*: the layout's tile set is already in the browser, so keeping it on screen discloses nothing new;
video is authorized per stream (spec 233's refusal handling is unchanged). Layouts are archived, never deleted, and an archive reaches the
kiosk through the hub frame or a successful read, both of which keep their behaviour. This matches what `WallPage` already does.

### User Story 2 — A load that failed with nothing to show retries by itself (Priority: P2)

A cell kiosk or a wall loads while the backend is coming back. The first read of the layout or the wall fails, and there is no earlier
answer to show. The kiosk retries on the spec 011 ladder until the read succeeds, then renders, without anyone touching it.

**Why this priority**: it is the other half of the same outage; without it a kiosk whose one reconnect re-read failed stays dark until the
next hub reconnect.

**Independent test**: component tests with fake timers and jitter pinned: `LayoutGrid` (and, separately, `WallPage`) served an error with no
data calls `refetch` at 0, 2, 5, 10, 30 and 30 s, and stops once data arrives.

**Acceptance scenarios**

```gherkin
Scenario: a layout that failed to load is retried on the ladder until it arrives
  Given a kiosk whose layout read failed with HTTP 502 and returned no data
  Then the kiosk re-reads the layout at 0, 2, 5, 10 and 30 seconds, then every 30 seconds, each within ±20 %
  When a re-read succeeds with a Published revision
  Then the grid renders and no further re-read is scheduled

Scenario: a wall that failed to load is retried the same way
  Given a wall kiosk whose wall read failed and returned no data
  Then the kiosk re-reads the wall on the same ladder until it arrives

Scenario: a failure while data is held is not retried on the ladder (scope)
  Given a kiosk rendering a layout
  When a background refetch fails
  Then no ladder retry is scheduled; the next re-read is the next hub reconnect, as today

Scenario: leaving the page stops the retries
  Given a kiosk retrying a failed layout read
  When the grid unmounts (a scene change or navigation)
  Then no further re-read is made for it

Scenario: a refused first read is retried too (auth, assumption A-1)
  Given a kiosk whose first layout read failed with HTTP 403 and returned no data
  Then it is retried on the same ladder

Scenario: no identifier, no retry (bad request)
  Given a cell kiosk routed with an empty layout identifier
  Then the query is skipped and nothing is retried
```

### Edge cases

- **The error object changes on every failed attempt** (RTK Query stores a new one each time). The ladder must advance, not restart at 0 ms,
  or the kiosk would re-read at network round-trip pace: a request storm against a backend that is already failing.
- **A render in which the error is briefly absent while a re-read is in flight.** Same rule: the ladder position survives it.
- **`WallPage`'s own re-reads** (hub `connected`, `onReconnected`, the Retry button) still fire. RTK Query drops a re-read issued while
  one is pending, so they do not double the request rate.
- **The ladder starts at 0 ms**, as the hub's does: the first retry follows the first failure immediately, then backs off.
- **A wall's scene change remounts `LayoutGrid`** (`key={currentLayout}`); the new layout starts a fresh ladder. Intended.

## Requirements

- **FR-001** `LayoutGrid` MUST render the grid from `data` whenever `data` holds a Published revision with at least one tile, whatever the
  query's `error`. The fallback is shown only when there is no data, no Published revision, or no tiles.
- **FR-002** `LayoutGrid` MUST still leave an unavailable layout (call `onUnavailable` or navigate) only when the query is not in error,
  exactly as today.
- **FR-003** While a layout query (in `LayoutGrid`) or a wall query (in `WallPage`) holds an error and no data, the kiosk MUST re-read it on
  the spec 011 FR-006 ladder (0/2/5/10/30 s, then every 30 s, ±20 % jitter), never giving up, each attempt scheduled after the previous
  one settles.
- **FR-004** The ladder position MUST reset only when data arrives. A new error object, a re-render, or a render with the error briefly
  absent MUST NOT restart it.
- **FR-005** No ladder retry is scheduled while the query holds data, with or without an error.
- **FR-006** Retries MUST stop when the component unmounts or data arrives.
- **FR-007** The ladder MUST use the hub's values (`layoutHub.ts`: 0/2/5/10/30 s, ±20 %, unbounded), so a kiosk recovers its hub and its
  reads at one cadence. The hub itself is not changed. (Why the values are restated rather than imported: plan "Rejected alternatives".)
- **FR-008** The retry MUST be observable (spec 011 FR-017): one `[resilience]` line, subsystem `query`, transition `failed→retrying` when a
  retry episode starts, and one `retrying→recovered` when data arrives after at least one retry; each names the query (`layout` or `wall`)
  and its identifier.
- **FR-009** No backend, contract, hub message, user-facing copy or e2e spec changes. `WallPage`'s Retry button stays.
- **FR-010** The red tests MUST be observed failing on the unfixed code and their output quoted in the PR (ADR-0139).

## Assumptions

- **A-1 — every failure is retried, including 401, 403 and 404.** The kiosk cannot tell a transient 4xx during a restart (a route not yet
  loaded behind the gateway) from a permanent one. At steady state the ladder costs two `GET`s a minute, inside spec 011 SC-005's 30. A 401
  already gets one silent renewal in `gateway.ts`; a session that is really over is taken off the screen by the app-level flow of
  ADR-0133, not by this retry. ADR-0133's "refused, do not retry" rule is about the identity provider, where a retry puts a login box on
  a wall; nothing comparable happens here. `WallPage`'s manual Retry already retries any error. Overturn in review if refusals should be
  terminal, as `useWhepSession` treats them for streams.

## Success criteria

- **SC-001** The new tests are red before the fix and green after; every existing kiosk-web and `apps/shared` test passes **unmodified**,
  including `LayoutGridUnavailable.test.tsx`, `LayoutGridPage.test.tsx`, the `CellPage*` suites and `WallPage.test.tsx`.
- **SC-002** With jitter pinned, a layout that never loads is re-read 5 times in its first minute (0, 2, 7, 17, 47 s) and twice a minute after that
  (spec 011 SC-005).
- **SC-003** (phase 5, live) A grid survives a forced 502 on its reconnect re-read with no tile remounted; a cell kiosk whose layout reads
  are forced to fail renders on its own within one ladder step of the reads succeeding.

## End-to-end procedure (phase 5)

Against the Aspire stack, with the kiosk open in a browser whose requests can be intercepted (Playwright `page.route` or DevTools request
blocking):

1. **US2.** Answer `GET …/layouts/{id}` with 502 for the first three requests, then let them through. Open `/layouts/{id}`. Expect the
   fallback, `[resilience] … failed→retrying` in the console, re-reads at about 0, 2 and 7 s, then the grid and `retrying→recovered`.
   Repeat for `/walls/{id}` with `GET …/walls/{id}`.
2. **US1.** Open a wall showing a layout with live tiles. Start answering `GET …/layouts/{id}` with 502. Restart the layout-composition
   resource from the Aspire dashboard; when the hub reconnects, its re-read fails. Expect the grid, its video and the tile elements to stay;
   no "Layout is no longer available."

Not added to the e2e suite: CI's full-stack job cannot restart a resource mid-spec, and the component tests carry the regression guard.

## Out of scope

- #3306 (republish frames and `onPublished` in `LayoutGrid`).
- Retrying a failed re-read while data is held. **Known residual**: a layout republished during an outage, whose reconnect re-read then
  fails, stays on its old revision until the next reconnect. #3306 covers republishes after the hub is back; this residual is recorded,
  not covered.
- The fallback's wording while a retry is pending ("Layout is no longer available." is shown during a boot-time outage).
- One shared ladder module for the hub and this retry: a refactor, so a separate issue under ADR-0144 (plan "Rejected alternatives").
