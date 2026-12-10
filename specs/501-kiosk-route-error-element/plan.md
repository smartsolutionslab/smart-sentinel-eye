# Implementation Plan: A crash inside a kiosk route must reach the kiosk's own recovery

**Spec**: [spec.md](./spec.md) | **Tasks**: [tasks.md](./tasks.md) | **Issue**: #3296 | **Lane**: autonomous (ADR-0144)

## Summary

The kiosk's data router has no `errorElement`, so React Router's own root boundary catches every route render error and shows its default
screen; `App.tsx`'s `ErrorBoundary` around `RouterProvider`, and the `KioskCrashRecovery` reload ladder behind it, never see the error.
Fix: one pathless root layout route whose `errorElement` logs the error and renders `KioskCrashRecovery`, with the four existing routes as
its children; move `DevCrashTrigger` into that root route's element so the manual crash procedure exercises the real path.

## Constitution and ADR check

| Rule | Status |
|---|---|
| §IV latency budget | N/A: failure path only (spec.md header). |
| Spec 011 FR-016 / FR-017 / SC-006 | Restored for route render errors; currently broken for all of them. |
| ADR-0074 (two apps) | kiosk-web only. management-web gets a one-clause comment correction, no behaviour change. |
| ADR-0166 (inline screens) | `KioskCrashRecovery` stays the kiosk's crash screen; no new surface. |
| ADR-0036 (smallest change) | One small new component, one route-table wrap, one line moved out of `App.tsx`. Existing routes keep their paths and elements. |
| ADR-0139 / ADR-0144 colour | **Behaviour-changing: red first.** |
| Bounded contexts / `Shared.Contracts` / backend | Untouched. |
| New ADR needed? | **No.** management-web already established the mechanism (`ShellLayout.tsx:111-129`). |

## Where the change lives

**1. New: `apps/kiosk-web/src/features/recovery/RouteCrashRecovery.tsx`**, beside `KioskCrashRecovery` and `DevCrashTrigger`.

```tsx
export function RouteCrashRecovery() {
  const error = useRouteError();
  const logged = useRef<unknown>(NOTHING_LOGGED); // module-level Symbol, so a thrown undefined still logs

  useLayoutEffect(() => {
    if (logged.current === error) return;
    logged.current = error;
    logResilienceEvent('crash', 'render-error', { message: describeRouteError(error), path: window.location.pathname });
  }, [error]);

  return <KioskCrashRecovery />;
}
```

`describeRouteError`: `isRouteErrorResponse(error)` → `` `${error.status} ${error.statusText}` ``; `Error` → `.message`; otherwise
`String(error)` (FR-003). Logged in a layout effect, which runs before the child's passive effect that logs `reload-scheduled`, so `render-error` precedes it.
A ref latch seeded with a unique sentinel (not `undefined`) keeps StrictMode's second run from logging twice and still logs a thrown
`undefined`. `path` is `window.location.pathname`, the same value `App.tsx`'s boundary logs.

**2. `apps/kiosk-web/src/app/router.tsx`**: wrap the existing four route objects, byte-for-byte unchanged, as children of one pathless
root route.

```tsx
[
  {
    element: (
      <>
        <DevCrashTrigger />
        <Outlet />
      </>
    ),
    errorElement: <RouteCrashRecovery />,
    children: [/* the four existing route objects, unchanged */],
  },
]
```

Absolute child paths under a pathless parent are valid in React Router 7 (the parent contributes an empty path prefix), so no address
changes (FR-001). A route's `errorElement` catches errors from its own element as well as its descendants, so `DevCrashTrigger` throwing
in the root element lands on `RouteCrashRecovery` (FR-004). A no-match is reported as a 404 on the root route and lands there too
(spec.md A1).

**3. `apps/kiosk-web/src/App.tsx`**: delete `<DevCrashTrigger />` (line 107) and its import (line 12). The `ErrorBoundary`, its `onError`
and its `KioskCrashRecovery` fallback stay (FR-005); they now back up errors the routes cannot catch.

**4. `apps/management-web/src/app/ShellLayout.tsx:18-19`**: the clause "which is what kiosk-web does" becomes false. Delete that clause;
nothing else in the comment changes. Comment-only.

`KioskCrashRecovery.tsx` and `DevCrashTrigger.tsx` are not edited. Their doc comments say "ErrorBoundary fallback" and
"ErrorBoundary/watchdog path"; both remain true in the general sense (an error element is a boundary), so they are left alone rather than
churned.

## Rejected alternatives

