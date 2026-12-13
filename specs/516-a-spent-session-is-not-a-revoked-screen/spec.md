# Feature Specification: A spent session is not a revoked screen, the retry ladder backs off, and expiry never sends a screen away

**Feature Branch**: `fix/3304-kiosk-session-expiry`

**Created**: 2026-12-13

**Status**: Revision 1 (2026-12-13), ready for plan. No `[NEEDS CLARIFICATION]` markers remain; six marked assumptions (A1 to A6)
stand in for them.

**Issue**: #3304. **Lane**: autonomous (ADR-0144), `agent:ready`. **Phase-4a colour**: red (behaviour-changing).

**Input**: "kiosk-web: session expiry handling — invalid_grant shown as 'no longer authorized', retry ladder never backs off, expiry
can redirect a wall away" (#3304).

**Governing decisions**: ADR-0133 (a renewal failure is classified by its cause; *refused* is a shut-out screen, *interactive* is a
session that ended, and "a session that ended is not a screen that was shut out"; retry 2 s doubling to a 30 s ceiling, ±30 %
jitter, no bound), ADR-0080 as amended by ADR-0131 (the kiosk signs in with `react-oidc-context` and keeps its grant in storage that
survives the process), ADR-0134 (a wall display holds an offline grant through its own client), ADR-0159 (one realm per
deployment, so a realm lifetime reaches every kiosk), ADR-0139 (red first), ADR-0150 (settle on a condition, never a count),
ADR-0144 (the lane chooses no policy). Built on specs 011 (FR-011 to FR-014: silent renewal, automatic re-sign-in with the deep link,
the loop-guarded "Session expired"), 049 (the restart path), 051 (the classifier and the ladder), 052 (wall mode), 205 (the renewer
resolves the token) and 439 (the wall stays mounted through a renewal). **No new ADR is needed**: this slice makes the code do what
ADR-0133 already decided. It does not change ADR-0080's kiosk flow, commissioning, or what a wall may do.

**Related, not duplicated**: #3303 / spec 514 (the console), #3391 (the realm lifetimes, a human decision), #3394 (a WHEP 401 never
reaches "Session expired"), #3395 (the layout hub has no `CloseOnAuthenticationExpiration`), #3396 (a console renewal that times out).

**Latency budget (§IV)**: no leg changes. Nothing here runs on the event-to-overlay path, and nothing adds work to the SFU, decode,
presentation buffer, overlay-state or composite legs. The hook decides whether the wall stays mounted at all. Today a mid-renewal
expiry can redirect a wall, which unmounts every tile's media and the overlay composite with it. After this slice that path keeps the
wall mounted. That is an availability gain, not a latency change.

## The issue's premises, checked (2026-12-13, `origin/develop` at `71118f14`)

Library behaviour was read in the installed packages at the pinned versions (`react-oidc-context@3.3.1`, `oidc-client-ts@3.5.0`,
`apps/kiosk-web/package.json`) and then **driven**: a throwaway Vitest probe (not committed) rendered `useSessionExpiry` under the real
`AuthProvider` over a real `UserManager`, with `fetch` routed by URL. Keycloak's answers were **measured** on the pinned
`quay.io/keycloak/keycloak:26.6.4` in a throwaway container: a scratch realm with `ssoSessionIdleTimeout` 30 s and
`ssoSessionMaxLifespan` 60 s, a public client with direct grants, and the refresh-token grant presented exactly as renewal presents it.
The realm's own values come from spec 514's measurement on the same image (`accessTokenLifespan` 3600; idle 1800 and max 36000 are
unset provider defaults, re-read here on a default realm; `refresh_expires_in` 1800). `kiosk-web` and `kiosk-wall` carry no lifetime
attribute in `src/AppHost/Realms/smart-sentinel-eye-realm.json`, so they inherit those.

### Claim 1: `invalid_grant` is classified as *refused*

