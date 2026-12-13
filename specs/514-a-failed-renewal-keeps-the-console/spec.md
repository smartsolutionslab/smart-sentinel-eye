# Feature Specification: A failed renewal keeps the console

**Feature Branch**: `fix/3303-console-silent-renew-failure`

**Created**: 2026-12-13

**Status**: Revision 2 (2026-12-13), ready for plan. No `[NEEDS CLARIFICATION]` markers remain; three marked assumptions (A1 to A3)
stand in for them.

**Revision 2, and why.** Revision 1 kept the console mounted past a refused renewal and left expiry to the next refused request. The
adversarial pass (`83994764`) found what that costs. MediaMTX authorises a WHEP reader only when its session starts
(`src/AppHost/Resources/mediamtx.yml:54-55`, `authMethod: http`), nothing in the console polls, and so after revision 1 an unattended
camera page would stream live video **indefinitely past the token's expiry**. Today the refused renewal at 59 minutes unmounts the
console, and the stream with it. That is accidental, but it is a bound, and this slice must not remove it. Revision 2 adds FR-006: once
the token expires after its automatic renewal was refused, the console ends on "Session expired" without waiting for a request. That
unmounts every page, and every WHEP session closes with it. Premise row 12, US1 scenarios 7 and 8, the first edge case, A2, SC-006 and
SC-007 and the phase-5 procedure change with it, and three pre-existing gaps are recorded as follow-ups.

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

| 12 | *(revision 2)* An established stream outlives the token that admitted it | **True, read in source and config** | MediaMTX calls the authorisation hook when a WHEP session opens (`mediamtx.yml:54-55`); an established peer connection is not re-checked. The console's streams are `useWhepSession` sessions: `CameraViewer` on the cameras remote's detail page (`apps/management-cameras/src/features/cameras/CameraDetailViewer.tsx`) and `FrameGrabber` in the layout tile view and the overlay editor (`apps/management-web/src/features/layouts/tileView/TileView.tsx`, `features/overlays/OverlayDraftForm.tsx`). All three are mounted inside `RoutedApp`. Unmounting one closes its peer connection and sends the WHEP `DELETE` (`useWhepSession.ts` cleanup → `WhepClient.close()`; guarded by `CameraViewer.test.tsx`, "Aborts the session and releases it on unmount"). Nothing in the console polls, so nothing else ends a stream on an unattended page. |

**What the realm values mean for this slice.** With today's realm a console renewal at 59 minutes **cannot** succeed, so this slice
alone changes *how* the hour ends, not *when*: today it ends at 59 minutes on "Sign-in failed" with no way back to the page; after
this slice it ends at 60 minutes, when the token expires, on "Session expired", whose *Sign in* returns to the same page.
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
7. *(auth, revision 2)* **Given** the automatic renewal was refused and the operator is idle on a page that streams a camera,
   **When** the access token expires, **Then** the console shows "Session expired" without waiting for any request, every page and
   every stream it held is gone, and *Sign in* returns to that page.
8. *(conflict, revision 2)* **Given** the access token expires while its automatic renewal is still in flight (a laptop waking up
   fires both timers at once), **When** that renewal is granted, **Then** the console stays as it was; **when** it is refused, **then**
   the console shows "Session expired". Expiry and the renewal's verdict may arrive in either order.

### Edge Cases

- **The token expires on an unattended console** (no request in flight). **Phase 6 reviews this for security.**
  - *Before this slice*, the refused renewal at T − 60 s replaces the console with "Sign-in failed". As an accident of the defect, that
    also hides what was on screen and closes every stream about a minute before the token expires.
  - *After revision 1*, the console would have stayed mounted past T. The REST data on screen is what this operator was authorised to
    read, and nothing new can be fetched. But **an established WHEP stream keeps playing indefinitely** (premise 12), so revision 1
    removed the bound.
  - *After revision 2*, the console stays mounted until T and ends on "Session expired" at T (FR-006). That hides the data and closes
    every stream. Media and data are bounded by the token's own expiry, which is the instant MediaMTX would stop admitting a new
    session on it. In practice that is T plus the library's timer granularity. Its expired timer is armed for T + 1 s and polled every
    5 s, so the screen changes at most about 6 s after T. A browser that throttles timers in a hidden tab delays this, but it delays
    the renewal timer that bounded the stream before by just as much.
- **The token expires while the renewal never answers.** An identity provider that times out, rather than refusing, raises no
  renewal error: `oidc-client-ts` retries a timed-out automatic renewal every 5 s without limit (`maxSilentRenewTimeoutRetries` is
  unset). FR-006 then has no refusal to act on, and streams play until the operator's next request. **This is the same as before
  this slice**, where the same loop raised no error and no screen either. It is recorded as follow-up O4, not closed here.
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
- **FR-005**: This slice MUST NOT change the realm file, any client's token or session lifetime, `oidcConfig`, the gateway client,
  anything under `apps/shared`, the cameras remote (`apps/management-cameras`) or `apps/kiosk-web`. `AuthGate` in
  `apps/management-web/src/App.tsx` is the whole production change.
