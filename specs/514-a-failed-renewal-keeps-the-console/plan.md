# Implementation Plan: A failed renewal keeps the console

**Branch**: `fix/3303-console-silent-renew-failure` | **Date**: 2026-12-13 | **Spec**: [spec.md](./spec.md) | **Issue**: #3303

## Summary

`AuthGate` in `apps/management-web/src/App.tsx` replaces the whole console whenever the OIDC provider reports an error or is busy,
even while the operator still holds a valid token. Both states are raised by token *renewal*: a refused automatic renewal sets
`error`, and a renewal started by the gateway's 401 path sets `isLoading`. Neither clears `isAuthenticated`. The fix gives the
console the rule the kiosk already has (spec 439, spec 051): **those two screens are shown only when there is no authenticated
operator.** Expiry keeps reaching "Session expired" through the gateway's 401 path, unchanged. Two conditions change; nothing else.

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
| §Security ("token-bound, short-lived credentials") | **No lifetime changes.** No realm, client, scope or `oidcConfig` change. The visible change (an unattended console keeps already-loaded data on screen past expiry until its next request) is recorded in spec §Edge Cases and goes to `security-reviewer` at phase 6. |
| §Testing: new behaviour starts red | R1 and R2 are red on `0ebe82ef`; G1, G2 and the existing suites are guards, green before and after. |
| ADR-0144 (lane may not choose policy, write an ADR, or weaken a gate) | The realm lifetime is split to a human. No ADR, no constitution edit, no test relaxed. |
| CLAUDE.md comments rule | Each changed condition gets at most a one-line *why*. No spec or issue numbers in source. |

## Bounded context and layers

None. `AuthGate` is presentation wiring in one app. No entities, value objects, invariants, domain or integration events, messaging,
persistence, migration or contract. The boundary rule that matters here is the app's: `apps/management-web` changes, and
`apps/shared` (the gateway client) and `apps/kiosk-web` do not.

## Design

### The gate after the change (`apps/management-web/src/App.tsx`, `AuthGate`)

Order of checks, with the two changed conditions marked:

1. `sessionExpired` → "Session expired" (unchanged; set by the gateway's `onSessionExpired`).
2. `auth.isLoading && !auth.isAuthenticated` → "Signing in…" (**changed**: was `auth.isLoading`).
3. `auth.error !== undefined && !auth.isAuthenticated` → "Sign-in failed" with *Try again* (**changed**: was
   `auth.error !== undefined`).
4. `!auth.isAuthenticated` → the sign-in landing (unchanged).
5. Otherwise `<RoutedApp />` (unchanged).

One shared *why* comment above checks 2 and 3, one or two lines, in the spirit of the kiosk's at `apps/kiosk-web/src/App.tsx:51-53`:
a renewal's progress or failure leaves a signed-in console mounted, and expiry is reached through the gateway's 401 path. No spec or
issue number in the comment.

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

The "Session expired" screen still unmounts the console. By then no request can succeed, so there is nothing left for an editor
to save, and its *Sign in* already returns to the page.

### Alternatives rejected

- **Escalate on `accessTokenExpired`** (spec 011's plan, never built for the console). After sleep or a suspended tab, both
  `oidc-client-ts` timers fire on their next tick, so this would end sessions that the renewal starting at the same instant is about
  to save. The 401 path renews first and escalates only on a real refusal. (Spec assumption A2.)
- **Gate on `auth.error.source === 'renewSilent'`.** This is narrower than the rule and misses the error a refused *401-started*
  renewal raises (`source: 'signinSilent'`) as well as the loading case. The kiosk keys on `isAuthenticated`; mirror that.
- **Gate on `auth.user?.expired`.** It is a getter read only at render, and nothing re-renders at expiry, so it would act at some
  unrelated later render.
- **Fixing the realm in this slice.** It is a security-policy decision with two knobs and no deciding record (spec §Out of scope).
- **Giving *Try again* a `returnTo`.** After the change that screen is reached only without a session, which here means a failed
  first sign-in on `/`. It is not needed.

## Tests

**Phase-4a colour: red.** R1 and R2 must be observed failing on unfixed code, and the output quoted verbatim in the PR. G1 and G2
must be green before and after. If R1 or R2 arrives green, that is a phase-4 failure: stop and report.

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

**Existing tests: guards, unmodified.** `App.test.tsx`, `App.affordance.test.tsx` (whose *Try again* case is error with no session,
which must still show "Sign-in failed"), `app/staleBearerRetry.test.tsx` and `app/subjectChangeResetsCache.test.tsx`, plus the whole
`apps/management-web` suite.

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

### Not added, deliberately

- **No Playwright spec.** The real-library Vitest test already exercises the provider and library chain the issue depends on, in
  seconds. A committed e2e would need the full-stack job to observe its red, and its token-endpoint answer would be stubbed in either
  case. Phase 5 runs the spec's end-to-end procedure on the stack instead.
- **No realm test.** The realm is not changed here. The guard belongs with the human's realm decision (spec §Out of scope).
- **No `tests/Integration.Tests` class**, so there is no `ci-shards/shard-N.filter` line.

## Runs

The worktree has no `node_modules`. Start with `pnpm install --frozen-lockfile` at the repository root.

- Red and green: `pnpm --filter @smart-sentinel-eye/management-web exec vitest run src/App.renewalKeepsConsole.test.tsx`
- Whole app: `pnpm --filter @smart-sentinel-eye/management-web test`
- Static: `pnpm --filter @smart-sentinel-eye/management-web lint`, then `… typecheck`, then `pnpm format:check`.

## Verification (phase 5)

The spec's *Independent end-to-end test procedure*, on the dev stack, as an ad-hoc Playwright script (not committed). It is
written up on the PR with the observed screens before and after the change. The console is not on a §IV leg, so no latency is
cited.

## Phase 6 reviewers

`frontend-reviewer` covers the gate and the test harness. `security-reviewer` covers the change in what an unattended console shows
after expiry (spec §Edge Cases) and confirms that no lifetime, scope or client changed.

## Complexity Tracking

None.
