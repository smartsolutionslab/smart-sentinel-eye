# Implementation Plan: A spent session is not a revoked screen, the retry ladder backs off, and expiry never sends a screen away

**Branch**: `fix/3304-kiosk-session-expiry` | **Date**: 2026-12-13, revision 2 2026-12-14 | **Spec**: [spec.md](./spec.md) | **Issue**: #3304

**Revision 2** settles the adversarial pass's findings (spec §Revision 2). §3 is new: the timeout and retry settings in `auth.ts`.
§2c gains FR-010. §Tests gains the harness corrections, R10 and the R8 note. The follow-ups gain F8 to F12.

**Revision 3** (spec §Revision 3). The fix at `ac9fd6fb` let a ladder attempt overlap the expiry renewal. §2g is new: the hook's
renewals are single-flight (FR-012). §Tests gains R11 and names the failing adversarial case as revision 3's red. §Runs corrects the
formatting command.

**Revision 4** (spec §Revision 4) follows the phase-6 review of `2d86eb9f`.
- §2c and §2e: a refusal is final for the page (FR-010, strengthened; spec 051 FR-014).
- §2h is new: `describeCause` reads the code through `innerError` (FR-009).
- §1: the code and description readers become one walk.
- §3: the comment names the derived silent timeout and the code-exchange bound.
- §Tests gains R12 to R16, G5 and the classifier's unit cases.
- §Follow-ups gains F13 to F15, and extends F4, F6, F8 and F10. F9 moves into scope.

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
4. **Revision 2, the provider's timeout.** Discovery is bounded too: `requestTimeoutInSeconds: 10` in `oidcConfig`, from which the
   library derives the silent timeout the hook passes. A library renewal that times out is handed to the hook's ladder on its first
   timeout (`maxSilentRenewTimeoutRetries: 0`), instead of being retried by the library every 5 s. An interactive answer never
   replaces a standing refusal.
5. **Revision 4, a refusal is final.** Once refused, the screen ignores every later answer: recoverable, interactive, or a ladder
   attempt's grant. Each is logged as today, and changes nothing. The logged cause is the OAuth code, read through the binding's
   wrapping.

Production change: three files in `apps/kiosk-web/src/app/`: `useSessionExpiry.ts`, `identityFailure.ts`, and two settings in
`auth.ts`. No change to `App.tsx`, the screens, `apps/shared`, the console or the realm, and no client, scope, lifetime or storage
change in `oidcConfig`.

## Technical Context

**Language/Version**: TypeScript, React 19.3.1. **Auth**: `react-oidc-context` 3.3.1 over `oidc-client-ts` 3.5.0 (ADR-0080 as amended
by ADR-0131). **Testing**: Vitest 5.1.0 with jsdom, `@testing-library/react` 16.3.3; `asyncUtilTimeout` is 10 s workspace-wide
(`apps/kiosk-web/src/test/setup.ts`). **Target**: `apps/kiosk-web` only. **Performance goals**: none; no hot path. **Constraints**:
§IV, no leg changes (spec header). **Scale**: three production files.

## Constitution Check

| Gate | Result |
|---|---|
| §I to §III (DDD, value objects, no cross-context references) | N/A. Frontend only; no domain, contract or context boundary. |
| §IV latency budget | No leg changes. Availability gains: a wall is no longer unmounted by a mid-renewal expiry redirect. |
| §Availability (a wall comes up and stays up unattended) | Moves it forward: US2 removes a path that took a wall out of the application. **The record is wrong for non-wall screens** (spec premise 1e). §Availability says a session-bound screen "drops out about twice a day". With today's realm it drops out hourly, and today it does not come back. The lane may not amend the constitution, so this goes to a human (follow-up F7). |
| §Security ("token-bound, short-lived credentials") | No lifetime, scope, client or grant changes. `oidcConfig` gains a request timeout and a retry hand-off (§3), nothing else. No new credential prompt on a wall: a wall's classification is unchanged (FR-002), and US2 removes an automatic redirect. A non-wall screen whose session ended now reaches the sign-in form it was always meant to reach (ADR-0133, spec 011 FR-013). A **disabled** account is shut out while Keycloak still reads the account (G1). Past its refresh token, it is answered like any spent session and reaches the form, where Keycloak refuses it (spec A7, measured). No kiosk-side discriminator exists, and the remedy is the realm's (F8, human). A revoked client is unaffected (spec premise 1j). `security-reviewer` reviews this at phase 6. |
| §Testing: new behaviour starts red | R1 to R10 and the adversarial file's in-slice reds are red on unfixed production code (`71118f14`; after the 2026-12-14 rebase `7e4e93ad`, with the same production code), each for the stated reason. G1 to G4, the adversarial guards and every existing test are guards. *(Revision 4)* R12 to R16 are red at `2d86eb9f`. G5 and the classifier's unit cases are characterisation, observed green at `2d86eb9f`, and they guard the one-walk refactor and the comments. |
| ADR-0144 (no ADR, no constitution edit, no weakened gate, no policy chosen) | None written. The realm is #3391 (human). These are follow-ups for a human: `Session not active` (A3), the gateway's cause-less wall path (A6), and a disabled operator past the refresh token (A7, F8). The retry hand-off is ADR-0133's ladder, not #3396's console policy (spec A8). The two harness corrections are declared harness changes, with no assertion edited (spec premise 4c). *(Revision 4)* "Refused is final" is spec 051 FR-014, already decided, so it is not a policy choice. Refresh-token rotation (F15) goes to a human. |
| CLAUDE.md comments rule | One- or two-line *why* comments only. The `interactive` doc comment in `identityFailure.ts`, which states spec 051's mistaken premise, is corrected because its lines are touched. No spec or issue numbers in source. |
| ADR-0141 `Option<T>` | Frontend; not applicable. |

## Bounded context and layers

None. This is presentation-side session handling in one app. There are no entities, value objects, events, messaging, persistence or
contracts. The boundary that matters is the app's: `apps/kiosk-web/src/app/useSessionExpiry.ts`,
`apps/kiosk-web/src/app/identityFailure.ts` and `apps/kiosk-web/src/app/auth.ts` change, and nothing else in production does.

