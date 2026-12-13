# Feature Specification: A failed renewal keeps the console

**Feature Branch**: `fix/3303-console-silent-renew-failure`

**Created**: 2026-12-13

**Status**: Draft, ready for plan. No `[NEEDS CLARIFICATION]` markers remain; three marked assumptions (A1 to A3) stand in for
them.

**Issue**: #3303. **Lane**: autonomous (ADR-0144), `agent:ready`. **Phase-4a colour**: red (behaviour-changing).

**Input**: "management-web: a failed silent renew replaces the whole console with 'Sign-in failed'; the realm sets no SSO idle
timeout" (#3303).

**Governing decisions**: ADR-0080 (the console signs in with `react-oidc-context`; "silent renew handled automatically"), ADR-0159
(one realm per deployment, so a realm lifetime is deployment-wide and reaches the kiosk too), ADR-0160 (the product owner's position
on `accessTokenLifespan`, which bears on the split-out realm half), ADR-0139 (red first), ADR-0150 (settle on a condition, never a
count). Built on spec 011 (FR-011, FR-012, FR-014: renewal is silent; a refused request gets one renewal and then the explicit
re-sign-in prompt), spec 205 (the renewer resolves the renewed token) and spec 439 (#2781), which gave **the kiosk** exactly the
guard this spec gives the console. **No new ADR is needed for this slice**: it applies an accepted kiosk rule to the console. The
realm half does need a human decision, and is split out (see *Out of scope*).

**Latency budget (§IV)**: N/A. The operator console is not on the event-to-overlay path; the gate decides which screen the console
shows and adds no work to any leg.

## The issue's premises, checked (2026-12-13, `origin/develop` at `0ebe82ef`)

Library behaviour was read in the published packages at the exact pinned versions (`react-oidc-context@3.3.1`,
`oidc-client-ts@3.5.0`, from `apps/management-web/package.json`), not from memory. Realm values were **measured**: Keycloak
`26.6.4` (the tag pinned at `src/AppHost/AppHost.cs:149`) was booted in a throwaway container importing
`src/AppHost/Realms/smart-sentinel-eye-realm.json` unchanged, the realm read back through the admin API, and a token minted.

| # | Claim | Verdict | Evidence |
|---|---|---|---|
| 1 | `App.tsx` checks `auth.error` before `auth.isAuthenticated` | **True** | `apps/management-web/src/App.tsx:58` (error) precedes `:70` (not authenticated); a set `error` returns the "Sign-in failed" screen whatever `isAuthenticated` says. |
| 2 | A failed `signinSilent` from automatic renewal sets `error` and keeps `user` and `isAuthenticated` | **True, read in source** | `react-oidc-context` 3.3.1 subscribes `addSilentRenewError` and dispatches `ERROR` with `source: "renewSilent"`; the reducer's `ERROR` case returns `{ ...state, isLoading: false, error }`, leaving `user` and `isAuthenticated` alone. `oidc-client-ts` 3.5.0's `SilentRenewService._tokenExpiring` catches the failure and raises `silentRenewError`; nothing removes the user. |
| 3 | What `isAuthenticated` becomes when the access token expires | **It stays `true`** | The reducer sets `isAuthenticated: !user.expired` only on `INITIALISED` and `USER_LOADED`, and clears it only on `USER_UNLOADED` and `USER_SIGNED_OUT`. The provider subscribes to no `accessTokenExpired` event, and `oidc-client-ts` does not unload the user on expiry. **So the gate cannot notice expiry by itself**: expiry is noticed when a request is refused, by the gateway's 401 path (`apps/shared/src/api/gateway.ts:113-142`), which renews once and otherwise calls `onSessionExpired`. |
| 4 | The router unmounts while the token is still valid | **True** | `AuthGate` returns the error screen in place of `<RoutedApp />` (`App.tsx:81`), and the router lives in `RoutedApp`'s own `useState` (`:104`). Unmounting discards every page's local state, including an open editor's unsaved input. |
| 5 | "Try again" does a full redirect with no `returnTo` | **True** | `App.tsx:63`, `auth.signinRedirect()` with no state; `onSigninCallback` then falls back to `/` (`apps/management-web/src/app/auth.ts`). |
| 6 | Realm: `accessTokenLifespan: 3600`, no `ssoSessionIdleTimeout` | **True, and measured** | Realm file `:6`. Effective values on the booted 26.6.4 realm: `accessTokenLifespan` 3600, `ssoSessionIdleTimeout` **1800**, `ssoSessionMaxLifespan` **36000**, `clientSessionIdleTimeout`/`clientSessionMaxLifespan` 0 (inherit), `offlineSessionIdleTimeout` 2592000; client `management-web` carries no lifetime attribute. A token minted from the realm: `expires_in` 3599, **`refresh_expires_in` 1800**. |
| 7 | Automatic renewal fires at about 59 minutes | **True** | `oidc-client-ts` 3.5.0: `automaticSilentRenew` defaults to `true`, `accessTokenExpiringNotificationTimeInSeconds` to 60; `oidcConfig` overrides neither. `signinSilent` uses the refresh token whenever the user holds one (`_useRefreshToken`), so the renewal at 3540 s presents a refresh token that died at 1800 s. |
| 8 | "Plausible" that this hits every session longer than an hour | **Stronger than plausible; not watched** | It follows from rows 6 and 7 and from one more fact: nothing in the console renews before 3540 s. The only other renewal call site is the gateway's 401 path (`App.tsx:31-36`; a grep of `apps/management-web`, `apps/management-cameras` and `apps/shared` finds no other `signinSilent`). Keycloak's session idles out at 1800 s whatever the operator does, because using an access token against an API does not refresh it. Not observed in a browser over an hour. |
| 9 | A second realm source that must stay consistent | **None for lifetimes** | One application realm file, imported by the AppHost (`WithRealmImport("../AppHost/Realms")`). `master-realm.json` sets `accessTokenLifespan: 60` for the bootstrap `master` realm only (spec 324). `tests/Architecture.Tests` reads the application realm file for scopes and clients; `RealmImportMirrorTests` pairs secrets. `deploy/helm/` holds only the Mosquitto chart; e2e uses the AppHost's realm. |
| 10 | *(found here)* A renewal **started by a 401** also unmounts the console, even when it succeeds | **True, read in source** | `AuthGate`'s renewer calls `auth.signinSilent()` (`App.tsx:31-36`), the provider's wrapped navigator method, which dispatches `NAVIGATOR_INIT` (`isLoading: true`) for its whole duration. `App.tsx:54` then returns "Signing in…" in place of the console. This is the path a failed automatic renewal hands the session to (row 3), so a failed renewal followed by a recoverable one still loses the operator's unsaved work. |
| 11 | *(precedent)* The kiosk already has both guards | **True** | `apps/kiosk-web/src/App.tsx:54` (`auth.isLoading && !auth.isAuthenticated`, spec 439, commit `29968a0d`: "keep the wall mounted while a signed-in display renews silently") and `:73` (`auth.error !== undefined && !auth.isAuthenticated`, spec 051). The console never received either. |

**What the realm values mean for this slice.** With today's realm a console renewal at 59 minutes **cannot** succeed, so this slice
alone changes *how* the hour ends, not *when*: today it ends at 59 minutes on "Sign-in failed" with no way back to the page; after
this slice it ends at the first refused request after 60 minutes on "Session expired", whose *Sign in* returns to the same page.
Making the session outlast the hour is a realm decision, split out below.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - A renewal never takes the console away while the operator still holds a token (Priority: P1)

An operator is editing in the console. In the background the identity provider refuses the automatic token renewal, or a refused
request starts a renewal of its own. The operator's access token is still valid, so nothing they can see should change: the page,
its open dialog and its unsaved input stay where they are. Only when the session can really no longer be used does the console say
so.

**Why this priority**: it is the whole of #3303's user-visible harm (unsaved work lost; the page forgotten), and it is the
robustness layer every later realm setting relies on: a renewal that fails for a moment (a provider restart, a network blip at the
59th minute) must not end a session that the next attempt could save.

**Independent Test**: render the real `App` with the real `react-oidc-context` provider over a real `oidc-client-ts` `UserManager`
holding a signed-in operator whose token is about to need renewal, answer the refresh with `invalid_grant`, and check that the
console's navigation is still mounted and no "Sign-in failed" heading appears. Then hold a renewal started through the gateway open
and check the same.

**Acceptance Scenarios**:

1. **Given** a signed-in operator on the console whose access token is still valid, **When** the automatic renewal is refused
   (`invalid_grant`), **Then** the console stays mounted on the same page and no "Sign-in failed" screen appears.
2. **Given** a signed-in operator on the console, **When** a refused request starts a renewal and that renewal is still in flight,
   **Then** the console stays mounted and no "Signing in…" screen replaces it.
3. **Given** that renewal then succeeds, **When** it completes, **Then** the console is still the same mounted console (no remount)
   and the retried request carries the renewed token.
4. *(auth, conflict)* **Given** an automatic renewal was refused earlier, **When** a later request is refused (401) and its one
   renewal is refused too, **Then** the console shows "Session expired", and its *Sign in* starts a sign-in whose `returnTo` is the
   page the operator was on.
5. *(bad request: no session)* **Given** no operator has signed in yet and the sign-in callback fails, **When** the console renders,
   **Then** it shows "Sign-in failed" with *Try again*, as today.
6. **Given** a first load, **When** the stored session has not been read yet, **Then** the console shows "Signing in…", as today.

### Edge Cases

- **The token expires with no request in flight** (an idle page). The console keeps showing its last screen; the operator's next
  action is refused and reaches "Session expired" through scenario 4. See assumption A2 for why expiry is not escalated on a timer.
  **This is a visible change, and phase 6 reviews it for security.** Today the failed renewal at 59 minutes replaces the console with
  "Sign-in failed", so data already on screen is hidden about a minute *before* the token expires. That is an accident of the defect,
  not a designed control. After this slice, an unattended console keeps showing what it already loaded until its next request. The
  data is what this operator was authorised to read, nothing new can be fetched, and the layouts, overlays, audit and variables list
  pages refetch on focus (spec 317), so the operator's return is a request that ends on "Session expired". Locking an unattended
  workstation is the operating system's job, not an OIDC session's.
- **A burst of refused requests during one renewal.** The gateway's single in-flight renewal (`renewSessionOnce`) already makes them
  share one attempt; the console must end on one "Session expired", never "Sign-in failed".
- **A refused automatic renewal followed by a successful 401 renewal.** `USER_LOADED` clears `error`; the console carries on.
- **The SignalR hubs.** A hub reconnecting with an expired token is refused at negotiation, which is not a gateway REST call and does
  not reach "Session expired". Unchanged by this slice, and not made worse by it.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001 (US1)**: While the provider reports the operator authenticated, a renewal failure MUST NOT replace the console. The
  "Sign-in failed" screen is shown only when there is an error **and** no authenticated operator.
- **FR-002 (US1)**: While the provider reports the operator authenticated, a renewal in progress MUST NOT replace the console. The
  "Signing in…" screen is shown only while loading **and** no authenticated operator.
- **FR-003 (US1)**: A refused request whose one renewal fails MUST still end on "Session expired", whose *Sign in* carries the
  current path as `returnTo` (spec 011 FR-012 and FR-014; unchanged, guarded here).
- **FR-004 (US1)**: The first-load screens, "Signing in…" before the session is read and "Sign-in failed" for a failed sign-in with
  no session, MUST behave as today.
- **FR-005**: This slice MUST NOT change the realm file, any client's token or session lifetime, `oidcConfig`, or the gateway
  client. The gate's conditions in `App.tsx` are the whole production change.

### Key Entities

None. No data, contract or persisted state changes.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: Against the real provider and `UserManager`, a refused automatic renewal leaves the console's navigation mounted and
  shows no "Sign-in failed" heading. Observed **red** before the change.
- **SC-002**: Against the real provider, a renewal started through the gateway and held open leaves the console's navigation mounted
  and shows no "Signing in…" text. Observed **red** before the change.
- **SC-003**: After a refused automatic renewal, a refused request whose renewal is refused ends on "Session expired", and *Sign in*
  calls `signinRedirect` with `returnTo` equal to the page's path. Green before and after.
- **SC-004**: Every existing `apps/management-web` test passes unmodified, `App.affordance.test.tsx`'s sign-in-failed case included.
- **SC-005** (phase 5, on the dev stack): with the console's stored token made to need renewal and the token endpoint answering
  `invalid_grant`, an operator's typed but unsaved input in an open editor is still there after the renewal is refused; a refused
  request afterwards ends on "Session expired", and signing in returns to the same page.

## Independent end-to-end test procedure (phase 5)

On the running dev stack, in Playwright (an ad-hoc script; no committed spec, see plan §Tests):

1. `signInAsOperator(page)` (`e2e/support/sign-in.ts`).
2. `page.route('**/protocol/openid-connect/token', …)` to answer
   `400 {"error":"invalid_grant","error_description":"Token is not active"}`.
3. Rewrite the `oidc.user:*` entry in `sessionStorage` so `expires_at` is now + 90 s, then reload. The library loads the stored user
   and arms its automatic renewal for 60 s before that, about 30 s away.
4. Go to `/layouts`, open the layout editor and type into it without saving.
5. Wait on a condition, not a delay: the token route has been hit once.
6. Observe: the editor and its typed input are still there; no "Sign-in failed". (Before the fix: "Sign-in failed" with the
   provider's message, and the editor gone.)
7. `page.route('**/api/**', 401)` and trigger any request (switch tab or refetch). Observe "Session expired"; click *Sign in*; after
   the Keycloak form, the console lands on `/layouts`.

The token stays valid at the API until step 7 (its real `exp` is an hour away), which is exactly the issue's window.

## Assumptions

- **A1 (marked guess)**: A refused automatic renewal is **not announced** to the operator: no banner and no toast. While the token is
  valid there is nothing for them to do, and the moment action is needed the expiry path says so. Announcing it would be new UX that
  no requirement asks for.
- **A2 (marked guess, with a reason)**: Expiry is detected by the next refused request, not by a timer at the token's `exp`. Spec 011's
  plan (US3) said `addAccessTokenExpired` would route to the expiry path; it was never built for the console, and this slice does not
  build it. After a sleep or a suspended tab, `oidc-client-ts`'s expiring and expired timers both fire on their next tick, so
  escalating on "expired" would end a session that the renewal started at the same instant is about to save. The 401 path renews
  first and escalates only on a real refusal.
- **A3**: The realm stays as it is in this slice, so the console session still ends at about one hour (see the note under the
  premise table). The improvement is that it ends on "Session expired" with the page remembered.

## Out of scope

- **The realm's session and token lifetimes (human decision; follow-up).** The console's access token (3600 s) outlives the SSO idle
  window (1800 s, a provider default), so the console's automatic renewal can never succeed. Two knobs would fix that, and both are
  security policy, not engineering:
  - **(A) raise the realm's `ssoSessionIdleTimeout` above 3600 s.** This is the issue's suggestion. It lengthens how long an
    abandoned session survives for **every** client in the deployment (ADR-0159), kiosk sessions included (#3304 reasons from the
    30 min / 10 h defaults). It also falsifies constitution §Availability's recorded "30 minutes idle" and its statement that
    every session figure is an unset provider default.
  - **(B) give the `management-web` client its own `access.token.lifespan` below the idle window** (anything at or under about 1500 s
    leaves margin for the 60 s renewal lead). The realm's session policy stays as the constitution records it, and the console
    then keeps its session alive while open, up to the 10 h ceiling, which is what spec 011 FR-011 asks for. But it shortens a
    lifetime that ADR-0160 records the product owner declining to shorten realm-wide ("multiplies token mints across every
    client"), and it makes the constitution's "the realm file sets `accessTokenLifespan` and nothing else" incomplete.

  No ADR, NFR or spec fixes either the knob or the number, and the lane may not choose a security setting (ADR-0144). It is filed for a
  human with this analysis. Whichever is chosen should land with a guard that compares the **effective** values on the running
  provider (the console's renewal lead time is less than its refresh token's lifetime), because the defaults it depends on can move
  under a Keycloak upgrade with every test green (constitution §Availability).
- **The kiosk's session-expiry handling**: #3304. Kiosk code is not touched.
- **"Try again" carrying `returnTo`.** After FR-001, "Sign-in failed" is reached only with no authenticated operator. In this console
  that means a failed first sign-in, landing on `/?code=…`, where the path is `/` anyway. Unchanged.
- **SignalR hubs escalating an expired token to "Session expired".** Pre-existing; not affected by this slice.
