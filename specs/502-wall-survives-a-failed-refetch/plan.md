# Implementation Plan: A kiosk keeps its wall through a failed refetch, and retries a load that left it nothing

**Spec**: [spec.md](./spec.md) | **Tasks**: [tasks.md](./tasks.md) | **Issue**: #3297 | **Lane**: autonomous (ADR-0144)

## Summary

`LayoutGrid` treats any query `error` as "unavailable", so one failed re-read replaces a working grid with the fallback and unmounts every
tile. Neither the layout query nor the wall query is ever retried after a failure. Fix: drop the `error` clause from `LayoutGrid`'s fallback
condition (the pattern `WallPage` already follows), and add one small kiosk-web hook that re-reads a query on the hub's ladder values while
it holds an error and no data, used by `useLayoutData` and `WallPage`.

## Constitution and ADR check

| Rule | Status |
|---|---|
| §IV latency budget | N/A: layout/wall `GET` failure and recovery only; nothing on the event-to-overlay path changes. |
| §Availability (24/7), ADR-0133 | Served: a recoverable failure now recovers unattended. |
| ADR-0143 (retry only idempotent methods) | Respected: only `GET`s are re-issued. |
| ADR-0075 (RTK Query) | Used as designed: last good `data` survives a failed refetch; a refetch issued while one is pending is dropped. |
| Spec 011 FR-006 / FR-017 / SC-005 | Ladder values reused; new `[resilience]` transitions logged; ≤ 2 requests/min at steady state. |
| ADR-0074 (two apps) / bounded contexts / `Shared.Contracts` | kiosk-web plus one union member in `apps/shared`. No .NET, contract or hub change. |
| Spec 492 (frontend imports) | No re-export, no extension in relative imports. |
| ADR-0139 / ADR-0144 §Testing | Behaviour-changing: **red**. No refactor travels with the fix (see Rejected alternatives). |
| New ADR needed? | **No.** |

## Where the change lives

| File | Change |
|---|---|
| `apps/kiosk-web/src/features/cell/LayoutGrid.tsx` | Line 124: remove `error !== undefined \|\|`. The leave-effect at lines 108-112 keeps its `error === undefined` guard unchanged (FR-002). |
| `apps/kiosk-web/src/features/recovery/useRetryUntilLoaded.ts` | **New** hook (below). |
| `apps/kiosk-web/src/features/cell/layoutGrid/useLayoutData.ts` | Call the hook with the layout query's `error`, `data`, `refetch`, `query: 'layout'` and the identifier. Hooks run before `LayoutGrid`'s early returns, so this is the right seat. |
| `apps/kiosk-web/src/features/wall/WallPage.tsx` | Destructure `error` from `useGetWallQuery`; call the hook with `query: 'wall'`. |
| `apps/shared/src/observability/resilienceLog.ts` | Add `'query'` to `ResilienceSubsystem` (`'navigation'` was added the same way). The line's shape is unchanged. |

Untouched: `apps/shared/src/realtime/layoutHub.ts`, `apps/shared/package.json`, every existing test file.

### The hook

```ts
export interface UseRetryUntilLoadedOptions {
  query: 'layout' | 'wall';
  identifier: string;
  error: unknown;
  data: unknown;
  refetch: () => unknown;
}
export function useRetryUntilLoaded(options: UseRetryUntilLoadedOptions): void;
```

Shape mirrors `useTemplateMissRefetch` (latest `refetch` held in a ref, a `cancelled` flag, the timer cleared in cleanup, an attempt's answer
awaited through `Promise.resolve(...).catch(() => undefined)`):

- **Ladder**: `[0, 2_000, 5_000, 10_000, 30_000]` ms, the last step repeating, each delay `× (0.8 + Math.random() × 0.4)`, rounded. The
  hub's values (FR-007). One why-comment naming `layoutHub.ts` as the source of the values.
- `failing = error !== undefined && data === undefined`.
- **Ladder position in a ref**, reset to 0 only when `data !== undefined` (FR-004). Not an effect-local counter: an effect that restarts
  must resume where the ladder was, or a render with the error briefly absent becomes a 0 ms hot loop.