## Design

### Facts the design rests on (spec premises)

- The wrapped `auth.signinSilent` never rejects. It resolves `null` and puts the failure on `auth.error`, normalised, with the
  original under `innerError` (4a). `codeOf` already unwraps `innerError`.
- `auth.signinSilent` and `auth.settings` are stable for the provider's lifetime. The context value is not (2b).
- A refresh-token renewal called without `silentRequestTimeoutInSeconds` has no timeout at all (3c). Passed explicitly, it aborts,
  resolves `null`, and sets `auth.error` to an `ErrorTimeout`, which `classifyIdentityFailure` already calls recoverable.
- Spent session: `invalid_grant` / `Token is not active`. Disabled account: `invalid_grant` / `User disabled`. Administrator sign-out:
  `invalid_grant` / `Session not active`. An offline grant outlives both SSO limits (1a, 1b, 1g).
- *(revision 2)* Those descriptions differ only while the refresh token is alive. Past its expiry, every account state gets
  `Token is not active`. A revoked client gets `invalid_client` either way (1i, 1j).
- *(revision 2)* A page's first renewal fetches discovery, bounded only by `requestTimeoutInSeconds`. The library derives the silent
  timeout from it when that is unset. Its automatic renewal retries a timeout every 5 s unless `maxSilentRenewTimeoutRetries` is set
  (3e, 3f).
- *(revision 4)* The library's renewal failure reaches the hook twice: raw on the renew-error event, and wrapped on `auth.error`
  (`handleSilentRenewError`). The hook's own renewals reach it once, wrapped. `ErrorResponse.form` holds the posted body, refresh
  token included (`oidc-client-ts.js:473`).
- *(revision 4)* `fetchWithTimeout` clears its timer once the headers arrive (`:704`), and the body is read with no signal (`:784`).
- *(revision 4)* `App.tsx` renders the not-authorized screen in place of the router, so a refused screen starts no request of its
  own. A later answer comes from a renewal already out at the refusal.

### 1. `identityFailure.ts`: one new, separate step (US1)

- `classifyIdentityFailure(cause)` is **unchanged**: same signature, same lists, same tests (FR-002).
- Add a reader for `error_description`, unwrapping `innerError` the way `codeOf` does.
- Add one exported function, named by the engineer, with this contract:
  `(cause: unknown, grant: <session-bound | outlives-session>) => IdentityFailureVerdict`. It returns `'interactive'` exactly when the
  grant is session-bound, the code is `invalid_grant` and the description is `Token is not active`. Otherwise it returns
  `classifyIdentityFailure(cause)`. The description is one named constant with a one-line *why* (a spent session is answered this
  way; the code alone is also what a disabled account gets).
- Correct the doc comment on the `interactive` member. It now *is* produced from an error.
- *(Revision 4, §2h)* Export the code reader, so that `describeCause` reads the code the way the classifier does. No second walk.
- *(Revision 4, review F7; refactor)* `codeOf` and `descriptionOf` become one walk over `innerError`, which reads a named string
  field. The two readers stay as thin names over it, and the unwrap's existing *why* comment stays on the walk. Behaviour is
  unchanged: `MAXIMUM_WRAPPING`, the empty-string rule, the non-string rule and the cycle bound all stay as they are. The guards are
  `identityFailure.test.ts` (with revision 4's classifier cases), R1 to R3, G1 to G3, R16, and the adversarial block *The
  session-ended answer is matched exactly*.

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
- **interactive, while the verdict is refused** (FR-010; revision 2): log it, and return. The refusal stands, with no redirect and no
  state change. This is one guard ahead of the interactive branch below, which is the adversary's `f01`.
- **Any classification while the verdict is refused** (FR-010; revision 4; replaces the guard above). After the log line, and ahead
  of both the interactive and the recoverable/refused branches: if `verdict.current` is `'refused'`, return. The line is logged as
  today, and nothing else happens: no verdict write, no `setIdentityFailure`, no `setAttempt`, no redirect. One guard replaces the
  interactive-only one, which it subsumes. The cause-less branch needs nothing new: it already returns on any verdict.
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

*(Revision 4; FR-010.)* The success branch logs `renewal→recovered` as today. Then, if `verdict.current` is `'refused'`, it returns
without clearing the verdict, the state or the attempt number. This is the only place in the hook that clears a verdict.
- An attempt can still be out when the refusal lands: the effect's cleanup clears the timer, not the request. Since FR-012 that
  attempt may be a renewal the ladder joined.
- The `null` branch is left alone. Its `setAttempt` cannot restart a ladder whose verdict is not `recoverable`.
- The `.catch` is left alone (F6).

The one-line *why* covers this guard and (c)'s: a refusal stands for the page's life, and only a reload asks again.

**f. The renewer and the restart attempt** change only to use (a).

**g. One renewal of the hook's own at a time (revision 3; FR-012).** The bounded renewal (a) becomes single-flight:
- It keeps the promise of the request it started. While that promise is unsettled, a further call returns the same promise
  instead of calling `signinSilent` again.
- It clears the promise when it settles. The clearing is chained onto the promise **before** the promise is handed out, so every
  caller's continuation runs after it, and a follow-up renewal (the ladder's next attempt) starts fresh.
- It stays a stable `useCallback` on the two stable members. The promise lives in a ref.
- The call sites do not change. Each keeps its own continuation, which already does the right thing with a shared answer:
  - the ladder advances on `null`, and recovers on a user;
  - the expiry renewal and the restart attempt settle and stand down, because a verdict now exists;
  - the gateway renewer returns the token.
- `renewalInFlight` keeps its own meaning, which is narrower: one of the hook's renewals is out **or** settling its cause, the
  250 ms window. FR-005's guard on it stays.
- The *why* comment, one line: a second request while one is out was the overlap that a timed-out library renewal's hand-off made
  possible.

It is about ten lines, in the function every call site already uses.

**h. `describeCause` names the code (revision 4; FR-009).**
- It returns the code from the classifier's reader (§1), which unwraps `innerError`. If there is no code, it returns the outermost
  error's `name`, as today, so `TypeError` and `ErrorTimeout` are unchanged. A non-object is still `String(cause)`.
