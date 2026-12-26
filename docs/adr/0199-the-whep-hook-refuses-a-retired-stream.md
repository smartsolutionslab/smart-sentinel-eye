# ADR-0199: The WHEP hook refuses a retired stream

**Status:** **Accepted** by the owner on 2026-12-26 (issue 3351)
**Date:** 2026-12-26
**Amends:** ADR-0161 (which paths the hook admits)
**Relates to:** ADR-0171, ADR-0182, spec 119, spec 233, spec 318, issues 2742, 2743, 3295 and 3351

## Context

MediaMTX asks `POST /streams/authorize` before it opens a WHEP session. The hook refused an `Offline` stream and
admitted a `Retired` one. Retiring a camera therefore protected it only as long as its MediaMTX path was really gone.
A failed delete, a race with a re-add or a provision, or a path added by hand kept the camera viewable for anyone in
the fab who holds `sse.streams.read`. Issues 2742 and 2743 each closed one such way; nothing stood behind them.

## Decision

**The hook refuses a stream in state `Retired` with 403, code `WHEP_STREAM_RETIRED`.** The check runs after the fab
check, beside the `Offline` one, so a caller from another fab still gets the fab refusal and learns nothing about the
state.

The answer is never 401. A 401 asks for other credentials, and none make a retired stream watchable.

## Consequences

- **Positive:** a path that outlives its retire can no longer be opened, whatever left it there.
- **Neutral:** no extra read. The hook already loads the row.
- **Neutral:** the viewer's browser cannot tell this refusal from any other. MediaMTX turns every refusal by the hook
  into its own 401 (spec 119, measured on 1.21.0). The client retries a 401 with growing pauses, so an open tile keeps
  asking and keeps being refused until its page drops the camera.
- **Negative:** a session that is already open is not cut. The hook runs when a session is negotiated; an open one
  ends when the path is removed.
- **Unchanged:** a path with no `streams` row is still admitted (ADR-0161).

## Alternatives considered

- **Rely on removing the path.** Rejected: it has failed in more than one way, and each fix closed only one of them.
- **Reuse `WHEP_STREAM_UNAVAILABLE`.** Rejected: its text says the stream is offline, which is false here. ADR-0161
  gives each refusal its own code.
