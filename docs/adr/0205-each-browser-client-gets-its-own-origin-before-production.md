# ADR-0205: Each browser client gets its own origin before production

**Status:** **Proposed** (awaits the owner's decision; issue 3277)
**Date:** 2026-12-26
**Would amend:** ADR-0192 decisions 1 and 2 (one external origin for the console, the kiosk and the wall display)
**Relates to:** ADR-0134, ADR-0131, ADR-0153, ADR-0204, specs 494 and 499

## Context

ADR-0192 put the console at `/`, the kiosk at `/kiosk/` and the wall display at `/wall/` on the gateway's one origin.
The owner wanted one URL. A browser separates pages by origin, not by path, so these three can read each other's
storage and script each other. Spec 499 added a Content-Security-Policy and recorded that it does not isolate them.

**Read from source on current `develop`; no attack was tried:**

- The kiosk and the wall display keep their sign-in in `localStorage`. The wall display's includes a long-lived
  offline grant. The console uses the library's default, `sessionStorage`, which is kept per tab.
- ADR-0134 gave the wall display its own client so that its token is read-only. Scopes belong to clients, and the
  realm file has no rule that ties a scope to a role. So a script running in `/wall/` could ask the identity provider
  silently (`prompt=none`) for a `management-web` token while the account's session lives, and get write scopes.
- All three clients accept a redirect to the one origin, and in development to any `http://localhost:*`.

**What limits the risk today:** it needs a script-injection bug first. None is known, and the production policy allows
only our own script files. No production deployment exists. A page can only reach what its own browser profile holds,
and a wall screen normally has no console open. The silent-token route does not need one.

## Decision (proposed)

1. **One origin per browser client.** The console, the kiosk and the wall display each get their own origin. The same
   gateway serves all three and tells them apart by host. No new service.
2. **One URL to remember stays.** On the console's origin, `/kiosk/...` and `/wall/...` only redirect to the new
   origins and serve no page.
3. **Each realm client lists only its own origin** in `redirectUris` (in development also its own fixed port), and the
   `http://localhost:*` entry goes. Without this, separate origins protect the storage but not the silent-token route.
4. **When:** before the first production deployment that serves a kiosk or a wall display. Not before that.

REST stays same-origin: each origin offers its own `/api`. The hub, the media server and Keycloak stay direct.

## Consequences

- **Positive:** a script bug in one app can no longer read another app's sign-in or obtain another client's token.
  ADR-0134's read-only wall holds against a script too, not only by configuration.
- **Negative:** it takes back part of what ADR-0192 gave: three host names, three certificate names, and three origins
  in the realm and in the hub's allowed list. The address bar shows a different host after the redirect.
- **Negative:** the gateway's page routing, the kiosks' API base, the development ports and the end-to-end suite's
  base addresses all change.
- **Negative:** a screen that is already signed in must sign in once more, because its storage stays at the old origin.
- **Neutral:** no §IV leg moves. The gateway is still one instance (ADR-0153), so this adds no availability.

**How it would be verified:** in a browser, from each origin, another client's authorization request is refused for
its redirect address, and another app's storage keys are not there. According to the realm file, the first
check fails today. A test on the realm file fails when two browser clients share a redirect origin. The existing
policy tests run on all three origins.

## Alternatives considered

- **Keep one origin and accept the risk in writing.** Free, and defensible while nothing is deployed. Not recommended
  for production: the wall's read-only rule would then depend on there never being a script bug.
- **One extra origin, shared by the kiosk and the wall display.** Cheaper by one host name, and it protects the
  console. Not recommended: `kiosk-web` may write events (`sse.events.write`), which is the scope ADR-0134 took from
  the wall display, and a script there could still get it.
- **A restrictive policy on every non-HTML response** (`default-src 'none'; frame-ancestors 'none'; sandbox`, plus
  `X-Frame-Options: DENY`). It closes one route, framing an answer that has no policy. A popup or a top-level
  navigation stays open, and so does the shared storage. It amends spec 499 (FR-001, SC-005). Not recommended as
  the answer; it could be added on top.

## Dependency on ADR-0204

This ADR does not decide whether the hub is cross-origin. It is today, and it stays so: the change only alters which
origins the hub allows, and that list is configuration already. ADR-0204's recommended option can be taken before or
after. If the owner wants the hub at the page's origin instead, decide this one first.
