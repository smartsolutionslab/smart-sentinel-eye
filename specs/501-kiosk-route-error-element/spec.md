# Feature Specification: A crash inside a kiosk route must reach the kiosk's own recovery

**Feature Branch**: `fix/3296-kiosk-route-error-element`

**Created**: 2026-12-10

**Status**: Ready for plan. No `[NEEDS CLARIFICATION]` markers remain. One decided consequence (A1) is flagged for the reviewer.

**Issue**: #3296. **Lane**: autonomous (ADR-0144).

**Input**: "kiosk-web: a render error inside any route never reaches KioskCrashRecovery; the wall shows React Router's default error
screen forever" (#3296).

**Governing decisions**: spec 011 FR-016 (a kiosk render crash reloads itself, with backoff), FR-017 (every crash recovery is logged) and
SC-006 (an injected crash recovers within 30 s) are the requirements this restores. ADR-0074 (kiosk-web is the wall app), ADR-0166 (the
kiosk surfaces state on its own inline screens, `KioskCrashRecovery` among them), ADR-0036 (smallest change), ADR-0139/ADR-0144 (red
first). **No new ADR is needed**: the fix uses React Router's own containment mechanism, which management-web already uses for the same
requirement and documents (`apps/management-web/src/app/ShellLayout.tsx:111-129`).

**Latency budget (§IV): N/A.** The change is on the failure path only. When no route throws, the one added pathless route renders a
fragment once per route mount; nothing on the event → overlay path runs per event that did not before.

## The issue's premises, checked (2026-12-10, `origin/develop` at `397f8ad2`)

| # | Claim in #3296 | Verdict | Evidence |
|---|---|---|---|
| 1 | The kiosk's data router has no `errorElement` on any route | **True** | `apps/kiosk-web/src/app/router.tsx:7-30`: four flat routes, none with `errorElement`. |
| 2 | The app wraps `RouterProvider` in its own `ErrorBoundary` whose fallback is `KioskCrashRecovery` | **True** | `apps/kiosk-web/src/App.tsx:98-109`. |
| 3 | A data router catches a route's render error in its own boundary first | **True** | React Router 7 (`react-router-dom` 7.18.5) always wraps the root match in its own error boundary and renders its default error element ("Unexpected Application Error!") when the route has none. management-web hit exactly this after its router conversion; its crash test (`apps/management-web/src/App.test.tsx:302-336`) is what found it. |
| 4 | So `KioskCrashRecovery` and its reload ladder never run for a route error | **True, and also no log** | The outer boundary's `onError` never fires either, so no `[resilience] {subsystem: 'crash'}` event is written: FR-017 is broken as well as FR-016. |
| 5 | "The crash test passes because `DevCrashTrigger` is a sibling of `RouterProvider`" | **True** | "The crash test" is spec 011's manual quickstart §4, recorded in `specs/011-frontend-247-resilience/verification-note.md` §4. `DevCrashTrigger` throws in `App.tsx:107`, outside the router, so the outer boundary catches it. **No automated test renders a route that throws**: `KioskCrashRecovery.test.tsx` renders the component directly, and `apps/kiosk-web/src/App.test.tsx` has no crash case. |
| 6 | Wire drift or a null dereference in `LayoutGrid`, `Tile` or `CameraViewer` leaves the wall on the default screen | **True by reading** | Every one of those renders under `CellPage` or `WallPage`, which are route elements. |

**Two records that relied on the broken path, recorded so they are not cited as evidence it works.** Spec 141's blast-radius paragraph
(`specs/141-a-safe-looking-branch-says-so/spec.md:65-72`) describes a `CellPage` render throw reaching `App.tsx`'s boundary and a reload
loop; by the reading above it reached React Router's default screen instead. That spec is history and is not edited. The comment at
`apps/kiosk-web/src/features/cell/layoutGrid/useTileLiveElements.ts:47-50` assumes the reload; it becomes true with this fix.

## User Scenarios & Testing

### User Story 1: a wall whose route crashes recovers itself (Priority: P1)

A kiosk is showing a layout or a wall. Something in the route's render throws. The display shows the kiosk's own "Recovering…" screen,
logs the crash, and reloads itself on the existing 5/15/60 s ladder, instead of sitting on a library error page until someone walks up to
it.

**Why this priority**: it is the whole defect. One story, one slice.

**Independent test**: a kiosk-web Vitest file that renders the real exported `router` inside `RouterProvider` **alone**, without `App`'s
outer boundary, so a "Recovering…" screen can only have come from the route tree. End to end: spec 011 quickstart §4 against the dev
stack, with the trigger now inside a route (SC-002).

**Acceptance scenarios**