| # | Question | Verdict | Evidence |
|---|---|---|---|
| 1a | Does Keycloak answer a refresh with `invalid_grant` at the SSO idle and max limits? | **Yes, measured** | Idle passed: `400 {"error":"invalid_grant","error_description":"Token is not active"}`. Max passed, with idle kept alive by refreshing every 20 s: the same answer. The access token was still valid in both cases. |
| 1b | What do the cases the classifier was written for send? | **Also `invalid_grant`, with a different description** | Account disabled: `invalid_grant` / `User disabled` (both clients, offline grant included). Sessions revoked by an administrator's sign-out: `invalid_grant` / `Session not active`. **The code alone cannot tell a spent session from a shut-out screen. The description can.** |
| 1c | Is the non-wall client's renewal classified *refused* today? | **Yes, driven** | `REFUSED_CODES` includes `invalid_grant` (`apps/kiosk-web/src/app/identityFailure.ts:40`). Probe: a `kiosk-web` screen whose automatic renewal is answered `Token is not active` ends with `identityFailure: 'refused'` and no redirect. |
| 1d | What screen follows? | **"This screen is no longer authorized … Someone needs to re-commission this screen", and it is sticky** | `App.tsx` checks `refused` first. The screen has no button, and the library keeps the dead grant on disk, so a reload takes the restart path (spec 049), is refused again, and lands on the same screen. The e2e `kiosk-identity-refused.spec.ts` drives exactly that reload path, for `User disabled`. Only clearing browser storage gets out. |
| 1e | When does it happen? | **At about 59 minutes, not at hour 10** | The access token lives 3600 s; the refresh token dies with the idle window at 1800 s; nothing in the kiosk renews before the library's automatic renewal at 3540 s (no 401 before expiry, no session monitor, no other `signinSilent` caller). So the **first** automatic renewal of every non-wall screen presents a dead refresh token. The issue's "hour 10, or after an outage longer than 30 minutes" understates it. Not watched in a browser over an hour. |
| 1f | Is this what ADR-0133 decided? | **No. It contradicts it** | ADR-0133: "Interactive — unchanged. A session that ended is not a screen that was shut out", and its table row "Session ended at the ceiling → 'Session expired' → unchanged". Spec 051's research (R3) assumed the ceiling arrives as "a redirect that completes and still lands unauthenticated", with no error object. With refresh tokens it arrives as an error, `invalid_grant`, and is classified *refused*. |
| 1g | Does the wall (`kiosk-wall`, `offline_access`) hit this? | **No, measured** | The offline grant refreshed `200` after both the SSO idle and max limits had passed. A wall's `invalid_grant` means its offline grant itself is gone or its account is disabled, and "re-commission this screen" is then true. |
| 1h | Would the issue's suggested fix (all `invalid_grant` on the non-wall client to *interactive*) be safe? | **No** | It would also send a **disabled** account's screen to the provider's login form. That reverses spec 051 US2 for the non-wall kiosk, and it breaks `e2e/kiosk-identity-refused.spec.ts`, which runs on `/kiosk/` (the non-wall client) with `User disabled`. This slice narrows the rule to the measured session-ended description instead (FR-001, A1). |

### Claim 2: the retry ladder never backs off

| # | Question | Verdict | Evidence |
|---|---|---|---|
| 2a | Does the attempt counter reset on every recoverable classification? | **Yes** | `beginReauthentication` calls `setAttempt(1)` whenever the verdict is recoverable (`useSessionExpiry.ts:135-137`), whatever it was before. Every failed ladder attempt sets a fresh `auth.error`, the `auth.error` effect re-classifies it, and the counter goes back to 1. |
| 2b | Does the ladder effect re-run on `auth` identity changes? | **Yes** | Its dependencies are `[identityFailure, attempt, auth]` (`:398`). `react-oidc-context` rebuilds the context value on every state change (`react-oidc-context.js:265`), and each wrapped `signinSilent` dispatches `NAVIGATOR_INIT`, then `ERROR` and `NAVIGATOR_CLOSE`. The function itself is stable: the probe saw **one** `signinSilent` identity across 42 renders. |
| 2c | What is the observed interval? | **About 2 s, flat, for as long as the outage lasts** | Probe, provider unreachable for 40 s: **20 token requests**, gaps 1444 to 2590 ms (mean about 2.05 s); the counter never passed 2. Twenty screens therefore send about ten requests a second to a provider that is down. ADR-0133 promised 2, 4, 8, 16, then 30 s. |
| 2d | *(found here)* Can two attempts from one screen be in flight at once? | **Yes, driven** | With a provider that takes 3 s to fail, the probe saw **2 attempts in flight at once**. The `NAVIGATOR_INIT` re-run schedules a second timer for the same attempt while the first is still out. Spec 051 FR-013 ("must not leave two retry loops running") is broken. |
| 2e | *(found here)* Why did the existing tests pass? | **Their double rejects, and the real binding never does** | See the next table. A rejecting double takes the ladder's `.catch` path, which does not re-classify, and its `auth.error` never changes. So the reset in 2a cannot happen under it. |

