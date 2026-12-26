# ADR-0204: Long polling stays the last fallback, and pays its preflight

**Status:** **Proposed** (awaits the owner's decision; issue 3265)
**Date:** 2026-12-26
**Confirms:** ADR-0152 (transport negotiation within SignalR), now that the hub is on another origin than the page
**Relates to:** ADR-0192 (the hub stays direct), ADR-0205, constitution §IV, spec 494

## Context

The kiosk, the wall display and the console's wall page call the layout hub on `layout-composition`'s own origin
(spec 494). `createLayoutHubClient` names no transport and the server sets none, so SignalR tries WebSockets, then
server-sent events, then long polling. No test pins this.

**Read from source** (`@microsoft/signalr` 11.0.0, the locked version; the issue read 10.0.11):

- Every poll goes to a new URL (`&_=<time>`) and carries `Authorization` and `X-SignalR-User-Agent`. Browsers cache a
  preflight per URL, so the hub's ten-minute cache never helps a poll.
- The client moves to the next transport only when one fails to **start**. Long polling is therefore reached only on
  a network that refuses both WebSockets and server-sent events.

**Measured on 2026-12-26 with a stub, not our hub**: Chrome 159, the library's own browser bundle, a stub server that
refuses the first two transports and simulates a 100 ms round trip. 20 pairs of messages per case, medians:

| Hub origin   | Polls | Preflights for polls | Single message | Second message, sent 5 ms after the first |
| ------------ | ----- | -------------------- | -------------- | ----------------------------------------- |
| same as page | 40    | 0                    | 53 ms          | 155 ms                                    |
| another      | 40    | 40                   | 53 ms          | 256 ms                                    |

So the preflight is real, but the issue overstates its cost. A single message pays nothing, because its poll is
already waiting. Only a message that arrives before the next poll is open waits longer, by at most one extra round
trip. That is a cost on the _event → overlay state_ leg (≤ 200 ms).

**Not measured:** the round trip on a fab network, and long polling against our own hub. No fab network that refuses
both other transports is known.

## Decision (proposed)

**Keep all three transports and accept the extra round trip on long polling.** Nothing changes in the client, the hub
or its CORS policy.

Serving the hub at the page's own origin would remove every preflight. That belongs to the production edge, which
ADR-0192 decision 10 defers. It is an option there, not decided here.

## Consequences

- **Positive:** a screen on a network that refuses the first two transports still gets its live values.
- **Negative:** on such a screen, messages in quick succession arrive up to one round trip later than they need to. On
  a slow link that can use up much of the leg's 200 ms, and no dashboard says which transport a screen is on.
- **Neutral:** WebSockets and server-sent events are not affected. They pay preflights only while connecting or sending.

**How it would be verified:** a browser test hides `WebSocket` and `EventSource` from the kiosk page and checks that an
overlay push still arrives from the real hub. It must not use request interception to count preflights, since the test
tool may answer those itself. ADR-0152 records that nobody had watched the fallback happen; the stub run above is the
first time, and this test would be the first against our hub.

**Reopen this** if a fab network turns out to need long polling and its round trip is more than a few tens of
milliseconds.

## Alternatives considered

- **Drop long polling, keep the other two** (`transport: WebSockets | ServerSentEvents`, one line in the client).
  Not recommended: it swaps a slightly late overlay for none. The screen would stay on its "degraded" badge, and
  nothing else fetches overlay values while the hub is away. Its merit: every connected screen is on a push transport.
- **WebSockets only, with `skipNegotiation`.** Not recommended: it also loses server-sent events, and that fallback
  was ADR-0152's deciding argument for SignalR. It would save one request at connection start.
- **Proxy the hub through the gateway, to make it same-origin.** Rejected by ADR-0192: it adds a hop on a §IV leg and
  breaks the architecture test that keeps the gateway off it.
- **Strip the extra header and the changing URL with a custom HTTP client.** Not recommended: `Authorization` alone
  forces a preflight, so the token would have to move into the URL of every poll, in code we would own.

## Dependency on ADR-0205

None for this decision: the hub is on another origin whether or not the screens get their own, so the two can be
decided in any order. Only if the owner prefers the hub at the page's origin must ADR-0205 come first, because it
fixes how many page origins the edge would have to serve the hub on.
