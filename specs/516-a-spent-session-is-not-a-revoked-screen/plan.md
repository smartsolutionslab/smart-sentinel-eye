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

**Revision 5** (spec §Revision 5) follows the security re-review of `ba8835b5`.
- §2i is new: the cause-less fallback waits for the commit that carries the cause, not for 250 ms (FR-013). §2c, §2d and §2g are
  annotated where they named the wait.
- §2h gains F-B: `describeCause` returns a string by construction.
- §Tests gains the stall harness change, R17 to R19, and the review's probe table (head against base, and the validated fix).
- §Phase 6 reviewers gains the revision-5 items. No follow-up is added.

**Revision 6** (spec §Revision 6) follows the phase-6 `/code-review high` and the T012 delta review of `c46db92a`.
- §2j is new: the ladder's rejection is classified with the grant (FR-014).
- §2k is new: each error object is classified once (FR-015).
- §2l is **withdrawn**: it would have stopped a refused screen's late-401 renewal (FR-016). The coordinator chose option (b) of
  spec §Revision 6 item 3, so nothing in §2l is built.
- §2m is new: comments in the hook that say what holds now.
- §2h gains N-7. §1 and §3 gain comment corrections (N-2, N-9, CR-e).
- §Design facts gains the scheduler dependency (N-4) and the shape of a repeated error.
- §Tests gains revision 6:
  - R20, G6 and R21;
  - the declared rename-only and comment-only edits, and how each is proved.
- §Alternatives rejected, §Phase 6 reviewers and §Follow-ups gain the revision-6 items: F6 narrowed, F15 extended, and F16 and
  F17 new.

**Revision 7** (spec §Revision 7) follows the three phase-6 reviews of `fb41877a`: the `/code-review high`, T047 and T048.
- §2n is new: the renewal the expiry starts is the restart's one attempt (FR-017).
- §2o is new: only the newest ladder attempt acts on an answer (FR-018).
- §2p is new: a refused screen logs no recovery (FR-010, amended).
- §2q is new: comment-only corrections in the hook. §3 gains one in `auth.ts`.
- §Design facts gains what the restart race rests on, and the order of a joined promise's handlers.
- §Tests gains revision 7:
  - R22, R23 and G7;
  - R15's declared amendment;
  - T047-6's declared edit;
  - the probes that verified CR7-1 and chose §2o's design.
- §Alternatives rejected, §Phase 6 reviewers and §Follow-ups gain the revision-7 items. F4 is extended, F10 narrowed and F16
  withdrawn; F18 and F19 are new.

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
6. **Revision 5, the cause wins however slow the commit.** A failed renewal's cause-less fallback no longer waits 250 ms. It runs
   from an effect declared after the `auth.error` effect, one microtask behind the cause's classification in the same commit. A
   slow device can no longer send a refused or offline wall to sign-in. `describeCause` returns a string by construction.
7. **Revision 6, one answer, classified once, by the rules every path uses.**
   - The ladder's rejection handler classifies with the grant, like every other path, so a spent session it meets asks for
     sign-in instead of being shut out.
   - The `auth.error` effect classifies each error object once. A stale error is no longer re-read on every change of the
     provider's state, and so can no longer redirect a screen after its loop guard has gone stale.
   - A refused screen still runs one renewal on a late 401, logged and ignored, as revision 4 decided (option (b); F17).
   - The rest is comments, names and wording.
8. **Revision 7, one attempt per stored grant, one handler per answer.**
   - A restart whose expiry fires first presents its stored grant once. The expiry's renewal counts as the restart attempt.
   - *Try now* during an attempt advances the ladder one rung, not two. Only the newest attempt acts on an answer.
   - A grant that a refused screen ignores is no longer logged as a recovery.
   - The rest is comments and one spec line.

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
| §Testing: new behaviour starts red | R1 to R10 and the adversarial file's in-slice reds are red on unfixed production code (`71118f14`; after the 2026-12-14 rebase `7e4e93ad`, with the same production code), each for the stated reason. G1 to G4, the adversarial guards and every existing test are guards. *(Revision 4)* R12 to R16 are red at `2d86eb9f`. G5 and the classifier's unit cases are characterisation, observed green at `2d86eb9f`, and they guard the one-walk refactor and the comments. *(Revision 5)* R17 to R19 are red at `ba8835b5`, three times each. The stall harness change, the five cause-less-`null` cases and F-B are characterisation, green before and after, unmodified. *(Revision 6)* R20 and R21 ×2 are red three times each against `c46db92a`'s production code. G6, N-7 and every rename-only and comment-only commit are characterisation, each with a stated proof (§Tests, Revision 6). *(Revision 7)* R22 ×2, R23 ×2 and R15 ×2 as amended are red three times each against `54c9639c`'s production code. Throwaway probes observed R22's and R23's shapes red there before this plan was written. G7, T047-6's edit and the comment-only commit are characterisation, each with a stated proof (§Tests, Revision 7). |
| ADR-0144 (no ADR, no constitution edit, no weakened gate, no policy chosen) | None written. The realm is #3391 (human). These are follow-ups for a human: `Session not active` (A3), the gateway's cause-less wall path (A6), and a disabled operator past the refresh token (A7, F8). The retry hand-off is ADR-0133's ladder, not #3396's console policy (spec A8). The two harness corrections are declared harness changes, with no assertion edited (spec premise 4c). *(Revision 4)* "Refused is final" is spec 051 FR-014, already decided, so it is not a policy choice. Refresh-token rotation (F15) goes to a human. *(Revision 5)* No ADR: replacing the wait is implementation, and the specified outcome of every path is unchanged. No gate is weakened: the flaky guard is fixed, not quarantined. *(Revision 6)* No ADR: FR-014 and FR-015 make two paths do what ADR-0133 and spec 011 FR-014 already decided. N-8 was held rather than built, because building it changes three committed cases (R12, R13 ×2) and reverses a revision-4 decision. A committed test changes only once someone has decided that the behaviour it encodes moves. The coordinator chose option (b): revision 4's decision stands, R12 and R13 are untouched, and N-8 is follow-up F17 (spec §Revision 6 item 3). *(Revision 7)* No ADR: FR-017 and FR-018 make the restart and the ladder keep promises already made (R11's one request, spec 051 FR-013's one loop). FR-010's amended logging is the coordinator's disposition of CR7-4. R15's amendment is a declared, behaviour-changing amendment of a committed case, made because that disposition decided the behaviour it encodes moves. Every assertion R15 had is kept, and one is added, so no gate is weakened. CR7-2 is accepted in writing on the realm's evidence, not on a policy choice. |
| CLAUDE.md comments rule | One- or two-line *why* comments only. The `interactive` doc comment in `identityFailure.ts`, which states spec 051's mistaken premise, is corrected because its lines are touched. No spec or issue numbers in source. *(Revision 5)* The comments that describe the 250 ms wait are corrected or removed where they stand (§2i). The new effect carries one line of *why*. None of the reviewer's `REVIEW-FIX` markers is kept. *(Revision 6)* The review found comments in lines revisions 4 and 5 touched that still retell history or describe the removed timer (N-1, N-2, I-1), and test comments that cite spec numbers (CR-f). They are corrected in commits that change nothing else (§2m, §Tests). *(Revision 7)* The three fixes each carry at most one line of *why*. The review found one comment too wide, one docblock attached to the wrong declaration, and two claims wider than the code (T047-2, T047-3, T047-9b, CR7-6). They are corrected in one comment-only commit (§2q). |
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
- *(revision 5)* The wrapper dispatches `ERROR`, then `NAVIGATOR_CLOSE`, and only then returns `null`
  (`react-oidc-context.js:179-190`). The hook's `null` continuation runs in a microtask of that same task, so a state update it
  makes is batched into the same render as the cause. It can never be committed before the cause (spec A9).
- *(revision 5)* React runs a component's passive effects in declaration order, and microtasks run in the order they were
  queued. The `auth.error` effect hands its cause to `beginReauthentication` in a microtask.
- *(revision 5)* The cause's render is not a synchronous one (no user event dispatched it), so React flushes its passive effects
  in a later scheduler task, not at the end of the commit. A timer that expired during a long render can therefore run before
  them. That is how the 250 ms wait beat a 400 ms render in the probes, every time.
- *(revision 5)* On a restart, the commit that carries an unclassified cause renders `ReconnectingScreen`, because `App.tsx` shows
  it for any `auth.error` on an unauthenticated screen. On an authenticated wall, that commit re-renders the wall, whose pages
  read `useAuth()`. The tests' stall goes in those two places.
- *(revision 6)* The binding's reducer keeps `error` through `NAVIGATOR_INIT`, `NAVIGATOR_CLOSE`, `USER_UNLOADED` and
  `USER_SIGNED_OUT`. Only `USER_LOADED` and `INITIALISED` clear it (`react-oidc-context.js:17-73`). So every one of those state
  changes rebuilds `auth`, and with it `beginReauthentication`, while `auth.error` still holds the same object.
- *(revision 6)* The binding builds a fresh error object for every `ERROR` it dispatches (`:180-187`, `:246-251`). A new
  failure is therefore always a new object. The library's renew error reaches the hook as two objects: the raw error on the
  event, and the binding's wrapped copy on `auth.error`.
- *(revision 6)* `react` 19.3.1 requests a paint on every commit, and `scheduler` 0.28.0 yields to the host while a paint is
  pending. So a microtask checkpoint always separates the passive-effect flushes of two commits. Revision 5's ordering also
  rests on this (spec A9, N-4).
- *(revision 6)* On `undefined` from the renewer, the gateway logs `session expired` and calls `onSessionExpired`, which is
  `beginReauthentication()` with no cause (`gateway.ts:130-139`).
