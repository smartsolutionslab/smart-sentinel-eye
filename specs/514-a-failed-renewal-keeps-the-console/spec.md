# Feature Specification: A failed renewal keeps the console

**Feature Branch**: `fix/3303-console-silent-renew-failure`

**Created**: 2026-12-13

**Status**: Revision 3 (2026-12-13), ready for phase 4a. No `[NEEDS CLARIFICATION]` markers remain; five assumptions (A1 to A5)
stand in for them. A1 is a marked guess and A4 a marked decision.

**Revision 2, and why.** Revision 1 kept the console mounted past a refused renewal and left expiry to the next refused request. The
adversarial pass (`83994764`) found what that costs. MediaMTX authorises a WHEP reader only when its session starts
(`src/AppHost/Resources/mediamtx.yml:54-55`, `authMethod: http`), the pages that stream through `FrameGrabber` do not poll, and so
after revision 1 an unattended layout tile view or overlay editor would stream live video **indefinitely past the token's expiry**.
The camera detail page does poll, and would have stopped about five minutes after it (premise 12, as corrected in revision 3). Today
the refused renewal at 59 minutes unmounts the console, and the stream with it. That is accidental, but it is a bound, and this slice
must not remove it. Revision 2 adds FR-006: once the token expires after its automatic renewal was refused, the console ends on
"Session expired" without waiting for a request. That unmounts every page, and every WHEP session closes with it. Premise row 12, US1
scenarios 7 and 8, the first edge case, A2, SC-006 and SC-007 and the phase-5 procedure change with it, and three pre-existing gaps are
recorded as follow-ups.

**Revision 3, and why.** Phase 6 reviewed revision 2's fix and found three defects.

- Revision 2 derived "expired and refused" afresh on every render, from `auth.error.source`. Any later error replaces that source. A
  failed *Sign in* on the expired screen therefore brought the console back on a dead token, and its streams with it (CR1, B1;
  observed with a probe). **FR-007** latches the end.
- `NAVIGATOR_INIT` does not clear `error`. An expiry during a renewal that the console itself started after a 401 therefore ended
  the console on an earlier, stale refusal, and a grant then remounted it (CR2). **FR-008** waits for that renewal's verdict.
- Keeping the console mounted during that renewal (FR-002) removed develop's accidental bound on it, and the renewal has no timeout
  (security S1). **FR-009** bounds it with the provider's own `silentRequestTimeoutInSeconds`, the lever spec 516 chose for the kiosk.

Revision 3 also corrects three statements:

- the stalled-provider mechanism in the edge cases, A2 and O4: there is one renewal that never settles, not a retry every 5 s
  (security S2, #3396);
- the claim that T is the moment the server stops admitting the token: that moment is T + 300 s (security S3, frontend S1);
- premise 12's "nothing polls" (security S4).

The decision to end at T stands, with a corrected justification. The production change is still `AuthGate` and nothing else.

**Issue**: #3303. **Lane**: autonomous (ADR-0144), `agent:ready`. **Phase-4a colour**: red (behaviour-changing).

**Input**: "management-web: a failed silent renew replaces the whole console with 'Sign-in failed'; the realm sets no SSO idle
timeout" (#3303).

**Governing decisions**: ADR-0080 (the console signs in with `react-oidc-context`; "silent renew handled automatically"), ADR-0159
(one realm per deployment, so a realm lifetime is deployment-wide and reaches the kiosk too), ADR-0160 (the product owner's position
on `accessTokenLifespan`, which bears on the split-out realm half), ADR-0139 (red first), ADR-0150 (settle on a condition, never a
count). Built on spec 011 (FR-011, FR-012, FR-014: renewal is silent; a refused request gets one renewal and then the explicit
re-sign-in prompt), spec 205 (the renewer resolves the renewed token) and spec 439 (#2781), which gave **the kiosk** exactly the
guard this spec gives the console. Revision 3 follows spec 516 (#3304, the kiosk), which bounds every renewal its hook starts by
the provider's own `silentRequestTimeoutInSeconds`. **No new ADR is needed for this slice**: it applies an accepted kiosk rule to the
console, and revision 3 applies a provider setting that already exists. The realm half does need a human decision, and is split out
(see *Out of scope*).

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

| 12 | *(revision 2; corrected in revision 3)* An established stream outlives the token that admitted it | **True, read in source and config** | MediaMTX calls the authorisation hook when a WHEP session opens (`mediamtx.yml:54-55`); an established peer connection is not re-checked. The console's streams are `useWhepSession` sessions: `CameraViewer` on the cameras remote's detail page (`apps/management-cameras/src/features/cameras/CameraDetailViewer.tsx`) and `FrameGrabber` in the layout tile view and the overlay editor (`apps/management-web/src/features/layouts/tileView/TileView.tsx`, `features/overlays/OverlayDraftForm.tsx`). All three are mounted inside `RoutedApp`. Unmounting one closes its peer connection and sends the WHEP `DELETE` (`useWhepSession.ts` cleanup → `WhepClient.close()`; guarded by `CameraViewer.test.tsx`, "Aborts the session and releases it on unmount"). **Revision 2 said that nothing in the console polls. That was wrong** (security S4). Two reads poll every 5 s: CamerasPage's stream list (`apps/management-cameras/src/features/cameras/CamerasPage.tsx:105-108`), and `useCameraStream` (`apps/shared/src/hooks/useCameraStream.ts:16`), which `CameraViewer` uses on the camera detail page. A poll is refused only once the server stops admitting the token, at T + 300 s (premise 15), and its renewal then ends the console through the gateway. So without FR-006 the camera detail page would have streamed until about T + 305 s, not indefinitely. The two `FrameGrabber` sites read the stream once and do not poll (`TileView.tsx:54`, `OverlayDraftForm.tsx:91`), so on those pages nothing else ends the stream. FR-006 stands for both kinds of page. |
| 13 | *(found in revision 3)* The renewal the console starts after a 401 has no timeout | **True, read in source; probed for spec 516** | `AuthGate`'s renewer calls `auth.signinSilent()` with no arguments (`App.tsx:46-51` at `13ca0dc9`). On the refresh-token path `oidc-client-ts` 3.5.0 forwards `timeoutInSeconds: args.silentRequestTimeoutInSeconds`, which is `undefined` here (`oidc-client-ts.js:3122`). `_useRefreshToken` spreads that `undefined` over its own default (`:3156-3158`), so `fetchWithTimeout` attaches no abort (`:684-690`). A stalled identity provider therefore leaves the renewal, the gateway's single-flight `renewalInFlight` and the provider's `activeNavigator` pending for ever. The library's automatic renewal makes the same call with no arguments (`:2853`). Spec 516 premise 3c found and probed this; the comment on #3396 records it. Passed explicitly, the provider's `silentRequestTimeoutInSeconds` aborts the request with `ErrorTimeout`. Its value is 10 s unless configured (`:2460`, `:2500`), and `oidcConfig` configures none. |
| 14 | *(found in revision 3)* `auth.error` is one slot that any later error overwrites, and that starting a navigator call does not clear | **True, read in source** | `react-oidc-context` 3.3.1: the reducer's `ERROR` case replaces `error` whatever its source. `NAVIGATOR_INIT` sets `isLoading` and `activeNavigator` and leaves `error` alone (`:35-40`). Only `INITIALISED` and `USER_LOADED` clear it (`:18-27`). The navigator wrapper dispatches `ERROR` with `source` set to the method's name when a wrapped call fails (`:174-190`). Revision 2's condition, derived on every render from `error.source === 'renewSilent'`, therefore goes false again when a later call fails, for example *Sign in* on the expired screen (`signinRedirect`). It also stays true while the console's own renewal runs. |
| 15 | *(found in revision 3)* The server admits a token for five minutes past its expiry | **True, read in source** | Two validators. The bearer pipeline's `AddJwtBearer` (`src/ServiceDefaults/AuthenticationDefaults.cs:73`) and the WHEP hook's `WhepAuthValidator.CreateParameters` (`src/StreamDistribution/Infrastructure/Auth/WhepAuthValidator.cs:98-109`) both validate lifetime and set no `ClockSkew`, so the library default of 5 minutes applies to both. `RevokedClientSnapshot.ClockTolerance` (`src/ServiceDefaults/Revocation/RevokedClientSnapshot.cs:26-32`) records the same figure as "the bearer pipeline's own ClockSkew". The token's expiry T is therefore not the moment the server stops admitting it. That moment is T + 300 s. |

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
9. *(auth, revision 3)* **Given** the console has ended on "Session expired" because its token expired after its automatic renewal
   was refused, **When** the operator's *Sign in* fails before it leaves the page, **Then** "Session expired" stays, and no page and
   no stream is mounted again.
10. *(conflict, revision 3)* **Given** an automatic renewal was refused earlier, and a refused request has started the console's own
    renewal, **When** the access token expires while that renewal is in flight, **Then** the console stays as it was until that
    renewal's verdict.
11. *(conflict, revision 3)* **Given** scenario 10, **When** that renewal is granted, **Then** it is still the same mounted console,
    with no remount; **when** it is refused, **then** the console shows "Session expired".
12. *(bad request: a stalled provider, revision 3)* **Given** a refused request has started the console's own renewal, **When** the
    identity provider never answers, **Then** the renewal is abandoned once the provider's `silentRequestTimeoutInSeconds` has
    passed, and the console shows "Session expired".

### Edge Cases

- **The token expires on an unattended console** (no request in flight). **Phase 6 reviews this for security.**
  - *Before this slice*, the refused renewal at T − 60 s replaces the console with "Sign-in failed". As an accident of the defect, that
    also hides what was on screen and closes every stream about a minute before the token expires.
  - *After revision 1*, the console would have stayed mounted past T. The REST data on screen is what this operator was authorised to
    read, and nothing new can be fetched. But **an established WHEP stream keeps playing indefinitely** (premise 12), so revision 1
    removed the bound.
  - *After revision 2*, the console stays mounted until T and ends on "Session expired" at T (FR-006). That hides the data and closes
    every stream. In practice that is T plus the library's timer granularity. Its expired timer is armed for T + 1 s and polled every
    5 s, so the screen changes at most about 6 s after T. A browser that throttles timers in a hidden tab delays this, but it delays
    the renewal timer that bounded the stream before by just as much.
  - *Corrected in revision 3*: revision 2 said T was the instant MediaMTX would stop admitting a new session on the token. It is
    not. The REST APIs and the WHEP hook both allow a 5-minute clock skew (premise 15), so they keep admitting the token until
    T + 300 s. In that window FR-006 is the only thing that ends an idle console. On a page that does not poll (premise 12) it is
    the only thing at all.
  - **Ending at T is kept.** T is the token's expiry as its issuer stated it. The skew is a tolerance for clock differences between
    servers, not extra lifetime granted to the client, and a client that waited for it would depend on a server setting it does not
    own. The cost is narrow: an operator who returns within five minutes of T, to a console whose renewal was already refused, loses
    unsaved input that the server would still have accepted.
- **The token expires while the automatic renewal never answers** *(corrected in revision 3)*.
  - On the refresh-token path the library's automatic renewal has no timeout (premise 13). A stalled identity provider, one that
    accepts the connection and never answers, therefore leaves **one renewal that never settles**: no `ErrorTimeout`, no retry and
    no `silentRenewError`. FR-006 has no refusal to act on, and an unattended console keeps its pages until its next request.
    **This is the same as before this slice.**
  - A provider that is down outright (connection refused, reset, a DNS failure) fails fast with a `TypeError` and raises
    `silentRenewError`, so FR-006 applies.
  - Revision 2 described a timed-out renewal retried every 5 s here. That was wrong: `maxSilentRenewTimeoutRetries` counts only
    `ErrorTimeout`, which this path never raises (security S2; the correction is recorded on #3396, comment 7679727482).
  - Bounding the automatic renewal is #3396, a human decision, and not this slice. FR-009 bounds only the renewal the console
    starts itself.
- **A *Sign in* that fails on "Session expired"** *(revision 3)*. The provider records an error with source `signinRedirect`, which
  replaces the automatic renewal's. The end is latched (FR-007), so nothing comes back.
- **A refused request's renewal is in flight when the token expires** *(revision 3)*. This needs a 401 before T, which is rare
  because the server admits the token until T + 300 s (premise 15). It happens after a sleep, when the expiry timer, the automatic
  renewal and a refetch on focus fire together, or when a 401 has another cause. FR-008 waits for the console's own renewal, and
  FR-009 bounds the wait.
- **A renewal the console starts after it has ended** *(revision 3)*. After a sleep, a request still in flight when the pages unmount
  can be refused and start one.
  - The end is latched, so the renewal cannot bring the console back while it runs.
  - If it is refused, the gateway's `onSessionExpired` sets the same latch again.
  - If it is granted, the console still stays on "Session expired" (A4).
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
  provider's `userLoaded`) clears the expiry **before the console has ended**; once it has ended, FR-007 applies. FR-008 extends
  "waits for its verdict" to the renewal the console starts itself. The rule does not end the OIDC session, sign out, or attempt
  another renewal.
- **FR-007 (US1, revision 3)**: Once FR-006 has ended the console, it MUST stay on "Session expired" for the rest of the page's
  life, whatever the provider reports afterwards. That covers:
  - a later error from any other source: a failed *Sign in* reports source `signinRedirect`, and a failed renewal reports
    `signinSilent` (premise 14);
  - the start or end of a navigator call;
  - any change in `isLoading`.

  No page and no stream is mounted again. The end is the same terminal state that the gateway's `onSessionExpired` sets (FR-003).
  Its exit is *Sign in*, whose redirect loads a new user on a new page (A4).
- **FR-008 (US1, revision 3)**: While a renewal that the console itself started after a refused request is in flight (the provider
  reports `activeNavigator === 'signinSilent'`), FR-006 MUST NOT end the console, whatever an earlier automatic renewal's refusal
  left in `auth.error`. The console waits for that renewal's verdict:
  - **granted**: the same console stays mounted, with no remount (`userLoaded` clears the expiry, as in FR-006);
  - **refused or timed out**: the console ends on "Session expired" through the gateway's existing `onSessionExpired` (FR-003).

  FR-009 bounds the wait.
- **FR-009 (US1, revision 3)**: The renewal that the console starts after a refused request MUST be bounded by the provider's own
  `silentRequestTimeoutInSeconds`, passed explicitly to `signinSilent`, because `oidc-client-ts` drops the setting on the
  refresh-token path when it is called without arguments (premise 13). A renewal that the identity provider never answers therefore
  ends on "Session expired" within that bound plus the refused request's round trip. The bound is the provider's configured value,
  not a new constant (A5; spec 516 FR-004 chose the same lever). This slice does not bound the library's automatic renewal: that is
  #3396, a human decision.
- **FR-009, amended in revision 4.** The bound MUST cover the **whole** renewal, not only the token request. The argument above
  aborts the token POST. But on a page whose user was restored from storage (a reload, a deep link in the same tab), the first
  renewal first fetches the discovery document. That fetch uses `requestTimeoutInSeconds`, which `app/auth.ts` does not set, so it
  carries no abort signal (`oidc-client-ts.js:878`).
  - Fix: the renewer races `signinSilent` against a timer of the same `silentRequestTimeoutInSeconds`. Whichever settles first
    wins, and the timer is cleared when the renewal settles first.
  - A timer that wins resolves the renewal with no token, so the gateway calls `onSessionExpired` and FR-007 latches.
  - The explicit argument stays, because it still aborts the POST.
  - Without this, FR-008 waits indefinitely behind a stalled discovery fetch. Both phase-6 re-reviews observed that, and revision 2
    did not have it.
  - Setting `requestTimeoutInSeconds` in `oidcConfig` would also bound discovery, but it changes the automatic renewal (a stalled
    discovery becomes `ErrorTimeout`, retried every 5 s). That is #3396's ground and FR-005 freezes the config, so it is not done
    here.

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
- **SC-009** (revision 3, FR-007): Against the real provider and `UserManager`, after FR-006 has ended a console on `/cameras`, a
  *Sign in* whose `signinRedirect` rejects leaves the *Session expired* heading in place, and the stream stand-in has mounted exactly
  once. Observed **red** on revision 2 (`13ca0dc9`): the heading goes and the stand-in mounts a second time.
- **SC-010** (revision 3, FR-008): Against the real provider, an earlier automatic renewal is refused, and the console's own
  renewal is held open across the token's expiry. When the expiry fires, the console is still the same mounted console. Released as
  a grant, it stays the same console; released as a refusal, it ends on *Session expired*. Both are observed **red** on revision 2,
  which ends the console at expiry, before either verdict.
- **SC-011** (revision 3, FR-009): Against the real provider with `silentRequestTimeoutInSeconds: 2`, a refused request whose
  renewal the token endpoint never answers ends on *Session expired* within a 6 s bound, and the token request was aborted.
  Observed **red** on revision 2: nothing is aborted, and the console stays mounted. The 6 s bound is below the library's 10 s
  default, so a hard-coded 10 s would fail it too.
- **SC-012** (phase 5, revision 3): on the dev stack, runs 3 and 4 of the procedure below, and run 5 if it is practical.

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
console closing the stream itself, which is the property FR-006 adds. The detail page polls its stream every 5 s (premise 12).
Because the real token is still valid, those polls succeed, so what closes the stream at the rewritten expiry is FR-006 and nothing
else.

Revision 3 adds three runs.

**Run 3, FR-007.** Continue from step 10, before clicking *Sign in*.

11. Break the next sign-in before it leaves the page:
    `page.evaluate(() => { Storage.prototype.setItem = () => { throw new DOMException('blocked', 'QuotaExceededError'); }; })`.
    `oidc-client-ts` writes its sign-in state to `localStorage` before it redirects (`createSigninRequest`, `:1965`; the default
    `stateStore`, `:1073-1074`), so `signinRedirect` rejects without navigating.
12. Click *Sign in*. Observe: *Session expired* stays, no `video` element appears, and the network log shows no WHEP `POST` and no
    gateway request after the click. (On revision 2 the console comes back on a dead token.) Reload the page to restore storage.

**Run 4, FR-009.**

13. Sign in afresh. Leave the token endpoint unanswered (`page.route('**/protocol/openid-connect/token', () => undefined)`). Answer
    the next gateway request with 401 (`page.route('**/api/**', …)`, once), and trigger one by switching page.
14. Wait on a condition: the *Session expired* heading appears. Observe that it appears about 10 s after the token request (the
    provider's default `silentRequestTimeoutInSeconds`), and that the network log shows that request cancelled. (On revision 2 the
    console stays mounted with the renewal pending indefinitely. On develop it shows "Signing in…" indefinitely.)

**Run 5, FR-008.** Best effort: R6a and R6b are the primary evidence.

15. Repeat steps 1 to 4, with the token route refusing the first request (the automatic renewal) with `invalid_grant` and
    **holding** the second.
16. After the first token request is answered, and before the rewritten `expires_at`, answer one gateway request 401. The console
    then starts its own renewal, which is the held second token request.
17. Wait until `expires_at` + 6 s has passed: a condition on the clock against the stored value. Observe: the editor and its typed
    input are still there, and there is no *Session expired*.
18. Release the held request with `route.continue()`. Keycloak grants it, because the session is fresh. Observe: the same editor
    and the same input, and no *Session expired*. Repeat, releasing the held request with `invalid_grant` instead: *Session expired*
    appears, and *Sign in* returns to `/layouts`.

## Assumptions

- **A1 (marked guess)**: A refused automatic renewal is **not announced** to the operator: no banner and no toast. While the token is
  valid there is nothing for them to do, and the moment action is needed the expiry path says so. Announcing it would be new UX that
  no requirement asks for.
- **A2 (revised in revisions 2 and 3)**: Expiry escalates on the library's `accessTokenExpired` event only once the automatic
  renewal has been **refused** (FR-006). Otherwise it is left to the next refused request.
  - Spec 011's plan (US3) routed `accessTokenExpired` to the expiry path unconditionally, and that was never built for the console.
  - Unconditional is wrong. After a sleep or a suspended tab, `oidc-client-ts`'s expiring and expired timers both fire on their
    next tick. Escalating on "expired" alone would end a session that the renewal started at that same instant is about to save.
    Waiting for the renewal's verdict keeps that case safe and still bounds every stream at expiry.
  - One more renewal attempt at T was also rejected. It would only help after a transient failure, and only once the realm lets
    renewals succeed at all (F1). It would also stream past expiry for a renewal round trip, which is bounded only if the call
    passes the provider's timeout explicitly (10 s by default; premise 13).
  - *Corrected in revision 3*: revision 2 said a timed-out automatic renewal is retried every 5 s. On the refresh-token path it has
    no timeout, so a stalled provider leaves one renewal that never settles (Edge Cases; #3396).
- **A3**: The realm stays as it is in this slice, so the console session still ends at about one hour (see the note under the
  premise table). The improvement is that it ends on "Session expired" with the page remembered.
- **A4 (marked decision, revision 3)**: **The latch is the gateway's own `sessionExpired`, and nothing on the page clears it.**
  - After FR-006 has ended the console, a user loaded later on the same page does not bring it back either. That can only happen
    when a renewal the console started after the end is granted (Edge Cases). It needs the earlier refusal to have been transient
    (follow-up CR3). In that case, too, the operator signs in again.
  - One terminal state with one exit keeps the console from reappearing by itself, at a moment nobody can foresee, after it has
    told the operator that the session ended. The pages and their unsaved input are already gone, so a remount would win nothing.
  - This reads the phase-6 disposition's "stays ended until a new user loads" as the user that *Sign in* loads. Its redirect
    starts a new page, and with it a fresh gate.
- **A5 (revision 3)**: **The bound is the provider's own `silentRequestTimeoutInSeconds`.** `oidcConfig` sets none, so
  `oidc-client-ts`'s 10 s default applies (premise 13).
  - It is read from `auth.settings` and passed explicitly. No new constant is added, and the tests can shorten it. Spec 516's A5
    chose the same lever for the kiosk.
  - A renewal that times out is not classified. The console has one rule for a failed renewal after a 401 (spec 011 FR-012). The
    kiosk's classification (spec 516 FR-004) belongs to the wall's posture, not the console's.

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
- **Bounding the automatic renewal** (#3396; human decision). FR-009 passes the timeout only on the renewal that the console starts
  after a 401. The library's own automatic renewal still has none (premise 13), so a provider that stalls at T − 60 s leaves an idle
  console mounted until its next request, as before this slice. Bounding it means wrapping or replacing `SilentRenewService`'s call,
  or adding a watchdog. It also means deciding what a timed-out renewal does to an idle console during an identity-provider outage,
  and that is the trade-off #3396 holds for a human.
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
- **O4 (#3396; corrected in revision 3)**: the automatic renewal has no timeout on the refresh-token path (premise 13). A stalled
  identity provider therefore leaves one renewal that never settles and raises no error, so FR-006 never fires, and an unattended
  console streams past expiry until its next request. Same as before this slice. Revision 2 described this as a timed-out renewal
  retried every 5 s for want of `maxSilentRenewTimeoutRetries`. That was wrong: the setting counts only `ErrorTimeout`, which this
  path never raises, so it would close nothing (#3396, comment 7679727482).
- **CR3 (revision 3)**: a transient network error on the single automatic renewal counts as a refusal. `oidc-client-ts` does not
  retry it, so FR-006 ends the console at T although a later attempt might have succeeded. This is not a regression: develop ended
  the console at T − 60 s on the same error. The options are to tell a refusal (`invalid_grant`) from a transport failure, or to make
  one bounded retry at T. Neither is chosen here.
  *Amended 2027-01-02 (owner)*: a renewal that fails without an answer from the provider is retried until the token expires: after
  1 s, then 5 s after each failed attempt. The console still ends at T. An answer that refuses the automatic renewal starts no retry.
- **N5 (revision 3)**: accessibility. "Session expired" now also appears on a timer, with no action by the operator. Focus does not
  move to the heading and nothing is announced (no live region), so a screen-reader user is not told that the console ended. The
  gateway's path has the same gap, but there an action of the operator's comes first.
- **O5 (revision 3)**: `app/staleBearerRetry.test.tsx` and `app/subjectChangeResetsCache.test.tsx` mirror `AuthGate`'s renewer
  "with the same expressions the real AuthGate uses today". After FR-009 the mirrors lack the timeout argument. Neither property
  depends on it, because both stub or drive `manager.signinSilent` themselves, so both stay unmodified guards. Their mirrors and
  comments should be brought back in line.