- It never serialises the object. One line of *why* (review S6): this is the only place a cause becomes text, and the library's
  error keeps the posted form, refresh token included.
- When the doc comment's lines are touched, it drops its spec references (CLAUDE.md comments rule).
- **Restore the cause-less guard's why** (review F7). One line above `if (renewalInFlight.current || verdict.current !==
  undefined)`: a caller with no cause must not pre-empt one on its way. Revision 3's edit lost the seven-line original.

### 3. `auth.ts`: the provider's timeout, once, and one retry ladder (revision 2; FR-004, FR-011)

Two settings join `oidcConfig`. Nothing else in it changes.

- **`requestTimeoutInSeconds: 10`.** It bounds discovery (`oidc-client-ts.js:878`), and with it the code exchange after a sign-in
  redirect. `silentRequestTimeoutInSeconds` stays **unset**, so the library derives it from this value (`:2500`). That makes "discovery
  never outlasts the token request's bound" true by construction. The adversarial run showed that a request timeout longer than the
  silent one leaves every discovery probe red. The *why* comment, one line: discovery is otherwise unbounded, and the silent timeout
  is derived from this.
- **`maxSilentRenewTimeoutRetries: 0`.** The library's automatic renewal raises its first `ErrorTimeout` as `silentRenewError`
  instead of retrying every 5 s (`:2857-2872`). The hook already classifies that cause *recoverable* and starts the ladder, so one
  ladder, with ADR-0133's backoff and jitter, owns every retry. The *why* comment, one line: the hook's ladder retries with backoff;
  the library's own retry is a flat 5 s.

*(Revision 4, review F6.)* The comment on `requestTimeoutInSeconds` says what it actually bounds:
- discovery;
- the code exchange after a sign-in redirect (`oidc-client-ts.js:1195`);
- through the derived `silentRequestTimeoutInSeconds`, every renewal the hook starts.

It is still one or two lines. The guards are `auth.test.ts`, `authBase.test.ts` and `wallMode.test.ts`, unmodified.

The value 10 equals the library's default silent timeout, so the bound the hook passes is unchanged. Only discovery and the code
exchange gain a bound they did not have. The tests that read `oidcConfig` (`auth.test.ts`, `authBase.test.ts`, `wallMode.test.ts` and
`App.test.tsx`) check its client, scopes, storage, renewal flag, redirect URI and callback. They are guards for this task, and two more
keys must leave them green and unmodified.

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
| *(rev. 2)* A screen restored from storage renews while discovery hangs | The discovery request never ends; "Signing in…" or the wall, indefinitely | Aborted at 10 s, then *recoverable* and the ladder |
| *(rev. 2)* The library's automatic renewal times out (discovery) | Unreachable today (nothing times out) | One `silentRenewError`, *recoverable*, the ladder; no 5 s loop |
| *(rev. 2)* Non-wall already refused, then a late `Token is not active` | "No longer authorized" (every `invalid_grant` is refused) | **unchanged**: still refused, no redirect (FR-010) |
| *(rev. 2)* Non-wall, disabled account, refresh token already expired | "No longer authorized" (as for every account) | Sign-in form; Keycloak refuses the account (A7) |
| *(rev. 3)* The ladder's wait ends while the expiry, restart or gateway renewal is out | (rev. 2) a second request; two in flight | No request; the attempt takes the in-flight renewal's answer |
| *(rev. 3)* A refused request needs a renewal while a ladder attempt is out | A second request beside the attempt | No request; the gateway gets the attempt's token, or none |
| *(rev. 4)* Non-wall refused (`User disabled`), then an outage, then `Token is not active` (PROBE-1) | At `2d86eb9f`: a sign-in redirect | Not authorized; both answers logged and ignored |
| *(rev. 4)* Wall refused (`invalid_client`), then an outage or a timeout (PROBE-2) | Wall mounted again; the ladder asks the revoked client once more and is refused again | Not authorized; no ladder, no request |
| *(rev. 4)* Wall refused while the library's renewal is out, which then fails | Wall mounted again (recoverable overwrote refused) | Not authorized |
| *(rev. 4)* A ladder attempt, its own or a joined one, granted after a refusal | Wall mounted again; the verdict cleared | Not authorized; `renewal→recovered` logged and ignored |
| *(rev. 4)* The cause logged for an answer reported through `auth.error` | `ErrorResponse` | The code: `invalid_grant`, `invalid_client`. A cause with no code keeps its name. |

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
  provider's configured value is the right bound. The cost is the harness completion below. *(Revision 2 configures that value,
  10 s, in `oidcConfig` (§3). It is still the provider's configuration, read through `auth.settings`, and the hook still holds no
  constant of its own.)*
- **The reducer state machine.** None of the three defects needs it. Each fix is a few lines in the existing shape.
- **Remove the `.catch` branches the real binding never reaches.** That is a refactor. It is kept out of a behaviour change (F6).
- *(rev. 2)* **A watchdog that races the renewal against a timer** (spec 514's console remedy). It ends the hook's wait, but the
  request stays out and the provider's navigator stays loading, so `App.tsx` stays on "Signing in…". All four discovery probes stayed
  red under it.
- *(rev. 2)* **Seed `metadata` in `oidcConfig`.** It skips discovery, and the probes passed. But it hard-codes the provider's
  endpoints into the kiosk, duplicating what discovery is for, and it would go stale silently if the realm's paths change.
- *(rev. 2)* **Set `silentRequestTimeoutInSeconds` explicitly beside `requestTimeoutInSeconds`.** Two numbers that must keep an order
  invite a later edit that breaks it. One number, with the library deriving the other, cannot.
- *(rev. 2)* **Leave the library's 5 s timeout retry** (`maxSilentRenewTimeoutRetries` unset). Bounding discovery would then start
  a flat, unjittered retry beside the ladder, which is the defect US3 removes (spec premise 3f). **A limit above 0** only delays the
  hand-off by 15 s per extra retry, and buys nothing the ladder does not already do.
- *(rev. 2)* **A further discriminator for a disabled account past its refresh token.** None exists on the client (spec 1i, A7).
  Parsing the refresh token cannot help either: the account's state is not in it.
- *(rev. 3)* **Ignore `silentRenewError` while one of the hook's renewals is out.** The same failure reaches the hook through
  `auth.error` (`react-oidc-context`'s `handleSilentRenewError`), so the verdict arrives anyway. The engineer tried it: the case
  stayed red and the `f01` guard broke. It also drops a cause (spec 051 FR-012).
- *(rev. 3)* **Have the ladder skip an attempt while a renewal is out, and re-arm.** The ladder advances only on its own attempt's
  answer. A skipped attempt needs a second way to advance, and without one the ladder stalls.
- *(rev. 3)* **Make single flight a ladder-only rule.** The gateway renewer can overlap a ladder attempt in the same way (R11). One
  rule in the one function all four call sites use is smaller than a guard at each site.
- *(rev. 3)* **Join the library's own automatic renewal too.** Its token request has no timeout (premise 3c), so joining it would
  hang the hook's renewals with it.
- *(rev. 3)* **Revert FR-011.** The case passed under it only through the 2 s gap before the library's 5 s retry.
- *(rev. 4)* **Keep the interactive-only guard, and remember that the screen was once refused.** It closes PROBE-1 but not
  PROBE-2: the wall would still be mounted again and still ask a revoked client. One guard on the standing verdict closes both.
- *(rev. 4)* **A new transition, `renewal→ignored`.** The resilience log's transition names are a contract (`resilienceLog.ts`,
  Playwright reads them), and the tests settle on `renewal→recoverable` after a refusal. Logging the answer as today keeps both.
  Revision 2's FR-010 set the precedent.
- *(rev. 4)* **Abort the ladder's in-flight attempt on a refusal.** The provider's `signinSilent` takes no cancel signal. Ignoring
  its answer gives the same result, in one line.
- *(rev. 4)* **Send no request from the gateway renewer once refused.** That would change spec 205's renewer contract, and neither
  probe needs it. On a refused screen the renewer runs only for a request that was already out (§Facts).
- *(rev. 4)* **Let a grant after the refusal through, because FR-014 says "without a successful sign-in".** A renewal's grant is
  not a sign-in, and it can answer a request sent before the provider refused the screen. The cost is an account re-enabled while a
  renewal is out: it waits for a reload (spec §Edge Cases).
- *(rev. 4)* **A second unwrap loop inside `describeCause`.** That is the duplication review F7 removes. It reuses the classifier's
  reader instead.

## Tests

**Phase-4a colour: red.** R1 to R10 must be observed failing on unfixed production code for the reason stated: `71118f14`, or on the
rebased branch `7e4e93ad`, whose production code is the same. The output is quoted verbatim in the PR. An R-test that arrives green
is a phase-4 failure: stop and report, and do not adjust it. G1 to G4, the adversarial file's guards and every existing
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
  discovery request is made, `redirect_uri`, *(revision 2: seeding `metadata` is what hid premise 3e from this file. The file keeps it,
  so that its cases stay about the token request, and the discovery cases run in the adversarial file's block configured as for
  production, §Revision 2 below.)*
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
- **Spy the redirect** with a promise that never settles:
  `vi.spyOn(manager, 'signinRedirect').mockImplementation(() => new Promise<void>(() => undefined))`. A real redirect never returns,
  because the page leaves. *(Revision 2: the frozen file has `mockResolvedValue()`, and T013 corrects it; spec premise 4c.)* The
  provider's wrapper looks the method up on each call.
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

### Revision 2: two harness corrections, one new red, and the adversarial file in the brief

**T013, harness corrections to `App.sessionExpiry.test.tsx` (test-writer; declared as harness changes; no assertion, name or setup
otherwise changes).**

1. **The settle helper also settles on "Session expired"**, the heading of `App.tsx:42`. Today it waits for a redirect or the
   not-authorized screen (`:183-184`), and R3's correct outcome is neither. Its name should say what it waits for (for example, *settle
   on an ending*). R1, R3 and G1 to G3 reach it through `startRefusedAutomaticRenewal`, and R2 calls it directly. On unfixed code each
   of them still settles on the not-authorized screen, so their reds and greens keep their reasons. Gate 6's "Session expired —
   signing in again…" is a paragraph, not a heading, so the settle cannot match it early.
2. **The redirect spy never resolves** (`:162`), as above. A spy that returns lets the navigator close, and "Reconnecting" then
   appears over a screen that would in reality have left. R2 asserts that "Reconnecting" is absent.

Expected after T013, on unfixed code: 10 red and 4 green, as the adversary's scratch copy showed. R2 is red on `signinRedirect`
called 0 times, and R3 on the missing *Session expired* heading. Every other test keeps its revision-1 reason. Expected under the
fix: 14 of 14.

**T014, R10 in `App.sessionExpiry.adversarial.test.tsx` (test-writer).** It goes into the block *A renewal that has to ask for
discovery first*, whose `asConfiguredForProduction` reads production's `oidcConfig` through `vi.importActual`.

- **Harness change, declared.** `asConfiguredForProduction` also reads
  `maxSilentRenewTimeoutRetries: production.maxSilentRenewTimeoutRetries`, beside the two timeouts it already reads. Without it, the
  file cannot see FR-011.
- **R10** (US2, US3): `A wall whose automatic renewal meets a hanging discovery hands the timeout to the ladder instead of retrying
  every five seconds`.
  - Setup: as configured for production, wall, `automaticSilentRenew: true`, `expiresInSeconds: 61`, so the library's renewal starts
    after about 1 s and expiry is a minute away. Discovery and token both hang, honouring the signal.
  - Settle, with a bound of the provider's timeout plus 3 s from the first discovery request: on a test-owned `silentRenewError`
    listener having fired.
  - Assert: the hook logged `renewal→recoverable`; `signinRedirect` was never called; the stand-in mounted once.
  - **Expected red on unfixed code, and under the adversary's `d01` (timeout only)**, to be observed by T015: no
    `silentRenewError` is ever raised. Unfixed, discovery
    never ends. Under `d01`, the library retries silently every 5 s.
  - A limit of 1 or more would raise it only after a second timeout, 15 s later, outside the bound. So R10 also pins the value to 0.

**What the adversarial file (`7e4e93ad`) brings to the engineer's brief.** All 57 of its cases are green under the reference fix
plus `f01` plus `requestTimeoutInSeconds: 10` (its run log, §4). On unfixed code, 23 are red. Under revision 1's design, 5 are red:
the `f01` guard (*A screen already shut out is not sent to sign in by a late answer that its session ended*, green on unfixed
code) and the four discovery probes. Together with T013's file and R10, the engineer's target is every case in both files green.

**R8 and the ladder's dependencies (finding 5).** R8 sets the bound to 2 s, equal to the first wait. A ladder still keyed on the
provider's state object (the adversary's mutant `m23`) re-arms a timer when the state changes. But every slow attempt is aborted at
2 s, before that timer can fire, so R8 passes the mutant. R8 stays as it is: it is the red for the fork on unfixed code, and it is
not weakened. **The guard for FR-007's dependency rule is the adversarial StrictMode probe**, *A provider slower than the first wait
but inside the bound never has two attempts in flight under StrictMode*. Its bound is 5 s and its provider answers at 3 s, and it
failed under `m23` with `expected 2 to be 1`. Phase 6 should check that this probe is present and green, not only R8.

### Revision 3: the overlap's red, and R11

**Phase-4a colour for revision 3: red.** FR-012 is new behaviour. Its first red already exists and needs no edit: the adversarial
case *A wall whose token expires while discovery hangs ends the renewal its expiry starts within the bound*. It is red at
`ac9fd6fb`, run 2 of `.claude/worktrees/_lane/green_3304.txt`:

```
 FAIL  src/App.sessionExpiry.adversarial.test.tsx > … > A renewal that has to ask for discovery first > A wall whose token expires while discovery hangs ends the renewal its expiry sta