- *(revision 7)* `NAVIGATOR_INIT` sets `isLoading` and `activeNavigator`. `INITIALISED` sets `isLoading: false` and leaves
  `activeNavigator` alone. `NAVIGATOR_CLOSE` clears both (`react-oidc-context.js:19-46`).
- *(revision 7)* `silentAttempted` is set only by the restart effect, after its guards (`useSessionExpiry.ts:330-333`). The
  restart effect checks neither the in-flight mark nor the verdict. It is declared after the error effect and the null
  fallback, so in one passive flush it runs after both have queued their microtasks, and before either microtask runs.
- *(revision 7)* The harness's `startRestartWhoseExpiryFiresFirst` (`App.sessionExpiry.adversarial.test.tsx:341-353`) holds the
  provider's first read of the stored grant until the expired event has fired. So the expiry's renewal always starts before
  the provider reports its first state. That is premise 3d(2)'s order, without depending on how slow anything is.
- *(revision 7)* Handlers on one promise run in the order they were attached. When a ladder attempt joins a renewal in
  flight, every caller's continuation runs on the same answer, the replaced attempt's first.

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
- *(Revision 6; comments only.)*
  - The walk reads the description too, so its comment (`:60`) and `MAXIMUM_WRAPPING`'s (`:92`) say "the field" or "a field"
    where they say "the code" (review N-9). The sentence about the binding keeping the original under `innerError` names the
    code and the description.
  - The walk comment's last sentence, "Read in the binding's source after an end-to-end test disagreed with a passing unit
    test" (`:65-66`), is history, and goes (review N-2).
  - The guards are `identityFailure.test.ts` and the whole suite, unmodified, and the built bundle is byte-identical (§Tests,
    Revision 6).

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
    `renewalInFlight` for 250 ms after a `null`, and the cause it is waiting for is this one. *(Revision 5: it holds it until the
    fallback of §2i runs, one microtask after the cause's classification. The rule here is unchanged.)*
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
  *(Revision 5: on `null` it bumps §2i's counter instead, and keeps the mark held. The fallback runs once the commit has run its
  effects.)*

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
- The `.catch` is left alone (F6). *(Revision 6: no longer. It classifies with the grant; see §2j.)*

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
  250 ms window. FR-005's guard on it stays. *(Revision 5: "settling its cause" now lasts until §2i's fallback runs, not 250 ms.)*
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
- *(Revision 5, review F-B; characterisation.)* The name fallback reads `name` as `unknown` and returns it only when
  `typeof name === 'string'` and it is not empty, otherwise `'unknown'`. Today it is `(cause as Error).name || 'unknown'`, which
  returns a non-string `name` as is, and the `as Error` cast hides that from the compiler. Results for a string name, an empty
  name and a missing name are unchanged. A non-string name cannot reach the hook: every cause comes from `oidc-client-ts` or from
  the binding's `normalizeError`, and both produce `Error`s. The guards are G5 (`TypeError`, `ErrorTimeout`) and R16 (the codes),
  unmodified.
- *(Revision 6, review N-7; characterisation.)* The non-object branch returns `typeof cause` instead of `String(cause)`
  (`useSessionExpiry.ts:43`).
  - That is a word from a fixed set, so the branch can no longer write a caller's text into the log. `null` logs `object`.
  - Nothing else in `describeCause` changes: the code reader, the name fallback with its `typeof` check (F-B), and the one-line
    *why*.
  - No cause the hook receives is a non-object, for the same reason as F-B.
  - The guards are G5 and R16, and the rest of the block *The resilience log names the cause*, unmodified. Commit as
    `refactor(kiosk-web): …`.

