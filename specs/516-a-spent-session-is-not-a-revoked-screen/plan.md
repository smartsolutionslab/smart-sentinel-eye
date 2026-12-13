# Implementation Plan: A spent session is not a revoked screen, the retry ladder backs off, and expiry never sends a screen away

**Branch**: `fix/3304-kiosk-session-expiry` | **Date**: 2026-12-13 | **Spec**: [spec.md](./spec.md) | **Issue**: #3304

## Summary

All three defects live in `apps/kiosk-web/src/app/useSessionExpiry.ts` and its classifier, and all three hid behind unit tests whose
`signinSilent` double rejects where the real binding resolves `null` (spec premise 4).

1. **US1, the misclassification.** Keycloak answers a spent session with `invalid_grant` / `Token is not active`, and the classifier
   calls every `invalid_grant` *refused*. For a session-bound screen (the non-wall kiosk), that one answer becomes *interactive*, and
   the existing interactive path runs. Nothing else is reclassified.
2. **US2, expiry.** The access-token-expired event stops redirecting. It starts one renewal of its own and lets that renewal's answer
   decide, exactly as the restart attempt does. Every renewal the hook starts passes the provider's `silentRequestTimeoutInSeconds`
   explicitly, because `oidc-client-ts` 3.5.0 drops it otherwise and a hung renewal never ends.
3. **US3, the ladder.** The attempt number resets only on entering *recoverable*. The ladder effect is keyed on the verdict, the
   attempt and the stable renewal function, not on the provider's whole state object, so it neither restarts at 2 s nor forks.

Production change: two files in `apps/kiosk-web/src/app/`. No change to `App.tsx`, the screens, `apps/shared`, the console, the realm or
`oidcConfig`.

## Technical Context

**Language/Version**: TypeScript, React 19.3.1. **Auth**: `react-oidc-context` 3.3.1 over `oidc-client-ts` 3.5.0 (ADR-0080 as amended
by ADR-0131). **Testing**: Vitest 5.1.0 with jsdom, `@testing-library/react` 16.3.3; `asyncUtilTimeout` is 10 s workspace-wide
(`apps/kiosk-web/src/test/setup.ts`). **Target**: `apps/kiosk-web` only. **Performance goals**: none; no hot path. **Constraints**:
§IV, no leg changes (spec header). **Scale**: two production files.

## Constitution Check

| Gate | Result |
|---|---|
| §I to §III (DDD, value objects, no cross-context references) | N/A. Frontend only; no domain, contract or context boundary. |
| §IV latency budget | No leg changes. Availability gains: a wall is no longer unmounted by a mid-renewal expiry redirect. |
| §Availability (a wall comes up and stays up unattended) | Moves it forward: US2 removes a path that took a wall out of the application. **The record is wrong for non-wall screens** (spec premise 1e). §Availability says a session-bound screen "drops out about twice a day". With today's realm it drops out hourly, and today it does not come back. The lane may not amend the constitution, so this goes to a human (follow-up F7). |
| §Security ("token-bound, short-lived credentials") | No lifetime, scope, client or grant changes. No new credential prompt on a wall: a wall's classification is unchanged (FR-002), and US2 removes an automatic redirect. A non-wall screen whose session ended now reaches the sign-in form it was always meant to reach (ADR-0133, spec 011 FR-013). A **disabled** account still never does (G1). `security-reviewer` reviews this at phase 6. |
| §Testing: new behaviour starts red | R1 to R9 are red on `71118f14`, each for the stated reason. G1 to G4 and every existing test are guards. |
| ADR-0144 (no ADR, no constitution edit, no weakened gate, no policy chosen) | None written. The realm is #3391 (human); `Session not active` (A3) and the gateway's cause-less wall path (A6) are follow-ups for a human. |
| CLAUDE.md comments rule | One- or two-line *why* comments only. The `interactive` doc comment in `identityFailure.ts`, which states spec 051's mistaken premise, is corrected because its lines are touched. No spec or issue numbers in source. |
| ADR-0141 `Option<T>` | Frontend; not applicable. |

## Bounded context and layers