### Claim 3: expiry can redirect a wall away

| # | Question | Verdict | Evidence |
|---|---|---|---|
| 3a | Does `renewalInFlight` see the library's own automatic renewal? | **No** | It is set only by the hook's renewer and restart path (`:180`, `:293`). The automatic renewal is `SilentRenewService` calling `UserManager.signinSilent()` directly (`oidc-client-ts.js:2850-2881`). It is not the provider's wrapped method, so it dispatches nothing and sets no `activeNavigator`. |
| 3b | Can the expiry event call `signinRedirect` while that renewal hangs? | **Yes, driven** | Probe: the token endpoint never answers, the token expires 3 s after the renewal started, and the hook calls `signinRedirect({ state: { returnTo: '/' } })` at expiry, with zero `silentRenewError`s raised. Nothing in the expiry path asks whether the screen is a wall. |
| 3c | *(found here)* Does a hung renewal ever end? | **No. The library drops its own timeout** | `UserManager.signinSilent(args = {})` passes `timeoutInSeconds: args.silentRequestTimeoutInSeconds` (`:3122`), which is `undefined` when called with no arguments. `_useRefreshToken` then spreads it over its default, `{ timeoutInSeconds: this.settings.silentRequestTimeoutInSeconds, ...args }` (`:3156-3160`). `fetchWithTimeout` skips the abort when the value is falsy (`:687`). Probe: a hung request was still pending after 22 s, with no `ErrorTimeout` and no retry. Every refresh-token renewal called without an explicit timeout has none: the library's automatic renewal, and every call this hook makes today. Passing `silentRequestTimeoutInSeconds` explicitly to the provider's wrapped `signinSilent` does abort, resolves `null`, and sets `auth.error` to an `ErrorTimeout` (probe, 2 s). |
| 3d | Can a wall ever redirect? | **Yes, by three cause-less paths today** | (1) The expiry event during an untracked or hung renewal (3b). (2) For a stale stored grant, the library arms the expired event for about 1 s; if it fires before the restart attempt starts, the cause-less redirect wins. The probe hit this because it built the manager before rendering. In production the window is the first render, so it takes a main thread blocked for about a second, which is plausible on a weak kiosk device and not observed. (3) The gateway's 401 path, when a renewal succeeds but the retried request is still refused, or the renewal returns a user with no access token. That path calls `onSessionExpired` with no cause and no in-flight renewal. This slice closes (1) and (2) (FR-007). (3) is not an expiry, does not involve a slow provider, and is a follow-up (F4). |

### The issue's note on the unit tests

| # | Question | Verdict | Evidence |
|---|---|---|---|
| 4a | Does `react-oidc-context`'s `signinSilent` reject on failure? | **No** | The navigator wrapper catches, dispatches `ERROR` with `{ ...normalizeError(error), source: 'signinSilent' }` (the original under `innerError`), and **returns `null`** (`react-oidc-context.js:170-192`). |
| 4b | Do the kiosk's unit tests use a double that rejects? | **Yes** | `useSessionExpiry.test.ts` builds `signinSilent: vi.fn(() => Promise.reject(…))` for every failure case. `App.test.tsx` does the same for the refused cases. ADR-0133 already recorded this class of gap ("the doubles rejected; the library resolves null"). **Consequence for this spec**: every red test drives the real provider over a real `UserManager`. No hand-built `AuthContextProps` is used for new behaviour. |

## User Scenarios & Testing *(mandatory)*

### User Story 1 - A screen whose session ran out is asked to sign in, not told it was revoked (Priority: P1)

