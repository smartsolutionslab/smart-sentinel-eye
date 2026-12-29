# 538 — Plan

Spec: `spec.md`. Phase 4a colour: **characterisation** (ADR-0139, ADR-0144), observed green.

## Change

A small store, `cameraViewer/sessionStatusStore.ts`, owns `{ status, errorMessage }`. It logs a change
of status when it happens. The hook reads it with `useSyncExternalStore`; `transitionTo` writes to it.
The mirror ref, the two `useState` calls and the suppression are removed. Effects, timers and the retry
ladder are not restructured: that would risk more than it would gain (ADR-0036).

A `useReducer` was rejected: the log needs the previous status at the moment of the call, so it would
still need the mirror, or a reducer with side effects.

## One difference in scheduling

React renders an external-store change synchronously, where a `useState` change from a timer or a
promise could wait for the next scheduler task. No test observes a difference.

## FR-013 measurement

`e2e/click-to-first-frame.spec.ts` measures it in CI and prints `[click-to-first-frame]` lines in the
e2e job log. Compare p50, p95 and the minimum of two `develop` runs with two runs of this branch.
The fixture's 1 s keyframe interval dominates p95; the minimum is the product's own share.

Before (`develop`, runs 52621696137 and 52614161451), in ms: p50 614 / 814, p95 991 / 1114,
minimum 214 / 214.