None. This is presentation-side session handling in one app. There are no entities, value objects, events, messaging, persistence or
contracts. The boundary that matters is the app's: `apps/kiosk-web/src/app/useSessionExpiry.ts` and
`apps/kiosk-web/src/app/identityFailure.ts` change, and nothing else in production does.

## Design

### Facts the design rests on (spec premises)

- The wrapped `auth.signinSilent` never rejects. It resolves `null` and puts the failure on `auth.error`, normalised, with the
  original under `innerError` (4a). `codeOf` already unwraps `innerError`.
- `auth.signinSilent` and `auth.settings` are stable for the provider's lifetime. The context value is not (2b).
- A refresh-token renewal called without `silentRequestTimeoutInSeconds` has no timeout at all (3c). Passed explicitly, it aborts,
  resolves `null`, and sets `auth.error` to an `ErrorTimeout`, which `classifyIdentityFailure` already calls recoverable.
- Spent session: `invalid_grant` / `Token is not active`. Disabled account: `invalid_grant` / `User disabled`. Administrator sign-out:
  `invalid_grant` / `Session not active`. An offline grant outlives both SSO limits (1a, 1b, 1g).

### 1. `identityFailure.ts`: one new, separate step (US1)

- `classifyIdentityFailure(cause)` is **unchanged**: same signature, same lists, same tests (FR-002).
- Add a reader for `error_description`, unwrapping `innerError` the way `codeOf` does.
- Add one exported function, named by the engineer, with this contract:
  `(cause: unknown, grant: <session-bound | outlives-session>) => IdentityFailureVerdict`. It returns `'interactive'` exactly when the
  grant is session-bound, the code is `invalid_grant` and the description is `Token is not active`. Otherwise it returns
  `classifyIdentityFailure(cause)`. The description is one named constant with a one-line *why* (a spent session is answered this
  way; the code alone is also what a disabled account gets).
- Correct the doc comment on the `interactive` member. It now *is* produced from an error.

### 2. `useSessionExpiry.ts`

**a. One bounded renewal (US2, US3; FR-004).** A `useCallback` that calls
`auth.signinSilent({ silentRequestTimeoutInSeconds: auth.settings.silentRequestTimeoutInSeconds })`, with dependencies on the two stable
members, so its identity is stable. It is used at all four call sites: the registered renewer, the restart attempt, each ladder
attempt, and the expiry renewal (d). It gets one *why* comment: the library drops its own timeout when none is passed.

**b. The grant kind (US1; A4).** Derived where a failure is classified, from `auth.settings.scope`: session-bound unless it includes
`offline_access`.

**c. `beginReauthentication(cause)` (US1, US3; FR-001, FR-003, FR-006, FR-009).**

- Classify with the new function from §1 and log `renewal→<verdict>` with the cause, as today.
- **recoverable**: record whether the previous verdict was already recoverable **before** overwriting it. Set the verdict and the
  state as today, and call `setAttempt(1)` only if it was not already recoverable.
- **refused**: unchanged.
- **interactive**: set the verdict ref to `interactive`, which widens the ref's type from `Exclude<…, 'interactive'>` to the full union.
  Clear the `identityFailure` state, which stops the ladder and removes "Reconnecting". Then ask for sign-in: the existing tail of the
  cause-less branch (a fresh guard gives "Session expired", otherwise one `signinRedirect` with `returnTo`), factored into a local
  function that both branches call.
  - This must **not** pass through the cause-less branch's `renewalInFlight || verdict` early return. The restart attempt holds
    `renewalInFlight` for 250 ms after a `null`, and the cause it is waiting for is this one.
  - Once the verdict is `interactive`, the cause-less branch returns early as it does for the other verdicts, so the settling fallback
    and a later expiry cannot redirect a second time. `redirectStarted` already blocks a second redirect after the first.
- The cause-less branch is otherwise **unchanged**. In particular it still redirects a wall (A6, follow-up F4).

**d. Expiry renews instead of redirecting (US2; FR-005).** The `addAccessTokenExpired` subscription stops calling
`beginReauthentication()`. It calls a renewal step that:

- returns if a redirect has started, a verdict stands, or one of the hook's own renewals is in flight;
- otherwise marks a renewal in flight and runs the bounded renewal (a);
- on a user, clears the in-flight mark;
- on `null`, waits `CAUSE_SETTLING_MS` for the cause to be classified by the `auth.error` effect, then clears the mark and calls the
  cause-less `beginReauthentication()`, which by then finds the verdict and stands down. This is the restart attempt's existing shape.

The engineer may have the restart attempt and this step share one function. If so, the restart attempt's behaviour must stay
identical: its `restart→silent` log line, its `silentAttempted` once-only rule, and its conditions. Its existing tests are the guard.

**e. The ladder (US3; FR-007).** The effect uses the bounded renewal (a), and its dependencies become
`[identityFailure, attempt, <the bounded renewal>]`. Its body, its `.catch`, `retryNow` and the schedule constants are unchanged. The
re-classification in the `auth.error` effect is what still moves the verdict. With (c) it no longer moves the attempt number.

**f. The renewer and the restart attempt** change only to use (a).

### Why each case now lands where it should

| Situation | Today | After |
|---|---|---|
| Non-wall, automatic renewal answered `Token is not active` (about 59 min with today's realm) | "No longer authorized", and again after every reload | One sign-in redirect with `returnTo`; "Session expired" if the guard is fresh |
| Non-wall on "Reconnecting", provider returns and refuses the stale grant (`Token is not active`) | "No longer authorized" | The ladder stops; one sign-in redirect |
| Non-wall, `User disabled` | "No longer authorized", no redirect | **unchanged** |
| Non-wall, `Session not active` | "No longer authorized" | **unchanged** (A3) |
| Wall, any `invalid_grant` | "No longer authorized" | **unchanged** |
| Provider unreachable, ladder | 2 s flat; two attempts in flight if failing is slow | 2, 4, 8, 16, 30 s (±30 %); one in flight |
| A hook renewal meets a hung provider | Hangs forever; the ladder accidentally re-arms by forking | Aborted at the configured timeout (10 s), then classified *recoverable* |
| Token expires during a hung automatic renewal (wall or not) | `signinRedirect`: an error page or a login form on the wall | One bounded renewal; on timeout *recoverable*, and the wall stays mounted |
| Token expires during a slow renewal that is then granted | `signinRedirect` at expiry | No redirect; the wall keeps its mount |
| Token expires after a verdict (recoverable or refused) | Nothing (the verdict guard) | Nothing (**unchanged**) |
| Stale stored grant, slow first render: expiry before the restart attempt | Cause-less redirect (premise 3d(2)) | A renewal; the outcome is classified |
| Gateway 401, renewal granted, retry still 401 | Cause-less redirect, wall included | **unchanged** (A6, F4) |

### Alternatives rejected

- **All `invalid_grant` on the non-wall client to *interactive*** (the issue's suggestion). It would send a disabled account's screen
  to the login form and break `e2e/kiosk-identity-refused.spec.ts`, so it reverses spec 051 US2 (spec premise 1h).
- **Parse the refresh token's expiry instead of reading the description.** The token is opaque by contract, so this swaps a provider
  string for a provider implementation detail and adds clock skew to the mix (A1).
- **Wall mode never redirects on any cause-less path.** It would close the gateway's path (premise 3d(3)) as well, but it decides
  what an unattended wall shows instead, and that is the wall's posture (A6). It is not needed for any confirmed defect, so it is filed
  as F4.
- **Track the library's automatic renewal** (on `accessTokenExpiring`, cleared on `userLoaded` or `silentRenewError`). That renewal has
  no timeout (premise 3c), so the mark could stay set forever, and expiry would then wait on a request that never ends. A bounded
  renewal of the hook's own gives an answer either way.
- **A module constant for the timeout** (10 s). It would duplicate the library's default, and the tests could not shorten it. The
  provider's configured value is the right bound. The cost is the harness completion below.
- **The reducer state machine.** None of the three defects needs it. Each fix is a few lines in the existing shape.
- **Remove the `.catch` branches the real binding never reaches.** That is a refactor. It is kept out of a behaviour change (F6).

## Tests

**Phase-4a colour: red.** R1 to R9 must be observed failing on `71118f14` for the reason stated, and the output quoted verbatim in the
PR. An R-test that arrives green is a phase-4 failure: stop and report, and do not adjust it. G1 to G4 and every existing
`apps/kiosk-web` test are guards, green before and after.

### Harness completion in existing files (test-writer, before the new file; declared in the PR)

The hook will read `auth.settings` (§2a, §2b). The hand-built `useAuth` doubles in `apps/kiosk-web/src/App.test.tsx`,
`apps/kiosk-web/src/App.boundary.test.tsx` and `apps/kiosk-web/src/app/useSessionExpiry.test.ts` lack it, where the real context
always has it. Each double gains `settings: { scope: 'openid', silentRequestTimeoutInSeconds: 10 }`, which is the non-wall
configuration. **No assertion changes.** The three files must be green before and after this edit on unfixed code (characterisation),
and this is declared in the PR so that it is not read as adjusting tests to pass. The engineer never touches these files.

### New file: `apps/kiosk-web/src/App.sessionExpiry.test.tsx`

**It must not mock `react-oidc-context` or `oidc-client-ts`, and it must not build an `AuthContextProps` by hand.** Spec 514's
`apps/management-web/src/App.renewalKeepsConsole.test.tsx` (in its worktree) is the model.

- **Inject a real `UserManager` into the real `App`.** `vi.mock('./app/auth', () => hoisted)`, where `hoisted.oidcConfig` is a mutable
  object and each test sets `oidcConfig.userManager` before rendering. `App` spreads it into `AuthProvider`. Settings: authority
  `https://keycloak.test/realms/smart-sentinel-eye`, an explicit `metadata` (`issuer`, `authorization_endpoint`, `token_endpoint`) so no
  discovery request is made, `redirect_uri`,
  `userStore: new WebStorageStateStore({ store: window.localStorage })`, `automaticSilentRenew` per test, and
  **`silentRequestTimeoutInSeconds: 2`** so the timeout cases take seconds.
  - **Restart cases (R2, R7, R8, R9) use `automaticSilentRenew: false`.** With it on, the constructor loads the stale grant and arms the
    one-second expired timer when the test builds the manager, not when the provider initialises. A slow first render then lets expiry
    beat the restart attempt: the race the premise probe hit (spec premise 3d(2)). That race belongs to adversarial probe 2, not to
    these tests. In production both happen within milliseconds of the first render.
  - Two configurations:
    - non-wall: `client_id: 'kiosk-web'`, `scope: 'openid'`;
    - wall: `client_id: 'kiosk-wall'`, `scope: 'openid offline_access'`.
- **Seed the grant** with `manager.storeUser(new User({ access_token, refresh_token: 'REFRESH', token_type: 'Bearer', scope, profile:
  { sub, iss, aud, exp, iat }, expires_at }))`, and set `sse.auth.wasAuthenticated` in `localStorage` for a screen that has signed in
  before. `expires_at`: now + 61 puts the automatic renewal about 1 s out. Now + 3 puts the renewal about 1 s out and expiry about 4 s
  out. A past value is the restart case.
- **Replace the router with a stand-in wall.** `vi.mock('./app/router', …)` exports a memory router whose only route renders a
  `WallStandIn` that counts mounts and unmounts in hoisted counters (spec 514's stream stand-in). The property under test is the auth
  gate and the hook, not the pages. Set `window.history.replaceState({}, '', '/layouts/7')` before rendering, so that `returnTo` has a
  value to check.
- **Route `fetch` by URL** with `vi.stubGlobal`. Token-endpoint answers are set per test: a JSON 400 body, a `TypeError('Failed to
  fetch')`, a delayed rejection, a held promise, or a **hang that honours `init.signal`** (rejecting with
  `new DOMException('aborted', 'AbortError')` on abort, and counting aborts). Keep a list of every pending token request.
- **Spy the redirect**: `vi.spyOn(manager, 'signinRedirect').mockResolvedValue()`. The provider's wrapper looks the method up on each
  call.
- **Pin the jitter** where the ladder's timing is asserted: `vi.spyOn(Math, 'random').mockReturnValue(0.5)`.
- **Silence** `console.info` (the resilience log).
- **Clean up** in `afterEach`, in this order:
  1. Reject every token request still pending. Otherwise a hung request on unfixed code leaks into the next test through the gateway's
     single-flight `renewalInFlight`.
  2. `manager.stopSilentRenew()`, then `await manager.events.unload()`.
  3. `cleanup()`, clear both storages, `vi.unstubAllGlobals()`, `vi.restoreAllMocks()`.
- **Settle on conditions (ADR-0150)**: the token request count, the library's events through test-owned listeners (`addSilentRenewError`,
  `addAccessTokenExpired`, `addUserLoaded`, subscribed after render, as spec 514's `nextAccessTokenExpired` is), the abort count, and
  DOM text. No fixed sleeps and no yield counts. Every `waitFor` on a timer-driven event carries an explicit bound. Per-test timeouts
  are set where the ladder runs.

| ID | Story | Test name | Setup → action → assertion | Colour on `71118f14` |
|---|---|---|---|---|
| **R1** | US1 | `A non-wall screen whose session ran out is sent to sign in, not told it is no longer authorized` | Non-wall; `expires_at` now + 61; `automaticSilentRenew: true`; token → 400 `invalid_grant` / `Token is not active`. Settle on the `silentRenewError` listener, then on `signinRedirect` having been called. Assert: called **once**, with `{ state: { returnTo: '/layouts/7' } }`; `identity-not-authorized` absent. | **Red**: the not-authorized screen; `signinRedirect` never called. |
| **R2** | US1 | `A non-wall screen that outlived an outage longer than its session is sent to sign in once the provider answers` | Non-wall restart (past `expires_at`, marker set). Token → `TypeError` until switched. Settle on `identity-reconnecting`. Switch the answer to `Token is not active`. Settle on `signinRedirect` having been called. Assert: once; `identity-reconnecting` gone; `identity-not-authorized` absent. | **Red**: the not-authorized screen. |
| **R3** | US1 | `A non-wall screen whose session ran out while a sign-in is fresh shows Session expired instead of redirecting again` | As R1, with `sse.auth.redirectGuard` set to now in `sessionStorage`. Assert: the *Session expired* heading; `signinRedirect` never called; `identity-not-authorized` absent. | **Red**: the not-authorized screen. |
| **G1** | US1 | `A non-wall screen whose account is disabled is still told it is no longer authorized, and is not redirected` | As R1 with `User disabled`. Assert: `identity-not-authorized`; no redirect. | Green before and after. |
| **G2** | US1 | `A wall display whose grant ran out is still told it is no longer authorized, and is not redirected` | Wall config; `Token is not active`. Assert as G1. | Green before and after. |
| **G3** | US1 | `A non-wall screen whose sessions were signed out is still told it is no longer authorized` | Non-wall; `Session not active`. Assert as G1. This characterises A3. | Green before and after. |
| **R4** | US2 | `A screen whose token expires while the provider hangs is not redirected and keeps its wall` (`it.each` over the wall and the non-wall configuration) | `expires_at` now + 3; automatic renewal on; every token request hangs, honouring the signal. Settle on `accessTokenExpired`, then on **either** `signinRedirect` having been called **or** a second token request (the expiry renewal's). That condition holds before and after the fix, so the red reports the redirect and not a timeout. Assert: no redirect. Then settle on at least one aborted token request (the expiry renewal's, 2 s later). Assert: still no redirect; the stand-in mounted once and never unmounted; `identity-not-authorized` absent. | **Red**: `signinRedirect` called at expiry with `{ state: { returnTo: '/layouts/7' } }`. |
| **R5** | US2 | `A screen whose token expires during a slow renewal that is then granted keeps its wall` | Wall; `expires_at` now + 3; hold every token answer. Settle on `accessTokenExpired`, then on the same either-or as R4. Assert: no redirect. Release every held answer, and every later one, as a grant (`{ access_token: 'NEW', token_type: 'Bearer', expires_in: 3600, refresh_token: 'REFRESH-2' }`). Settle on `userLoaded`. Assert: no redirect; the stand-in mounted once and never unmounted. | **Red**: `signinRedirect` at expiry. |
| **R6** | US2 | `A renewal started by a refused request ends within the provider's timeout when the provider hangs` | Non-wall, valid token, `automaticSilentRenew: false`; every token request hangs. Keep the promise of `renewSession()` from `@smart-sentinel-eye/shared/api/gateway`. Assert: it resolves `undefined` within a 6 s `waitFor` bound, and one token request was aborted. In a `finally`, reject the pending token requests and await the kept promise. On unfixed code this is what stops the gateway's single-flight renewal leaking into the next test. | **Red**: never settles. |
| **G4** | US2 | `A screen whose token expires after its renewal failed for an outage keeps trying and is not redirected` | Wall; `expires_at` now + 3; every token request → `TypeError`. Settle on `accessTokenExpired`. Assert: no redirect; the stand-in still mounted. | Green before and after (the verdict guard). |
| **R7** | US3 | `The wait between attempts doubles while the provider stays away` | Non-wall restart; token → `TypeError`; jitter pinned. Record request times. Settle (15 s bound) on `identity-reconnecting-attempt` reading `Attempt 3`. Assert: at that moment the gap between the two most recent token requests, the first and second ladder attempts, is at least 3500 ms. It is 4000 ms with jitter pinned, and 2000 ms today. | **Red**: `Attempt 3` never appears. The counter goes back to 1 after every failure, so it never passes 2. |
| **R8** | US3 | `A slow provider never has two attempts from one screen in flight` | Non-wall restart; jitter pinned, so the first wait is exactly 2 s; every token request rejects with `TypeError` after 2.5 s; count the maximum in flight. Settle on two completed token requests: the restart attempt's, then the first ladder attempt's. Assert: the maximum in flight is 1. | **Red**: 2. The ladder re-arms its timer for the same attempt on `NAVIGATOR_INIT`, and the duplicate starts 2 s into a 2.5 s request; the premise probe measured 2 at 3 s. |
| **R9** | US3 | `An attempt the provider never answers is abandoned at the timeout and the ladder carries on` | Non-wall restart; every token request hangs, honouring the signal. Settle on at least two aborted requests, the restart attempt's and then the first ladder attempt's. Assert: `identity-reconnecting` shown; no redirect. | **Red**: nothing is ever aborted. |

Every test name is a sentence (ADR-0053). The IDs are for this table and the PR, not for the source.

### Adversarial pass (test-adversary), new file `apps/kiosk-web/src/App.sessionExpiry.adversarial.test.tsx`

Same harness, own file. Each probe is written to expose a problem:

1. **Expiry and the gateway renewer at once.** A 401's renewal is in flight when the token expires: exactly one token request from
   the two, and no redirect.
2. **A restart whose stored grant is stale, with a slow first render** (the race in spec premise 3d(2)): no redirect before the
   classified outcome, and for `Token is not active` on a non-wall screen exactly one redirect.
3. **Interactive after recoverable stops the ladder.** After R2's redirect, no further token request is made over one full ladder
   interval. Settle on the redirect, then on a deadline derived from the pinned schedule, citing ADR-0150's rule for an asserted
   absence.
4. **`retryNow` at the ceiling** restarts from the first wait and does not fork (spec 051 FR-013, under the real binding).
5. **A refused verdict is never overwritten by a later recoverable one** from the gateway renewer (spec 051 FR-014). This is
   pre-existing. A red here is reported as a follow-up, not added to this slice's brief.

A probe that exposes a defect **in this slice's rules** (FR-001 to FR-009) becomes a red test for the engineer. A probe that exposes
something outside them is reported, filed as a follow-up, and left out of the commit or marked `it.skip` with the issue number, as
the lead decides.

### Not added, deliberately

- **No Playwright spec.** The defects live in the chain between the hook, the binding and the library, and the real-library Vitest
  tests drive that chain in seconds. An e2e would stub the token endpoint in any case: the realm's 1800 s idle window cannot be
  reached in CI, and a hung provider is a route that never fulfils. Its red would also need the full-stack job. Phase 5 runs the spec's
  procedure on the stack instead. The existing kiosk e2e suites (`kiosk-identity-refused`, `-recovery`, `-herd`, `kiosk-comes-back`,
  `wall-*`) are unmodified guards. `kiosk-identity-herd.spec.ts`'s comment that 90 s reaches "the ceiling" becomes true.
- **No `tests/Integration.Tests` class**, so there is no shard line.
- **No realm or provider-contract test.** The realm is #3391. A guard that `Token is not active` is still what the running provider
  sends is follow-up F5.
- **No change to `identityFailure.test.ts`.** The classifier it tests is unchanged. The new function's cases are covered through R1 to
  R3 and G1 to G3, which drive the real error shapes.

## Runs

The worktree has `node_modules` (`pnpm install --frozen-lockfile` was run at the root during phase 1).

- New file: `pnpm --filter @smart-sentinel-eye/kiosk-web exec vitest run src/App.sessionExpiry.test.tsx`
- Whole app: `pnpm --filter @smart-sentinel-eye/kiosk-web test`
- Static: `pnpm --filter @smart-sentinel-eye/kiosk-web lint`, then `… typecheck`, then `pnpm format:check`.

## Verification (phase 5)

The spec's *Independent end-to-end test procedure*, on the dev stack, as an ad-hoc Playwright script (not committed), written up on
the PR with before and after observations where practical. No latency figure: no §IV leg changes.

## Phase 6 reviewers

- `frontend-reviewer`: the hook's control flow (the interactive branch bypassing the in-flight early return, the transition-only
  reset, the ladder's dependencies, the expiry renewal), the harness, and the harness completion.
- `security-reviewer`:
  - no credential prompt can now reach a wall, or a disabled account's screen;
  - the description match fails toward today's behaviour (A1);
  - `Session not active` is unchanged (A3);
  - the gateway's cause-less wall path is unchanged and filed (A6, F4);
  - no lifetime, scope, client or `oidcConfig` changed, and nothing under `apps/shared`.

## Follow-ups (for the orchestrator to file; not part of this slice)

- **F1** (comment on #3391): the kiosk is affected exactly like the console. `kiosk-web`'s refresh token dies at 1800 s and its first
  automatic renewal runs at 3540 s, so every non-wall screen loses its session at about 59 minutes. Today it bricks; after this slice it
  asks for sign-in hourly. Walls are unaffected (offline grant).
- **F2** (human; upstream): `oidc-client-ts` 3.5.0's `signinSilent()` called without arguments has no timeout on the refresh-token path.
  `_useRefreshToken` spreads `timeoutInSeconds: undefined` over its own default. That makes the library's automatic renewal unbounded.
  It also bears on #3396's premise: on the refresh-token path a renewal does not time out and retry every 5 s, it hangs once,
  indefinitely.
- **F3** (human): should a non-wall screen whose sessions an administrator signed out (`invalid_grant` / `Session not active`) ask for
  sign-in rather than say "no longer authorized"? It is unchanged here (A3).
- **F4** (human, the wall's posture): the gateway's 401 path still redirects a wall when a renewal succeeds but the retried request is
  refused, or when the renewal returns a user with no access token (spec premise 3d(3)). Decide what a wall shows there instead; the
  existing "Session expired" screen is the obvious candidate.
- **F5**: a provider-contract guard that reads `Token is not active` (and `User disabled`) from the running provider, so that a Keycloak
  upgrade cannot silently reword them (A1). It is natural to land it with #3391's guard on effective lifetimes.
- **F6** (refactor): remove the `.catch` branches of the renewer, the restart attempt and the ladder that the real binding never
  reaches, and move `useSessionExpiry.test.ts` off its rejecting double.
- **F7** (human; constitution): §Availability says a session-bound screen drops out "about twice a day". With today's realm it is hourly
  (premise 1e). Correcting the record is a constitution amendment the lane may not make.

## Complexity Tracking

None.
