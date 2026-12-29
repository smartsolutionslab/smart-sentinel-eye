# 538 — One owner for the stream status

Issue #2157. Behaviour-preserving (ADR-0036: the smallest change that reaches the goal).

## Problem

`useWhepSession` keeps a tile's session status in React state and again in a ref. Effects and
connection callbacks write it through `transitionTo`, the ref exists so that duplicates can be told
apart and logged, and a lint suppression (`react-hooks/set-state-in-effect`) covers the writes made
from the connection effect.

## Goal

- The status and its message are held in one place.
- The suppression is gone, not moved.

## Must not change

Everything an operator or a caller can see: the status sequence and messages, the retry delays, the
time limits, refusal handling, what is released and when, and the `[resilience]` log lines.

The viewer path is spec 002 FR-013 (click to first decoded frame, at most 3 s p95). It is not one of
the event-to-overlay legs of constitution IV.

## Out of scope

Any change in behaviour, including oddities the new tests brought to light.

## Success

- `useWhepSession.test.tsx`, written and passing before the change, passes unmodified after it.
- All existing tests pass unmodified; lint passes with no suppression in the hook.
- Click-to-first-frame after the change is compared with the figure from `develop`.