- **One effect keyed on `failing`, `query`, `identifier`**, never on the error object. While `failing`: schedule the delay for the current
  position; when it fires, advance the position, call the latest `refetch`, await its settlement, then, unless cancelled, schedule the next
  step (FR-003). Cleanup cancels (FR-006).
- **Logging** (FR-008): `logResilienceEvent('query', 'failed→retrying', { query, identifier })` once when an episode starts;
  `logResilienceEvent('query', 'retrying→recovered', { query, identifier, attempts })` when data arrives after at least one retry. An
  episode is a run of failing renders ended by data; an effect restart inside it does not log again.
- No `try`/`catch` beyond the awaited settlement: a skipped query never has an `error`, so `refetch` on an unstarted query is unreachable.
- Comments: a short why at the position ref and at the ladder; no spec, task or issue numbers in source.

RTK detail relied on, and what happens if it is wrong: after a failed first load, a refetch keeps `error` but reports `isLoading: true` again
(`isLoading` is `(... || lastResult.isError) && !hasData && isFetching`), so the screen decides on `error` first: the fallback stays up through
every retry, the loading screen is for a first load with no error, and `failing` stays true. If `error` were cleared while pending, the position-in-a-ref rule still prevents a restart at
0 ms; test R6 pins that.

### Rejected alternatives

- **Import the hub's `jitteredRetryDelayMs` by exporting it from `layoutHub.ts`.** The obvious reuse, and the first design. Every kiosk-web
  test that mocks `layoutHub` does so with a bare factory (`WallPage.test.tsx`, `cellPageHarness.tsx`, `LayoutGridResolvedTextRace`,
  `LayoutGridLabelPairing`, `LayoutGridWallCredential`, `PickerPage.test.tsx`, `useLayoutLifecycle.test.tsx`). Vitest throws on access to an
  export such a factory does not define. `WallPage.test.tsx` mounts a real `LayoutGrid` whose real layout query fails in jsdom and stays
  failed in the shared store, so the hook would reach the missing export there: existing tests edited, or broken.
- **Move the ladder into its own `apps/shared` module and import it from both.** The right end state. It is a refactor, and ADR-0144 says
  a refactor and a fix are two issues. **Follow-up**: open one for it after this merges; it removes the duplicated constants below.
- **Accepted: restate the five values in the hook.** Five numbers and one jitter line, pinned by R2; the hub's are pinned by
  `layoutHub.test.ts`. An accidental edit to either fails its own test; a deliberate change to one does not reach the other until the
  follow-up unifies them.
- **Retry whenever `error` is set, data or not.** Would also close the reconciliation residual in spec "Out of scope", but the issue and the
  brief scope the retry to "error and no data". Recorded as the residual.
- **RTK Query `retry()` on the base query.** Changes every endpoint in both apps, retries inside one query lifetime (so `isLoading` and
  `error` would mean something different everywhere), and is bounded. Far beyond this defect.
- **`pollingInterval` while failing.** A fixed cadence, not a backoff.
- **Treat 401/403/404 as terminal.** See spec A-1.

## Tests

Two **new** files; no existing test file is edited. Harnesses are copied from the neighbours named, not shared.

**`apps/kiosk-web/src/features/cell/LayoutGridRefetchFailure.test.tsx`**. Harness from `LayoutGridUnavailable.test.tsx` (hoisted `h`,
`serve()`, `layoutOf`/`tileAt`, `useLayoutLifecycle` and `./CameraTile` mocked), plus: `vi.mock` of
`@smart-sentinel-eye/shared/observability/resilienceLog` as in `useTemplateMissRefetch.test.ts`; `vi.useFakeTimers()`;
`vi.spyOn(Math, 'random').mockReturnValue(0.5)` so each delay is exactly the ladder value; `refetch` returns `Promise.resolve()`; steps
advanced with `await vi.advanceTimersByTimeAsync(...)` (never `waitFor` under fake timers: `src/test/setup.ts` says why).