A kiosk screen that a person signed in (not a wall display) has run for an hour. Its session at the identity provider has ended, as
every such session does. Today the screen announces that it is "no longer authorized" and must be re-commissioned. It stays like that
across reloads, so someone clears the browser to get it back. It should go the way ADR-0133 says an ended session goes: to sign-in,
returning to the layout it was showing.

**Why this priority**: with today's realm it hits **every** non-wall screen at about 59 minutes, and the screen tells the person in
front of it something false that sends them to do the wrong thing.

**Independent Test**: render the real kiosk `App` under the real provider and a real `UserManager` holding a non-wall grant about to
renew. Answer the refresh `400 invalid_grant` / `Token is not active`, and check that `signinRedirect` is called once with the current
path as `returnTo` and that the not-authorized screen never appears.

**Acceptance Scenarios**:

1. *(happy)* **Given** a non-wall screen showing a layout whose session has ended at the provider, **When** its renewal is answered
   `invalid_grant` / `Token is not active`, **Then** it starts a sign-in whose `returnTo` is the path it was showing, and the
   not-authorized screen does not appear.
2. *(happy)* **Given** a non-wall screen on "Reconnecting" through an identity outage that outlasted its session, **When** the provider
   comes back and refuses the stale grant with `Token is not active`, **Then** the screen stops retrying and starts one sign-in.
3. *(conflict: loop guard)* **Given** a sign-in redirect started less than 60 s ago, **When** a renewal is refused with
   `Token is not active`, **Then** the screen shows "Session expired" with *Sign in again* and does not redirect again (spec 011 FR-014,
   unchanged).
4. *(auth: shut out)* **Given** a non-wall screen whose account was disabled, **When** its renewal is answered `invalid_grant` /
   `User disabled`, **Then** it shows the not-authorized screen and is not redirected (spec 051 US2, unchanged).
5. *(auth: wall)* **Given** a wall display, **When** its renewal is answered `invalid_grant` / `Token is not active`, **Then** it shows
   the not-authorized screen and is not redirected (unchanged: for an offline grant this means the grant itself is gone).
6. *(bad request: an answer nobody enumerated)* **Given** a non-wall screen, **When** its renewal is answered `invalid_grant` with any
   other description, `Session not active` included, **Then** it is classified exactly as today, *refused* (A3).

---

### User Story 2 - Expiry never sends a screen away while a renewal can still answer (Priority: P1)

A wall display's identity provider is slow: it accepts connections and answers nothing. The library's automatic renewal hangs. A
minute later the access token expires, and today the screen redirects to the provider. An unreachable provider then leaves a browser
error page on the wall. A reachable one shows its login form: a wall lives on its offline grant, and the online session behind its
sign-in cookie idled out long ago. Neither has a way back. Expiry should instead try one renewal of its own, bounded in time, and do what that renewal's answer says.

**Why this priority**: it is the security-facing harm. ADR-0133 exists so that a wall never shows a credential prompt on its own.
It is also the availability harm: the wall leaves the application, and its media and overlays go with it.

**Independent Test**: a wall-mode `UserManager` (`kiosk-wall`, `openid offline_access`) whose token expires a few seconds after its
automatic renewal starts. The token endpoint accepts and never answers. Settle on the library's `accessTokenExpired` and on the
renewal's abort, then check that `signinRedirect` was never called and the wall is still the same mount.

**Acceptance Scenarios**:

1. *(conflict: expiry during a hung renewal)* **Given** a wall or a non-wall screen whose renewal is hanging, **When** its access token
   expires, **Then** it is not redirected, it starts one renewal bounded by the provider's request timeout, and it keeps showing what
   it showed.
2. *(happy: the slow renewal is granted)* **Given** a screen whose token expires while its renewal is slow, **When** that renewal is
   then granted, **Then** the screen keeps its wall, mounted once, and was never redirected.
3. *(bad request: the provider never answers)* **Given** a renewal the screen started, **When** the provider does not answer within
   its configured request timeout, **Then** that renewal ends, is classified *recoverable*, and the retry ladder takes over (ADR-0133).
4. *(auth: after a verdict)* **Given** a screen whose earlier renewal was already classified (recoverable or refused), **When** its
   token expires, **Then** expiry starts nothing and redirects nothing. The verdict stands.
