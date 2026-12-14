# Implementation Plan: A republish keeps the kiosk on its layout

**Spec**: [spec.md](./spec.md) | **Tasks**: [tasks.md](./tasks.md) | **Issue**: #3306 | **Branch**: `fix/3306-kiosk-republish`

**Revision 2 (2026-12-14)** adds the following:
- *A frame is answered only by a read that started after it* (closes spec A3).
- `rereadLayout`'s fold check and mounted guard in §2.
- The rejected clock-based alternative.
- A shared frame-fixture module.
- R12 and R13.
- The `refetchResult` helper in every frame-firing test.
- M4's restored leave.
- Counterfactuals (f) and (g).

## Summary

`LayoutGrid` stops acting on what a layout frame says and starts acting on what the layout *is*. An `Archived` or `Published` frame for
the rendered layout asks for a re-read. The existing "no Published revision" effect then decides whether the kiosk leaves (cell) or shows
its placeholder (wall). Only a read that started after the frame may answer it. If RTK folds the re-read into a read already in flight,
the kiosk reads once more after it. If the frame's re-read fails while the grid is held, the kiosk retries on spec 502's ladder until a
read answers. Frontend only: three production files in `apps/kiosk-web`, no server, contract or `apps/shared` change.

## Constitution and ADR check

| Principle / ADR | Check | Status |
|---|---|---|
| §I On-prem first | No new dependency or call. The re-read is the existing `GET /layouts/{id}` through the gateway. | ✅ |
| §II DDD + value objects | Frontend only. No domain model touched. | N/A |
| §III Bounded-context isolation | No backend context is touched. kiosk-web keeps importing only `@smart-sentinel-eye/shared`. The frames it consumes are the existing `LayoutRevisionPublished`/`LayoutRevisionArchived`, relayed by LayoutComposition from `LayoutRevisionPublishedV2`/`LayoutRevisionArchivedV1` after the commit (spec 515). No new domain or integration event. | ✅ |
| §IV Latency budget | **N/A**, with reasons in spec.md's header. The path's own SLO is spec 003 FR-011, costed under *Latency* below. | ✅ |
| §V Spec-driven | spec.md, this plan, tasks.md. Every task names a role and its files. | ✅ |
| §VI Aspire composition root | No resource added. | N/A |
| §VII Observability | No new log line. US2 reuses the ladder's `[resilience] query failed→retrying` / `retrying→recovered` lines (spec 502 FR-008), with `query: 'layout'`. | ✅ |
| §VIII Trust boundaries | Unchanged. The hub keeps `sse.layouts.read` and fab-group addressing (ADR-0152), and the re-read carries the kiosk's own token. | ✅ |
| §IX Forward-compatible interfaces | N/A. | N/A |
| §Testing | **Red** (behaviour-changing). Characterisation: *Must pass unmodified* below. | ✅ |
| ADR-0075 (RTK Query) | `refetch()` is the read path, as the picker and the reconnect path use it. RTK's pending-request rule and its identity test (spec A1) are what the fold check reads. | ✅ |
| ADR-0112 §3 | The frame is lean and carries no tile set (`layoutHub.ts:5-10`), so a kiosk must re-read to render a new revision. This plan does exactly that. | ✅ |
| ADR-0088, ADR-0185, #3401 | Frames reorder and may repeat, minutes late. The design is indifferent to both (*Design*). | ✅ |
| ADR-0036 (smallest change) | Three production files. No new hook, no new log line. The one new test-support module replaces fixture code that would otherwise be copied into four test files. | ✅ |
| ADR-0144 (lane) | No ADR, constitution or gate change. Four existing tests are rewritten, as spec A6 declares and the coordinator has accepted, and none is deleted. | ✅ |

## Design

### A frame asks for a re-read, and the read decides

The kiosk cannot learn from a frame whether its layout is still live (spec, claim row 9). In a republish, `Archived(N)` names exactly the
revision on screen. In a withdrawal it does too. The difference is whether some other revision is Published *now*, and only a read of the
layout answers that. Since spec 515 every frame follows its commit, so a read that **starts after** a frame arrived sees that frame's
committed state.