| # | Test (sentence-style) | Red today because |
|---|---|---|
| R1 | *Keeps the rendered grid and its tiles mounted when a background refetch fails* — serve a two-tile Published layout, capture the `camera-tile` elements, re-serve the same `data` with `error: { status: 502 }`, rerender; `layout-grid` present, each tile `toBe` its captured element, `Layout is no longer available.` absent, `onUnavailable` not called. | the fallback renders and the tiles are gone |
| R2 | *Re-reads a layout that failed with nothing to show on the 0, 2, 5, 10 and 30 second ladder, and keeps going every 30 seconds* — serve `{ error: { status: 502 } }` with no data; `refetch` calls: 1 after 0 ms, still 1 at 1 999 ms, 2 at 2 000, 3 at +5 000, 4 at +10 000, 5 at +30 000, 6 at +30 000, 7 at +30 000. | `refetch` is never called |
| R3 | *Stops re-reading and renders the layout once a re-read succeeds* — as R2 to the second call; serve a Published layout, rerender; advance 120 s; exactly 2 calls, `layout-grid` present. | `refetch` is never called |
| R4 | *Stops re-reading when it unmounts* — as R2 to the first call; unmount; advance 120 s; exactly 1 call. | first assertion fails (0 calls) |
| R5 | *Logs when it starts re-reading and when the layout recovers* — as R3; `logResilienceEvent` called once with `('query', 'failed→retrying', objectContaining({ query: 'layout', identifier: 'cam-1' }))` and once with `('query', 'retrying→recovered', objectContaining({ query: 'layout', identifier: 'cam-1' }))`. | neither line is logged |
| R6 | *Neither a new error on each failed attempt nor a render with the error briefly absent restarts the ladder* — after the first call, rerender with a fresh error object, then with `{ data: undefined, error: undefined }`, then a fresh error; the second call lands 2 000 ms after the first, not earlier. | `refetch` is never called |
| G1 | *Does not re-read on the ladder while it holds data, even with the refetch in error* — serve Published `data` plus `error`; advance 120 s; `refetch` not called. | **green today: a guard** (FR-005) against an over-broad fix |

**`apps/kiosk-web/src/features/wall/WallPageRetry.test.tsx`**. Harness from `WallPage.test.tsx` as is (its bare `layoutHub` mock is fine:
the hook does not import `layoutHub`), plus the timer, `Math.random` and `resilienceLog` setup above.

| # | Test | Red today because |
|---|---|---|
| W1 | *Re-reads a wall that failed with nothing to show on the same ladder until it arrives* — `getWallMock` returns `{ data: undefined, isLoading: false, error: { status: 502 }, refetch }`; wall `refetch` calls at 0 and 2 000 ms; then serve a wall and rerender; no further wall `refetch` call after 120 s; the wall's name is rendered. | `refetch` is never called |

W1 counts the **wall** query's `refetch` only. Once the wall arrives, a real `LayoutGrid` mounts with a real layout query that fails in jsdom
and starts its own ladder; that is the layout's `refetch`, a different function, and harmless.

**Characterisation, unmodified**: every existing kiosk-web test, and `apps/shared`'s suite (the union change is type-only).

**Counterfactuals** (phase 4, quoted in the PR): (a) restore `error !== undefined ||` at `LayoutGrid.tsx:124` → R1 red; (b) reset the
ladder position at the top of the effect instead of on data → R6 red; (c) widen `failing` to `error !== undefined` → G1 red. Revert each.

## Verification (phase 5)

- `pnpm --filter kiosk-web test` and `apps/shared`'s suite (or the workspace equivalents); `tsc --noEmit`, `eslint --max-warnings 0` and
  `prettier --check` for both packages.
- The live procedure in spec "End-to-end procedure", both stories; quote the console's `[resilience]` lines. If it is not run, the
  verification note says so in those words; the component tests are the evidence and CI's e2e run the no-regression check.

## Risks

- **Two copies of the ladder values** until the follow-up refactor. Each copy is pinned by its own test.
- **A permanent 404/403 is re-read every 30 s forever** (spec A-1). Two `GET`s a minute per kiosk, visible in the `[resilience]` log.
- **The residual** in spec "Out of scope": a failed reconcile re-read while data is held is not retried.
- **Existing tests that mount a real layout query** (`WallPage.test.tsx`) now start the hook's ladder when that query fails in jsdom. The
  hook calls the real `refetch` on real timers until RTL's cleanup unmounts it; expected harmless, and T001/T010 compare pass counts to
  catch it if not.