**i. The cause-less fallback waits for the commit, not the clock (revision 5; FR-013).** What changes, in `useSessionExpiry.ts`
only:
- **The three `null` branches.** In the registered renewer (the gateway's), `renewOnExpiry` and the restart attempt,
  `window.setTimeout(…, CAUSE_SETTLING_MS)` becomes one state update that bumps a counter of cause-less renewals
  (`setCount((count) => count + 1)`; the engineer names it). `renewalInFlight` is **not** cleared there: it stays held. The
  gateway branch still returns `undefined`. The ladder's `null` branch is not one of them, and does not change.
- **One effect runs the fallback.** It is declared **after** the `auth.error` effect, with the dependencies `[<the counter>,
  beginReauthentication]`. A ref holds the counter value it last acted on. If the counter equals the ref, it does nothing.
  Otherwise it records the counter in the ref, and queues a microtask that clears `renewalInFlight` and calls
  `beginReauthentication()` with no cause.
  - **Once per bump, not once per run.** `beginReauthentication` depends on `auth`, whose identity changes with every provider
    state change, so the effect re-runs far more often than the counter moves. The ref turns those re-runs into no-ops.
    StrictMode's double invocation at mount sees the counter at 0, equal to the ref, so nothing runs.
  - **A microtask, not a call from the effect body.** The `auth.error` effect hands its cause over in a microtask, because
    setting state synchronously inside an effect cascades renders. To come after it, the fallback must also be a microtask,
    queued after it. A synchronous call from the effect body would run before the cause's microtask, and redirect first.
  - **Declared after the `auth.error` effect.** Passive effects run in declaration order, so in the commit that carries both the
    cause and the bump, the cause's microtask is queued first.
- **Why the cause always wins.** The binding dispatches `ERROR` before its wrapper resolves `null` (spec A9). The `null`'s
  continuation, and so the bump, runs in a microtask of the same task, and React batches the two updates into one render. At
  worst the cause is committed earlier. Either way, when the fallback's microtask runs, the cause has already been classified and
  a verdict is set, and the cause-less branch returns on it through its existing guard. If no cause was committed, the fallback
  finds no verdict and asks for sign-in, as it did before.
- **`CAUSE_SETTLING_MS` is removed**, with its comment block (`:21-24`). The comments that describe the wait are corrected where
  they stand, trimmed to a short *why* or removed:
  - the verdict ref's "the settling timeout" (`:99`);
  - the `auth.error` effect's "a microtask is still far ahead of the cause-less fallback's wait" (`:288-291`), which now states
    the ordering this design depends on;
  - the restart attempt's "the cause-less fallback waits a beat" (`:344-352`);
  - the gateway branch's "hold the guard as the restart path does" (`:209-210`).

  The new effect carries one line of *why*: it is declared after the error effect so that a cause committed with the `null` is
  classified first. None of the reviewer's `REVIEW-FIX` markers is kept, and no spec or issue number goes into source.

The reviewer's commit-ordered diff (`fix2.diff`, in the scratch run `sr3304r4`) is this design. It passed 167 of 167 tests in the
seven files it ran, in 298 s (`review_fix2.out`). It is a reference for the engineer, not a patch to apply: its comments must be
rewritten to the rule above.

**Why a timer is the wrong tool.** The fallback waits for an event, React committing the cause. A timer measures something else:
elapsed wall-clock time. The two agree only while every commit is faster than the constant.
- **Any constant loses to some commit.** How long a commit takes depends on the device, the garbage collector and the size of the
  re-render, and the hook controls none of them. 250 ms lost to a 400 ms stall in every probe, and to load average about 99 in
  T027's gate.
- **A larger constant only moves the threshold.** It also delays the genuinely cause-less sign-in by the same amount on every
  device. A constant cannot be both safe and prompt.
- **`setTimeout(0)` and `requestAnimationFrame` are still clocks.** A zero timer is a task, and a task can run before React
  flushes passive effects, which is exactly how the 250 ms timer won after a 400 ms render. Animation frames do not run in a
  hidden page, or in jsdom.
- **The commit can be observed directly**, through an effect, so waiting on it costs nothing. ADR-0150 drew the same lesson for
  tests (wait on the condition, not on a count). This applies it to production code.

**§IV.** No leg changes. This is session handling, not the event-to-overlay path. The cause-less fallback now comes one commit
after a `null` rather than 250 ms after it.

**j. The ladder's rejection is classified with the grant (revision 6; FR-014).** In `useSessionExpiry.ts` only.
- **The classifier.** The ladder's `.catch` (`:420-431` at `c46db92a`) classifies with `classifyRenewalFailure(cause, grant)`,
  with the grant read from the configured scope as in §2b.
  - The derivation gets one home: a small function that both `beginReauthentication` and the ladder call. The engineer names
    it.
  - It stays in `useSessionExpiry.ts`, so that `identityFailure.ts` keeps only §1's comment change.
- **recoverable**: `setAttempt((previous) => previous + 1)`, as today, with no log line and no verdict write, as today.
- **refused or interactive**: the cause goes to `beginReauthentication`.
  - That logs `renewal→<verdict>` and applies FR-010's guard. It then either sets refused, or takes the interactive branch:
    the verdict, the state cleared (which stops the ladder), and the sign-in tail.
  - The catch's own refused branch, with its own log line and verdict writes, goes. `beginReauthentication`'s does the same,
    and adds FR-010's guard and the redirect-started check.
- **The ladder's dependencies stay `[identityFailure, attempt, renew]`.**
  - `settings` may join them if the grant is read from it, because it is stable, as `renew`'s own dependency on it is.
  - `beginReauthentication` must not join them. It changes with every `auth` change, so listing it would re-arm the ladder's
    timer on every state change of the provider. That is the fork FR-007 removed, which R8 and the StrictMode probe guard.
  - So the catch reaches `beginReauthentication` through a ref that always holds the latest one. The ref is written in an
    effect, because a ref written during render is what `react-hooks/refs` forbids. This is the verdict ref's pattern: a
    deferred caller reads what is current, not what its closure captured.
- `classifyIdentityFailure` stays exported and unchanged, with its tests (FR-002). If nothing in the hook calls it any more, the
  hook's import of it goes.
- The `.catch` is still unreachable with the pinned binding. Removing it remains F6's refactor.
- One line of *why*: a rejection is an answer like any other, and is classified by the same rule.

**k. One classification per error object (revision 6; FR-015).** In the `auth.error` effect (`:275-289`) only.
- **The check.** A ref holds the last error object classified. The microtask the effect queues checks it first. If
  `auth.error` is that object, the microtask does nothing. Otherwise it records the object, and calls
  `beginReauthentication(auth.error)` as today.
- **Recorded in the microtask, not in the effect body.** The cleanup cancels a queued microtask (`classified = false`) when the
  effect re-runs before it has run. If the effect body recorded the object, the re-run would find it recorded and skip it, and
  the cause would be lost. The fallback would then redirect a refused wall. Recorded in the microtask, a cancelled
  classification is simply made by the re-run's microtask.
- **Optional.** The effect body may also return early when `auth.error` is already the recorded object, so that it queues
  nothing. That is an optimisation, not the rule.
- **Unchanged:**
  - the cleanup, the queuing, and the effect's place ahead of the fallback effect;
  - the fallback effect itself;
  - the renew-error event subscription, which hands its error straight to `beginReauthentication` and does not read
    `auth.error`.
- **Nothing resets the ref.** A later failure is always a new object (§Facts), and `USER_LOADED` clears `auth.error`.
- One line of *why*: a stale error is re-read on every change of the provider's state, and an interactive cause would ask for
  sign-in again.
- **N-4 stays.** A re-run between the cause's passive flush and the microtask checkpoint would still queue the cause's
  classification behind the fallback. That cannot happen at the pinned versions (spec A9). Removing the dependency would mean
  the cleanup no longer cancels, which changes what a queued classification does after an unmount (§Alternatives rejected).

**l. A refused screen sends a late 401's renewal nothing (revision 6; FR-016). Withdrawn: not built.** The coordinator chose
option (b) of spec §Revision 6 item 3. The design below is kept only as the starting point for follow-up F17.
- **The guard.** While `verdict.current === 'refused'`, the registered renewer (`:200-221`) returns
  `Promise.resolve(undefined)` as its first step. It sets no in-flight mark, records no renewal answer (`recordRenewalAnswer`),
  logs nothing, and calls nothing.
- **What follows.** The gateway treats `undefined` as a failed renewal. It logs `session expired` and calls `onSessionExpired`,
  which is `beginReauthentication()` with no cause, and that returns on the standing verdict (§Facts). Nothing else changes.
- **Spec 205's contract holds.** The renewer still resolves a token or `undefined`. Revision 4 rejected this change
  (§Alternatives rejected); option (a) would have reversed that decision.
- One line of *why*: a refused client is not asked again.

**m. Comments that say what holds now (revision 6; comments only).** In `useSessionExpiry.ts`, after §2j and §2k. Line numbers
are at `c46db92a`; the comments are found by their text.
- **The two `null` branches.** The renewer's (`:207`) and the restart attempt's (`:343-351`) say that the cause is committed
  with the bump, because the binding dispatches it first, and that the error effect classifies it before the fallback runs.
  - "One commit later" goes (review I-1).
  - So does "That is the defect, reproduced by the very change meant to remove it" (review N-2).
- **The verdict ref (`:94-100`).** A short *why* only: a deferred caller reads the current verdict, rather than the one its
  closure captured. The story of the defect goes (review N-2).
- **The refused guard (`:158`).** "Refused is terminal for the page; a later answer is logged, not acted on." The current text
  says the provider cannot accept the screen, which is not true of a re-enabled account (review N-2).
- No spec, task or issue number in any of them.
- **The proof.** The built bundle is byte-identical before and after, because the minifier drops comments (§Tests, Revision 6).

**n. The renewal the expiry starts is the restart's one attempt (revision 7; FR-017).** In `renewOnExpiry` only
(`:222-238` at `54c9639c`).
- **The change.** After its guard, alongside the in-flight mark, it sets `silentAttempted.current = true`. One line of *why*:
  on a restart, this renewal is the stored grant's one attempt.
- **The forward reference.** `silentAttempted` is declared further down (`:323`). A callback reads it only when it runs, after
  render. `authenticatedThisLife` is already read this way, at `:306`, before its declaration at `:327`. The probe's `tsc` was
  clean, and the kiosk's ESLint configuration does not enable `no-use-before-define`. If lint objects all the same, move the
  ref's declaration, with its comment, above `renewOnExpiry`. The hook order then changes the same way on every render, which
  is harmless.
- **What it changes:**
  - **A restart, expiry first** (the race). The restart effect returns at `silentAttempted`. It sends nothing, and logs no
    `restart→silent`. The expiry's renewal decides, through the error effect and the null fallback the restart attempt uses.
  - **A restart, restart attempt first.** Unchanged. `renewOnExpiry` returns on the in-flight mark or the verdict before it
    reaches the new line.
  - **An expiry between the `INITIALISED` commit and its passive flush.** The restart effect's closure still sees no
    navigator. Today it joins the expiry's request, through the single flight. After the change it returns at
    `silentAttempted`. One request either way.
  - **A mid-run expiry.** Unchanged. The restart effect never runs on a page that has held a session (`authenticatedThisLife`).
- **Why not the other candidate.** That was to make the restart effect stand down while a renewal is in flight or a verdict
  stands.
  - It is re-evaluated on every change of `auth`, so it holds only while one of those holds. After a `null` with no cause
    (FR-013's specified path), the fallback clears the mark and asks for sign-in without recording a verdict (SEC-1). The
    restart effect's next run would then renew again.
  - It needs two conditions, where §2n needs one write.
- **A residual, recorded and not filed.** The in-flight mark is a boolean, not a count, so any `null`'s fallback clears it.
  After §2n the restart path no longer sends a renewal behind another one. A gateway renewal started between a `null` and its
  fallback could still be out when the mark clears. That matters only for a `null` with no cause (A9), because any cause sets
  a verdict first, and every cause-less caller stands down on a verdict.

**o. Only the newest ladder attempt acts on an answer (revision 7; FR-018).** In the ladder effect only (`:395-426`).
- **The change.** A ref counts the attempts the ladder has scheduled.
  - The effect body moves it, after its `recoverable` check and before it arms the timer, and keeps the value it moved to.
  - The `.then` and the `.catch` each return first if the ref has moved on since.
  - The engineer names the ref. It sits with the other refs.
- **What moves it.** Only a run of the effect that goes on to schedule an attempt:
  - the attempt number changing, whether an answer advanced it or *Try now* reset it;
  - the verdict becoming *recoverable* again.

  A run that returns early, because the verdict is no longer *recoverable*, does not move it. So an attempt out when a refusal
  lands stays current, and its answer still meets FR-010's guard (R15). The same holds for an unmount.
- ***Try now* while an attempt is out.** The new attempt's 0 ms timer fires and joins the request in flight (FR-012). Only its
  handlers act, so the attempt number moves 0 → 1.
  - If the held request is answered before that timer fires, the replaced attempt's answer is dropped, and the new attempt
    sends its own request.
  - No answer is lost either way. With the real binding the cause also reaches the error effect, which the ladder does not
    gate. A rejection, which only the doubles produce, is asked again by the new attempt.
- **Unchanged:**
  - the ladder's dependencies, `[identityFailure, attempt, renew, settings]`. The ref is written in the effect, never during
    render;
  - the schedule and the 0 ms first attempt;
  - the `.catch`'s classification (FR-014);
  - the success branch, apart from §2p.
- One line of *why*: an attempt that *Try now* replaced can share its answer with its replacement, which acts on it.
- **Evidence** (throwaway probes in the working tree, deleted). With this design alone, before §2p, R15 unmodified, *Try now at
  the ceiling* and the StrictMode two-in-flight case were green, 4/4. R15 passing there shows that its attempt's handler still
  ran. A unit probe of R23's shape gave `attempt=1 calls=2` on both rows. The
  same probe at `54c9639c` gave `attempt=2 calls=2`, three runs each.

**p. A refused screen logs no recovery (revision 7; FR-010 as amended).** In the ladder's success branch only. The
`renewal→recovered` line (`:406`) moves below the refused guard (`:408`). The guard's comment stays on the guard. Nothing else
in the branch moves. With §2o in place, R15's attempt is still current when its grant lands, so R15 as amended reaches this
line's new position. Reverting §2p alone turns it red.

**q. Comments that say what holds now (revision 7; comment-only).** In `useSessionExpiry.ts`. Find each by its text.
- **T047-2.** The renewer's `null` comment (`:202`): wrap it to the file's width (two lines), and say "the in-flight mark", not
  "the guard".
- **T047-3.** Move `lastClassifiedError`'s one-line comment and its `useRef` (`:270-271`) above the error effect's docblock
  (`:252-269`). The ref still comes after the subscription effect and before the error effect, so no hook changes its order.
- **CR7-6.** The docblock's last paragraph (`:264-268`), and the effect body's comment (`:275-277`), name the null fallback.
  Its microtask is queued after this effect's, so a cause committed with a `null` is ruled first. The paragraph must not
  promise that nothing can redirect before the cause is ruled: the mid-run fallback calls synchronously (F4).
- **T047-9b** is in `auth.ts` (§3).
- No spec, task or issue number in any of them.
- **The proof.** The built bundle is byte-identical before and after (§Tests, Revision 6, *T043 to T045*). If it differs, the
  move in T047-3 changed code order: stop and report.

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

*(Revision 6, review CR-e; comment only.)* The comment on `requestTimeoutInSeconds` (`auth.ts:120`) also says that the derived
silent timeout reaches only callers that pass it explicitly, as the hook's renewals do (§2a). The library's own automatic
renewal passes nothing, so its token request stays unbounded (premise 3c, F2).
- It is still one or two lines, and it carries no spec number.
- The guards are `auth.test.ts`, `authBase.test.ts`, `wallMode.test.ts` and `App.test.tsx`, unmodified, and the built bundle is
  byte-identical.

*(Revision 7, review T047-9b; comment only.)* The landed comment says "The library's automatic renewal stays unbounded"
(`auth.ts:121`). That is wider than the truth: this very setting bounds that renewal's discovery. It now says that the
automatic renewal's **token request** stays unbounded, as revision 6's text asked. Same guards, same proof.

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
| *(rev. 4)* A ladder attempt, its own or a joined one, granted after a refusal | Wall mounted again; the verdict cleared | Not authorized; `renewal→recovered` logged and ignored. *(Rev. 7: not logged.)* |
| *(rev. 4)* The cause logged for an answer reported through `auth.error` | `ErrorResponse` | The code: `invalid_grant`, `invalid_client`. A cause with no code keeps its name. |
| *(rev. 5)* Wall refused or offline on the gateway renewal, the restart attempt or the expiry renewal, and the commit carrying the cause is slower than 250 ms | At `ba8835b5`: `signinRedirect` (the settling wait ran first). The same at the merge base, except that expiry had no renewal of its own there | Refused: not authorized. Offline: *recoverable*. Never a redirect, however slow the commit |
| *(rev. 5)* Non-wall restart refused `User disabled`, slow commit | `signinRedirect` | Not authorized |
| *(rev. 5)* A `null` that no cause follows (unreachable with the pinned binding) | Cause-less path after 250 ms | Cause-less path one commit later: one redirect, or "Session expired" while the guard is fresh |
| *(rev. 6)* Non-wall on "Reconnecting"; a ladder attempt rejects with `Token is not active` (only a rejecting `signinSilent` can) | At `c46db92a`: "No longer authorized", final for the page | One sign-in redirect with `returnTo`; "Session expired" if the guard is fresh |
| *(rev. 6)* Wall on "Reconnecting"; a ladder attempt rejects with `Token is not active` | "No longer authorized" | **unchanged** |
| *(rev. 6)* Non-wall on "Session expired" (spent session, fresh guard); the guard goes stale; the provider's state changes with no new answer | At `c46db92a`: `signinRedirect`, with nobody pressing *Sign in again* | Stays on "Session expired" |
| *(rev. 6)* One error on `auth.error`, then N unrelated state changes | Classified, and logged, 1 + N times | Classified once |
| *(rev. 6)* A refused screen, then a late 401 | One `refresh_token` request; its answer logged and ignored | **unchanged** (option (b); F17) |
| *(rev. 7)* A restart whose expiry fires first; the expiry's renewal is refused or answered that the session ended | At `54c9639c`: two token requests with the same grant; a refused wall logs `renewal→refused` twice | One request, one verdict line; the same outcome |
| *(rev. 7)* *Try now* while an attempt is out; that attempt then fails | Attempt 0 → 2; the next wait is the second rung | Attempt 0 → 1; the next wait is the first |
| *(rev. 7)* A refused wall's ladder attempt, its own or a joined one, is granted | `renewal→recovered` logged, then ignored | Nothing logged; still not authorized |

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
  probe needs it. On a refused screen the renewer runs only for a request that was already out (§Facts). *(Revision 6 reopened
  this as review N-8, and the coordinator kept it rejected (option (b), spec §Revision 6 item 3). R12 and R13 encode the one
  renewal a late 401 runs. It is follow-up F17. The renewer's contract would in fact be kept, because `undefined` is one of its
  two answers.)*
- *(rev. 4)* **Let a grant after the refusal through, because FR-014 says "without a successful sign-in".** A renewal's grant is
  not a sign-in, and it can answer a request sent before the provider refused the screen. The cost is an account re-enabled while a
  renewal is out: it waits for a reload (spec §Edge Cases).
- *(rev. 4)* **A second unwrap loop inside `describeCause`.** That is the duplication review F7 removes. It reuses the classifier's
  reader instead.
- *(rev. 5)* **Drop the fallback, and let the `auth.error` effect release the in-flight mark** (the review's first candidate,
  `fix.diff`). It closes the race, but then a `null` with no cause never reaches sign-in. Five existing cases went red under it
  (`review_fix.out`): `useSessionExpiry.test.ts`'s *…no cause ever arriving still redirects once settled*, and four
  `App.test.tsx` cases (spec SC-022). A cause-less `null` is unreachable with the pinned binding, but it is specified, and those
  cases are its guard.
- *(rev. 5)* **Read `auth.error` in the `null` continuation.** It is still `undefined` there. That is why the wait was added in
  the first place (the restart attempt's comment).
- *(rev. 5)* **Raise the constant**, or use `setTimeout(0)` or `requestAnimationFrame`. See §2i: each is still a clock.
- *(rev. 5)* **Quarantine the flaky guard.** That weakens a gate (ADR-0144), and the guard is right: the defect is real.
- *(rev. 5)* **Commit the cause synchronously with `flushSync`.** The dispatch happens inside the binding's wrapper, where the hook
  cannot reach it.
- *(rev. 5)* **Commit the timer-forcing probes (R5, R6, G3, E2) as the reds.** They replace the hook's 250 ms timer with a
  microtask, so they test the timer, not the property, and under the fix they have nothing to force. The stall models what
  actually happens on a slow device, and it stays meaningful after the fix.
- *(rev. 6)* **Only swap the classifier in the ladder's `.catch`.** An interactive verdict would then fall through to
  `setAttempt(previous + 1)`, and the ladder would retry a spent session every 30 s, never asking for sign-in (FR-003). R20
  asserts the redirect, so it stays red under this.
- *(rev. 6)* **List `beginReauthentication` in the ladder's dependencies.** It changes with every `auth` change, so the ladder's
  timer would be re-armed on every state change of the provider. That is the fork FR-007 removed.
- *(rev. 6)* **Make `beginReauthentication` stable**, by depending on `auth.signinRedirect` and `auth.settings` instead of
  `auth`. That would also stop CR-b's re-runs. But it changes every effect and callback keyed on `beginReauthentication` (the
  event subscriptions, the fallback, `renewOnExpiry`) to fix one of them. The disposition chose the ref, which is local to the
  one effect.
- *(rev. 6)* **Make an interactive verdict final, like refused** (the code review's first suggestion for CR-b). That is a
  broader rule than the defect needs. It would also silence a genuinely new answer after the guard has gone stale, which spec
  011 FR-014 allows to redirect. The ref removes only the re-reading of an answer already acted on.
- *(rev. 6)* **Treat the library's raw error and the binding's wrapped copy as one answer** (compare through `innerError`).
  That would merge R16's two log lines, which R16 (d) asserts. And nothing redirects through the second delivery: on a fresh
  guard it logs its classification and a second `expired→final`, and on a stale guard the first delivery has already redirected.
- *(rev. 6)* **Record the classified object in the effect body.** A classification that the cleanup cancels would then be
  skipped by the re-run, and the cause lost (§2k).
- *(rev. 6)* **Stop the cleanup cancelling the queued classification.** That would remove N-4's scheduler dependency, but a
  classification queued just before an unmount would then run after it. No defect needs it at the pinned versions, so the
  dependency is recorded beside A9 instead.
- *(rev. 6)* **Build N-8 as a new red, and leave R12 and R13 as they are.** That is impossible: they drive the very request
  FR-016 removes, and their waits for its answer would time out (spec §Revision 6 item 3).
- *(rev. 6)* **Build N-8 by rewriting R12 and R13 as its reds** (option (a)). It was fully specified, and not chosen. The
  traffic it removes is one request, joined by the gateway's single flight and ignored. It is follow-up F17.
- *(rev. 7)* **For CR7-1, stand the restart effect down while a renewal is out or a verdict stands.** It holds only while
  one of those holds, so a `null` with no cause would renew again on the next change of `auth` (§2n).
- *(rev. 7)* **For CR7-3, a flag set in the ladder effect's cleanup** (the disposition's example). The cleanup also runs when
  the verdict leaves *recoverable*, so the flag drops a refused screen's late grant before FR-010's guard.
  - Probe: R15 unmodified failed both rows under it, `expected [ 'renewal→recoverable', …(2) ] to include 'renewal→recovered'`.
  - R15 would then cover the flag instead of the guard. §2p's line would be reached by no committed case, and SC-030's
    counterfactual could not discriminate.
- *(rev. 7)* **For CR7-3, a compare-and-set on the attempt number** (`previous === attempt ? previous + 1 : previous`). It
  fixes the double advance, but both handlers still run their success and rejection branches. That means two
  `renewal→recovered` lines, and two classifications of one rejection.
- *(rev. 7)* **For CR7-4, keep the line and add the screen's state to it** (F16). The coordinator ruled that a refused
  screen's ignored grant is not a recovery, so the line goes.
- *(rev. 7)* **Leave R15's settle as it is, and add CR7-4's red as a new case.** R15 would then wait for a line that is never
  written, and time out under the fix. The same trap held N-8 in revision 6.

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

### Revision 5: a slow commit, the stall harness and R17 to R19

**Colours.**
- **Red** (new behaviour, observed failing three times at `ba8835b5`): R17 to R19.
- **Characterisation** (green before and after, unmodified):
  - the stall harness change: the adversarial file's 70 existing cases;
  - the genuinely cause-less `null`: the five cases of spec SC-022;
  - F-B: G5 and R16.
- An R-test that arrives green is a phase-4 failure. A characterisation case that arrives red is a finding, not a test to adjust.
  Either way, stop and report.

**The evidence: the reviewer's probes.** The review ran these in a scratch copy (`sr3304r4`, not committed) against the real
`react-oidc-context` 3.3.1 and `oidc-client-ts` 3.5.0. It ran three trees: the merge base `83590b35`, the head `ba8835b5`, and the
head with the validated fix (`fix2.diff`, the design of §2i).
- *400 ms stall*: a busy-wait in the render of the commit that carries `auth.error`. That is the stand-in wall's render on an
  authenticated wall, and `ReconnectingScreen`'s first render on a restart.
- *Forced*: the hook's 250 ms timer replaced by a microtask, which models the timer firing before the commit. It is deterministic,
  but it mocks the hook's own constant, so it stays a probe (§Alternatives rejected).
- *Redirect*: `signinRedirect` called once, and `expired→redirecting` logged. *Refused*: the not-authorized screen, and no
  redirect. *Recoverable*: `renewal→recoverable` and no redirect, with the wall still mounted on the gateway path, and
  "Reconnecting" on the restart path.

| Probe | Path | Screen and answer | Commit | Base `83590b35` | Head `ba8835b5` | Head with the fix |
|---|---|---|---|---|---|---|
| R0 | restart | wall, `Token is not active` | no stall | refused | refused | refused |
| R1 | restart | wall, `Token is not active` | 400 ms stall | **redirect** | **redirect** | refused |
| R2 | restart | wall, `Token is not active` | 120 ms stall (control) | refused | refused | refused |
| R3 | restart | wall, outage | 400 ms stall | **redirect** | **redirect** | recoverable |
| R4 | restart | non-wall, `User disabled` | 400 ms stall | **redirect** | **redirect** | refused |
| R5 | restart | wall, `Token is not active` | forced | **redirect** | **redirect** | refused |
| R6 | restart | wall, `invalid_client` | forced | **redirect** | **redirect** | refused |
| G0 | gateway | wall, `invalid_client` | no stall | refused | refused | refused |
| G1 | gateway | wall, `invalid_client` | 400 ms stall | **redirect** | **redirect** | refused |
| G2 | gateway | wall, outage | 400 ms stall | **redirect** | **redirect** | recoverable |
| G3 | gateway | wall, outage | forced | **redirect** | **redirect** | recoverable |
| E0 | expiry | wall, `Token is not active` | no stall | redirect *(no expiry renewal at base)* | refused | refused |
| E1 | expiry | wall, `Token is not active` | 400 ms stall | redirect *(no expiry renewal at base)* | **redirect** | refused |
| E2 | expiry | wall, `Token is not active` | forced | redirect *(no expiry renewal at base)* | **redirect** | refused |
| PROBE-1r4 | gateway, then the ladder | non-wall, `User disabled`, then outage, then `Token is not active` | no stall | ends refused, but the stand-in is mounted again, and the ladder sends 1 request while refused | refused; never mounted again; no ladder request | as head |
| PROBE-2 | gateway, then the ladder | wall, `invalid_client`, then outage | no stall | ends refused, but the stand-in is mounted again once, and the revoked client gets 1 more request | refused; never mounted again; no request | as head |
| PROBE-4 | library's renewal | wall, `invalid_client` | no stall | logged `invalid_client`, then `ErrorResponse` | `invalid_client` twice | as head |

How to read it:
- **F-A is pre-existing on the restart and gateway paths.** Probes R1, R3 to R6 and G1 to G3 redirect at base and at head alike.
- **At base, the E rows fail for a different reason.** There is no expiry renewal at base, so the expiry event itself redirects
  (premise 3b, FR-005). At head, probe E0 is fixed and only the slow or forced commit still redirects. Spec 516 carried the wait into
  `renewOnExpiry`.
- **The threshold is the wait.** Probe R2's 120 ms stall is clean everywhere.
- **The fix closes every row, and moves nothing else.** Every no-stall probe (R0, G0, E0) and every revision-4 probe reads the same
  under the fix as at head.
- **Repeated.** Probes R0, R1, R2, R5, G1 and E2 ran three more times at head, with identical results each time (`repeat.jsonl`). Probe E1 ran
  once. T030 observes R17 to R19 three times each.

The probe IDs in this table are the review's own, not this plan's R and G tests. The committed reds are probes G1, R1 and E1,
renumbered because this plan already has an R1 and a G1: probe G1 becomes **R17**, probe R1 becomes **R18**, and probe E1 becomes
**R19**. Each redirects at head. The offline probes (R3, G2) take the same fallback with a different cause. They are evidence for
spec US2 scenario 11, not committed cases.

**The stall harness change (declared; characterisation).** In `apps/kiosk-web/src/App.sessionExpiry.adversarial.test.tsx`:
1. A hoisted stall record, `{ ms: 0, fired: false }`, and a hoisted busy-wait.
2. `WallStandIn`, in the existing router mock, reads `useAuth()`, as production's wall pages do. When `stall.ms > 0`,
   `stall.fired` is false and `auth.error` is set, it marks the stall fired and busy-waits `stall.ms` during render. Its mount
   counting does not change.
3. `./features/auth/ReconnectingScreen` is mocked with a wrapper over the **real** component, through `importOriginal`. On a render
   with `stall.ms > 0` and the stall not yet fired, it marks the stall fired and busy-waits. It always renders the real screen with
   the same props, so every existing case sees the same DOM, *Try now* included.
4. Only the new block sets `stall.ms`. The block resets the record in its own `beforeEach` and `afterEach`, so the stall is inert
   for the 70 existing cases. The top-level `beforeEach` and `afterEach` are not edited.

The file's own `CAUSE_SETTLING_MS` (`:55`) and `outlastTheSettlingFallback` are the test's waits for an asserted absence, not the
hook's constant. They stay as they are. A wait 250 ms longer than the fallback now needs still rules out the late redirect
(ADR-0150), and editing them would edit helpers whose stability this revision's gate measures. *(Revision 6, review N-1:
they are renamed, with their values unchanged, so that they name what they bound. That is T034, a rename-only commit, and
revision 6's gate measures the stability again.)*

The reviewer's probe harness (`header.tsx`, `harness.tsx`) is the model. Its `ReconnectingScreen` mock replaced the real screen;
this one must wrap it.

**R17 to R19**, in a new `describe` inside the top-level block: *A slow commit cannot let the cause-less fallback pre-empt the
cause*. They use real timers, as the whole file does. Jitter does not matter, because none of them reaches the ladder.

| ID | Story | Test name | Setup → action → assertion | Colour at `ba8835b5` |
|---|---|---|---|---|
| **R17** | US2 (FR-013) | `A wall whose gateway renewal is refused stays not authorized when the commit that carries the cause is slow` | Wall; `automaticSilentRenew: false`; `expiresInSeconds: 3600`; token → `revokedClient`. Render, and settle on the stand-in. Set `stall.ms` to 400. `renewSession()` resolves `undefined`. Settle on a redirect or `identity-not-authorized`, then `outlastTheSettlingFallback()`. Assert, in this order: `stall.fired` is true; then `expectNeverRedirectedAndStillRefused()`. | **Red**: `signinRedirect` called once (probe G1). |
| **R18** | US2 (FR-013) | `A wall whose restart attempt is refused stays not authorized when the commit that carries the cause is slow` | `startRestart({ wall: true })`; token → `refusal(SESSION_ENDED)`; `stall.ms` 400, set **before** render (it fires in `ReconnectingScreen`, which the commit carrying the unclassified cause renders). Render; `settleOnAnOutcome()`; `outlastTheSettlingFallback()`. Assert as R17. | **Red**: `signinRedirect` called once (probe R1). |
| **R19** | US2 (FR-013) | `A wall whose expiry renewal is refused stays not authorized when the commit that carries the cause is slow` | Wall; `automaticSilentRenew: true`; `expiresInSeconds: 3`; token → `byBound({ unbounded: hold, bounded: refusal(SESSION_ENDED) })`. Count `accessTokenExpired` with a test-owned listener. Render; settle on the stand-in; set `stall.ms` to 400. Settle on the expired count being above 0, then on a redirect or `identity-not-authorized`; `outlastTheSettlingFallback()`. Assert as R17. | **Red**: `signinRedirect` called once (probe E1). |

- **The assertion order matters.** `stall.fired` comes first, so that a stall that never happened fails loudly instead of letting
  a case pass with nothing tested. `expectNeverRedirectedAndStillRefused()` is the file's existing helper. Its first line asserts
  `signinRedirect` was not called, so the red reads `expected "signinRedirect" to not be called at all, but actually been called
  1 times`.
- **Settling (ADR-0150).** Each case settles on a condition: the outcome, a test-owned event count, or DOM text. Its only fixed
  wait is the file's asserted absence, `outlastTheSettlingFallback()`. Every `waitFor` carries the file's `SETTLE` bound. Wrap
  nothing in `.catch(() => undefined)`, as the probe's E1 did: a settle that fails must fail the case.
- **Why 400 ms.** It has to exceed the removed 250 ms wait, with margin, for the red at head. Under the fix the outcome does not
  depend on it, and that is the property under test. The counterfactual in T033 shows that the three cases detect the timer.

**Expected counts.**

| File | At `ba8835b5`, after T029 and T030 | After T031 and T032 |
|---|---|---|
| Adversarial file | 73 cases: 3 red (R17 to R19), 70 green | 73 green |
| Frozen file | 15 green, unchanged | 15 green |
| `identityFailure.test.ts` | 34 green, unchanged | 34 green |
| Whole app | 580: 3 red, 577 green | 580 green |

### Revision 6: R20, G6 and R21, and the declared renames and comments

**Colours.**
- **Red** (new behaviour; each observed failing three times against `c46db92a`'s production code, on an assertion, not a
  timeout):
  - R20 (FR-014);
  - R21 ×2 (FR-015).
- **Characterisation** (green before and after, unmodified):
  - G6 ×2, across T039;
  - G5, R16 and the rest of the block *The resilience log names the cause*, across T042 (N-7);
  - every test in the touched files, across T034, T035 and T043 to T045;
  - SC-022's five cases and R17 to R19, across T039 and T040.
- An R-test that arrives green is a phase-4 failure. A characterisation case that arrives red is a finding, not a test to
  adjust. Either way, stop and report.

**Declared rename-only and comment-only edits, and how each is proved.**
- **T034, `App.sessionExpiry.adversarial.test.tsx`** (N-1, CR-f).
  - **The rename.** `CAUSE_SETTLING_MS` becomes `COMMIT_MARGIN_MS`, and `outlastTheSettlingFallback` becomes
    `outlastTheCommitAndItsEffects`, at every use, including the two bounds at `:1203` and `:1236`. The values stay: 250, and
    the helper's `+ 500`.
  - **The constant's comment** (`:82-84`) says what it bounds now. A redirect that a case rules out would come from the effects
    of the commit that carries the last change. For a failed renewal, that is the fallback, one microtask behind the cause.
    The margin outlasts that commit and its effects on a loaded machine (ADR-0150). It is not a wait of the hook's.
  - **`afterEach`'s comment** (`:449-450`). No timer of the hook's outlives the unmount any more. It says what the wait covers
    now: the continuations of the requests ended just above it, which run while the test still owns its spies and storage.
    The test-writer checks that this holds before writing it. If no reason holds, the wait still stays, because removing it
    would not be comment-only. The commit body says so, and the lead decides.
  - **`:787`** says the ladder's first attempt comes after the classification, not after "the settling fallback".
  - **The header** (`:8-10`) describes the frozen file's harness, plus the stall in `WallStandIn` and the wrapped
    `ReconnectingScreen`.
  - **CR-f.** The comments at `:474`, `:640-642`, `:796-797` and `:886-887` drop `FR-002`, `spec 051 FR-014`,
    `spec premise 3d(2)` and `FR-005's` and keep their why.
  - **Proof.** Reverse the rename with `sed` on the new file, and diff it against the file at the commit's parent. Every
    differing line is a comment line. The whole file is 75/75 before and after.
- **T035, `app/useSessionExpiry.test.ts`** (I-1).
  - `:309` says that the binding commits the cause with the `null`, and that `rerender` delivers it in the same commit as the
    pending bump. It carries no assumption ID.
  - `:320` either says what the 400 ms outlasts now (the fallback's commit and microtask), or goes. The
    `setTimeout(…, 400)` line itself stays as it is.
  - **Proof.** `git diff` shows only those comment lines. The file is 15/15 before and after.
- **T043 to T045, production comments** (I-1, N-2, N-9, CR-e).
  - **Proof.** `pnpm --filter @smart-sentinel-eye/kiosk-web build` at the commit's parent and at the commit gives `.js`
    assets with the same hashed names and the same `shasum`. The minifier drops comments. Compare the `.js` files only, not
    source maps. If they differ, the commit is not comment-only: stop and report.

**R20 and G6**, in `apps/kiosk-web/src/app/useSessionExpiry.test.ts`, in a new `describe`: *A ladder attempt's rejection is
classified like any other answer*.
- Its own `beforeEach` clears both storages, silences `console.info`, and pins `Math.random` to 0.5, so the first wait is 2 s.
  Its `afterEach` calls `vi.restoreAllMocks()`.
- **A declared exception to the real-binding rule** (spec premise 4b). These cases use the file's hand-built `authWith` with a
  `signinSilent` that rejects. The real binding never rejects, so this path is reachable only this way, and this is the shape
  `App.test.tsx`'s doubles take. The commit body says so.

| ID | Story | Test name | Setup → action → assertion | Colour at `c46db92a` |
|---|---|---|---|---|
| **R20** | US1 (FR-014) | `A ladder attempt rejected because the session ended asks a session-bound screen to sign in instead of shutting it out` | `authWith` with `scope: 'openid'`, not authenticated, `WAS_AUTHENTICATED_STORAGE_KEY` set. `signinSilent` rejects with `TypeError('Failed to fetch')` until switched, then with `new ErrorResponse({ error: 'invalid_grant', error_description: 'Token is not active' })`. Render the hook. Settle on `identityFailure` being `'recoverable'` (the restart attempt's outage). Switch the rejection. Settle on **either** `signinRedirect` having been called **or** `identityFailure` being `'refused'`. That condition holds before and after the fix, so the red is an assertion. Assert, in this order: `signinRedirect` called once; with `{ state: { returnTo: window.location.pathname } }`; `identityFailure` is `undefined`. | **Red**: `… to be called 1 times, but got 0 times` on `signinRedirect`. The ladder's `.catch` ruled it refused. |
| **G6** | US1 (FR-002) | `A ladder attempt rejected for $answer still shuts the screen out` (`it.each`: *a wall whose grant ended*, scope `openid offline_access`, `Token is not active`; *a disabled account*, scope `openid`, `User disabled`) | As R20, with the row's scope and rejection, and the same either-or settle. Assert: `identityFailure` is `'refused'`; `signinRedirect` never called. | Green before and after. |

**R21**, in `App.sessionExpiry.adversarial.test.tsx`, in a new `describe` inside the top-level block: *An answer is acted on
once*. Real binding and library, as the whole file is.
- A new file-scope constant is allowed: the age that puts the redirect guard past its 60 s window (60 s plus a margin), named,
  with a one-line *why*. The hook's own constant is not exported, and exporting it would change production. Declare the
  constant in the commit body.
- The unrelated state change is a held renewal. `renewSession()` with the token answer set to `hold`, which ignores the abort
  signal, so the request never ends while the case runs. The binding dispatches `NAVIGATOR_INIT` before it calls the manager.
  That keeps `auth.error` and rebuilds `auth` (§Facts). Use `hold`, not `hang`: `hang` aborts at the 2 s bound, and its
  `ErrorTimeout` would be a new answer inside the window.
- The redirect being ruled out would come from the effects of `NAVIGATOR_INIT`'s commit. The case settles on the held request
  existing, then outlasts T034's margin (ADR-0150's asserted absence).

| ID | Story | Test name | Setup → action → assertion | Colour at `c46db92a` |
|---|---|---|---|---|
| **R21** | US1 (FR-015) | `A screen that showed Session expired is not sent to sign in by a later change that carries no new answer ($source)` (`it.each`: *its own renewal's answer*; *the library's renewal, reported twice*) | Non-wall. The first row uses `automaticSilentRenew: false` and `expiresInSeconds: 3600`; the second uses `true` and `61`. Token → `refusal(SESSION_ENDED)`. Set the redirect guard to now in `sessionStorage`. Render, and settle on the stand-in. First row only: `renewSession()` resolves `undefined`. Both rows: settle on the *Session expired* heading, then on `verdictsLogged()` reaching the row's count (1, or 2 for the library's raw and wrapped deliveries). Outlast the margin. Assert that `signinRedirect` has not been called, and note `verdictsLogged().length`. Then set the guard past its window; token → `hold`; call `void renewSession()`. Settle on one held request; outlast the margin. Assert, in this order: `signinRedirect` not called; `verdictsLogged().length` unchanged; the *Session expired* heading still shown. | **Red**: `expected "signinRedirect" to not be called at all, but actually been called 1 times`. The re-run classifies the same error again, finds the guard stale, and redirects. |

- **After the case.** The top-level `afterEach` ends the held request while the app is still mounted. Its answer is a new
  object, classified interactive, so it may redirect then, after every assertion. That is correct behaviour for a new answer
  with a stale guard, and it touches no assertion.

**R12 and R13 are not touched.** The coordinator chose option (b) of spec §Revision 6 item 3. Their post-refusal
`renewSession()` and its logged answer are the behaviour revision 4 decided, and they stay as committed. The amendment that
option (a) would have made is described in spec §Revision 6 item 3, for follow-up F17. T038 and T041 are withdrawn.

**Expected counts.**

| File | After T034 to T037, against `c46db92a`'s production code | After T039 to T045 |
|---|---|---|
| Adversarial file | 77 cases: 2 red (R21 ×2), 75 green | 77 green |
| `useSessionExpiry.test.ts` | 18 cases: 1 red (R20), 17 green (G6 ×2 among them) | 18 green |
| Frozen file | 15 green | 15 green |
| `identityFailure.test.ts` | 34 green | 34 green |
| Whole app | 587: 3 red, 584 green | 587 green |

These are the counts under option (b), which is the decision. No case is amended, and R12 and R13 stay green throughout.

### Revision 7: R22, R23, G7, R15's amendment and T047-6's edit

**Colours.**
- **Red** (new behaviour). Each is observed failing three times against `54c9639c`'s production code, on an assertion, not a
  timeout:
  - R22 ×2 (FR-017);
  - R23 ×2 (FR-018);
  - R15 ×2 as amended (FR-010 as amended).
- **Characterisation** (green before and after, unmodified):
  - G7, across T055;
  - the three cases of *A ladder attempt's rejection is classified like any other answer*, across T051's edit;
  - the whole suite, across T057, whose built bundle is also byte-identical;
  - across T054 to T056:
    - R12 to R14 and R16 to R21;
    - SC-022's five cases;
    - the *Expiry* block, Probe 2's three rows included;
    - the ladder block.
- An R-test that arrives green is a phase-4 failure. A characterisation case that arrives red is a finding, not a test to
  adjust. Either way, stop and report.

**How CR7-1 was verified, and what R22 reuses.** A throwaway copy of the adversarial file carried one extra case. It was
deleted, and never committed.
- **The case.** `startRestartWhoseExpiryFiresFirst({ wall })`; token → `refusal(SESSION_ENDED)`; `renderApp()`;
  `settleOnAnOutcome()`; `outlastTheCommitAndItsEffects()`. Then it asserted `requests()` and `verdictsLogged()`.
- **At `54c9639c`**, three runs, both rows red: `AssertionError: expected 2 to be 1`. The log read:
  - non-wall: `["restart→silent","renewal→interactive","expired→redirecting"]`, one redirect;
  - wall: `["restart→silent","renewal→refused","renewal→refused"]`, no redirect.
- **With §2n applied in the working tree only**, three runs, both rows green. The non-wall log read
  `["renewal→interactive","expired→redirecting"]`, and the wall log read `["renewal→refused"]`.
- **Under §2n, these stayed green:**
  - the adversarial blocks *Expiry* and *A spent session reaches sign-in through every renewal the hook starts* (16/16);
  - `App.sessionExpiry.test.tsx`, `App.test.tsx` and `app/useSessionExpiry.test.ts` (48/48).

  A whole-suite run under §2n was started and lost to a machine reboot. T058's full run covers it.
- **How the race is forced.** The gated store (§Facts) holds the provider's first read until the expired event has fired. So
  the expiry's renewal always starts before the restart effect can run, and no stall is needed. It is deterministic.

**R22**, in `App.sessionExpiry.adversarial.test.tsx`, a new `it.each` in the existing `describe('Expiry')`, placed after
Probe 2 (`:813-835`), whose setup it reuses. Real binding and library.

| ID | Story | Test name | Setup → action → assertion | Colour at `54c9639c` |
|---|---|---|---|---|
| **R22** | US2 (FR-017) | `A restart whose expiry fires first presents its stored grant once, for $name` (`it.each`: *a non-wall screen whose session ended*, `wall: false`, `renewal→interactive`; *a wall display whose grant ended*, `wall: true`, `renewal→refused`) | `startRestartWhoseExpiryFiresFirst({ wall })`. Token → `refusal(SESSION_ENDED)`. `renderApp()`. `settleOnAnOutcome()`, then `outlastTheCommitAndItsEffects()`. Assert, in this order: `requests()` is 1; `verdictsLogged()` equals `[<the row's line>]`. | **Red**: `expected 2 to be 1` on `requests()`, both rows. The restart effect sent the stored grant again. |

- **No outage row.** After an outage the ladder's first attempt is a legitimate second request, 1.4 s to 2.6 s later. Counting
  before it would be a margin against the clock, F19's class of test. §2n covers that path with the same line.
- Each row's outcome (the redirect count) is Probe 2's, which stays as it is.

**R15, amended (declared; behaviour-changing; decided by the CR7-4 disposition).** These are the two rows at
`App.sessionExpiry.adversarial.test.tsx:1249-1293`. Only this changes:
- **The settle.** Before the grants are released (`:1283`), count the library's `userLoaded` events, as the file already does at
  `:846`. Replace `await waitFor(() => expect(verdictsLogged()).toContain('renewal→recovered'), SETTLE);` (`:1285`) with a
  settle on that count passing 0. The library raises `userLoaded` when it stores the grant, before the renewal resolves.
  - The joined row still awaits `ladderJoined`.
  - Both rows still outlast the margin before asserting (ADR-0150's asserted absence).
- **One assertion added, after the existing three:** `expect(transitions()).not.toContain('renewal→recovered')`.
- **The name** gains what it now asserts, for example
  `A ladder attempt granted after the screen was refused neither brings the wall back nor logs a recovery ($attempt)`.
- **Nothing else moves.** The setup, the holds, the releases and the three existing assertions stay byte-for-byte.
- **Colour at `54c9639c`: red**, both rows, on the added assertion. The ladder's handler logs the line before its guard.
- **Why it discriminates at head.** Under §2o the attempt is still current when its grant lands. So reverting §2p alone turns
  it red again. Under the cleanup flag that was rejected, it would not (§Alternatives rejected).

**G7 and R23**, in `apps/kiosk-web/src/app/useSessionExpiry.test.ts`, on the file's hand-built `authWith`. **This is a declared
exception to the real-binding rule** (spec premise 4b).
- G7 drives the ladder's `.catch`, which only a rejecting `signinSilent` reaches.
- R23 calls `retryNow()` during an attempt. Through the screen, "Signing in…" hides *Try now* during an attempt (F10), so the
  hook's API is the only way in.
- The commit body says so.

| ID | Story | Test name | Setup → action → assertion | Colour at `54c9639c` |
|---|---|---|---|---|
| **G7** | US3 (FR-006, FR-014) | `A ladder attempt rejected because the provider is away advances the attempt and sends nobody to sign in` | In the existing `describe` *A ladder attempt's rejection is classified like any other answer*, whose `beforeEach` pins `Math.random` to 0.5. `WAS_AUTHENTICATED_STORAGE_KEY` set; `authWith` with `scope: 'openid'` and a `signinSilent` that always rejects `TypeError('Failed to fetch')`. Render the hook. Settle on `attempt` 1 (the restart attempt's outage), then on `attempt` 2 (the first ladder attempt's rejection, 2 s later). Assert: `identityFailure` is `'recoverable'`; `signinRedirect` never called. The next wait is 4 s, so nothing moves the number under the assertion. | Green before and after. |
| **R23** | US3 (FR-018) | `Try now while an attempt is out advances the attempt once when that attempt $outcome` (`it.each`: *resolves null*, the binding's failure shape; *rejects for an absent provider*, `TypeError`, the double's) | A new `describe`, *Try now while an attempt is out*, with R20's `beforeEach` and `afterEach` (storage cleared, `console.info` silenced, `Math.random` pinned to 0.5; `vi.restoreAllMocks()`). `WAS_AUTHENTICATED_STORAGE_KEY` set. `signinSilent`: the first call rejects `TypeError` (the restart attempt); every later call returns a promise the test holds, and settles only when told. Render. Settle on `attempt` 1, then on `signinSilent` having been called twice (the first ladder attempt, held). `act(() => result.current.retryNow())`. Then, inside `act`, await a `window.setTimeout(…, 0)` queued after it. It cannot run before the ladder's own 0 ms timer, queued earlier, so the new attempt has started. Assert `signinSilent` is still called twice (it joined, FR-012). Settle the held promise inside `act`, as the row says. Settle on `attempt` not being 0. Assert `attempt` is 1. | **Red**: `expected 2 to be 1`, both rows. Both handlers advanced the number. |

- **Why R23 cannot pass by load.** Every later attempt is held forever, so nothing else can move the number. The new attempt is
  known to have joined before the held promise settles: the order is fixed by a timer, not by a duration.
- **What the probe used.** The throwaway unit probe was close to this. It waited 100 ms of real time where R23 awaits the
  queued 0 ms timer. Under heavy load that wait could let the held promise settle before the new attempt joined, which makes
  the case pass at head. The queued timer removes that.

**T047-6, declared edit, `app/useSessionExpiry.test.ts:370`.** Drop `{ timeout: 8_000 }` from `ladderRejecting`'s settle.
- The workspace default is 10 s (`src/test/setup.ts:37`), and `LADDER_TEST_TIMEOUT` (20 s) still covers both settles.
- Not an assertion edit.
- **Proof**: the three cases of that `describe` are green before and after, and `git diff` shows that one argument removed,
  with whatever line joins prettier makes.

**Expected counts.**

| File | After T049 to T053, against `54c9639c`'s production code | After T054 to T057 |
|---|---|---|
| Adversarial file | 79 cases: 4 red (R22 ×2, R15 ×2 as amended), 75 green | 79 green |
| `useSessionExpiry.test.ts` | 21 cases: 2 red (R23 ×2), 19 green (G7 among them) | 21 green |
| Frozen file | 15 green | 15 green |
| `identityFailure.test.ts` | 34 green | 34 green |
| Whole app | 592: 6 red, 586 green | 592 green |

The baseline at `54c9639c` is 587, with 77 in the adversarial file and 18 in the unit file (T046, attempt 2). Revision 7 adds
R22 ×2 and R23 ×2 + G7. R15's amendment changes no count.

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

*(Revision 5.)* No new step. A commit slower than 250 ms cannot be produced on demand in a browser without instrumenting the page,
and that instrumentation would be R17 to R19 again. They discharge FR-013 against the real binding. If the lead re-runs T011's
step 3 as a smoke check of the changed `null` branches, it goes on the PR as an addition to T011's note.

*(Revision 6.)* No new step.
- R20's path needs a `signinSilent` that rejects, which the pinned binding never produces in a browser.
- R21 needs a redirect guard older than 60 s, then a state change that carries no new answer. It already drives the real
  binding and the real library, and discharges FR-015.
- If the lead re-runs T011's step 3 as a smoke check of the changed effects, it goes on the PR as an addition to T011's note.

*(Revision 7.)* No new step (spec, *Independent end-to-end test procedure*).
- R22's order needs a main thread blocked for about a second at load. The gated store produces that order through the real
  binding and library.
- R23 is unreachable through the screen (F10).
- R15 as amended drives the late grant through the real binding and library.
- If the lead re-runs T011's step 2 (US3, the ladder) as a smoke check of §2o, it goes on the PR as an addition to T011's
  note.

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
  - *(revision 5)* §2i: no `CAUSE_SETTLING_MS` and no timer is left on a `null` branch. The fallback effect is declared after the
    `auth.error` effect, acts once per bump whatever its re-runs, and queues a microtask rather than calling from the effect
    body. `renewalInFlight` stays held until that microtask runs. The ladder's `null` branch is unchanged. The comments that
    described the wait are corrected, and no `REVIEW-FIX` marker survives.
  - *(revision 5)* The stall harness change is inert while `stall.ms` is 0, wraps the real `ReconnectingScreen` rather than
    replacing it, and touches neither top-level hook. R17 to R19 assert that the stall fired before anything else.
  - *(revision 5)* F-B: `describeCause` returns a string by construction, and its results for string, empty and missing names
    are unchanged.
  - *(revision 6)* §2j: the ladder's `.catch` classifies with the grant, and its recoverable branch still only advances the
    attempt. Refused and interactive go through `beginReauthentication`. The ladder's dependencies gained nothing that changes
    with `auth`. The ref to `beginReauthentication` is written in an effect, not during render.
  - *(revision 6)* §2k: the classified-object ref is written inside the microtask, not in the effect body. The cleanup, the
    effect's order and the fallback effect are unchanged. The renew-error event's path does not consult the ref.
  - *(revision 6)* N-7: `describeCause`'s non-object branch returns `typeof cause`, and nothing else in it moved.
  - *(revision 6)* T034, T035 and T043 to T045 are rename-only or comment-only, as their stated proofs show. No comment names a
    spec, requirement, task or issue number, or retells a defect's history.
  - *(revision 6)* R20 and G6 are the only cases on a rejecting double, and say so in their commit. R21 settles on conditions
    and outlasts the margin before asserting an absence (ADR-0150).
  - *(revision 6)* R12 and R13 are unchanged, and nothing from §2l was built (option (b)).
  - *(revision 7)* §2n: `silentAttempted` is set only after `renewOnExpiry`'s guard, so an expiry that renews nothing does not
    stop the restart attempt. A mid-run expiry is unaffected.
  - *(revision 7)* §2o: the counter moves only in a run that schedules an attempt, so a refusal that lands while an attempt is
    out leaves that attempt current. Both handlers check it first. The ladder's dependencies are unchanged, and the ref is
    written in the effect, not during render.
  - *(revision 7)* §2p: `renewal→recovered` is below the refused guard, and nothing else in the success branch moved.
  - *(revision 7)* §2q and §3: comment-only, as the bundle proof shows. The docblock now sits on the error effect, and claims
    ordering only against the null fallback.
  - *(revision 7)* R22 asserts a count only where no legitimate second request can follow. R23 orders its settle by a queued
    timer, not a duration. R15's amendment changes only its settle, its name and one added assertion. T047-6's edit removes one
    argument. G7 and R23 are the only new cases on the hand-built double, and say so in their commits.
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
  - *(revision 5)* No route is left by which a cause-less fallback acts before a cause that was committed with its `null`, on the
    restart, gateway or expiry path, so a slow commit cannot send a refused or offline wall to sign-in. The ordering rests on
    spec A9; check that the reds drive the real binding, so a binding upgrade that broke it would fail them.
  - *(revision 6)* No answer is acted on twice. A stale `auth.error` cannot redirect a screen once its loop guard has gone
    stale, and a new failure is never mistaken for one already classified. Every classification uses the grant, so no path
    shuts a spent session out.
  - *(revision 6)* `describeCause` cannot write a caller's text into the log, whatever the cause's type.
  - *(revision 6, option (b))* A refused screen's late 401 runs one renewal, joined by the gateway's single flight. Its answer
    is logged and ignored, and nothing it says moves the screen (R12, R13). Stopping that request is follow-up F17.
  - *(revisions 5 and 6 together)* The revision-5 delta (T029 to T032) has had no security pass, so the items above for
    revisions 5 and 6 are reviewed in one pass, at T048.
  - *(revision 7; does a fix touch a classification or redirect path?)*
    - **§2o does**, narrowly. It gates the ladder's `.catch` hand-off to `beginReauthentication`, which classifies and, for
      *interactive*, can call `signinRedirect`. It also gates the success branch's verdict clear. Check three things:
      - a dropped answer is one the newer attempt also receives, through the joined promise, or asks for again;
      - a refusal still reaches FR-010's guard;
      - no route to `signinRedirect`, and no verdict clear, is added.
    - **§2n does not.** It changes no classification and no redirect condition. It removes a second presentation of the
      stored grant, and the one answer left takes the same path. Include it as context.
    - **§2p and §2q do not**: a log line below an existing guard, and comments.
    - So the security pass for revision 7 is one narrow item, T060, on §2o.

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
  It is unreachable, which is why it goes here and is not fixed in this slice. *(Revision 6, review CR-a: fixed in this slice
  after all (§2j, FR-014), because refused is now final and the hand-built doubles do reach it. F6 keeps the removal of the
  unreachable branches and the move off the rejecting double.)*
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
  *(Revision 6, review CR-c; filed as one follow-up with F15.)* At expiry, the expiry renewal can send a second `refresh_token`
  request while the library's automatic renewal is pending without a bound (F2). Under rotation, the later answer is
  `invalid_grant` for a spent token. It is ruled refused, and refused is final, so the device would be shut out.
- **F16** *(revision 6; review CR-d / N-3)*: `renewal→recovered` is logged before the refused guard in the ladder's success
  branch, so a refused screen's log can say "recovered". FR-010 keeps the line as it is today. Add the screen's state to it, so
  that a reader of the log cannot take an ignored grant for a recovery.
- **F17** *(revision 6; review N-8; option (b) of spec §Revision 6 item 3)*: on a refused screen, a 401 that lands after the
  refusal runs the gateway renewer. The renewer sends one `refresh_token` request, whose answer is logged and ignored. A
  refused client need not be asked again. The design withdrawn here is the starting point: §2l, with R12 and R13 rewritten as
  its reds, as spec §Revision 6 item 3 (a) describes.

*Revision 7 changes these:*
- **F4** *(extended; reviews SEC-1 and CR7-6, both pre-existing, both the same at the merge base `83590b35`)*. Two cause-less
  fallbacks can redirect later with no verdict recorded.
  - **SEC-1: a cause-less "Session expired" is not a resting state.** On a fresh guard, `askForSignIn` sets `sessionExpired`
    and records no verdict. The mid-run fallback effect re-runs `beginReauthentication()` on every change of `auth`, so once
    the guard is 60 s old it redirects, with no new answer.
    - *Red-test shape, R21's on the mid-run path.* A non-wall screen that has held a session this page's life, with a fresh
      redirect guard, loses its user with no cause (`removeUser()`), and shows "Session expired". Age the guard past its
      window, as R21 does. Then make a state change that starts none of the hook's renewals, such as a second `removeUser()`.
      A held `renewSession()`, R21's stimulus, would hold the in-flight mark and hide the defect. Expect no `signinRedirect`,
      and "Session expired" still shown. At `54c9639c` this should redirect once.
  - **CR7-6: the mid-run fallback is not ordered after a cause.** It calls `beginReauthentication()` synchronously in its
    effect body. The error effect only queues a microtask. So a commit that carries both a cause and the mid-run trigger
    redirects before the cause is ruled.
    - *Red-test shape.* One commit carrying a refused cause on `auth.error` that nothing has ruled yet (no raw renew-error
      event, no in-flight mark), together with the mid-run trigger: unauthenticated, not loading, no navigator, signed in this
      life. Expect not authorized, and no `signinRedirect`.
    - The library's own renewal is not such a source: its raw event rules the cause synchronously, before any commit. The
      issue's first step is to find a real source with the pinned libraries. If none exists, it records CR7-6 as unreachable
      there and keeps the shape for a binding upgrade.
  - A wall reaches SEC-1 only through F4's existing entries (T048). The fix belongs with F4's decision about what a wall shows
    on a cause-less path.
- **F10** *(narrowed)*: the double advance is fixed here (§2o, FR-018). F10 keeps the UX finding alone: "Signing in…" covers
  *Try now* during each attempt of up to 10 s.
- **F16** *(withdrawn; review CR7-4)*: a refused screen no longer writes `renewal→recovered` (§2p), so there is no line to
  annotate. Do not file it.
- **F18** *(new; review CR7-2, accepted in writing; with the SEC-lead)*. A grant with no refresh token makes
  `renewOnExpiry` and the ladder call `signinSilent`, which takes the hidden `prompt=none` iframe. `silent_redirect_uri`
  defaults to `redirect_uri`. The iframe's `login_required` is not a recognised code, so it is classified *recoverable*, and
  the ladder never ends. Before this branch the screen redirected to sign-in.
  - **Not reachable with the shipped realm.** `src/AppHost/Realms/smart-sentinel-eye-realm.json` leaves `use.refresh.tokens`
    at its default (on) for both `kiosk-web` and `kiosk-wall`, and the wall also asks for `offline_access`.
  - **Fix direction:** fall through to re-authentication when the stored user holds no `refresh_token`.
  - **The SEC-lead to probe in the same issue, unverified.** A screen with `wasAuthenticated` set but no stored user takes the
    same iframe path. Does `onSigninCallback` then run inside the iframe and clear the page's redirect guard, since
    `sessionStorage` is shared? Drive a restart with `sse.auth.wasAuthenticated` set and no `oidc.user:*` entry against the
    real library, and watch `sse.auth.redirectGuard`.
- **F19** *(new; review T047-1)*: tests that assert wall-clock margins and fail under load.
  - *Try now at the ceiling makes one attempt at once and then waits the first wait again*
    (`App.sessionExpiry.adversarial.test.tsx:1112-1130`) asserts under 1 s from the click to the request, and a next wait
    under the first wait plus 500 ms. It failed at load 84.67 (T046 attempt 1), and once in the adversarial pass
    (`expected 1450 to be less than 1000`).
  - `CellPageLabelAge.test.tsx`, spec 204's timing test, failed at load 109 in the same gate.
  - The remedy is ADR-0150's: settle on conditions, or derive the bound from the schedule rather than from a margin.
- **PR wording, not follow-ups** (reviews CR7-5 and SEC-2, accepted):
  - say "each error object is classified once", not "an answer is acted on once". The library's failure arrives as two
    objects, and R21's `verdicts: 2` records it;
  - say that `describeCause` logs `typeof` for non-object causes and names, and OAuth codes verbatim and structured. It sets
    no length or charset limit.

## Complexity Tracking

None.


**Amendment 2026-12-26 (#3446):** option (b) is superseded. A refused screen sends Keycloak nothing more: the registered renewer answers `undefined` without a request while the verdict is refused (plan §2l, now built). R12 and R13 were rewritten accordingly.

**Amendment 2026-12-26 (#3451):** assumption A3 is decided. On a session-bound (non-wall) grant `invalid_grant` / `Session not active`, an administrator's sign-out, is interactive and goes to sign-in like `Token is not active`. A wall and a grant that outlives the session stay refused; `User disabled` and every other refusal stay refused. Wherever this spec or plan records `Session not active` as refused or "unchanged (A3)", including plan rows G3 and the outcome table, this amendment supersedes it.