- **FR-006 (US1, revision 2)**: When the access token's expiry is reached and the provider's **automatic** renewal of that token was
  refused, the console MUST show "Session expired" without waiting for a request. Its *Sign in* carries the current path as
  `returnTo`, as in FR-003. Showing that screen unmounts every page, and every WHEP session closes with it (premise 12). The two
  facts may arrive in either order: an expiry while the renewal is still in flight waits for its verdict. A granted renewal (the
  provider's `userLoaded`) clears the expiry. The rule does not end the OIDC session, sign out, or attempt another renewal.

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
- **SC-006** (revision 2): Against the real provider and `UserManager`, a console whose automatic renewal was refused ends on
  "Session expired" when its token expires, with no request made, and a stand-in for a stream mounted in the routed tree has been
  unmounted. Observed **red** on unfixed code ("Sign-in failed") **and** on revision 1's fix alone (the console and the stand-in are
  still mounted past expiry). The second red is the evidence that this test guards the adversary's finding.
- **SC-007** (revision 2): An expiry that arrives while the automatic renewal is in flight ends on "Session expired" if that renewal
  is refused (red before) and leaves the console untouched if it is granted (green before and after).
- **SC-008** (phase 5, revision 2): on the dev stack, a camera detail page streaming live, with its renewal refused, ends on
  "Session expired" within about 6 s of the stored token's expiry. The browser's network log shows the WHEP `DELETE`, and the video
  stops.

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

Revision 2 adds a second run, for FR-006 and SC-008:

8. Sign in again, keep the token route refusing, and rewrite `expires_at` to now + 90 s as in step 3. Reload, then open a camera's
   detail page and wait until its viewer reads *Live*.
9. Make no request. Wait on a condition: the *Session expired* heading appears. It should do so about 30 s after the refused
   renewal, and within about 6 s of the stored `expires_at`.
10. Observe: the network log holds a `DELETE` to that viewer's WHEP session URL, and no video element remains. *Sign in* lands on the
    same camera page. (Before revision 2, the page and its video would still be playing.)

The rewritten `expires_at` drives the console's own expiry handling. MediaMTX still holds a valid token, so this observes the
console closing the stream itself, which is the property FR-006 adds.

## Assumptions

- **A1 (marked guess)**: A refused automatic renewal is **not announced** to the operator: no banner and no toast. While the token is
  valid there is nothing for them to do, and the moment action is needed the expiry path says so. Announcing it would be new UX that
  no requirement asks for.
- **A2 (revised in revision 2)**: Expiry escalates on the library's `accessTokenExpired` event only once the automatic renewal has been
  **refused** (FR-006). Otherwise it is left to the next refused request. Spec 011's plan (US3) routed `accessTokenExpired` to the
  expiry path unconditionally, and that was never built for the console. Unconditional is wrong: after a sleep or a suspended tab,
  `oidc-client-ts`'s expiring and expired timers both fire on their next tick, and escalating on "expired" alone would end a session
  that the renewal started at that same instant is about to save. Waiting for the renewal's verdict keeps that case safe and still
  bounds every stream at expiry. Making one more renewal attempt at T was also rejected: it would only help after a transient failure,
  and only once the realm lets renewals succeed at all (F1), and it would stream past expiry for a renewal round trip, up to the
  10 s request timeout.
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
- **Closing media without ending the console** (the adversary's first option): stop every WHEP session at expiry but keep the console
  mounted. Rejected for this slice. It would need a stop signal reaching three stream sites in two separately built apps, one of
  them the federated cameras remote, and so a new hook in `apps/shared`. It would need a resume path for a later granted renewal. It
  would still leave the REST data on screen past expiry, under a console that cannot do anything. FR-006 bounds media at the same
  instant, adds the data bound, and changes one file.

### Pre-existing gaps found on the way (follow-ups; not changed here)

- **O2**: a WHEP `POST` answered 401 goes back on the jittered backoff ladder forever and never reaches "Session expired"
  (`apps/shared/src/ui/composites/useWhepSession.ts:407-413`). This is by design today: renewal is owned by the stream read's 401
  handling (ADR-0133). But a viewer whose token cannot be renewed retries every 15 s until it is unmounted. It is shared code that
  the kiosk also runs, so it falls under #3304's territory as well as the console's.
- **O3**: `LayoutLifecycleHub` is mapped with no `CloseOnAuthenticationExpiration`
  (`src/LayoutComposition/Api/Program.cs:54`; no occurrence anywhere in `src`). An established SignalR connection therefore outlives
  its token on the server side, whatever the client does.
- **O4**: a timed-out automatic renewal is retried every 5 s without limit and raises no error (`maxSilentRenewTimeoutRetries` is
  unset in `oidcConfig`). An identity provider that times out, rather than refusing, therefore never triggers FR-006, and an
  unattended console streams past expiry until its next request. Same as before this slice.