So for either frame type, whenever `message.layout === layoutIdentifier`: re-read. `LayoutGrid.tsx:108-112` is unchanged and remains the
only place that decides "unavailable". It fires when a read lands with data, no error and no Published revision. A republish's re-read lands
revision N+1, so the effect stays quiet and the grid renders N+1. A withdrawal's or revert's re-read lands no Published revision, so the
effect calls `onUnavailable` (wall, which shows the placeholder per PD-6) or navigates to the picker (cell).

This is what `PickerPage.tsx:27-35` already does for the picker, and what `onReconnected` (`LayoutGrid.tsx:102-105`) already does for
missed frames.

### A frame is answered only by a read that started after it (revision 2)

`refetch()` does not always start a read. If one is already pending for the layout, such as a reconnect re-read, a ladder retry, the
initial load or the previous frame's re-read, RTK starts nothing. It resolves the frame's refetch with the running read's answer (spec
A1). That read started before the frame arrived, so it may predate the frame's commit.

The kiosk tells the cases apart the way RTK itself does, by **identity**. `refetch()` returns an object carrying the `requestId` it
dispatched, and its promise resolves with the query state after the read that actually ran, which carries that read's `requestId`. If the
two differ, the re-read was folded. In that case, once the folded read has answered, and only if `LayoutGrid` is still mounted:

1. re-arm US2's debt against the folded read's fulfilment, so that read cannot pay it; and
2. call `refetch()` once more. Anything that starts now started after the frame.

The re-issue is a plain `refetch()` and is not checked again. A second fold is possible only if another read started between the folded
read settling and this callback. Such a read also started after the frame, so it may answer it. Each frame therefore costs at most one
extra request, and nothing cascades.

Until the re-issued read answers, the kiosk shows the folded read's answer. That is a state that really committed. If it has no Published
revision, a cell leaves on a state that existed, which FR-011 requires.

**Cost**: one extra `GET` per folded frame. This is not rare. A republish's two frames land about 14 ms apart (#3401), usually inside the
first frame's `GET`, so the second frame is typically folded and re-read once more. The kiosk cannot know both frames share one commit. A
typical republish costs 2-3 `GET`s per kiosk, against 1 in revision 1. The worst case stays at 4. The common path gains no latency, because
the first answer already follows the commit (spec, *Edge cases*).

### Why there is no revision check (the overlay pattern, and #3408's sketch)

- **The overlay pattern** (`useOverlayHubHandlers.ts:133,143-144`) treats an archive as genuine until a `Published` frame has been seen.
  In the domain order (`Archived(N)` first) a cell kiosk would still navigate away, and navigation unmounts the grid, so the later
  `Published(N+1)` has nothing left to correct. The overlay survives this only because its "unavailable" flag is reversible.
- **#3408's sketch**, "leave only when the archived revision is the one shown", ejects on every republish, because the republish archives
  the shown revision.
- **A filter that skips `Archived(M)` for `M ≠ shown`** saves one `GET` on a late stale copy, but it is wrong when the kiosk's own view is
  stale. If a `Published(N+1)` frame was lost (frames are best-effort, per spec 515) and `N+1` is later archived, the filter skips the only
  frame that says so, and the kiosk shows a withdrawn layout. R5 pins this.

### Why there is no debounce

A debounce delays the FR-011 path by its own length, adds a timer to test, and saves nothing RTK does not already save. A refetch issued
while the layout's request is pending starts no new request (spec A1). A late copy costs one request, and that request is the correct
reaction to a frame nobody can tell is late.

### A re-read that a frame asked for is retried until it answers (US2)

Spec 502 deliberately runs its ladder only while there is **no** data (`failing = error !== undefined && data === undefined`, its FR-005),
and `LayoutGridRefetchFailure.test.tsx:205` pins that. This plan keeps that rule for every re-read except one that a frame asked for and
that has not yet answered. That re-read is **owed**:

- **Set** when a frame for this layout arrives. The mark is the query's current `fulfilledTimeStamp`.
- **Re-armed** on a fold, against the folded read's `fulfilledTimeStamp`, taken from the state the refetch promise resolved with, not from
  a stale render.
- **Owed** while `fulfilledTimeStamp` still equals the mark, meaning no request has been fulfilled since. A rejected request leaves
  `fulfilledTimeStamp` where it was (spec A2), so the re-read stays owed through any number of failures.