AssertionError: requests the expiry started still out after the bound: expected 1 to be +0 // Object.is equality
```

That run was clean. Run 3 carried a trial guard and does not count. T017 re-observes this red on `ac9fd6fb` before T018 lands.

That case covers the ladder overlapping the **expiry** renewal. FR-012 also covers the **gateway** renewer overlapping a ladder
attempt, which nothing tests today. So:

**R11** (US3; in `apps/kiosk-web/src/App.sessionExpiry.test.tsx`, test-writer): `A refused request during a ladder attempt sends no
second request and is answered with the attempt's token`.
- **Setup**: a non-wall restart, the token endpoint answering `TypeError`, jitter pinned. Spy on `manager.signinSilent`, passing
  through to the real method. The provider's wrapper looks the method up on each call. Settle on `identity-reconnecting`, then switch
  the token answer to `hold`.
- **Action**:
  1. Settle on a held token request existing: the ladder's attempt.
  2. Note the spy's call count and the token request count.
  3. Call `renewSession()` (`@smart-sentinel-eye/shared/api/gateway`), keep its promise, and read the spy's count again at once.
     This needs no waiting: `renewSession()` calls the renewer synchronously (`gateway.ts:85-99`), the renewer calls the bounded
     renewal, and the provider's wrapper calls `manager.signinSilent` before its first `await`.
  4. Switch the token answer to a grant, release every held request, await the kept promise, and settle on `userLoaded`.