5. *(happy: the gateway's renewal)* **Given** a refused request whose one renewal meets a hung provider, **When** the request timeout
   passes, **Then** the renewal resolves with no token instead of hanging the request forever.

---

### User Story 3 - The retry ladder backs off and never runs twice at once (Priority: P2)

Twenty screens lose their identity provider overnight. Each should try again after 2 s, then 4, 8, 16, and from then on every 30 s,
spread by jitter. Today each tries every 2 s, about ten requests a second against a service that is down. A slow provider also gets two
overlapping attempts from the same screen.

**Why this priority**: it is load on a recovering provider and a broken promise (ADR-0133, spec 051 FR-006, FR-011 and FR-013), but no
screen shows anything wrong because of it, so it ranks below US1 and US2.

**Independent Test**: a non-wall screen restarted with a stale grant against an unreachable provider, with jitter pinned. Check that
the reconnecting screen reaches "Attempt 3" and that the wait before the third request is about twice the wait before the second.

**Acceptance Scenarios**:

1. *(happy)* **Given** a screen on "Reconnecting", **When** each attempt fails, **Then** the attempt number climbs 1, 2, 3, … and the
   wait doubles to the 30 s ceiling.
2. *(conflict: slow provider)* **Given** a provider that takes longer to fail than the next scheduled wait, **When** the ladder runs,
   **Then** at most one attempt from this screen is ever in flight.
3. *(bad request: a hung attempt)* **Given** an attempt the provider never answers, **When** its request timeout passes, **Then** the
   attempt ends and the ladder carries on, rather than stalling on it.
4. *(happy: unchanged)* **Given** a person presses *Try now*, **Then** the next attempt is immediate and the schedule restarts from the
   first wait, without a second loop (spec 051 FR-013).

### Edge Cases

- **With today's realm, every non-wall screen reaches US1 at about 59 minutes** (premise 1e). After this slice that screen asks for a
  sign-in once an hour, where today it bricks once an hour. Making the session outlast the hour is the realm decision in #3391, not
  this slice.
- **The redirect starts up to 60 s before the access token expires**, because the automatic renewal runs 60 s early. The token is
  still valid, but the session behind it is over and the next renewal cannot succeed, so the remaining minute has no use. Accepted.
- **A stale stored grant on a slow first render**: the expiry event and the restart attempt race (premise 3d(2)). After this slice
  both start a renewal and neither redirects on the event itself. The hook may make one extra token request in that race. It never
  makes two attempts from the ladder at once (US3).
- **The library's own automatic renewal stays unbounded** (premise 3c). It is the library's call and this slice does not replace it.
  The expiry renewal runs beside it, against the same refresh token. The realm does not rotate refresh tokens, so both are accepted.
- **Recovery after the outage**: at the ceiling the worst wait is 39 s (30 s plus 30 % jitter). That is inside spec 051 SC-001's
  two-minute budget, which `retrySchedule.test.ts` already guards. Today's flat 2 s ladder recovers sooner, by spending about 15 times
  as many requests to do it.
- **A wall stays mounted on an expired token while it retries.** The provider keeps `isAuthenticated` true after expiry, and a wall
  with a recoverable verdict keeps showing (spec 439). Media already established continues. This is today's behaviour, and the design
  ADR-0133 chose.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001 (US1)**: A renewal failure carrying `invalid_grant` with the description `Token is not active` MUST be classified
  **interactive** for a screen whose grant is bound to the session (the non-wall kiosk: its configured scope does not include
  `offline_access`). It then takes the existing interactive path unchanged: one `signinRedirect` with `returnTo` set to the current path,
  or "Session expired" while the 60 s redirect guard is fresh. It MUST NOT show the not-authorized screen.
- **FR-002 (US1)**: Every other classification MUST be unchanged. A wall display's `invalid_grant` stays *refused*, whatever its
  description. A non-wall `invalid_grant` with any other description stays *refused*. The refused and recoverable code lists stay as
  they are, and `classifyIdentityFailure(cause)` keeps its signature, its behaviour and its tests.
- **FR-003 (US1)**: An interactive verdict MUST stop the retry ladder, and the screen MUST start at most one redirect for it.
- **FR-004 (US2)**: Every renewal the hook starts itself (the gateway renewer, the restart attempt, each ladder attempt, and the expiry
  renewal of FR-005) MUST be bounded by the provider's configured `silentRequestTimeoutInSeconds`, passed explicitly so that the library
  cannot drop it (premise 3c). A renewal that times out MUST be classified like any other failure; an `ErrorTimeout` is *recoverable*.
- **FR-005 (US2)**: When the access token expires, and no verdict stands and none of the hook's own renewals is in flight, the hook
  MUST start one bounded renewal and act on its classified outcome, the way the restart attempt does. It MUST NOT redirect on the
  expiry event itself.
- **FR-006 (US3)**: The attempt number MUST be reset to 1 only when the verdict **becomes** recoverable. A further recoverable failure
  advances it.
- **FR-007 (US3)**: At most one ladder attempt per screen MUST be in flight. The ladder's schedule MUST be keyed on the verdict and the
  attempt number only, not on the identity of the provider's state object.
- **FR-008**: This slice MUST NOT change `apps/shared`, `apps/management-web`, `apps/management-cameras`, the realm file, `oidcConfig`, the
  retry schedule's constants, the screens' text, or `App.tsx`. The production change is `apps/kiosk-web/src/app/useSessionExpiry.ts` and
  `apps/kiosk-web/src/app/identityFailure.ts`.
- **FR-009**: The interactive verdict MUST be written to the resilience log like the other two, with the cause's code (spec 051
  FR-009), and its words MUST NOT reach the screen (FR-010).