```gherkin
Scenario: a render error inside a route reaches the kiosk's recovery (happy path of the fix)
  Given the kiosk is at a layout address
  When the layout route's page throws while rendering
  Then the "Recovering…" screen is shown, not React Router's "Unexpected Application Error!"
  And a reload is scheduled on the existing ladder (crash count 1, 5 s)
  And exactly one [resilience] event {subsystem: 'crash', transition: 'render-error'} is logged, naming the thrown message

Scenario: the dev crash trigger exercises the route path
  Given a development build at any kiosk address with ?crash=render
  When the kiosk renders
  Then the throw happens inside the router and the "Recovering…" screen is shown

Scenario: an address no route matches (bad-request analogue; decided consequence A1)
  Given the kiosk is at an address that matches no route
  When the router renders
  Then the "Recovering…" screen is shown, not React Router's 404 screen
  And the logged crash event names "404 Not Found"

Scenario: a route that renders cleanly is untouched (must not regress)
  Given the kiosk is at the picker address without ?crash
  When the router renders
  Then the picker is shown, no "Recovering…" screen, and no crash event is logged
```

*Auth*: N/A. The router renders only inside `AuthGate`'s authenticated branch (`App.tsx:98`), which is unchanged; the reload re-enters the
same sign-in path a crash reload already uses.

### Edge cases

- **A crash outside any route element** (the error element itself throwing, or `RouterProvider` internals): still caught by `App.tsx`'s
  outer `ErrorBoundary`, which stays and still falls back to `KioskCrashRecovery` (FR-005). It is no longer dead code for its stated case;
  it is now the backstop for what the routes cannot catch.
- **A navigation while the recovery screen is up** resets React Router's boundary and re-renders the route, unmounting
  `KioskCrashRecovery` and clearing its pending reload. A route that now renders is itself a recovery; the crash count stays in
  `sessionStorage` and the existing 5-minute stability window applies. Accepted, not new: the outer boundary had no such reset, but nothing
  on the kiosk navigates from a crashed tree.
- **Errors thrown from effects, event handlers or promises** are not render errors; neither boundary catches them, today or after. Out of
  scope.
- **Loader and action errors**: the kiosk has none. Were one added, it would reach the same error element.
- **Blast radius**: a crash in one tile takes the whole display to recovery, as spec 011 FR-016 intended with the outer boundary.
  Per-tile containment is out of scope.

### Decided consequence A1, flagged for the reviewer

**An address no route matches now reaches the recovery ladder** instead of React Router's default "404 Not Found" screen. This is not a
choice the fix can avoid: the router reports a no-match as an error on the root route, and the root route is where the error element
goes. The alternative is a dedicated kiosk not-found screen, which is new UI and out of scope. Accepted because (1) the wall should not show
the library's own words, the same reasoning `App.tsx:70-73` applies to identity failures; (2) the ladder caps at 60 s, so a mistyped kiosk
address costs one reload a minute, not a hot loop; (3) the log names `404 Not Found`, so the cause is recoverable from the logs rather
than from a screen nobody is watching. If the reviewer wants a static not-found screen instead, that is a separate issue.

## Requirements

- **FR-001** The kiosk router MUST have one root layout route carrying an `errorElement`, with the four existing routes as its children.
  Every existing address MUST resolve to the same element it does today.
- **FR-002** The root route's error element MUST render `KioskCrashRecovery`, unchanged: same ladder, same `sessionStorage` keys, same
  `?crash` stripping, same reload.
- **FR-003** The error element MUST log exactly one `logResilienceEvent('crash', 'render-error', { message, path })` per caught error, ordered before `reload-scheduled`, the shape
  `App.tsx`'s boundary also logs (`path` is `window.location.pathname` in both), so log consumers see one shape whichever boundary caught it. `message` is the `Error`'s message; for a
  route error response it is `"<status> <statusText>"`; otherwise `String(error)`.
- **FR-004** `DevCrashTrigger` MUST render inside the root route's element, not beside `RouterProvider`. It stays development-only and its
  body is unchanged.
- **FR-005** `App.tsx`'s `ErrorBoundary`, with its `onError` log and `KioskCrashRecovery` fallback, MUST stay.
- **FR-006** No change to `KioskCrashRecovery`, to management-web's behaviour, to the backend, or to any e2e spec. Existing tests pass
  unmodified.
- **FR-007** The red tests MUST be observed failing on the unfixed code, for the reason named in tasks.md, and their output quoted in the
  PR (ADR-0139).

## Success criteria

- **SC-001** `apps/kiosk-web/src/app/router.test.tsx` is red before the fix on its four behaviour tests and green after; its guard test is
  green both times; `KioskCrashRecovery.test.tsx` and `App.test.tsx` pass unmodified.
- **SC-002** Phase 5, dev stack: `<kiosk base>layouts/<id>?crash=render` shows "Recovering…", the console shows `[resilience]` `crash` /
  `render-error` then `reload-scheduled`, and within 30 s (SC-006 of spec 011) the display is back on the same layout without the `crash`
  parameter.

## Out of scope

- A dedicated kiosk not-found screen (see A1).
- Containment narrower than the whole display (per tile, per route).
- Errors that are not render errors.
- management-web, beyond correcting one comment that describes kiosk-web's old composition (plan.md).
- A Playwright spec for crash recovery. The Vitest file renders the real exported router; the browser run is phase 5's observation.