- **Assert**:
  - the spy's count did not move across the `renewSession()` call;
  - the kept promise resolved to the grant's access token;
  - exactly one token request was made after the noted count;
  - `tokens.maxInFlight` is 1.
- **Expected red at `ac9fd6fb`**: the spy's count moved by one (a second `signinSilent`), and two token requests. Expected green after
  T018.

R11 adds a test. It edits no existing assertion, so it is not a harness change. The frozen file's 14 cases stay as T013 left them.

### Revision 4: a refusal is final, the logged cause, and the classifier's own cases

**Colours.**
- **Red** (new behaviour, observed failing at `2d86eb9f`): R12 to R16.
- **Characterisation** (observed green at `2d86eb9f`, and green unmodified after): G5 and the classifier's unit cases. They guard
  §2h's fallback and §1's one-walk refactor.
- An R-test that arrives green is a phase-4 failure. A characterisation case that arrives red is a finding, not a test to adjust.
  In both cases stop and report.

**Where.**
- R12 to R16 and G5 go in `apps/kiosk-web/src/App.sessionExpiry.adversarial.test.tsx`, in two new `describe` blocks inside its
  top-level block, so they share its `beforeEach` and `afterEach`:
  - *A refusal is final for the life of the page*: R12 to R15;
  - *The resilience log names the cause*: R16 and G5.
- That file already has what these need: `refusal(description, code)`, `byBound`, `hold` and `hang` with per-request `release`,
  `countEvents`, the `info` spy and `transitions()`. The review's probes and the out-of-slice block were written against it, and
  T014 set the precedent of the test-writer adding to it.
- New file-scope helpers are allowed, and are declared in the commit body. Examples: `revokedClient` (a `401 invalid_client`
  answer, as PROBE-2 defines it), and a reader for the logged entries' `cause`. **No existing case or helper is edited.**
- The classifier's unit cases go in `apps/kiosk-web/src/app/identityFailure.test.ts`. They use the library's real `ErrorResponse`,
  as that file's header requires.

**Settling (ADR-0150).**
- Jitter is pinned with `vi.spyOn(Math, 'random').mockReturnValue(0.5)` wherever the ladder could run.
- An asserted absence (no mount, no request) waits out the latest moment the excluded event could happen:
  `outlast(delayForAttemptMs(1, () => 0.5) + CAUSE_SETTLING_MS + 1_000)`. This follows the file's own precedent (*Try now* case,
  `outlast(delayForAttemptMs(attempt + 1, () => 0.5) + 1_000)`).
- Every other wait is on a condition: a logged transition, a test-owned event count, a held request, or DOM text.