- **Answered** as soon as `fulfilledTimeStamp` moves. Nothing needs clearing, because the comparison goes false by itself. A later frame
  takes a new mark.

`fulfilledTimeStamp` is compared only with itself, never with the wall clock, so a PTP step cannot affect it. A folded read's fulfilment
moves it for the instant before the fold is seen. The re-arm in the same task takes that back, and nothing in between is decided on
anything except the folded read's answer, which is a real committed state (*A frame is answered only by a read that started after it*).

While owed, the ladder treats the query as not yet loaded: `failing = error !== undefined && (data === undefined || owed)` and
`loaded = data !== undefined && !owed`. `loaded` must take `owed` too. Otherwise it is already true when the frame arrives, the
`[loaded]` effect never re-runs, and the ladder position is never reset and the recovery never logged after an owed episode (R10).

### Where the change lives

**1. `apps/kiosk-web/src/features/recovery/useRetryUntilLoaded.ts`.** Add one optional option. `WallPage` does not pass it, so the wall
query's ladder is unchanged.

```ts
export interface UseRetryUntilLoadedOptions {
  // ...existing fields unchanged
  /** A re-read was asked for and has not been answered: retry its failure even while data is held. */
  owed?: boolean;
}
// in the body, with `owed = false` destructured:
const failing = error !== undefined && (data === undefined || owed);
const loaded = data !== undefined && !owed;
```

Nothing else in the hook changes: ladder values, position ref, episode logging, the in-flight rule, the identifier effect.

**2. `apps/kiosk-web/src/features/cell/layoutGrid/useLayoutData.ts`.** Read `fulfilledTimeStamp`, keep the mark, derive `owed`, pass it to
the ladder, and return `rereadLayout`. The function checks for a fold and is guarded against unmount.

```ts
const { error, refetch, currentData, fulfilledTimeStamp } = query;
// The fulfilment a frame's re-read has to move past; null until a frame asks for one.
const [rereadMark, setRereadMark] = useState<{ past: number | undefined } | null>(null);
const rereadOwed = rereadMark !== null && rereadMark.past === fulfilledTimeStamp;
const mounted = useRef(false);
useEffect(() => {
  mounted.current = true;
  return () => {
    mounted.current = false;
  };
}, []);

const rereadLayout = () => {
  setRereadMark({ past: fulfilledTimeStamp });
  const request = refetch();
  void request.then((answer) => {
    // RTK answers a refetch with the read already in flight, which may predate the frame's commit.
    if (!mounted.current || answer.requestId === request.requestId) return;
    setRereadMark({ past: answer.fulfilledTimeStamp });
    void refetch();
  });
};
useRetryUntilLoaded({ query: 'layout', identifier: layoutIdentifier, error, data, refetch, owed: rereadOwed });
// ...and add `rereadLayout` to the returned object.
```

The engineer chooses the mark's exact type, as long as "no frame yet" stays distinct from "a frame arrived before any fulfilment"
(`past: undefined`). `rereadLayout` is not memoised, and it need not be: `useLayoutLifecycle` reads the latest handlers through its ref
(`useLayoutLifecycle.ts:76-79`).

The `.then` callback runs after a stale render, so it may read only the values it is handed: `answer` and `request`. The hook's `refetch`
is stable, memoised on RTK's promise ref (`buildHooks.ts:2002`), so calling it from the callback is safe while mounted. After unmount it
throws (spec A1), which is what the `mounted` guard is for.

The `mounted` ref is written only in the effect and read only in the async callback, never during render, so `react-hooks/refs` has
nothing to flag.

**3. `apps/kiosk-web/src/features/cell/LayoutGrid.tsx`.** Take `rereadLayout` from `useLayoutData`. Replace the `onArchived` body at
`:96-100` and add `onPublished`:

```ts
// A frame cannot tell a republish from a withdrawal; the re-read's answer decides, through the effect below.
onPublished: (message) => {
  if (message.layout === layoutIdentifier) rereadLayout();
},
onArchived: (message) => {
  if (message.layout === layoutIdentifier) rereadLayout();
},
```

`onReconnected` (`:102-105`) and the effect (`:108-112`) are unchanged. `handleUnavailable` is now reached only through the effect.
Correct the `onUnavailable` prop doc (`:20-27`), which says "(archived, or loaded with no Published revision)", so that it names the one
trigger that remains: a read that finds no Published revision. Under CLAUDE.md's comment rule, drop the spec references from the lines
being rewritten.

