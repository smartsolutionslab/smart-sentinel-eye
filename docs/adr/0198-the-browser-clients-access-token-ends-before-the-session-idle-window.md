# ADR-0198: The browser clients' access token ends before the session idle window

**Status:** **Accepted** by the owner on 2026-12-26 (issue 3391, option B)
**Date:** 2026-12-26
**Amends:** constitution §Availability, version 1.14.0
**Narrows:** ADR-0160's rejected alternative "shorten `accessTokenLifespan`", for two clients
**Relates to:** ADR-0131, ADR-0132, ADR-0134, ADR-0159, issues 3303, 3304, 3391 and 3455

## Context

`management-web` and `kiosk-web` renew their access token 60 s before it expires, with the refresh token they got
along with it. The realm gave them an access token of 3600 s. A session-bound refresh token dies after the SSO idle
window, 1800 s by the provider's default. So every automatic renewal presented a refresh token that had been dead for
about 29 minutes, and every console and every non-wall kiosk screen lost its session after about an hour.

The provider answers an expired refresh token with `Token is not active` before it looks at the account. A kiosk
could therefore not tell a disabled operator from a spent session.

## Decision

`management-web` and `kiosk-web` each set `access.token.lifespan` to **1500 s** in the realm file. They renew after
24 minutes, 6 minutes inside the idle window.

The realm-wide `accessTokenLifespan` (3600 s) stays, and so do the SSO idle and maximum values, which the realm file
does not set. `kiosk-wall` keeps 3600 s: its offline grant does not depend on the idle window.

Two guards hold this. `BrowserClientTokenLifespanTests` reads the realm file. `BrowserSessionRenewalIntegrationTests`
compares the effective values on the running provider, because the idle window is a default that an upgrade can move.

ADR-0160 records that the owner declined to shorten the lifetime realm-wide. That stands: the reason given was token
mints across every client, and every service, device and webhook client keeps its lifetime.

## Consequences

- **Positive:** an open console or non-wall screen keeps its session until the ten-hour SSO maximum, instead of
  about one hour.
- **Positive:** a renewal now meets a live refresh token, so the answer carries the account's state. The non-wall
  screen of a disabled operator says it is no longer authorized at its next renewal, instead of asking for a sign-in.
- **Positive:** an operator's token stays usable for at most 25 minutes after the account is disabled, not 60.
  ADR-0160's check does not cover people.
- **Negative:** an unattended console that is left open now stays signed in for up to ten hours. Before, the failed
  renewal ended it after about one. The idle window ends only sessions whose page is closed or suspended.
- **Negative:** each open console or non-wall screen asks for a token every 24 minutes.
- **Neutral:** the layout hub closes a non-wall connection when its token expires, so such a screen reconnects about
  every 25 minutes instead of every 60. It fetches the current state when it reconnects.
- **Neutral:** the idle window counts from the last renewal. A screen that is switched off needs a sign-in after 30
  minutes at best, and after about 6 when it was about to renew.
- **Neutral:** the realm import runs only on a fresh provider volume. An existing realm needs the attribute set on
  both clients, or its volume dropped.

## Alternatives considered

- **(A) Raise `ssoSessionIdleTimeout` above 3600 s.** Rejected: it lengthens how long an abandoned session survives
  for every client in the deployment (ADR-0159), and it replaces a provider default the constitution records.
- **Shorten the realm-wide `accessTokenLifespan`.** Rejected, as in ADR-0160: the other clients do not renew against
  an idle window and would only mint more tokens.