| ID | Story | Test name | Setup → action → assertion | Colour at `2d86eb9f` |
|---|---|---|---|---|
| **R12** | US1 | `A non-wall screen already shut out is not sent to sign in after an outage and a later answer that its session ended` | Non-wall; `automaticSilentRenew: false`; `expiresInSeconds: 3600`; jitter pinned; token → `refusal('User disabled')`. Settle on the stand-in. (1) `renewSession()` resolves `undefined`; settle on `identity-not-authorized`. (2) Token → `outage`; `renewSession()`; settle on `renewal→recoverable` logged. (3) Token → `refusal(SESSION_ENDED)`; `renewSession()`; settle on a redirect **or** `renewal→interactive` logged; outlast the settling fallback. Assert: `signinRedirect` never called; `expired→redirecting` not logged; `identity-not-authorized` shown. | **Red**: `signinRedirect` called once with `{ state: { returnTo: '/layouts/7' } }`. If the ladder fires before step 3, its attempt carries the answer, and the red is the same. |
| **R13** | US3 | `A wall whose client was refused is not mounted again when a later renewal $kind, and sends the refused client nothing more` (`it.each`: *meets an outage* → `outage`; *times out* → `hang`, aborted at the 2 s bound) | Wall; `automaticSilentRenew: false`; 3600; jitter pinned; token → `revokedClient`. Settle on the stand-in. (1) `renewSession()`; settle on `identity-not-authorized`; note `wall.mounted`. (2) Token → the row's answer; `renewSession()` resolves `undefined`; settle on `renewal→recoverable` logged; note `requests()`. (3) Token → `revokedClient`; outlast the ladder's first wait (above). Assert: `identity-not-authorized` shown; `wall.mounted` unchanged since (1); `requests()` unchanged since (2); no redirect. | **Red**: the stand-in mounts again, and one further token request is made (the ladder's). The merge base gave the same: `"wallMountsAfterRefusal":1,…,"ladderRequestsAgainstRevokedClient":1`. |
| **R14** | US3 | `A wall refused while the library's renewal is still out stays not authorized when that renewal then fails` | The out-of-slice probe, kept: wall; `automaticSilentRenew: true`; `expiresInSeconds: 61`; jitter pinned. The first token request (the library's, unbounded) is held, and every later one is `refusal('User disabled')`. Settle on the stand-in, then on one request. `renewSession()`; settle on `identity-not-authorized`; note `wall.mounted` and `requests()`. End the held request (`TypeError`). Settle on a test-owned renew-error count, then on `renewal→recoverable` logged. Outlast the ladder's first wait. Assert: not authorized; no new mount; no further request; no redirect. | **Red**: `identity-not-authorized` gone, and the stand-in mounted again. The probe was red on unfixed code, under revision 1's design and under `f01`. |
| **R15** | US3 | `A ladder attempt granted after the screen was refused does not bring the wall back ($attempt)` (`it.each`: *the ladder's own attempt*; *a gateway renewal the ladder joined*) | Wall; `automaticSilentRenew: true`; 61; jitter pinned; token → `byBound({ unbounded: hold, bounded: outage })`. Settle on the stand-in, then on the library's held request, and keep its handle. (1) `renewSession()`; settle on `renewal→recoverable`; the ladder is armed. (2) Switch the bounded answer to `hold`, which ignores the signal, as R11's does. *Own*: settle on a held bounded request, the ladder's attempt. *Joined*: call `renewSession()` at once and keep its promise. Outlast `delayForAttemptMs(1, () => 0.5) + 1_000`, and assert the request count did not move: the ladder joined it. (3) Release the library's request as `refusalBody('User disabled', 'invalid_grant')`; settle on `identity-not-authorized`; note `wall.mounted`. (4) Release the bounded request as a grant; settle on `renewal→recovered` logged; outlast the settling fallback. Assert: not authorized; no new mount since (3); no redirect. | **Red**: `identity-not-authorized` gone, and the stand-in mounted again (the success branch cleared the verdict). |
| **R16** | US1 (FR-009) | `The resilience log names $answer by its code` (`it.each`, four rows): (a) a wall's gateway renewal answered `invalid_client` → `renewal→refused`, `invalid_client`; (b) a non-wall gateway renewal answered `User disabled` → `renewal→refused`, `invalid_grant`; (c) a non-wall gateway renewal answered `Token is not active` → `renewal→interactive`, `invalid_grant`; (d) a wall's automatic renewal answered `invalid_client` → two `renewal→refused` lines, the event's and `auth.error`'s, both `invalid_client` | (a) to (c): `automaticSilentRenew: false`, 3600, `renewSession()`. (d): `automaticSilentRenew: true`, 61. Settle on the outcome: not authorized, or the redirect for (c); for (d), two `renewal→` lines, as `failAutomaticRenewal` does. Outlast the settling fallback. Assert: every logged `renewal→*` entry's `cause` is the row's code, and none is `ErrorResponse`. | **Red**: (a) to (c) log `ErrorResponse`; (d) logs `invalid_client`, then `ErrorResponse` (PROBE-4). |
| **G5** | US1 (FR-009) | `The resilience log names a failure that carries no code by its error's name` (`it.each`: `outage` → `TypeError`; `hang`, aborted at the bound → `ErrorTimeout`) | Wall; `automaticSilentRenew: false`; 3600; `renewSession()`; settle on `renewal→recoverable`. Assert: its `cause` is the row's name. | Green before and after. It turns red under a §2h that loses the name, for example one returning `'unknown'`. The phase-5 procedure reads `ErrorTimeout`. |

**Why R12 delivers its third answer itself.** The review's PROBE-1 waits for the *ladder* to bring the interactive answer. Under
the fix the ladder never starts on a refused screen, so that wait could never end, and the test would time out instead of passing.
R12 makes the answer arrive through the gateway renewal, which reaches the same branch before and after the fix.

**Why R13 reads a counter instead of waiting for the stand-in.** PROBE-2 waited for the stand-in with `waitFor(…).then(() => true,
() => false)`. A failed wait was the passing outcome, so under the fix every run would spend the whole 10 s bound, which is an
arbitrary number. ADR-0150's asserted absence waits for the latest moment the excluded events can come instead: the re-mount comes
with the recoverable classification, and the ladder's request after its first wait. Then it reads the mount counter and the
request count.

**The classifier's unit cases** (new `describe` in `identityFailure.test.ts`: *A spent session is told apart by its code, its
description and the grant*). Each builds a real `ErrorResponse`. The wrapped form is the binding's shape, built by a local copy of
that file's `asTheBindingDelivers`; the existing helper is not moved.
1. `Calls a spent session interactive on a session-bound grant`: raw `invalid_grant` / `Token is not active`, `'session-bound'` →
   `'interactive'`.
2. `Finds the spent session through the binding wrapper`: the same, wrapped → `'interactive'`.
3. `Keeps a spent session refused on a grant that outlives the session` (`it.each`: raw, wrapped): `'outlives-session'` →
   `'refused'`.
4. `Keeps any other description refused` (`it.each`: `User disabled`, `Session not active`, `token is not active`), on
   `'session-bound'` → `'refused'`. The last row pins the exact, case-sensitive match of A1.
5. `Does not read the description under another code` (`it.each`: `invalid_client` → `'refused'`; `server_error` →
   `'recoverable'`), each with `Token is not active` on `'session-bound'`. Both fall through to `classifyIdentityFailure`.
6. `Keeps invalid_grant with no description refused` (`it.each`: raw, wrapped): `new ErrorResponse({ error: 'invalid_grant' })`,
   whose `error_description` is `null`, on `'session-bound'` → `'refused'`.

That is eleven cases, all green at `2d86eb9f`.

**Expected counts.**

| File | At `2d86eb9f`, tests added | After the fix |
|---|---|---|
| Adversarial file | 70 cases: 10 red (R12, R13 ×2, R14, R15 ×2, R16 ×4), 60 green | 70 green |
| `identityFailure.test.ts` | Its cases plus 11, all green | All green |
| Frozen file | 15 green, unchanged | 15 green |
| Whole app | 577: 10 red, 567 green | 577 green |

If the test-writer's rows differ from these, the counts follow the rows. The per-test reasons do not change.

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
  R3 and G1 to G3, which drive the real error shapes. *(Revision 4, review F8: the new function now gets its own unit cases there,
  added as characterisation. No existing case changes.)*

## Runs

The worktree has `node_modules` (`pnpm install --frozen-lockfile` was run at the root during phase 1).

- New file: `pnpm --filter @smart-sentinel-eye/kiosk-web exec vitest run src/App.sessionExpiry.test.tsx`
- Adversarial file: `pnpm --filter @smart-sentinel-eye/kiosk-web exec vitest run src/App.sessionExpiry.adversarial.test.tsx`; its
  discovery block alone with `-t 'ask for discovery first'`
- Whole app: `pnpm --filter @smart-sentinel-eye/kiosk-web test`
- Static: `pnpm --filter @smart-sentinel-eye/kiosk-web lint`, then `… typecheck`. Then formatting:
  `pnpm exec prettier --check <the changed files>`, or `pnpm format:check` **from the repository root**, which checks
  `{apps,e2e}/**`. `apps/kiosk-web` has no `format:check` script of its own (revision 3).

## Verification (phase 5)

The spec's *Independent end-to-end test procedure*, on the dev stack, as an ad-hoc Playwright script (not committed), written up on
the PR with before and after observations where practical. No latency figure: no §IV leg changes.

## Phase 6 reviewers

- `frontend-reviewer`:
  - the hook's control flow: the interactive branch bypassing the in-flight early return, FR-010's guard ahead of it, the
    transition-only reset, the ladder's dependencies, and the expiry renewal;
  - the two `auth.ts` settings, and that `silentRequestTimeoutInSeconds` is left unset;
  - the harness, the harness completion, and T013's two corrections (harness only, no assertion);
  - that the StrictMode probe guards FR-007 where R8 cannot;
  - §2g's single flight: the promise is cleared before any caller's continuation runs, a joined `null` advances the ladder exactly
    once, and the library's automatic renewal is not joined.
  - *(revision 4)* The refused guard sits after the log line and ahead of both classified branches. The ladder's success branch
    returns while refused, and nothing else in the hook clears a verdict. The log's transition names are unchanged.
  - *(revision 4)* `describeCause` reuses the classifier's reader and keeps the name fallback. `descriptionOf` and `codeOf` are one
    walk. The cause-less guard and `describeCause` each carry a one-line why. The `auth.ts` comment names what the timeout bounds.
  - *(revision 4)* R12 to R16 and G5 edit no existing case or helper, and the classifier's unit cases use real `ErrorResponse`s.
- `security-reviewer`:
  - no credential prompt can now reach a wall, or a disabled account's screen;
  - the description match fails toward today's behaviour (A1);
  - `Session not active` is unchanged (A3);
  - the gateway's cause-less wall path is unchanged and filed (A6, F4);
  - no lifetime, scope, client or storage changed in `oidcConfig`, beyond the request timeout and the retry hand-off, and nothing
    under `apps/shared`;
  - A7: a disabled operator's non-wall screen past its refresh token reaches the sign-in form, where Keycloak refuses the account;
    no kiosk-side discriminator exists, and the residual goes to a human (F8);
  - `maxSilentRenewTimeoutRetries: 0` is kiosk-only, and does not pre-empt #3396 (spec A8).
  - *(revision 4)* After a refusal, no answer moves the screen: not a recoverable one, not an interactive one, not a grant. PROBE-1
    and PROBE-2 are closed by R12 and R13, and A7 now has one route only.
  - *(revision 4)* `describeCause` is still the only serialiser of a cause, and it emits only a code or an error's name, never the
    error's `form`.

## Follow-ups (for the orchestrator to file; not part of this slice)

- **F1** (comment on #3391): the kiosk is affected exactly like the console. `kiosk-web`'s refresh token dies at 1800 s and its first
  automatic renewal runs at 3540 s, so every non-wall screen loses its session at about 59 minutes. Today it bricks; after this slice it
  asks for sign-in hourly. Walls are unaffected (offline grant).
- **F2** (human; upstream): `oidc-client-ts` 3.5.0's `signinSilent()` called without arguments has no timeout on the refresh-token path.
  `_useRefreshToken` spreads `timeoutInSeconds: undefined` over its own default. That makes the library's automatic renewal's token
  request unbounded. It also bears on #3396's premise. On the refresh-token path, a renewal does not time out and retry every 5 s: it
  hangs once, indefinitely. The 5 s retry is reached only by a request that does time out, which means discovery, and only once
  `requestTimeoutInSeconds` is set (spec premises 3e, 3f).
- **F3** (human): should a non-wall screen whose sessions an administrator signed out (`invalid_grant` / `Session not active`) ask for
  sign-in rather than say "no longer authorized"? It is unchanged here (A3).
- **F4** (human, the wall's posture): the gateway's 401 path still redirects a wall when a renewal succeeds but the retried request is
  refused, or when the renewal returns a user with no access token (spec premise 3d(3)). Decide what a wall shows there instead; the
  existing "Session expired" screen is the obvious candidate. *(Revision 4, review PROBE-5)* A wall whose renewal is answered
  `200` with `expires_in: 0` reaches the same cause-less path. The probe logged `renew-start`, `renew-success`,
  `expired→redirecting`, with one `signinRedirect`. This is pre-existing.
- **F5**: a provider-contract guard that reads `Token is not active` (and `User disabled`) from the running provider, so that a Keycloak
  upgrade cannot silently reword them (A1). It is natural to land it with #3391's guard on effective lifetimes.
- **F6** (refactor): remove the `.catch` branches of the renewer, the restart attempt and the ladder that the real binding never
  reaches, and move `useSessionExpiry.test.ts` off its rejecting double. *(Revision 4, review F5)* The ladder's `.catch` still
  classifies with `classifyIdentityFailure`, not `classifyRenewalFailure`, so a spent session reaching it would be called refused.
  It is unreachable, which is why it goes here and is not fixed in this slice.
- **F7** (human; constitution): §Availability says a session-bound screen drops out "about twice a day". With today's realm it is hourly
  (premise 1e). Correcting the record is a constitution amendment the lane may not make.
- **F8** (human; comment on #3391, the security side of the realm decision): past its refresh token, a disabled operator's non-wall
  screen cannot be told from a spent session. Keycloak answers both `Token is not active` (spec premise 1i, measured), so after this
  slice it reaches the sign-in form, where Keycloak refuses the account (A7). The remedy is the realm's: an access token shorter than
  `ssoSessionIdleTimeout`, so that renewal meets a live refresh token and the answer carries the account's state. With today's
  numbers (3600 s against 1800 s) the hourly renewal never does. If a human rules that such a screen must never show the form, #3304
  takes `agent:blocked`: no kiosk-side change can deliver it. *(Revision 4, review Q1)* The same comment also records what is
  untested or out of the kiosk's reach:
  - a disabled account with a live sign-in cookie;
  - an administrator's sign-out, which is not a revocation;
  - the hourly credential prompt on non-wall screens with today's realm.
- **F9** (pre-existing; spec 051 FR-014): a refused verdict is overwritten by a later *recoverable* answer. A wall refused by the
  gateway's renewal leaves the not-authorized screen when a later renewal meets an outage, or when the library's renewal that was
  still out then fails. The probes are in
  `.claude/worktrees/_lane/adversary_3304_oos_block.tsx` (two cases, uncommitted). Both are red on unfixed code, under revision 1's
  design, and under `f01`. FR-010's guard is the interactive half of the same rule. A guard ahead of every classification ("a refused
  verdict is terminal") would subsume it. That needs its own red tests and its own slice. **Revision 4 brings this into the slice**
  (review S2, FR-010). The probes become R13 and R14, so there is nothing left to file.
- **F10** (UX; pre-existing, made longer by this slice): `App.tsx` shows "Signing in…" whenever the provider is loading and the screen
  is not authenticated. Each bounded ladder attempt is now up to 10 s of loading, so *Try now* on "Reconnecting" can be reached only
  between attempts. *(Revision 4, review F4)* Once *Try now* is reachable during an attempt, pressing it would advance the ladder
  twice. The new run joins the attempt in flight, so a `null` reaches two continuations, each calling `setAttempt(previous + 1)`. It
  is latent until this follow-up is fixed, and the fix must handle it.
- **F11** (test hygiene; relayed from the adversarial pass, not re-derived here): the `afterEach` spy-restore leak in the
  real-binding harness. Spies are restored while work the test started can still be pending. It has no production effect.
- **F12** (comment on #3396): the kiosk now sets `maxSilentRenewTimeoutRetries: 0`, because its timeout is classified *recoverable*
  and goes to ADR-0133's ladder (spec A8). The console's setting and its policy question are untouched.
- **F13** *(revision 4; review F1)*: a response body that stalls after its headers is unbounded. The library clears its timer when
  the headers arrive (`oidc-client-ts.js:704`) and reads the body with no signal (`:784`). The hook's single flight (§2g) makes
  every caller wait on that body. The review observed 12 s with one request. It needs a mid-response stall with no reset, and
  develop is unbounded everywhere.
  - Remedy, to be decided in that issue: a bound on the body read, or releasing the single-flight slot at the bound.
  - The PR body says "up to the response headers" wherever it claims a bound.
- **F14** *(revision 4; review F3)*: on first boot, a code exchange slower than 10 s times out (`requestTimeoutInSeconds` now bounds
  it, §3). The `ErrorTimeout` is classified *recoverable*, and the screen then runs a ladder that cannot succeed, because there is
  no grant to renew. It needs a provider that takes more than 10 s to answer one code exchange.
- **F15** *(revision 4; review S3; human, realm posture)*: the design depends on the realm not rotating refresh tokens (spec §Edge
  Cases, the expiry renewal beside the library's). With `revokeRefreshToken` on, a renewal the client aborts at 10 s, after the
  provider has already rotated the token, leaves the device holding a spent refresh token. The device is then stranded. The realm
  does not rotate today. A human decides whether that stays a recorded constraint of the realm, alongside #3391.

## Complexity Tracking

None.