### Key Entities

None. No data, contract or persisted state changes. The verdict union `IdentityFailureVerdict` already contains `interactive`. Its
comment ("never produced by `classifyIdentityFailure`, reached only where there is no error") rests on spec 051's mistaken premise
(1f), and is corrected where it is touched.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001 (US1)**: against the real provider, a non-wall automatic renewal answered `Token is not active` calls `signinRedirect` once,
  with `returnTo` equal to the current path, and never shows the not-authorized screen. Observed **red** before the change.
- **SC-002 (US1)**: a non-wall screen on "Reconnecting" whose next attempt is answered `Token is not active` leaves "Reconnecting" and
  redirects once. With the guard fresh, it shows "Session expired". Both observed **red** before the change.
- **SC-003 (US1)**: `User disabled` on a non-wall screen, `Token is not active` on a wall, and `Session not active` on a non-wall screen
  all still end on the not-authorized screen with no redirect. Green before and after.
- **SC-004 (US2)**: against the real provider, a wall **and** a non-wall screen whose token expires while the token endpoint hangs are
  never redirected, keep their wall mounted once, and their expiry renewal's request is aborted at the configured timeout. Observed
  **red** before the change (the redirect).
- **SC-005 (US2)**: a token that expires during a slow renewal which is then granted leaves the wall mounted once, with no redirect.
  Observed **red** before the change.
- **SC-006 (US2)**: the gateway's `renewSession()` against a hung token endpoint resolves `undefined` within the configured timeout.
  Observed **red** before the change (it never settles).
- **SC-007 (US3)**: with jitter pinned, the reconnecting screen reaches "Attempt 3", and the wait before the third request is at least
  3.5 s (it is 2 s today). Observed **red** before the change.
- **SC-008 (US3)**: a provider that takes 2.5 s to fail never has two attempts from one screen in flight. Observed **red** before (2 in
  flight).
- **SC-009 (US3)**: a hung restart attempt and a hung ladder attempt are each aborted at the timeout, and the ladder makes a further
  attempt. Observed **red** before (nothing is ever aborted).
- **SC-010**: every existing `apps/kiosk-web` test passes. The only edit to an existing test file is the declared harness completion
  of plan §Tests (the hand-built `useAuth` doubles gain the `settings` the real context has), and no assertion changes.
- **SC-011 (phase 5)**: on the dev stack, the procedure below shows US1, US2 and US3 in a real browser.

## Independent end-to-end test procedure (phase 5)

On the running dev stack, as an ad-hoc Playwright script (not committed; see plan §Tests):

