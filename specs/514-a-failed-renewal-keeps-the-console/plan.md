# Implementation Plan: A failed renewal keeps the console

**Branch**: `fix/3303-console-silent-renew-failure` | **Date**: 2026-12-13 | **Spec**: [spec.md](./spec.md) | **Issue**: #3303

## Summary

`AuthGate` in `apps/management-web/src/App.tsx` replaces the whole console whenever the OIDC provider reports an error or is busy,
even while the operator still holds a valid token. Both states are raised by token *renewal*: a refused automatic renewal sets
`error`, and a renewal started by the gateway's 401 path sets `isLoading`. Neither clears `isAuthenticated`. The fix gives the
console the rule the kiosk already has (spec 439, spec 051): **those two screens are shown only when there is no authenticated
operator.** Expiry keeps reaching "Session expired" through the gateway's 401 path, unchanged.

**Revision 2** (spec FR-006) restores the bound that revision 1 removed by accident. MediaMTX authorises a WHEP reader only when it
connects, so a console kept mounted past expiry would stream indefinitely. `AuthGate` therefore also listens for the library's
`accessTokenExpired` and `userLoaded`. When the token has expired **and** its automatic renewal was refused, in either order, it shows
"Session expired". That unmounts every page and so closes every stream. Production change: `AuthGate` only.

**Revision 3** (spec FR-007 to FR-009) answers phase 6's three defects. It still changes `AuthGate` only.

- The end is **latched** into the existing `sessionExpired`, so that a later error from another source cannot bring the console back.
- The derived condition **waits** while the console's own renewal is in flight (`activeNavigator === 'signinSilent'`), so that a
  stale refusal cannot end it.
- The renewer passes the provider's own **`silentRequestTimeoutInSeconds`**, so that the wait, and every 401-started renewal, is
  bounded.

The realm half of #3303 (the console's token outlives the SSO idle window) is a security-policy choice and goes to a human
(spec §Out of scope). This slice is correct whatever that choice is.

## Technical Context

**Language/Version**: TypeScript, React 19.3.1. **Auth**: `react-oidc-context` 3.3.1 over `oidc-client-ts` 3.5.0 (ADR-0080).
**Testing**: Vitest 5.1.0 with jsdom, `@testing-library/react` 16.3.3. **Target**: `apps/management-web` only.
**Performance goals**: none; no hot path. **Constraints**: §IV N/A (the console is not on the event-to-overlay path).
**Scale**: one component, one file of production code.

## Constitution Check