### Rejected alternatives

- **Compare a receipt time with `startedTimeStamp`** (the coordinator's first proposal for closing A3). RTK 2.14 does expose
  `startedTimeStamp`, but it is `Date.now()` (`buildThunks.ts:402`). Comparing it with a frame's receipt time is an epoch comparison on a
  fab clock that PTP steps. `useOverlayHubHandlers.ts:66-69` and spec 011's edge case rule that out.
  - A backward step between the frame and the next read's start leaves the debt unpayable. A rule that re-issues on settle then repeats
    the `GET` until real time catches up.
  - A backward step before the frame lets a pre-frame read pay.
  - Identity has neither failure, and it is the test RTK applies itself (`buildInitiate.ts:457`).
- **Check `isFetching` from the render when the frame arrives.** The frame handler sees the last render. A reconnect re-read dispatched
  in the same tick as the frame looks idle, so the fold is missed. Re-issuing from an effect would also need a `setState` in that effect,
  which `react-hooks/set-state-in-effect` flags.
- **Recurse on a fold** (call `rereadLayout` again instead of a plain `refetch`). Unbounded in principle, and not needed: a read that
  starts after the folded one settles started after the frame.
- **Skip the re-issue when the folded read was started by an earlier frame's re-read.** This would save the extra `GET` on a typical
  republish. It is correct only if both frames share one commit, which the kiosk cannot know, so it would reopen a narrower A3. Not worth
  one `GET` per publish.
- **Mirror `useOverlayHubHandlers`' revision check**, or **#3408's "leave only when the archived revision is shown"**: see *Why there is
  no revision check*. Counterfactual (b) shows the second fails R1.
- **On `Archived`, wait some time for a `Published` before leaving.** Order is not guaranteed, a withdrawal never sends a `Published`, and
  the wait comes out of FR-011.
- **Retry every failed re-read while data is held** (widen spec 502's `failing` to `error !== undefined`). This would also close the
  reconnect residual, but it overturns spec 502 FR-005 and its guard G2. Counterfactual (d) shows it. Recorded as a follow-up.
- **Pass `data: undefined` to the ladder while owed**, instead of a new option. Identical behaviour, but it lies to the hook about what it
  holds.
- **Use the refetch promise's `isSuccess` as the "answered" signal.** The ladder ignores its attempts' results, so every attempt would
  need a wrapper. The promise is used only to detect a fold. `fulfilledTimeStamp` stays the debt's one source of truth.
- **Invalidate the `Layout` tag instead of calling `refetch()`.** Same effect through the cache, but invalidation returns no `requestId`
  to detect a fold with, and `refetch` is what the picker and the reconnect path use.
- **A new e2e spec.** Spec 515's integration tests (I1-I3) already pin the server half on the real stack: the frames follow the commit,
  both are sent, possibly twice, in either order. The kiosk half is a reaction to frames and read results, which the component harness
  drives deterministically. That includes orders, duplicates, late copies, folds and a failed re-read, none of which an e2e can force.
  Phase 5 observes the whole path once (spec, *End-to-end procedure*).

## Tests

**What is new or changed:**
- one new test-support module;
- two new test files;
- four rewritten tests.

The new module, `apps/kiosk-web/src/features/cell/layoutFrameFixtures.ts`, holds plain builders and no `vi.mock`. It replaces code that
would otherwise be copied into four files. `layoutGridGapFixtures.ts` is not edited.

**Every frame is fully typed**, using `LayoutRevisionArchivedMessage` / `LayoutRevisionPublishedMessage`. No `as never`, so a frame without
a `revisionNumber` cannot hide a case again.

**`layoutFrameFixtures.ts`** exports:

- `archivedFrame(layout, revisionNumber)` and `publishedFrame(layout, revisionNumber)` return typed messages with fixed ISO timestamps and
  `name: 'Line-1'`.
- `refetchResult(own, answer = {})` returns what RTK's `refetch()` returns:
  `Object.assign(Promise.resolve({ requestId: own, ...answer }), { requestId: own })`.
  - `refetchResult('q1')` is a read that ran.
  - `refetchResult('q1', { requestId: 'q0', fulfilledTimeStamp: 2 })` is a re-read folded into `q0`.
- `deferredRefetchResult(own)` returns `{ result, answer(state) }`, for R13, where the folded read answers only when the test says so.
  Build it with a hand-rolled deferred, not `Promise.withResolvers`.

**Every test that fires a layout frame** sets `refetch` to return a `refetchResult`, because the fixed code calls `.then` on it. A plain
`vi.fn()` returning `undefined` would throw inside the frame handler. Tests that never fire a layout frame keep their existing `refetch`.

**Layout fixtures, inline in each new file.**

- `published()`: `layoutOf([tileAt(0, 0)])`, revision 1 Published.
- `archived()`: `layoutOf([tileAt(0, 0)], { state: 'Archived' })`.
- `republished()`: revision 1 `Archived` plus revision 2 `Published`, a 1×2 grid with `tileAt(0, 0)` and `tileAt(0, 1)`, and
  `revisionIdentifier: 'r2'`.
- `bothArchived()`: revisions 1 and 2, both `Archived`.

Assertions on the tile set use `screen.getAllByTestId('layout-tile').map((tile) => tile.getAttribute('data-camera-identifier'))`, as
`LayoutGridPage.test.tsx:231` does.

### New: `apps/kiosk-web/src/features/cell/LayoutGridRepublish.test.tsx` (US1)

The harness comes from `LayoutGridUnavailable.test.tsx`: hoisted `h`, the `useGetLayoutQuery`/overlay/snapshot mocks, `react-oidc-context`,
`useNavigate` → `h.navigate`, `useLayoutLifecycle` capturing its options into `h.lifecycle`, `./CameraTile` stubbed, and `serve()`.

- **Default `refetch`.** In `beforeEach`, set `refetch.mockImplementation(() => refetchResult(`q${++n}`))`, which never folds.
- **Firing frames.** Fire them inside `act(...)` through `h.lifecycle?.onArchived?.(...)` / `onPublished?.(...)`. R12 and R13 use
  `await act(async () => …)` so the fold's microtasks run inside `act`.
- **Simulating a read's answer.** Call `serve(...)`, then `view.rerender(...)`.
- **Cell cases** render `<LayoutGrid layoutIdentifier="cam-1" />` with no callback, as `CellPage` does.
- **Wall cases** pass `onUnavailable={vi.fn()}` (WallPage passes a no-op) and `headerTitle="Line 3 rotation"`.

| # | Test (sentence-style) | Red on `332d22ff` because |
|---|---|---|
| R1 | *Stays on a republished layout when the superseded revision's archive frame arrives first, and shows the new revision*: serve `published()`, then `archivedFrame('cam-1', 1)`. `refetch` is called once and `navigate` is not called. Serve `republished()` and rerender, then `publishedFrame('cam-1', 2)`, serve `republished()` and rerender. `navigate` is never called and the tiles read `['cam-0-0', 'cam-0-1']`. | `navigate('/')` runs on the archive frame |
| R2 | *Stays on a republished layout when the new revision's publish frame arrives before the superseded revision's archive frame*: `publishedFrame('cam-1', 2)`, then `refetch` is called. Serve `republished()`, rerender, and check the tiles are revision 2's. Then `archivedFrame('cam-1', 1)`, and `navigate` is not called. | `refetch` is never called: no `onPublished` |
| R3 | *Stays on a republished layout when every frame arrives twice and an archive copy arrives after the new revision is shown*: serve `published()`, then fire `publishedFrame('cam-1', 2)`, `archivedFrame('cam-1', 1)`, `publishedFrame('cam-1', 2)` and `archivedFrame('cam-1', 1)` in that order, serving `republished()` and rerendering after each. `navigate` is never called, the tiles are revision 2's, and `refetch` was called between 1 and 4 times. | `navigate('/')` runs on the first archive frame |
| R4 | *Leaves for the picker only once the re-read an archive frame asked for finds no Published revision*: serve `published()`, then `archivedFrame('cam-1', 1)`. `refetch` is called once and `navigate` is not called. Serve `archived()` and rerender: `navigate` is called once with `('/', { replace: true })`. | `navigate` runs before any re-read |
| R5 | *Re-reads on an archive frame for a revision it is not showing, and leaves when no revision is Published*: serve `published()` (revision 1 shown), then `archivedFrame('cam-1', 2)`. `refetch` is called once and `navigate` is not called. Serve `bothArchived()` and rerender: `navigate` is called once. | `navigate` runs before any re-read |
| R6 | *A wall re-reads its layout on a publish frame and shows the new revision's tile set under its own name*: wall props, serve `published()`, then `publishedFrame('cam-1', 2)`, and `refetch` is called once. Serve `republished()` and rerender: tiles are `['cam-0-0', 'cam-0-1']`, "Line 3 rotation" is visible, and `onUnavailable` is not called. | `refetch` is never called |
| R7 | *A wall shows the placeholder under its own name, and stays, once an archive frame's re-read finds no Published revision*: wall props, serve `published()`, then `archivedFrame('cam-1', 1)`. `refetch` is called once and `onUnavailable` is not called. Serve `archived()` and rerender: "Layout is no longer available." and "Line 3 rotation" are visible, there is no "Back to picker" button, `onUnavailable` is called once, and `navigate` is not called. | `onUnavailable` runs on the frame, and `refetch` is never called |
| R12 | *Re-reads once more when a publish frame's re-read is answered by a read that was already in flight, and ends on the new revision* (revision 2). Serve `{ data: published(), fulfilledTimeStamp: 1 }`. `refetch` returns, once, `refetchResult('q1', { requestId: 'q0', fulfilledTimeStamp: 2 })`, a fold into the in-flight `q0`, and then the default. In `await act(async () => …)`, fire `publishedFrame('cam-1', 2)`. Serve `q0`'s answer `{ data: published(), fulfilledTimeStamp: 2 }` and rerender: the tiles are still revision 1's, `navigate` is not called, and **`refetch` has been called exactly twice**. Serve the re-issued read's answer `{ data: republished(), fulfilledTimeStamp: 3 }` and rerender: tiles are revision 2's and `navigate` is never called. | `refetch` is never called: no `onPublished` |
| R13 | *Does not re-read after it has unmounted when a folded re-read answers late* (revision 2). Serve `published()`. `refetch` returns `deferredRefetchResult('q1').result` once. Fire `archivedFrame('cam-1', 1)`: `refetch` is called once. Unmount, then inside `await act(async () => …)` answer the deferred with `{ requestId: 'q0', fulfilledTimeStamp: 2 }`. `refetch` has still been called exactly once, and nothing threw. | `refetch` is never called (0 ≠ 1) |
| G1 | *Neither re-reads nor leaves on a publish or archive frame that names another layout*: `publishedFrame('other', 4)` and `archivedFrame('other', 3)` lead to no `refetch` call and no `navigate` call. | **green today: a guard** (FR-004) |

R12 and R13 are red on `332d22ff` for the US1 reason. What they pin is FR-010, which counterfactuals (f) and (g) show: each goes red
against revision 1's `rereadLayout` and against a missing mounted guard respectively.

### New: `apps/kiosk-web/src/features/cell/LayoutGridRereadRetry.test.tsx` (US2)

Harness from `LayoutGridRefetchFailure.test.tsx`:
- `vi.useFakeTimers()`, with `Math.random` mocked to `0.5`;
- the `resilienceLog` mock;
- steps advanced with `await vi.advanceTimersByTimeAsync(...)`, never with `waitFor` under fake timers.

Add to it:
- `useLayoutLifecycle` capturing its options, as in `LayoutGridUnavailable.test.tsx`;
- `refetch.mockImplementation(() => refetchResult(`q${++n}`))`, which never folds; the ladder ignores the result;
- `serve()` also takes `fulfilledTimeStamp`. The first load serves `fulfilledTimeStamp: 1`, and an answered re-read serves `2`.

| # | Test | Red on `332d22ff` because |
|---|---|---|
| R8 | *Keeps the grid and re-reads on the ladder when the re-read an archive frame asked for fails*: serve `{ data: published(), fulfilledTimeStamp: 1 }`, then `archivedFrame('cam-1', 1)`. `refetch` is called once (the frame's own) and `navigate` is not called. Serve the same `data` with `error: { status: 502 }` and `fulfilledTimeStamp: 1`, then rerender. At +0 ms there are 2 calls, at +1 999 ms still 2, at +1 ms 3, and at +5 000 ms 4. `layout-tile` is still mounted, the fallback text is absent, and `navigate` is not called. | `navigate('/')` runs on the frame |
| R9 | *Leaves for the picker once a retried re-read finds no Published revision, and re-reads no more*: as R8 up to the third call. Serve `{ data: archived(), fulfilledTimeStamp: 2 }` and rerender: `navigate` is called once with `('/', { replace: true })`. After +120 s there are still 3 calls. | as R8 |
| R10 | *Stops re-reading and shows the new revision once a retried re-read answers with the layout still published, and logs the episode*: as R8 up to the third call. Serve `{ data: republished(), fulfilledTimeStamp: 2 }` and rerender. After +120 s there are still 3 calls and the tiles are revision 2's. `logResilienceEvent` is called exactly once with `('query', 'failed→retrying', objectContaining({ query: 'layout', identifier: 'cam-1' }))` and exactly once with `('query', 'retrying→recovered', objectContaining({ query: 'layout', identifier: 'cam-1' }))`. | as R8 |
| R11 | *Does not re-read on the ladder for a later failure once the frame's re-read has been answered*: serve `{ data: published(), fulfilledTimeStamp: 1 }`, then `archivedFrame('cam-1', 1)`, and `navigate` is not called. Serve `{ data: published(), fulfilledTimeStamp: 2 }` and rerender, then serve the same with `error: { status: 502 }` and rerender. After +120 s `refetch` has been called exactly once in total. | `navigate('/')` runs on the frame |

### Rewritten tests (spec A6): the old assertion is the defect

Phase 4a rewrites these four tests and does not delete them. Each is observed red on unfixed code. Each keeps its original intent wherever
that intent is still true: a withdrawn layout still leaves, or still reaches the callback, now after the re-read answers.

The diff in the two files is limited to:
- these four `it` blocks;
- the import from `layoutFrameFixtures.ts`;
- a `refetch.mockReturnValueOnce(refetchResult('q1'))` inside each block.

| # | File:line, current name | Becomes | Red on `332d22ff` because |
|---|---|---|---|
| M1 | `LayoutGridUnavailable.test.tsx:97` *does the same when a pushed archive frame names this layout* | *does the same once the re-read a pushed archive frame asked for finds no Published revision*: serve `published()` with `onUnavailable`, then `archivedFrame('cam-1', 1)`. `onUnavailable` is not called and `refetch` is called once. Serve `archived()` and rerender: `onUnavailable` is called once and `navigate` is not called. | `onUnavailable` runs on the frame |
| M2 | `:111` *replaces the history entry with the picker when a pushed archive frame names this layout and no callback is given* | *replaces the history entry with the picker once the re-read a pushed archive frame asked for finds no Published revision and no callback is given*: as M1 without a callback. `navigate` is not called after the frame, and after the answer it is called once with `('/', { replace: true })`. | `navigate` runs on the frame |
| M3 | `:173` *routes a later archive frame to the callback it holds now, not the one it mounted with* | The name is unchanged. Mount with `first`, rerender with `second`, then `archivedFrame('cam-1', 1)`: `second` is not called. Serve `archived()` and rerender with `second`: `second` is called once and `first` is not called. | `second` runs on the frame |
| M4 | `LayoutGridLive.test.tsx:87` *ignores an archive frame that names another layout, and acts on one that names this layout* | The name is unchanged, because the intent still holds. After `archivedFrame('some-other-layout', 1)`, neither `refetch` nor `onUnavailable` is called. After `archivedFrame('cam-1', 1)`, `refetch` is called once and `onUnavailable` is not called yet. Re-serve the layout with `state: 'Archived'` and rerender: `onUnavailable` is called once. | `onUnavailable` runs on the frame |

### Must pass unmodified (guards)

Captured green before the fix (T006) and after it (T010), with no edit:

- `LayoutGridRefetchFailure.test.tsx`, all of it. In particular **G2**, `:205` *Does not re-read on the ladder while it holds data, even
  with the refetch in error* (spec 502 FR-005; no frame, so no owed re-read).
- `recovery/useRetryUntilLoaded.test.ts`, all of it: the option defaults to off.
- `wall/WallPage.test.tsx` and `wall/WallPageRetry.test.tsx`, all of them: no wall code changes, and neither fires a layout frame.
- `LayoutGridUnavailable.test.tsx`, every test except M1-M3, including the addressing block.
- `LayoutGridLive.test.tsx`, every test except M4. In particular `:102` *refetches the layout after the hub reconnects, and only then*,
  which fires no layout frame.
- Every other kiosk-web test file: the `CellPage*` files (`CellPageStaleArchiveFrames` and `CellPageLiveUpdates` pin the overlay revision
  check, which is not touched), the other `LayoutGrid*` files, `picker/`, and `revocation/useLayoutLifecycle.test.tsx`.

### Counterfactuals (phase 4, quoted in the PR)

Each change is applied to the fixed code, the named test is run red, and the change is reverted.

- (a) Remove the `onPublished` registration: R2, R6 and R12 go red.
- (b) #3408's sketch: in `onArchived`, call `handleUnavailable()` when `message.revisionNumber` equals the shown Published revision, and
  re-read otherwise. R1 goes red.
- (c) Drop `owed` from `failing` in `useRetryUntilLoaded`: R8 goes red.
- (d) Widen `failing` to `error !== undefined`: G2 (`LayoutGridRefetchFailure.test.tsx:205`) goes red.
- (e) Make the mark never answer (compare against a constant instead of `fulfilledTimeStamp`): R11 goes red.
- (f) Revision 1's `rereadLayout`: delete the `.then` fold check. R12 goes red (1 call, not 2).
- (g) Remove the `mounted` guard: R13 goes red (2 calls, not 1).

## Latency

§IV: N/A (spec header). Spec 003 FR-011 requires a cell kiosk to reach the picker in ≤ 1 s at p95 after the archive command completes.

| Step | Before | After |
|---|---|---|
| Commit to frame at the kiosk | 24-111 ms warm, on three fresh stacks (spec 515 T034); the relay chains warmed at start-up (spec 515 FR-009) | unchanged |
| Frame to decision | 0: leave on the frame | one `GET /layouts/{id}` through the gateway, **not measured** (spec A4). Two `GET`s in sequence only when the frame folds into a read that started before it and answers with the old state |
| Decision to picker | one `navigate` | unchanged |

About 890 ms remains for the `GET` at the worst warm push figure.

- **A withdrawal's duplicate archive copy** folds into the first copy's read. That read is post-commit and decides at once. The re-issue
  only confirms, or is skipped because the cell has already unmounted.
- **A failed re-read** waits on the ladder (0 ms, then 2 s, …). That is a failure mode, where today the kiosk leaves without reading at
  all, and FR-011 is a p95 for the healthy path.
- Phase 5 records the measured frame-to-picker time if a stack is available (spec SC-005).
- A republish has no SLO of its own. Its new revision appears one `GET` after the first frame, where before it appeared only after a
  reconnect.

## Verification (phase 5)

Spec.md, *End-to-end procedure*, steps 1-6, on the running Aspire stack. The verification note records:
- the number of `GET …/layouts/L` requests per republish (expected 2-3, at most 4);
- the frame-to-picker time from step 4;
- the two `[resilience]` lines from step 6;
- what each tab showed.

If the stack cannot be run (one per machine, and others may hold it), the note says so in those words. The component tests carry the gate.

## Risks

- **RTK internals.** Spec A1 and A2 cover the pending rule, the refetch result's `requestId`, the promise's resolved state, and unmount. An
  upgrade could change any of them, and the component tests would not notice, because they mock the query hook and model those internals
  in `refetchResult`. The phase-5 observation would notice. Mitigation: `@reduxjs/toolkit` is pinned at 2.14.0, and spec A1 names every
  line relied on.
- **Re-read load.** At most 4 `GET`s per kiosk showing the layout per publish, typically 2-3. Walls and cells at the 250-camera target are
  tens of screens, and a publish is a human action.
- **A hidden consumer of leave-on-frame.** None: only `LayoutGrid` and `PickerPage` register layout-frame handlers in kiosk-web, and
  `management-web` registers none. Re-checked by `grep` at phase 4 (T006).
- **A frame-firing test left on `vi.fn()`.** It throws inside the handler once the fix lands, because `undefined` has no `.then`. Every
  such test is one of M1-M4 or new, and each sets `refetchResult`. T006's `grep` and T010's full run catch any other.