1. **US1.** `signInToKiosk(page)` (`e2e/support/kiosk-session.ts`) and `openFirstLayout(page)`. Route
   `**/protocol/openid-connect/token` so that a request whose body holds `grant_type=refresh_token` is answered
   `400 {"error":"invalid_grant","error_description":"Token is not active"}`, and every other request falls through. Rewrite the
   `oidc.user:*` entry in `localStorage` so `expires_at` is now + 90 s, and reload. Wait on a condition: the refused refresh has been
   intercepted. Observe that the page navigates to the provider's authorization endpoint. The operator's sign-in cookie is still alive,
   so the code exchange goes through, and the kiosk comes back **on the same layout**. No "no longer authorized" was ever shown. (Before
   the fix: "This screen is no longer authorized", and the same after a reload.)
2. **US3.** Route the token endpoint to `abort('failed')`, age the grant to the past, and reload. Record the request timestamps and the
   "Attempt N" text. Observe gaps of about 2, 4, 8, 16 and then 30 s (each ±30 %), and N climbing. (Before: about 2 s, N at 1 or 2.)
3. **US2.** Sign a wall display in on `/wall/` (the wall account, as `e2e/wall-outlives-its-session.spec.ts` does). Route the token
   endpoint with a handler that never fulfils. Age `expires_at` to now + 70 s and reload. Wait on conditions: the library's renewal
   request (at about 10 s), then expiry (at about 70 s). Observe that the page stays on its own origin under `/wall/`, the layout grid
   stays visible, no `input` element exists, and the resilience log shows `renewal→recoverable` with cause `ErrorTimeout` about 10 s
   after expiry. Unroute, and observe the ladder's next attempt store a new grant with the wall never unmounted. (Before: navigation to
   the provider at expiry.)

## Assumptions

- **A1 (marked guess)**: **The session-ended signal is Keycloak's description `Token is not active`.** It was measured on 26.6.4 for both
  the SSO idle and the SSO max limit, and it is not part of OAuth. If a provider upgrade rewords it, US1 silently falls back to today's
  *refused*. For a non-wall screen that is the known defect, and for a wall it changes nothing, so the drift fails toward the current
  behaviour rather than toward a credential prompt. A guard against the running provider is follow-up F5. Rejected alternative: parsing
  the refresh token's own expiry. The token is opaque by contract, so that would only swap a string for an implementation detail.
- **A2**: **The interactive path is used as built** (spec 011 FR-013 and FR-014; ADR-0133 "Interactive — unchanged"). What a non-wall
  screen shows at its session limit was decided there. This slice reroutes the misclassified failure into that path and does not
  reopen what the path shows.
- **A3**: **`Session not active` stays refused.** It was measured for an administrator signing the account's sessions out, which is not
  the session limit. Whether a signed-out (not disabled) operator's screen should ask for sign-in is a security and product call
  (follow-up F3).
- **A4**: **A wall is told apart by its configured scope**: `auth.settings.scope` includes `offline_access`. Spec 052 makes that one
  flag decide both the client and the scopes, so this is the same fact as wall mode, and it is the fact that matters: an offline grant
  does not end with the session.
- **A5**: **The bound is the provider's own `silentRequestTimeoutInSeconds`** (10 s unless configured). It is read from `auth.settings`
  and passed explicitly, so this adds no new constant. That is the value the library would have used if its argument spread did not
  drop it.
- **A6**: **The gateway's cause-less path stays as it is.** When a renewal succeeds but the retried request is still refused, a wall can
  still be redirected (premise 3d(3)). Deciding what a wall shows there instead is a choice about the wall's posture and is left to a
  human (follow-up F4).

## Out of scope

- **The realm's lifetimes** (#3391, human). With today's realm, US1 fires hourly on every non-wall screen (premise 1e).
- **Rewriting the hook as an explicit reducer state machine** (the issue's longer-term suggestion). None of the three defects needs
  it (plan §Alternatives).
- **The console**: #3303 / spec 514, and #3396.
- **#3394** (a WHEP 401 and "Session expired"; shared code) and **#3395** (the layout hub's `CloseOnAuthenticationExpiration`).
- **The library's own automatic renewal being unbounded** (premise 3c). Reporting it upstream is follow-up F2.
- **The `.catch` branches the real binding never reaches** (the renewer's, the restart path's and the ladder's). They are left in
  place, since removing them is a refactor (follow-up F6).