| Gate | Result |
|---|---|
| §I to §III (DDD, value objects, no cross-context references) | N/A. Frontend only; no domain, contract or context boundary is touched. |
| §IV latency budget | N/A. The console is not on any leg. |
| §Security ("token-bound, short-lived credentials") | **No lifetime changes.** No realm, client, scope or `oidcConfig` change. **No weaker bound.** Before this slice, data and streams leave the screen at T − 60 s as an accident of the defect. After it, they leave at T, the token's own expiry (FR-006, spec §Edge Cases). The server admits the token until T + 300 s (spec premise 15), so in that window FR-006 is what ends an idle console. *Revision 3*: the end is latched (FR-007). The renewal the console starts after a 401 is bounded by the provider's timeout (FR-009). On develop that renewal unmounted the console behind "Signing in…"; revisions 1 and 2 kept it mounted without a bound. The one case FR-006 cannot reach is a stalled automatic renewal that never settles. It behaves exactly as before (O4, #3396). `security-reviewer` reviews this at phase 6. |
| §Testing: new behaviour starts red | R1 to R4 are red on `0ebe82ef`. R3 and R4 are also red on revision 1's two conditions alone. R5, R6a, R6b and R7 are red on revision 2 (`13ca0dc9`). G1 to G3 and the existing suites are guards, green before and after. Revision 3's harness changes are characterisation, so every test keeps its colour. |
| ADR-0144 (lane may not choose policy, write an ADR, or weaken a gate) | The realm lifetime and the automatic renewal's bound (#3396) go to a human. No ADR, no constitution edit, no test relaxed. The latch is written so that the app's `react-hooks` rules pass without a suppression (§Design). |
| CLAUDE.md comments rule | Each changed condition gets at most a one-line *why*. No spec or issue numbers in source. |

## Bounded context and layers

None. `AuthGate` is presentation wiring in one app. No entities, value objects, invariants, domain or integration events, messaging,
persistence, migration or contract. The boundary rule that matters here is the app's: `apps/management-web/src/App.tsx` changes.
`apps/shared` (the gateway client, `useWhepSession`, `CameraViewer`, `FrameGrabber`), the cameras remote (`apps/management-cameras`)
and `apps/kiosk-web` do not. Streams close because their owners unmount, through cleanup code that already exists and is already
tested; nothing in the stream code is touched.

## Design

### The gate after the change (`apps/management-web/src/App.tsx`, `AuthGate`)

**New state (revision 2).** One `useState`, `tokenExpired`, and one `useEffect` that subscribes
`auth.events.addAccessTokenExpired(() => setTokenExpired(true))` and `auth.events.addUserLoaded(() => setTokenExpired(false))`,
and removes both on cleanup (`auth.events` is stable per provider). From these, one derived value:
`renewalRefusedAtExpiry = tokenExpired && auth.error?.source === 'renewSilent'`. `renewSilent` is the source the provider gives the
**automatic** renewal's error. A refused 401-started renewal carries `signinSilent`, and that path already escalates through
`onSessionExpired`. `USER_LOADED` clears `error`, and the subscription clears `tokenExpired`, so a granted renewal undoes both halves.
Because the value is derived from two states, the order in which they arrive does not matter.

**Revision 3: wait, latch, bound.** The derived value gains a third term, and the first render in which it holds latches the end:

```ts
const expiredUnrenewed =
  tokenExpired && auth.error?.source === 'renewSilent' && auth.activeNavigator !== 'signinSilent';
if (expiredUnrenewed && !sessionExpired) {
  setSessionExpired(true);
}
```

- **Wait (FR-008).** `NAVIGATOR_INIT` sets `activeNavigator` for exactly the duration of a wrapped `signinSilent` call. In this
  console the only caller is `AuthGate`'s renewer, reached through the gateway's 401 path. (`renewSession()` is called only by the
  kiosk.) While it is set, `expiredUnrenewed` is false whatever `error` says. The renewal's verdict then decides:
  - **Granted.** `_useRefreshToken` raises `userLoaded` before the wrapped call returns. `USER_LOADED` clears `error`, and the
    subscription clears `tokenExpired`, in the same batch as `NAVIGATOR_CLOSE`. No render sees the third term drop while the other
    two still hold, and the same `RoutedApp` stays mounted.
  - **Refused or timed out.** The wrapper dispatches `ERROR` with source `signinSilent`, which makes `expiredUnrenewed` false. The
    renewer resolves `undefined`, and the gateway calls `onSessionExpired`, which sets `sessionExpired`. A render between those two
    steps still shows the console, which was mounted the whole time, so nothing flickers.
- **Latch (FR-007).** The latch sets the same `sessionExpired` that `onSessionExpired` sets. Nothing clears it (spec A4). From then
  on `error`, `isLoading` and `activeNavigator` no longer matter. Check 1 reads `sessionExpired || expiredUnrenewed`, so the render
  that latches already shows the screen, and no frame of the console follows it.
- **Why the latch is set during render.** The form above is React's "adjusting state while rendering" pattern: a conditional
  setter, guarded by `!sessionExpired`, on the component's own state. The alternatives fail this app's lint, whose recommended
  `eslint-plugin-react-hooks` 7.1.1 preset makes `set-state-in-effect` and `refs` errors:
  - An effect that latches fails `set-state-in-effect`.
  - Latching from the event callbacks needs the current in-flight state inside a callback, which means a ref. The renewer that would
    set the ref is registered during render, and that fails `refs` ("Passing a ref to a function may read its value during
    render").

  Both were checked by piping a sketch of `AuthGate` through the app's ESLint on stdin; the form above lints clean. A suppression
  would weaken a gate (ADR-0144). The render-time form also reads `activeNavigator` exactly: a `NAVIGATOR_INIT` dispatched before an
  expiry tick is in the same render as that tick. The phase-6 frontend reviewer's fixed probe latched the same way (`FixedApp.tsx`, in
  the reviewer's scratchpad, not committed).
- **Bound (FR-009).** The renewer calls `auth.signinSilent({ silentRequestTimeoutInSeconds: auth.settings.silentRequestTimeoutInSeconds })`.
  `auth.settings` is the manager's settings store, whose value is already resolved to the configured value or the library's 10 s
  default. On timeout, `fetchWithTimeout` aborts with `ErrorTimeout`. The wrapper reports it as an error and resolves `null`, and
  the gateway ends the console as it does for a refusal. The bound applies to every 401-started renewal, not only to one that spans
  an expiry.

Order of checks, with the changed conditions marked:

1. `sessionExpired || expiredUnrenewed` → "Session expired" (**changed**: was `sessionExpired`; revision 3 adds the in-flight term and
   the latch). The screen and its *Sign in* (`returnTo: window.location.pathname`) are unchanged.
2. `auth.isLoading && !auth.isAuthenticated` → "Signing in…" (**changed**: was `auth.isLoading`).
3. `auth.error !== undefined && !auth.isAuthenticated` → "Sign-in failed" with *Try again* (**changed**: was
   `auth.error !== undefined`).
4. `!auth.isAuthenticated` → the sign-in landing (unchanged).
5. Otherwise `<RoutedApp />` (unchanged).

One shared *why* comment above checks 2 and 3, one or two lines, in the spirit of the kiosk's at `apps/kiosk-web/src/App.tsx:51-53`:
a renewal's progress or failure leaves a signed-in console mounted. One more on the expiry subscription: an established stream is
not re-authorised, so a token that expired unrenewed must take the pages down. No spec or issue number in either comment.

*Revision 3* adds at most one line on the renewer: the library drops its own timeout when none is passed. The existing expiry
comment takes the wording that phase-6 finding N4 gives, which the orchestrator passes in the engineer's brief. `review_3303.md`
records only that the finding exists. If the brief does not carry it, the comment must still be true after revision 3. The
revision-2 text, "has no verdict left to wait for", is not true while the console's own renewal runs.

### Why each case now lands where it should

| Situation | Provider state | Screen before | Screen after |
|---|---|---|---|
| First load, stored session not read yet | loading, not authenticated | Signing in… | Signing in… |
| First sign-in callback failed | error, not authenticated | Sign-in failed | Sign-in failed |
| Automatic renewal refused, token still valid | error, **authenticated** | Sign-in failed (**the defect**) | console |
| 401-started renewal in flight | loading, **authenticated** | Signing in… (**console remounts**) | console |
| 401-started renewal succeeded | authenticated, error cleared by `USER_LOADED` | console, but **remounted** | console, same mount |
| 401-started renewal refused | error, authenticated; then `sessionExpired` | Session expired | Session expired |
| *Sign in* on "Session expired" | loading (redirecting) | Session expired | Session expired (check 1 is first) |
| Automatic renewal refused, then the token expires, no request made | error (`renewSilent`), authenticated, `tokenExpired` | Sign-in failed (already, at T − 60 s) | **Session expired at T**; pages and streams unmounted |
| Token expires while the automatic renewal is in flight; then refused | `tokenExpired`, then error (`renewSilent`) | Sign-in failed | Session expired |
| Token expires while the automatic renewal is in flight; then granted | `tokenExpired`, then `USER_LOADED` | console | console (`tokenExpired` cleared) |
| Automatic renewal refused, then a 401 renewal granted before T | error cleared by `USER_LOADED`; timers re-armed | Sign-in failed | console |
| Token expires, automatic renewal stalled (never settles, no error raised) | `tokenExpired`, no error | console until a request | console until a request (**unchanged**, O4, #3396) |

### What revision 3 changes against revision 2

| Situation | Revision 2 (`c68e5f18`) | Revision 3 |
|---|---|---|
| FR-006 ended the console; then *Sign in* fails (`ERROR`, source `signinRedirect`) | console remounts on a dead token; streams reopen | Session expired (latched) |
| FR-006 ended the console; then a renewal the console starts is granted | console remounts | Session expired (latched; spec A4) |
| Automatic renewal refused earlier; the console's own renewal is in flight at expiry and is then granted | Session expired at expiry; then a fresh console (a remount) | the same console throughout |
| … and is then refused | Session expired at expiry | console until the verdict; then Session expired |
| The console's own renewal meets a provider that never answers | console mounted with the renewal pending for ever | Session expired at `silentRequestTimeoutInSeconds` |

**The "Session expired" screen still unmounts the console.** That unmount is now also what ends every stream (FR-006).

- On the gateway's path the server has just refused the token. Nothing is left for an editor to save, and *Sign in* already returns
  to the page.
- On FR-006's path that is not so (corrected in revision 3). The server admits the token until T + 300 s (spec premise 15), so a
  save made in that window would succeed. Ending at T is kept anyway, for the reasons in spec §Edge Cases. T is the token's stated
  expiry. The skew is a server tolerance that the client does not own. The cost falls only on an operator who returns within five
  minutes to a console whose renewal was already refused.

### Alternatives rejected

- **Escalate on `accessTokenExpired` alone** (spec 011's plan, never built for the console). After sleep or a suspended tab, both
  `oidc-client-ts` timers fire on their next tick, so this would end sessions that the renewal starting at the same instant is about
  to save. FR-006 waits for that renewal's verdict. (Spec assumption A2.)
- **One more renewal at expiry before escalating.** This only helps after a transient refusal, and only once the realm lets renewals
  succeed at all (F1). Meanwhile it streams past T for the renewal's round trip. That is bounded only if the call passes the
  provider's timeout explicitly (spec premise 13). The bound wins.
- *(Revision 3)* **Latch in an effect, or in the event callbacks with refs.** Both fail this app's lint (`set-state-in-effect`;
  `refs`; see §Design). A suppression is a weakened gate.
- *(Revision 3)* **Clear the latch on `userLoaded`**, a literal reading of "until a new user loads". It needs a second terminal state
  beside the gateway's, with a different exit, for a case that only arises after a transient refusal (spec A4).
- *(Revision 3)* **Record the refusal from `silentRenewError` instead of reading `error.source`.** It would survive later errors
  before the end as well. But while the console is mounted, the only other source in this console is its own `signinSilent`, and
  that ends the console through the gateway when it fails. No case needs it, so `error.source` stays.
- *(Revision 3)* **A literal 10 s on the renewer** (security S1's suggestion). It would duplicate the library's default, and the
  tests could not shorten it. Spec 516 rejected the same constant.
- **Close media only and keep the console** (the adversary's first option). See spec §Out of scope. It needs a new `apps/shared`
  hook plus stop and resume wiring in three stream sites across two separately built apps, one of them the federated cameras remote.
  It also leaves REST data on screen past T. FR-006 gives the same media bound at the same instant, in one file.
- **Gate checks 2 and 3 on `auth.error.source === 'renewSilent'`.** This is narrower than the rule and misses the error a refused
  *401-started* renewal raises (`source: 'signinSilent'`) as well as the loading case. The kiosk keys on `isAuthenticated`; mirror
  that. (FR-006 does key on `renewSilent`, deliberately: there it means "the automatic renewal has given its verdict".)
- **Gate on `auth.user?.expired`.** It is a getter read only at render, and nothing re-renders at expiry, so it would act at some
  unrelated later render.
- **Fixing the realm in this slice.** It is a security-policy decision with two knobs and no deciding record (spec §Out of scope).
- **Giving *Try again* a `returnTo`.** After the change that screen is reached only without a session, which here means a failed
  first sign-in on `/`. It is not needed.

## Tests

**Phase-4a colour: red.** R1 to R4 must be observed failing on unfixed code, and the output quoted verbatim in the PR. R3 and R4 must
also be observed failing against revision 1's fix alone, the two conditions of checks 2 and 3 applied in a scratch worktree and
never committed. That second red is the evidence that they guard the adversary's finding and not merely the original defect. G1 to
G3 must be green before and after. If any R-test arrives green, that is a phase-4 failure: stop and report.

### New file: `apps/management-web/src/App.renewalKeepsConsole.test.tsx`

**It must not mock `react-oidc-context` or `oidc-client-ts`.** The issue rests on what the real provider does with a refused
renewal, and the repository has been misled by doubles before: #3304's unit tests use a double that rejects, which the real provider
does not do. `apps/management-web/src/app/staleBearerRetry.test.tsx` is the precedent for a real `AuthProvider` over a real
`UserManager`. This file goes one step further and renders the real `App`, so it is `AuthGate` itself under test, not a mirror of
it.

Harness, all in the new file:

- **Inject a real `UserManager` into the real `App`.** Only `App.tsx` imports `./app/auth`. Mock that module so `oidcConfig` is a
  mutable object from `vi.hoisted`, and set its `userManager` per test before rendering; `App` spreads it into `AuthProvider`.
  Manager settings: authority `https://keycloak.test/realms/smart-sentinel-eye`, `client_id: 'management-web'`, a `redirect_uri`,
  `userStore: new WebStorageStateStore({ store: window.sessionStorage })`, and an explicit `metadata` (`issuer`,
  `authorization_endpoint`, `token_endpoint`) so no discovery request is made.
- **Seed the operator** with `manager.storeUser(new User({ access_token, refresh_token: 'REFRESH', token_type: 'Bearer', scope:
  <the 21 console scopes>, profile: { sub: 'operator', … }, expires_at }))`. `App.test.tsx` has the scope list. Without the scopes
  the navigation gate hides the links the assertions look for.
- **Render the shell without a network.** Copy `App.test.tsx`'s module mocks for `@module-federation/runtime` and the shared API
  hooks. Stub `fetch` once, routed by URL: the nav manifest (as in `App.test.tsx`'s `beforeEach`), the token endpoint (per test), and
  the gateway origin (per test). `vi.stubEnv('VITE_API_GATEWAY_URL', 'http://gateway.test')` before importing anything that loads
  `gateway.ts` (the staleBearerRetry pattern).
- **Clean up** in `afterEach`: `manager.stopSilentRenew()` and `manager.events.unload()` (which cancels the expiring and expired
  timers), clear `sessionStorage`, `vi.unstubAllGlobals()`, `vi.restoreAllMocks()`, and reset the gateway's module singletons the
  way `staleBearerRetry.test.tsx` does. A real manager arms timers that must not outlive the test.
- **Settle on conditions (ADR-0150).** No fixed sleeps, and no yield counts.

| ID | Test name | Setup → action → assertion | Colour |
|---|---|---|---|
| **R1** | `A refused automatic renewal leaves a signed-in operator on the console` | Path `/layouts`. The stored user has `expires_at` = now + 61, so the library's renewal is armed about 1 s out (`automaticSilentRenew` left at its default, `true`). The token endpoint answers `400` `application/json` `{"error":"invalid_grant","error_description":"Token is not active"}`. After the console has rendered, subscribe a probe with `manager.events.addSilentRenewError` (subscribed after the provider's own, so it runs after the provider's dispatch) and `waitFor` it to have recorded one error. Assert: the *Layouts* nav link is present, no heading matches `/sign-in failed/i`, and `location.pathname` is still `/layouts`. | **Red**: "Sign-in failed" with "Token is not active" replaces the console. |
| **R2** | `A renewal started by a refused request keeps the console mounted while it runs` | `automaticSilentRenew: false`, and `expires_at` = now + 3600. Hold the token endpoint's response on a deferred promise. Capture the *Layouts* nav link element, then call `renewSession()` from `@smart-sentinel-eye/shared/api/gateway`, which runs `AuthGate`'s registered renewer through the provider's wrapped `signinSilent`. `waitFor` the token request to have been made. Assert: no `Signing in…` text, and the *Layouts* link is the **same element** captured earlier. Then resolve the deferred with `{ access_token: 'NEW', token_type: 'Bearer', expires_in: 3600, refresh_token: 'REFRESH-2' }`, and assert that `renewSession()` resolves `'NEW'` and that the link is still that same element. | **Red**: "Signing in…" replaces the console while the request is pending. |
| **G1** | `After a refused renewal a refused request ends on Session expired and signing in returns to the same page` | R1's setup and wait. Then call `gatewayBaseQuery('cameras')('items', queryApi, {})`, with the `queryApi` copied from `staleBearerRetry.test.tsx`; the gateway answers 401 and the token endpoint 400. Assert the *Session expired* heading. `vi.spyOn(manager, 'signinRedirect').mockResolvedValue()`, click *Sign in*, and expect `{ state: { returnTo: '/layouts' } }`. | Green before and after (the expiry path, guarded). |
| **G2** | `A first load shows Signing in until the stored session is read` | Seed a valid user and render. Synchronously, `Signing in…` is present. Then `findByRole` the *Layouts* link. | Green before and after. |
| **R3** *(rev. 2)* | `A console whose automatic renewal was refused ends on Session expired when its token expires, and what it streamed is unmounted` | Path `/cameras`. The mocked cameras remote's component is a **stream stand-in**: an effect that records `mounted` on setup and `unmounted` on cleanup, which is the lifecycle `useWhepSession` closes its peer connection and sends the WHEP `DELETE` on. `expiresInSeconds: 3`, so the renewal is armed at about 1 s and expiry at about 4 s. Every token request is answered with `invalid_grant`, and the gateway sees **no** request (assert that). `waitFor` the provider's `accessTokenExpired`, using a test-owned `manager.events.addAccessTokenExpired` listener (the adversarial file's `nextAccessTokenExpired` has the shape), then `findByRole` the *Session expired* heading. Assert: the stand-in recorded `unmounted`; no *Sign-in failed*; *Sign in* calls the spied `signinRedirect` with `{ state: { returnTo: '/cameras' } }`. | **Red** on unfixed code ("Sign-in failed" at about 1 s; never "Session expired"). **Red** on revision 1 alone (the console and the stand-in are still mounted after expiry). |
| **R4** *(rev. 2)* | `A token that expires while its automatic renewal is in flight ends on Session expired once that renewal is refused` | `expiresInSeconds: 5` (revision 3, H1; was 2). Hold the first token answer. Wait for `accessTokenExpired` while it is held, and assert that the console is still mounted (the verdict is pending). Then release `invalid_grant` and `findByRole` *Session expired*. | **Red** on unfixed code ("Sign-in failed"). **Red** on revision 1 alone (the console stays). |
| **G3** *(rev. 2)* | `A token that expires while its automatic renewal is in flight keeps the console when that renewal is granted` | As R4, on `/cameras` with the stand-in mounted before the expiry (revision 3, H2), but release a granted renewal (`NEW-TOKEN`, 3600 s). Settle on the provider's `userLoaded`. Assert: the *Layouts* link is the same element captured before expiry, no *Session expired*, and the stand-in did not record `unmounted`. This is the A2 race kept safe. | Green before and after. |

R3, R4 and G3 are added to **this** file by the test-writer, on the harness as amended in `12cfdd5c`. They are not given a new file,
so that the harness exists once for this spec's red tests.

**Existing tests: guards, unmodified.** `App.test.tsx`, `App.affordance.test.tsx` (whose *Try again* case is error with no session,
which must still show "Sign-in failed"), `app/staleBearerRetry.test.tsx` and `app/subjectChangeResetsCache.test.tsx`, plus the whole
`apps/management-web` suite.

**Harness completion, no assertion changed:** the `useAuth` mocks in `App.test.tsx` and `App.affordance.test.tsx` were extended with `addAccessTokenExpired` and `removeAccessTokenExpired`, the two `UserManagerEvents` methods the revision 2 gate subscribes to. They were incomplete stand-ins; this is declared so it is not read as adjusting tests to pass.

### Revision 3

**Phase-4a colour: red.** R5, R6a, R6b and R7 must be observed failing on revision 2's code, quoted verbatim in the PR. Revision 2's
code is `13ca0dc9` once `44be23da` has been dropped. Every other test in both files, and every existing suite, is a guard, green
before and after. The harness changes are characterisation. Each is declared, keeps every test's colour, and changes no assertion
except where H2 allows it.

**Harness changes (test-writer, each declared in the commit message):**

- **H1 (frontend S2).** Drop `44be23da`. Its `SETTLE` had no effect: `asyncUtilTimeout` is already 10 s app-wide
  (`src/test/setup.ts:59`), so its message is false.
  - Remove `EXPIRY_WAIT_MS` and the per-test timeouts that use it. The tests fall back to `testTimeout`, which is 30 s
    (`vite.config.ts:143`).
  - Give R4 and G3 `expiresInSeconds: 5`. `expires_at` is floored, so a 2 s token can expire about 1 s after `storeUser`, too close
    to the renewal timer to hold that renewal open first.
  - For every expiry wait: a 5 s token's expired timer is armed for about 6 s and polled every 5 s, so `accessTokenExpired` fires
    at about 5 or 10 s. Settle on the event; never assume when it fires.
- **H2 (N1).** G3 runs on `/cameras` and waits for the stream stand-in to have mounted before the expiry, so that its existing
  `unmounted` assertion means something. It may add `expect(streamStandIn.mounted).toBe(1)` (no remount). That is the one assertion
  revision 3 adds to an existing test.
- **H3 (N2).** The main file's `nextSilentRenewError`, `nextAccessTokenExpired` and `nextUserLoaded` stop removing themselves while
  the event is raised. `Event.raise` iterates the live handler array (`oidc-client-ts.js:382-386`), so a self-removal skips
  whichever handler follows.
  - They resolve and stay subscribed, as the adversarial file's `nextAccessTokenExpired` already does. Each test's manager is
    discarded, and its handlers with it.
  - The adversarial file's `nextSilentRenewError` has the same shape and gets the same change.
- **H4 (N3).** `App.renewalKeepsConsole.adversarial.test.tsx:347-349` begins "Unlike the red file's helper…". Since `12cfdd5c` the red
  file's helper does the same thing, so trim the comment to its *why*.
- **H5 (supports R7).**
  - `startManager` takes an optional `silentRequestTimeoutInSeconds`. It is unset by default, so every existing test keeps the
    library's 10 s.
  - `routedFetch` passes its `init` to `answers.token`, so that a hung answer can honour `init.signal`. Aborted, it rejects with an
    `AbortError` `DOMException`, as a real `fetch` does; `fetchWithTimeout` turns that into `ErrorTimeout`.
- **H6 (supports FR-009).** The `useAuth` doubles in `App.test.tsx` and `App.affordance.test.tsx` gain
  `settings: { silentRequestTimeoutInSeconds: 10 }`.
  - Both files render the real `App`. `App.test.tsx`'s `Registers a session renewer that reports silent-renewal success and
    failure` calls the registered renewer, which now reads `auth.settings`. Without the completion it would throw before
    `signinSilent` is called.
  - This is the same completion as revision 2's `addAccessTokenExpired`, and as spec 516's doubles. No assertion changes.

**New tests, in `App.renewalKeepsConsole.test.tsx`** (the harness exists once):

| ID | Test name | Setup → action → assertion | Colour |
|---|---|---|---|
| **R5** *(rev. 3, FR-007)* | `A Sign in that fails on Session expired leaves the console ended, and what it streamed is not mounted again` | R3's setup on `/cameras`: a refused renewal, and the stand-in mounted once before the expiry. Once *Session expired* shows, `vi.spyOn(manager, 'signinRedirect').mockRejectedValue(new TypeError('Failed to fetch'))` and click *Sign in*. Inside `act`, settle on the spy's returned promise having rejected; the wrapper dispatches its `ERROR` before that rejection reaches the test. Assert: the *Session expired* heading is still present; no *Layouts* link; the stand-in mounted exactly once and unmounted exactly once. | **Red** on revision 2: the heading goes, the console comes back, and the stand-in mounts a second time (the reviewer's probe, `unlatch.probe.test.tsx`, in its scratchpad). |
| **R6a** *(rev. 3, FR-008)* | `A token that expires while the console's own renewal is in flight waits for that renewal, and ends on Session expired when it is refused` | `/cameras`, `automaticSilentRenew: true`, `expiresInSeconds: 5`. The first token request (the automatic renewal) is refused at once; settle on `silentRenewError`. Hold the next token answer. The gateway answers 401: keep the promise of `gatewayBaseQuery('cameras')('items', queryApi, {})`, and settle on the second token request. Settle on `accessTokenExpired` while that request is held. Assert: the *Layouts* link is the element captured before; no *Session expired*; the stand-in has not unmounted. In a `finally`, release `invalid_grant`, then await the kept promise inside `act`. Assert: *Session expired*; no *Sign-in failed*. | **Red** on revision 2: *Session expired* at expiry, while the renewal is still held (the stale `renewSilent` error). |
| **R6b** *(rev. 3, FR-008)* | `A token that expires while the console's own renewal is in flight keeps the same console when that renewal is granted` | As R6a, except that the gateway answers 401 only to its first request and 200 after it, and the release is a grant (`NEW-TOKEN`, 3600 s). Settle on the kept promise and on `userLoaded`. Assert: the *Layouts* link is still the captured element; no *Session expired*; the stand-in mounted once and never unmounted. | **Red** on revision 2: *Session expired* at expiry, then a remount once `USER_LOADED` clears both halves. |
| **R7** *(rev. 3, FR-009)* | `A renewal started by a refused request ends on Session expired within the provider's timeout when the identity provider never answers` | `automaticSilentRenew: false`, `expiresInSeconds: 3600`, `silentRequestTimeoutInSeconds: 2` (H5). Every token request hangs and honours its signal. The gateway answers 401; keep the promise of `gatewayBaseQuery('cameras')('items', queryApi, {})`. Assert: *Session expired* within a 6 s bound (`findByRole(…, { timeout: 6_000 })`), and the token request's signal was aborted. In a `finally`, reject any pending token request and await the kept promise. On unfixed code that is what stops the gateway's single-flight renewal leaking into the next test. | **Red** on revision 2: nothing aborts, the console stays mounted, and the bound passes without *Session expired*. |

A red for any other reason is not the red asked for. That includes a harness error, a stand-in that never mounted, an expiry that
never fired inside `testTimeout`, or the R7 bound timing out before the token request was even made. Fix the harness and re-run.

### Adversarial pass (test-adversary), new file `apps/management-web/src/App.renewalKeepsConsole.adversarial.test.tsx`

Same harness, own file. Three probes, each written to expose a problem rather than confirm the happy path:

1. **The user-visible harm itself.** Open an editor on a mocked page, type an unsaved value, then run R1's path and R2's path. The
   typed value must survive both.
2. **A burst.** Five concurrent refused gateway requests during one refused renewal: exactly one token request, one *Session
   expired*, and never *Sign-in failed*.
3. **Recovery, then failure.** A refused automatic renewal, then a 401 whose renewal succeeds (`error` cleared, console usable), then
   a later 401 whose renewal is refused. That must still end on *Session expired*.

A probe that exposes a defect **in this slice's rule** becomes a red test for the engineer. A probe that exposes something outside
this slice is reported, filed as a follow-up and left out of the commit, or marked `it.skip` with the issue number, as the lead
decides.

**Revision 2 supersedes one committed adversarial test.** `An idle console past its token expiry keeps what it loaded, and its return
refetches into Session expired` (in `83994764`) asserts revision 1's design: after a refused renewal and expiry, the audit row is
still on screen until a focus refetch. FR-006 reverses that. Its owner, the test-adversary, rewrites it in place, as
`An idle console whose automatic renewal was refused ends on Session expired at its token's expiry, without waiting for a request`.
The setup is unchanged (`/audit`, `expiresInSeconds: 3`, refused renewal). After `accessTokenExpired`, with **no** focus event and
no new gateway request, it asserts *Session expired*, that the audit row is gone, and no *Sign-in failed*. It is red on unfixed code
and red on revision 1 alone. Changing a committed test is declared here so that it is not mistaken for adjusting a test to pass; the
engineer never touches it.

**Revision 3, optional (test-adversary).** These are orderings that the three new FRs combine, or leave open. Run them after the
test-writer's harness commit, in this file. A probe that is red on revision 2 *and* violates an FR is in-slice, and joins the
engineer's brief.

- **P4 (FR-007 with spec A4).** Once FR-006 has ended the console, start a renewal (`renewSession()`) on a held token answer, then
  grant it. The console must stay on *Session expired*, and the stand-in must not mount again. Revision 2 remounts once
  `USER_LOADED` clears both halves.
- **P5 (FR-008 bounded by FR-009).** R6a's order, but the console's own renewal meets a provider that never answers
  (`silentRequestTimeoutInSeconds: 2`). The console must still be mounted when the expiry fires, then end on *Session expired*
  within the timeout of that renewal's start, not later. This is the combination that makes FR-008's wait safe (phase-6 N6).
- **P6 (left open).** After a sleep, two renewals are in flight across the expiry. The console's own renewal is granted first, and
  the automatic one is refused after it. The console must stay mounted up to the **new** token's expiry. No FR decides what the
  stale refusal does after that. Report the outcome, and commit a test only if the console ends while it holds a valid token.

### Not added, deliberately

- **No Playwright spec.** The real-library Vitest test already exercises the provider and library chain the issue depends on, in
  seconds. A committed e2e would need the full-stack job to observe its red, and its token-endpoint answer would be stubbed in either
  case. Phase 5 runs the spec's end-to-end procedure on the stack instead.
- **No realm test.** The realm is not changed here. The guard belongs with the human's realm decision (spec §Out of scope).
- **No `tests/Integration.Tests` class**, so there is no `ci-shards/shard-N.filter` line.
- **No new WHEP test.** `apps/shared` already has a mocked-`RTCPeerConnection` harness (`FakePeerConnection` in
  `CameraViewer.test.tsx` and its siblings). Its `Aborts the session and releases it on unmount` already proves that unmounting a
  viewer closes the peer connection and sends exactly one WHEP `DELETE`. This slice changes nothing under `apps/shared`, so that test
  is an unmodified guard. The console tests prove the other half: at expiry, the routed tree that owns every viewer unmounts. That is
  R3's stand-in.

## Runs

The worktree has no `node_modules`. Start with `pnpm install --frozen-lockfile` at the repository root.

- Red and green: `pnpm --filter @smart-sentinel-eye/management-web exec vitest run src/App.renewalKeepsConsole.test.tsx`
- Whole app: `pnpm --filter @smart-sentinel-eye/management-web test`
- Static: `pnpm --filter @smart-sentinel-eye/management-web lint`, then `… typecheck`, then `pnpm format:check`.

## Verification (phase 5)

The spec's *Independent end-to-end test procedure*, on the dev stack, as an ad-hoc Playwright script (not committed). It is
written up on the PR with the observed screens before and after the change. Revision 2's run (steps 8 to 10) records the WHEP
`DELETE` from the browser's network log. The console is not on a §IV leg, so no latency is cited.

Revision 3 adds three runs:

- **Run 3 (FR-007).** On run 2's *Session expired* screen, make `localStorage` writes throw so that *Sign in* rejects before it
  navigates. Observe: the screen stays, and no WHEP `POST` or gateway request follows.
- **Run 4 (FR-009).** The token endpoint never answers, and one gateway request is answered 401. Observe: *Session expired* about
  10 s after the token request, and that request cancelled in the network log.
- **Run 5 (FR-008), if practical.** The console's own renewal is held across the rewritten expiry. Released as a grant, the editor
  and its typed input survive; released as a refusal, *Session expired*.

## Phase 6 reviewers

`frontend-reviewer` covers the gate, the expiry subscription and its cleanup, and the test harness. `security-reviewer` covers the
stream and data bound at expiry (FR-006, spec §Edge Cases), including the unchanged stalled-renewal case (O4, #3396). It confirms
that no lifetime, scope or client changed and that nothing under `apps/shared`, `apps/management-cameras` or `apps/kiosk-web`
changed.

Revision 3 is re-reviewed on its delta:

- `frontend-reviewer`: the latch and its lint-clean form, the in-flight term, the renewer's timeout, the N4 comment, and harness
  changes H1 to H6 (each declared, and no colour changed).
- `security-reviewer`: that FR-009 bounds every 401-started renewal; that FR-008's wait cannot outlive that bound; and that the
  [T, T + 300 s] reasoning in spec §Edge Cases is now accurate.

## Complexity Tracking

None.
