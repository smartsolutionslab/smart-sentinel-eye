# ADR-0202: No kiosk device runtime for now; the browser grant stays

**Status:** **Accepted** by the owner on 2026-12-27, on #3649. It records the owner's decision of 2026-10-21 on issue 1987.
**Date:** 2026-12-26
**Relates to:** ADR-0080, ADR-0131, ADR-0134, ADR-0178, ADR-0181, specs 049 and 052, issues 1987 and 1988

## Context

ADR-0080 gave each kiosk a credential bound to the device, kept in "a secure local store". A browser has no such store,
and nothing but a browser runs on a kiosk. ADR-0131 therefore let the screen keep its sign-in grant in browser storage,
and ADR-0134 gave wall displays a client and accounts of their own. ADR-0181 supersedes ADR-0134 and carries that part
forward unchanged.

A real device credential needs software on every screen, to be built, signed, distributed and updated in every fab.
It would buy two things: an audit trail that names the screen, and a stolen, switched-off screen that yields nothing.

## Decision

**We do not build a device runtime for now.** The browser grants of ADR-0131 and ADR-0134 stay.

These compensating controls are accepted in its place:

- **Central withdrawal.** A grant can be ended at the identity provider.
- **View-only scopes.** A wall display signs in through `kiosk-wall`, which carries five read scopes and no write scope.
- **Wall sign-in per fab.** Each wall account belongs to one fab, so its grant opens that fab only. All fabs share the
  one `kiosk-wall` client; the account makes the difference.

**This is revisited only when a customer or an audit requires device identity.**

## Consequences

- **Positive:** the kiosk stays a web page. There is no software to maintain on the screens.
- **Negative:** the audit trail names the account that signed the screen in, not the screen.
- **Negative:** a stolen screen, even one that was switched off, still yields a usable view-only grant until it is
  withdrawn or lapses.
- **Negative:** the view-only control covers screens in wall mode. The default client `kiosk-web` also carries
  `sse.events.write`.
- **Unchanged:** `POST /kiosks/enroll` still mints a credential nothing uses. The owner decided to keep and gate that
  endpoint; the shape of the gate belongs to issue 1988 and is not decided here.

## Alternatives considered

- **Build the device runtime.** Not now: it is a subsystem with its own lifecycle, not a feature.