- **An `errorElement` on each of the four routes** (management-web's per-child shape). management-web puts it on the children so its nav
  survives; the kiosk has no chrome to preserve, so four copies buy nothing, and the no-match 404 would still land on the first `/` route's
  error element anyway.
- **Remove `App.tsx`'s outer `ErrorBoundary`.** It still catches what no route boundary can: an error element that throws, or the router
  itself. Removing it is a separate decision, not part of this fix.
- **Turn `router` into a factory** (management-web's `createAppRouter`). It would make tests cleaner, but it changes `App.tsx`'s wiring for
  a test convenience; the tests below work against the existing singleton.
- **A dedicated not-found screen for the 404 case.** New UI; see spec.md A1.

## Tests

**New file: `apps/kiosk-web/src/app/router.test.tsx`** (Vitest, jsdom). It renders `<RouterProvider router={router} />` from the real
`./router` export **and nothing else**. That is the discriminator: `App`'s outer boundary is absent, so "Recovering…" can only come from the
route tree. Today, every red test fails on an assertion, not an import or compile error.

Harness:

- `vi.mock('../features/cell/CellPage', …)` → a `CellPage` that throws `new Error('cell page exploded')` during render.
- `vi.mock('../features/picker/PickerPage', …)` → a `PickerPage` stub rendering `<p>picker</p>` (keeps the store and auth out of the test).
- Each test positions the singleton router with `await router.navigate(path)` **before** `render`. The router reads the browser location
  once, at creation (the reason management-web's `router.tsx` gives for its factory), so per-test navigation is the reliable way in. Do not
  use `vi.resetModules()` plus a re-import: it can load a second copy of React Router beside the statically imported `RouterProvider`.
- `console.error` mocked (React reports caught render errors there); `console.info` spied to read `[resilience]` events.
- `sessionStorage.clear()` before each test.

| # | Test | Path | Asserts | Today |
|---|---|---|---|---|
| R1 | A render error inside a route shows the kiosk's recovery screen, not the router's error screen | `/layouts/<any guid>` | `findByRole('heading', { name: /recovering/i })`; `queryByText(/unexpected application error/i)` is null; `sessionStorage['sse.crash.count'] === '1'` | **Red**: React Router's default screen renders; no "Recovering…" heading |
| R2 | A render error inside a route is logged once as a crash, naming the error | `/layouts/<any guid>` | exactly one `console.info('[resilience]', objectContaining({ subsystem: 'crash', transition: 'render-error', message: 'cell page exploded' }))` | **Red**: zero such calls |
| R3 | The dev crash trigger throws inside the router | `/?crash=render` | `findByRole('heading', { name: /recovering/i })` | **Red**: the trigger lives in `App.tsx`, so the picker stub renders |
| R4 | An address no route matches shows the recovery screen and logs 404 Not Found | `/no-such-route` | "Recovering…" heading; one `render-error` event with `message: '404 Not Found'` | **Red**: React Router's default 404 screen renders |
| G1 | A route that renders cleanly shows its page and logs no crash | `/` | `findByText('picker')`; no "Recovering…" heading; zero `render-error` events | **Green** before and after (guard against an over-eager error element or trigger) |

Further tests: `router.test.tsx` also covers `render-error` logged once, before `reload-scheduled`, with `path`; `RouteCrashRecovery.undefined.test.tsx` covers a thrown `undefined`; `App.boundary.test.tsx` covers the app boundary logging `path`.

R3 also depends on `import.meta.env.DEV` being true under Vitest, which it is (mode `test`).

**Must pass unmodified**: `apps/kiosk-web/src/features/recovery/KioskCrashRecovery.test.tsx` (the ladder), `apps/kiosk-web/src/App.test.tsx`
(every case renders the same router at `/`), and the rest of the kiosk-web suite.

**Counterfactual for the PR** (after green): remove `errorElement` from the root route and confirm R1, R2 and R4 go red again; move
`<DevCrashTrigger />` back to `App.tsx` and confirm R3 goes red. Revert both.

## Verification (phase 5)

Spec 011 quickstart §4 step 2, now through the route path: on the dev stack, open a published layout at
`<kiosk base>layouts/<id>?crash=render`. Expect "Recovering…", the console lines `[resilience] {subsystem: 'crash', transition:
'render-error', message: 'Dev crash trigger: ?crash=render'}` then `reload-scheduled`, and the same layout back without `?crash` inside
30 s. Note in the verification that the trigger now throws inside the router, which is the point.

## Risks

- **A1 (no-match → reload ladder)**: a mistyped kiosk address reloads once a minute instead of showing a 404. Accepted in spec.md.
- **StrictMode in development** double-invokes effects; the sentinel latch keeps `render-error` to one log per error.
