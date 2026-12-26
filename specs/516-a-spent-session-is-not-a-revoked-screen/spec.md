# Feature Specification: A spent session is not a revoked screen, the retry ladder backs off, and expiry never sends a screen away

**Feature Branch**: `fix/3304-kiosk-session-expiry`

**Created**: 2026-12-13

**Status**: Revision 7 (2026-12-14), after the three phase-6 reviews of `fb41877a` (§Revision 7). No `[NEEDS CLARIFICATION]`
markers remain; nine marked assumptions (A1 to A9) stand in for them. Revision 1 (2026-12-13) is `ddade046`; revision 2 is
`5fd65650`; revision 3 is `e4eb856b`; revision 4 is `5640ed69`; revision 5 is `6d6048a1`; revision 6 is `a9cdfc87`, with
N-8 decided in `e938983c`.

**Issue**: #3304. **Lane**: autonomous (ADR-0144), `agent:ready`. **Phase-4a colour**: red (behaviour-changing). Revisions 4
to 7 also declare characterisation work (§Revision 4 to §Revision 7, *Phase-4a colours*).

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
wall mounted. That is an availability gain, not a latency change. *(Revision 5: the cause-less fallback now runs one commit after
a failed renewal instead of 250 ms after it. That is session handling, not the event-to-overlay path; no leg changes.)*
*(Revision 6: no leg changes. Its two fixes decide how a renewal's answer is classified. Neither runs on the event-to-overlay
path.)* *(Revision 7: no leg changes. Its fixes decide how many token requests a restart sends, which ladder attempt acts on
an answer, and where a log line sits.)*

## Revision 7: one attempt per stored grant, one handler per answer, and no recovery logged on a refused screen

Three phase-6 reviews of `fb41877a` found no blocker:
- the `/code-review high` on the whole branch (CR7-1 to CR7-6);
- the T047 frontend delta review of revision 6 (T047-1 to T047-9);
- the T048 security pass over revisions 5 and 6 (SEC-1, SEC-2 and the SEC-lead).

All three are in `.claude/worktrees/_lane/review_3304.md`. The dispositions are the coordinator's, in section *Dispositions
after the three phase-6 reviews at fb41877a → revision 7*, and are not reopened here. One choice inside them is this
revision's, and is argued in item 2. The review IDs are the reviews' own. The new tests continue this spec's numbering: R22,
R23 and G7. Line numbers are at `54c9639c`.

**1. A restart could present its stored grant twice (CR7-1).**
- **The mechanism, verified in the code.** Premise 3d(2): on a restart with a stale stored grant, the library's expired event
  can fire before the restart attempt starts.
  - The event runs `renewOnExpiry` (`useSessionExpiry.ts:222-238`). It sends a renewal and holds the in-flight mark, but
    leaves `silentAttempted` false. Only the restart effect sets that (`:333`).
  - For that renewal the binding dispatches `NAVIGATOR_INIT`, which sets `isLoading` and `activeNavigator`. `INITIALISED`
    changes neither (`react-oidc-context.js:19-40`). So the restart effect returns at `:330` without recording an attempt.
  - The renewal is refused or ended. The binding dispatches `ERROR` and `NAVIGATOR_CLOSE` and resolves `null` (A9). The
    single flight has cleared its promise (`:106-108`).
  - In the commit that carries all of that, the error effect and the null fallback each queue a microtask (`:279`, `:294`).
    The restart effect is declared after both, and runs synchronously in the same passive flush (`:329-355`). It finds
    nothing loading and no attempt recorded. So it sends a second request with the same dead refresh token, before the
    cause has been classified.
  - The null fallback's microtask then clears the in-flight mark (`:295`) while that second request is still out.
- **Observed.** A throwaway probe (deleted, not committed) appended this case to the adversarial harness. It ordered the
  expiry first with the harness's existing `startRestartWhoseExpiryFiresFirst` (`App.sessionExpiry.adversarial.test.tsx:341-353`)
  and counted token requests once the outcome had settled.
  - At `54c9639c`, three runs, both rows: `AssertionError: expected 2 to be 1`. The non-wall screen logged `restart→silent`,
    `renewal→interactive`, `expired→redirecting`. The wall logged `restart→silent`, `renewal→refused`, `renewal→refused`.
  - With the decision below applied in the working tree only: one request and one verdict line, three runs each. These
    stayed green under it:
    - the adversarial blocks *Expiry* and *A spent session reaches sign-in through every renewal the hook starts* (16 cases);
    - the frozen file, `App.test.tsx` and `app/useSessionExpiry.test.ts` (48 cases).
- **The harm.** A refused wall presents its revoked grant twice, and logs `renewal→refused` twice. A spent non-wall session
  presents its dead refresh token again while the page navigates away. The in-flight mark is cleared while a request is out.
- **Reach.** It needs premise 3d(2)'s main thread blocked for about a second: plausible on a weak kiosk device, not observed.
  §Edge Cases accepted "one extra token request" in this race from revision 1. Revision 3's single flight (FR-012) does not
  cover it, because the two requests run one after the other, not at once. The coordinator rules it a gap in R11's "one
  request".
- **Decision (FR-017).** The renewal that the expiry starts is the restart's one attempt: `renewOnExpiry` sets
  `silentAttempted` when it sends. This is one line. The other candidate, a restart effect that stands down while a renewal is
  out or a verdict stands, also leaves a `null` with no cause free to renew again (plan §2n).

**2. *Try now* during an attempt advanced the ladder two rungs (CR7-3).**
- **The defect.**
  - Pressing *Try now* while a ladder attempt is out moves the attempt number to 0. The ladder effect (`:395-426`) re-runs,
    and its 0 ms attempt joins the request in flight (FR-012).
  - The answer then reaches two continuations: the replaced attempt's and the new one's. Each advances the attempt number,
    so 0 becomes 2, and the next wait is the second rung, not the first. That breaks US3 scenario 4 and the hook's own
    contract (`:62-72`).
- **Reach.** Through the screen it is latent. With the real binding, "Signing in…" covers *Try now* while an attempt is out
  (`App.tsx:54`, F10). The ladder is this branch's own code, so it is fixed here.
- **Observed.** A throwaway unit probe (deleted, not committed) held a ladder attempt, called `retryNow()`, saw no second
  request, then settled the held attempt. At `54c9639c`, three runs, both rows (`null`, and a `TypeError` rejection):
  `attempt` 2, `AssertionError: expected 2 to be 1`. Under the decision below: 1.
- **Decision (FR-018).** Only the newest attempt that awaits an answer acts on it.
  - An attempt is replaced when the ladder schedules a newer one, and only then.
  - A change of verdict does not replace it. A refusal that lands while an attempt is out is still handled by FR-010's guard,
    as before.
- **Not the cleanup flag that the disposition gave as an example.** A flag set in the effect's cleanup also drops the answer
  when the verdict leaves *recoverable*.
  - A probe with that flag in the working tree failed R15, unmodified, on both rows:
    `expected [ 'renewal→recoverable', …(2) ] to include 'renewal→recovered'`. The flag dropped the late grant before it
    reached the refused guard.
  - So R15 would stop exercising the guard that FR-010 rests on. Item 3's red could then no longer tell its own fix apart.
  - A counter that moves only when an attempt is scheduled kept R15 green, unmodified. So did *Try now at the ceiling* and the
    StrictMode case. The design is plan §2o.

**3. A refused screen logged a recovery (CR7-4).**
- **The defect.** The ladder's success branch logs `renewal→recovered` (`:406`) before the refused guard (`:408`).
  - Revision 6 accepted this (CR-d / N-3), because FR-010 said that each answer is "logged as it is today". It filed F16.
  - The coordinator now reverses that: `renewal→recovered` says the screen recovered, and a refused screen has not.
- **Decision.** FR-010 is amended: a grant that a refused screen ignores is not logged. The line moves below the guard.
  - F16 is withdrawn: the line it would have annotated no longer appears.
- **R15 changes with it, declared.** R15's two rows (`App.sessionExpiry.adversarial.test.tsx:1249-1293`) settle on
  `renewal→recovered` (`:1285`). Under this decision that line is never written, so the settle would time out.
  - A committed test may change once someone has decided that the behaviour it encodes moves. This disposition is that
    decision.
  - R15 settles on the grant having arrived instead. It keeps every final assertion, and adds one: no `renewal→recovered`.
  - The amended R15 is this item's red.

**4. A characterisation the ladder lacked (T047-7).** No test pins that a ladder attempt rejected for an outage advances the
attempt number. G7 does: a `TypeError` rejection moves it from 1 to 2, with no redirect. It is green before and after item
2's fix, which touches that branch.

**5. A hand-tuned wait goes (T047-6).** `{ timeout: 8_000 }` on the settle in `ladderRejecting` (`app/useSessionExpiry.test.ts:370`)
is dropped.
- The workspace's `asyncUtilTimeout` is 10 s (`src/test/setup.ts:37`). That outlasts the ladder's 2 s first wait.
- This is a declared test edit, not an assertion edit. The file's cases are green before and after.

**6. Comments that say what holds now (T047-2, T047-3, T047-9b, CR7-6).** These are comment-only, and the built bundle is
byte-identical.
- **T047-2.** The renewer's `null` comment (`:202`) is wrapped to the file's width. It says "the in-flight mark" where it says
  "the guard", because "guard" is the redirect guard's word in this file.
- **T047-3.** `lastClassifiedError`'s comment and ref (`:270-271`) move above the error effect's docblock (`:252-269`), so that
  the docblock sits on the effect it describes. No hook changes its order.
- **T047-9b.** `auth.ts:121` says that the library's automatic renewal's **token request** stays unbounded. Its discovery is
  bounded by the setting that comment sits on.
- **CR7-6.** The docblock (`:264-268`) says the cause "is classified before anything can redirect on the absence of one".
  - That holds for the null fallback, which queues its microtask after the error effect's.
  - It does not hold for the mid-run fallback (`:357-382`). That one calls `beginReauthentication()` synchronously in its
    effect body, before any queued microtask runs.
  - The docblock, and the effect body's comment at `:275-277`, now name the null fallback only. The behaviour itself is
    pre-existing, and goes to F4 (item 8).

**7. A spec line corrected (T047-4).** §Revision 6's *Unchanged* listed "the ladder's schedule and its dependencies".
- Revision 6 added `settings` to the dependencies. They were `[identityFailure, attempt, renew]` at `c46db92a`, and are now
  `[identityFailure, attempt, renew, settings]`.
- `settings` is stable (premise 2b), so FR-007 holds. The line now says so.
- Revision 7 adds no dependency: item 2's counter is a ref.

**8. Accepted in writing, and follow-ups.**
- **CR7-2** (important as reported): a grant with no refresh token renews through the hidden `prompt=none` iframe. Its
  `login_required` is not recognised, so it is classified *recoverable*, and the ladder never ends.
  - **Accepted**, because the shipped realm cannot produce such a grant. `use.refresh.tokens` is at its default (on) for both
    `kiosk-web` and `kiosk-wall`, and the wall also asks for `offline_access`.
  - Follow-up **F18**, with the SEC-lead's probe.
- **CR7-6 and SEC-1** (pre-existing; the same shape at the merge base `83590b35`): two cause-less paths can redirect later with
  no verdict recorded. They are folded into **F4**, with a red test of R21's shape for each.
- **CR7-5 and SEC-2**: accepted.
  - The plan already records R21's `verdicts: 2`, and both deliveries' actions are idempotent.
  - The PR words the claims precisely: "each error object once", and "`typeof` for non-object causes and names; OAuth codes
    verbatim and structured".
- **T047-5** (`useEffectEvent`), **T047-8** (timezones) and **T047-9a** (the "Guard: green before and after" labels): as
  dispositioned. The ref-in-effect pattern has precedent in the repo. The T046 record and the PR state the timezones. The labels
  follow this file's convention.
- **T047-1** was reconciled in `tasks.md` after `fb41877a`. Its follow-up is **F19**: the load-sensitive cases.

**Phase-4a colours.**
- **Red.** Each is observed red three times against `54c9639c`'s production code, failing on an assertion, not a timeout:
  - R22 ×2, for item 1 (FR-017);
  - R23 ×2, for item 2 (FR-018);
  - R15 ×2 as amended, for item 3 (FR-010 as amended).
- **Characterisation.** Green before and after the change, unmodified:
  - G7, across item 2's fix;
  - for item 5: the three cases in its `describe`, across the edit;
  - for item 6: the whole suite, across the comment-only commit;
  - across items 1 to 3:
    - R12 to R14 and R16 to R21;
    - SC-022's five cause-less-`null` cases;
    - the adversarial *Expiry* block, Probe 2's three rows included;
    - the ladder cases.
- **Declared test edits.**
  - Item 5's, in `app/useSessionExpiry.test.ts`. It is not an assertion edit.
  - R15's amendment, in the adversarial file. It is a behaviour-changing amendment of a committed case, decided by the CR7-4
    disposition. Its existing assertions are all kept.

**§IV.** No leg changes. Items 1 to 3 are session handling, not the event-to-overlay path.

**Unchanged**:
- FR-001 to FR-009 and FR-011 to FR-015;
- the classifiers;
- the log's transition names;
- the ladder's schedule and its dependencies;
- `App.tsx`, the screens and `apps/shared`.

Production code changes only in `useSessionExpiry.ts`. `auth.ts` changes in one comment.

## Revision 6: one answer, classified once, by the rules every path uses

Two reviews of `c46db92a` found no blocker: the phase-6 `/code-review high` (CR-a to CR-f) and the T012 delta review of
revisions 4 and 5 (I-1, N-1 to N-9). Both are in `.claude/worktrees/_lane/review_3304.md`, sections */code-review high on
c46db92a*, *T012 delta review* and *Combined dispositions → revision 6*. The dispositions are the coordinator's and are not
reopened here, with one exception: item 3 was held for a decision, and the coordinator chose option (b). The review IDs are
the reviews' own. The new tests continue this spec's numbering: R20, G6 and R21.

**1. A ladder attempt's rejection was classified without the grant (CR-a).**
- **The defect.** The ladder's `.catch` (`useSessionExpiry.ts:420-431` at `c46db92a`) classifies with
  `classifyIdentityFailure(cause)` (`:424`), which calls every `invalid_grant` refused. Every other path classifies through
  `beginReauthentication`, which uses `classifyRenewalFailure(cause, grant)` (`:152-156`). So a non-wall screen whose ladder
  attempt is rejected with `invalid_grant` / `Token is not active` is ruled refused. Since revision 4, refused is final for the
  page (FR-010). The screen shows "no longer authorized" where US1 sends it to sign in, which is the outcome this slice exists
  to remove.
- **When it is reachable.** Only through a `signinSilent` that rejects. The pinned binding never rejects: it resolves `null`
  and puts the cause on `auth.error` (premise 4a). So in production the ladder's cause takes the `auth.error` path and is
  classified correctly. The hand-built doubles in `App.test.tsx` and `useSessionExpiry.test.ts` do reject (premise 4b), and
  they reach this branch.
- **Why now.** Revision 4 recorded this branch as unreachable and left it to F6. Revision 4 also made refused final, so a
  misclassification here can no longer be undone by a later answer.
- **Decision (FR-014).** The ladder's rejection is classified by `classifyRenewalFailure` with the screen's grant, like every
  other path.
  - A recoverable verdict advances the attempt exactly as today.
  - A refused or interactive verdict takes `beginReauthentication`'s branches: its log line, FR-010's guard and, for
    interactive, the sign-in tail.
  - `classifyIdentityFailure` stays exported and unchanged (FR-002). The hook stops calling it.

**2. One error was classified again on every unrelated change of the provider's state (CR-b, N-4).**
- **The defect.** The `auth.error` effect (`:275-289`) depends on `beginReauthentication`. That depends on `auth`, which the
  binding rebuilds on every state change (premise 2b). Each re-run classifies the same stale `auth.error` again. Before this
  slice no cause could redirect, so the re-runs were harmless. Since US1, an interactive one can.
- **The harm.** Take a non-wall screen whose session ended while the redirect guard was fresh. It shows "Session expired"
  (spec 011 FR-014). Once the guard is older than 60 s, the next unrelated state change re-runs the effect: a later renewal's
  `NAVIGATOR_INIT`, say, or the user being unloaded. Both keep `auth.error`. The same cause is classified interactive again,
  the guard is now stale, and `signinRedirect` is called with nobody having pressed *Sign in again*. That is the loop the guard
  exists to stop.
- **Also seen.** The T012 reviewer's probe (`probe3304/cancel.probe.test.ts`) logged `renewal→refused` twice for one error.
- **Decision (FR-015).** The `auth.error` effect classifies each error object at most once.
  - A ref holds the last object it classified. The ref is written when the classification runs, inside the queued microtask,
    not when the effect queues it. A classification that the effect's cleanup cancels must not mark its error as done.
  - Revision 5's ordering is kept. The effect, its microtask, its cleanup and its place ahead of the fallback effect are
    unchanged. A cause committed with a `null` is still classified before the fallback runs (FR-013, A9).
  - The cause-less fallback is unchanged, since it has no cause to classify.
  - The library's own renewal error still reaches the hook twice: raw on its renew-error event, and wrapped by the binding on
    `auth.error`. Those are two objects, and each is classified once. So R16's two log lines stay. On a fresh guard the second
    delivery logs its classification and a second `expired→final`, and changes nothing.
  - Nothing a later renewal reports is skipped: a new failure is always a new object, because the binding builds a fresh
    object for every `ERROR` (checked by the T012 reviewer).
- **N-4's scheduler dependency stays, and is recorded beside A9.** The ref does not remove it, and the reviewer's probe shows
  that it cannot be reached with the pinned libraries.

**3. Decided, option (b): a refused screen's late 401 runs one renewal, logged and ignored (N-8).**
- **The finding.** After the screen is refused, a 401 that lands later still runs the gateway renewer (`:200-221`). The renewer
  sends a `refresh_token` POST for a refused client. §Edge Cases said a refused screen "starts nothing new", but that 401
  starts one renewal.
- **The disposition, as first written.** Fix it in this slice: the renewer answers `undefined` when the verdict is refused
  (FR-016). The red test: refused, then a 401, and expect no token request.
- **Why it was held, not built** (in `a9cdfc87`). The disposition contradicts three committed cases, and does not mention them.
  - R12 (`App.sessionExpiry.adversarial.test.tsx:1151-1180`) and both rows of R13 (`:1182-1211`) drive exactly that stimulus,
    a `renewSession()` after the refusal. Each then waits for the answer that renewal brings: `renewal→recoverable`, and for
    R12 also `renewal→interactive`. Under FR-016 no request is sent and nothing is logged, so those waits time out.
  - R13's second step and FR-016's red have the same stimulus and opposite expectations about the request.
  - Revision 4 rejected this very change (plan §Alternatives rejected, *(rev. 4)* "Send no request from the gateway renewer
    once refused"), on the grounds that neither probe needed it.
  - The T012 reviewer rated N-8 a nit, and proposed a follow-up.

  Building it means rewriting R12 and R13. A committed test may change only once someone has decided that the behaviour it
  encodes moves. So `a9cdfc87` specified both outcomes and built neither.
  - **(a) Adopt FR-016** *(not chosen)*. R12 and the two R13 rows would have become its reds:
    - Each keeps its final assertions.
    - Its post-refusal `renewSession()` step now asserts that the call resolves `undefined` and sends nothing, in place of
      waiting for an answer that FR-016 no longer requests.
    - Its name is corrected to say what it now drives.
    - At `c46db92a` all three are red on the request count.

    This is a declared, behaviour-changing amendment of three committed cases. Under FR-016 the scenarios they encoded
    (PROBE-1 and PROBE-2, through a later 401) cannot occur. Only a renewal already out at the refusal can still answer, and
    at most one such renewal can be out. FR-010's remaining routes stay guarded, unmodified:
    - R14: the library's renewal fails;
    - R15: a ladder attempt, or a renewal the ladder joined, is granted;
    - the `f01` guard: the library's renewal answers that the session ended.

    No case is added, so the counts do not change.
  - **(b) Keep revision 4's decision** *(chosen)*. No code or test changes. §Edge Cases is corrected: a 401 that lands after
    the refusal runs one renewal, whose answer is logged and ignored. The gateway joins concurrent 401s into that one renewal.
    N-8 is filed as follow-up F17.
- **The decision: (b)**, by the coordinator, 2026-12-14. R12 and R13 already encode a late 401 after the refusal running one
  bounded renewal, logged and ignored, and the gateway's single flight joins any others into it. A refused screen renders no
  router, so only requests already out at the refusal can 401 afterwards. FR-016 and SC-026 are withdrawn, and their IDs are
  not reused. T038 and T041 are not built.

**4. `describeCause` writes no caller text for a cause that is not an object (N-7).**
- **Today.** The non-object branch returns `String(cause)` (`:43`). That is the one place an arbitrary value can reach the log.
  So "the only serialiser, and it emits a code or a name" (FR-009) held only because no primitive cause reaches the hook.
- **Decision.** It now returns `typeof cause`, a word from a fixed set, so FR-009 holds by construction. `null` is the one
  non-object whose `typeof` is `object`, and that is what it logs.
- **Why it is characterisation.** No cause the hook receives is a non-object: every one is an `Error` or the binding's
  normalised object, as for F-B in revision 5. Nothing observable moves (FR-009, amended).

**5. Comments and names that say what holds now.** These are behaviour-preserving. Each file's tests pass before and after,
unmodified apart from the rename and comment edits declared below.
- **I-1** (important, for what the test means).
  - **The text.** The unit test *a renewal that resolves null and then reports invalid_grant ends refused and never redirects*
    (`useSessionExpiry.test.ts:300-323`) says the cause comes "one commit after the null" (`:309`). It waits "past the
    settling window" (`:320`). The production comments at `useSessionExpiry.ts:207` and `:343-344` say the cause lands "one
    commit later".
  - **What holds.** Since revision 5, the cause must be committed **with** the bump, or before it (A9). The test stays green
    only because `rerender` runs in `act`, which renders the pending bump in the same commit as the error the test hands in.
    The reviewer's probe shows that at head, a cause one commit late redirects.
  - **The risk.** A maintainer who added an innocent `await` would see red, and could put a timer back.
  - **Decision.** The comments now say that the cause is committed with the bump, and that the binding dispatches it first.
    No assertion and no wait value changes.
- **N-1.** The adversarial harness still describes the removed timer:
  - `CAUSE_SETTLING_MS` and its comment (`:82-84`);
  - `outlastTheSettlingFallback` (`:385`);
  - the "settling timers" comment in `afterEach` (`:449-450`);
  - the "settling fallback" comment (`:787`);
  - the two bounds that add the constant (`:1203`, `:1236`);
  - the header's "Same harness as App.sessionExpiry.test.tsx" (`:8`). That stopped being true when the stall and the wrapped
    `ReconnectingScreen` were added.

  The constant and the helper are renamed to name what they bound now: a commit and its effects (ADR-0150). The comments are
  rewritten. **Rename and comments only: every value stays.**
- **N-2.** Lines that revisions 4 and 5 touched still carry comments that retell history (CLAUDE.md comments rule):
  - the verdict ref (`useSessionExpiry.ts:94-100`);
  - "That is the defect, reproduced by the very change meant to remove it" (`:345-347`);
  - "Read in the binding's source after an end-to-end test disagreed…" (`identityFailure.ts:65-66`).

  And the refused guard's comment (`useSessionExpiry.ts:158`) is not literally true. A re-enabled account *is* accepted by the
  provider; the page just ignores the answer.
- **N-9.** `identityFailure.ts:60` and `:92` say "the code", but the walk reads the description too.
- **CR-e.** `auth.ts:120` says `silentRequestTimeoutInSeconds` is derived from the request timeout. That reads as if every
  silent renewal were bounded. Only callers that pass the value explicitly get it. The library's own automatic renewal passes
  nothing, so its token request stays unbounded (premise 3c, F2). A maintainer who believed the comment could remove the
  explicit timeout from the hook's renewal as redundant.
- **CR-f.** Test comments in the adversarial file cite spec, requirement and premise numbers: `FR-002` (`:474`),
  `spec 051 FR-014` (`:640`), `spec premise 3d(2)` (`:796`) and `FR-005's verdict guard` (`:887`). They keep their why and
  drop the numbers.

**6. Spec wording.**
- **N-5.** FR-013 said the fallback acts "once per null". In fact it acts once per commit that moves the counter. Two `null`s
  batched into one commit get one fallback, and the second would have stood down anyway. FR-013 now says "at most once per
  `null`, and at least once per commit that carries one".
- **N-6.** SC-021 said the counterfactual put the 250 ms wait back "on top of the fix". T033 actually reverted the fix
  (`git show 100c5a52 | git apply -R`). A wait added on top would probably have been green, because a timer started inside the
  fallback effect runs after the cause's microtask. SC-021 now says "with the fix reverted".
- **N-4.** The scheduler dependency is recorded beside A9.

**7. Accepted, not built.**
- **CR-c.** At expiry, `renewOnExpiry` can send a second `refresh_token` POST while the library's automatic renewal is still
  pending. That renewal has no timeout (premise 3c). §Edge Cases already accepts the two running side by side.
  - It is harmless while the realm does not rotate refresh tokens.
  - If the realm did rotate them, the later answer would be `invalid_grant` for a spent token. That is classified refused, and
    refused is final, so the device would be shut out.

  It is filed with F15 (the rotation dependency) as one follow-up at PR time.
- **CR-d / N-3.** `renewal→recovered` is logged before the refused guard (`:413-415`), so the log can say "recovered" on a
  screen that stays refused. FR-010 requires each answer to be "logged as today". §Edge Cases says that a line after
  `renewal→refused` is an answer the screen ignored. Follow-up F16 adds the screen's state to that log line.

**Phase-4a colours.**
- **Red.** Behaviour-changing. Each is observed red three times against `c46db92a`'s production code, failing on an assertion,
  not a timeout:
  - R20, for item 1 (FR-014);
  - R21, two rows, for item 2 (FR-015).

  Item 3 adds no red: option (b) changes no behaviour.
- **Characterisation.** Green before and after the change, unmodified:
  - G6, two rows: the ladder's rejection still refuses a wall's spent grant and a disabled account (FR-002 on this path);
  - for item 4: G5, R16 and the rest of the block *The resilience log names the cause*;
  - for item 5: every test in the touched files, across the rename-only and comment-only commits;
  - across items 1 and 2: the five cause-less-`null` cases of SC-022, and R17 to R19.
- **Declared rename-only and comment-only test edits.** These are not edited assertions:
  - `App.sessionExpiry.adversarial.test.tsx`:
    - N-1: the rename of `CAUSE_SETTLING_MS` and `outlastTheSettlingFallback` at every use, and the comments at `:8`,
      `:82-84`, `:449-450` and `:787`;
    - CR-f: the comments at `:474`, `:640-642`, `:796-797` and `:886-887`.
  - `app/useSessionExpiry.test.ts`: I-1's comments at `:309` and `:320`.
- **No amendment of a committed case.** Under option (b), R12 and R13 stay exactly as they are.

**§IV.** No leg changes. Items 1 and 2 are session handling, not the event-to-overlay path.

**Unchanged**:
- FR-001 to FR-012, and FR-013 apart from its wording;
- the log's transition names;
- the ladder's schedule. *(Revision 7, review T047-4: this said "and its dependencies". Item 1 added `settings` to them, which
  is stable, so FR-007 holds.)*
- `App.tsx`, the screens and `apps/shared`.

Production code changes only in `useSessionExpiry.ts`. `identityFailure.ts` and `auth.ts` change in comments only.

## Revision 5: a slow commit lost the race to a fixed wait

The security re-review of `ba8835b5` (`.claude/worktrees/_lane/review_3304.md`, section *Revision 4 security re-review*) closed
S1 and S2. PROBE-1 and PROBE-2 are clean at head and reproduce the defect at the merge base `83590b35`, and PROBE-4 logs
`invalid_client` on both lines. The re-review raised one important finding, which is pre-existing, and one nit. The dispositions
are the review's and are not reopened here. The review's probe IDs (R0 to R6, G0 to G3, E0 to E2) are its own, and are always
written "probe R1" and so on here. The new tests, R17 to R19, continue this spec's numbering.

**1. The cause-less fallback ran on a clock, and a slow commit beat it (F-A).**
- **The mechanism.** When one of the hook's own renewals fails, the binding dispatches `ERROR` with the cause and then resolves
  `null` (`react-oidc-context.js:179-190`, premise 4a). The cause reaches the hook only once React commits that state and runs
  the `auth.error` effect. Each of the three `null` branches (the restart attempt, the gateway renewer and the expiry renewal)
  waited a fixed `CAUSE_SETTLING_MS`, 250 ms, and then called the cause-less `beginReauthentication()`. When the commit that
  carries the cause, effects included, takes longer than 250 ms, the timer runs first. No verdict is set yet and the in-flight
  mark has just been cleared, so the cause-less path asks for sign-in. `redirectStarted` then turns the cause's own
  classification into a no-op.
- **The harm.** A wall that is refused, or offline, reaches `signinRedirect`. On an unattended display that means the provider's
  login form or a browser error page. ADR-0133 says a wall never shows a credential prompt on its own, and the issue's own title
  names this ("expiry can redirect a wall away"). A non-wall screen refused `User disabled` reaches the sign-in form by the same
  route (probe R4).
- **When it happens.** It needs a commit slower than 250 ms: a slow kiosk device, a garbage-collection pause, or a heavy
  re-render of a wall with many tiles. In the suite it is the flake seen at load average about 99. In T027's gate, the guard
  *The restart attempt refused for a wall whose grant ended ends not authorized* failed twice (adversarial run 3 and the first
  full-suite run), each time with a redirect from the settling fallback. Its block, run alone, passed three times.
- **It is pre-existing.** The restart and gateway paths already waited at the merge base, where probes R1, R3 to R6 and G1 to G3
  redirect. Spec 516 copied the wait into `renewOnExpiry` (FR-005). The review's probe table is plan §Revision 5.
- **The control.** With a 120 ms stall, the restart attempt ends refused at base and at head (probe R2). The threshold is the
  wait.

**Decision: wait for the commit, not the clock (FR-013).** This is implementation only, and the specified behaviour is preserved,
so no ADR is needed.
- The three `null` branches each bump a counter held in state, and keep the in-flight mark held.
- One effect, declared after the `auth.error` effect, acts once per bump. It queues a microtask that clears the in-flight mark and
  then calls the cause-less `beginReauthentication()`.

The binding dispatches the cause before it resolves `null` (A9), so the cause is committed no later than the bump, and in practice
in the same commit. In that commit the `auth.error` effect runs first, because effects run in declaration order. Its
classification is queued first, and microtasks run in order. So the cause-less call finds the verdict already set, and stands
down. How long the commit takes no longer matters. `CAUSE_SETTLING_MS` goes away. Why a timer is the wrong tool is recorded in
plan §2i.

A `null` that no cause follows still reaches the cause-less path, one commit later instead of 250 ms later. With the pinned
libraries that cannot happen, but it stays specified. Five existing cases encode it: `useSessionExpiry.test.ts`'s *a renewal that
resolves null with no cause ever arriving still redirects once settled*, and four `App.test.tsx` cases. The review's first
candidate fix dropped the fallback altogether, and all five went red under it.

**2. `describeCause` returns a string by construction (F-B).** It returned `(cause as Error).name || 'unknown'`, which is not a
string when `name` holds some other truthy value. It now returns `name` only when `typeof name === 'string'` (and it is not
empty), and `'unknown'` otherwise. Every cause the hook sees today comes from the library or the binding, whose `name` is a
string. Nothing observable moves, so this is characterisation (FR-009, amended).

**3. F-C**, the ladder's `.catch` using the old classifier, is already recorded in F6. Nothing new. *(Revision 6 fixes it:
FR-014.)*

**A citation corrected.** Premise 3d said that this slice closes its paths (1) and (2) under "FR-007". FR-007 has been the
ladder's one-in-flight rule since revision 1. The requirement that closes those paths is FR-005, and the premise now says so. That
a wall is not sent to sign-in by the three cause-less fallbacks, however slow the commit, is FR-013.

**Phase-4a colours.**
- Item 1 is **red**: R17 to R19, one each on the gateway, restart and expiry paths. They are deterministic and use real timers,
  stalling the render of the commit that carries the cause by 400 ms. Each must be observed red three times at `ba8835b5`.
- The stall needs a declared harness change in the adversarial file, which is **characterisation**: its 70 existing cases are
  green before and after the change, unmodified.
- The genuinely cause-less `null` is **characterisation**: the five existing cases above are green before and after the fix,
  unmodified.
- Item 2 is **characterisation**: G5 and R16 are green before and after, unmodified.

**Unchanged**: FR-001 to FR-012 (FR-009 gains one sub-bullet); the log's transition names; `identityFailure.ts`, `auth.ts`,
`App.tsx`, the screens and `apps/shared`. The production change in this revision is `useSessionExpiry.ts` alone.

## Revision 4: the phase-6 review

The review of `2d86eb9f` (`.claude/worktrees/_lane/review_3304.md`) found no blocker. It ran six probes against the real
`react-oidc-context` 3.3.1 and `oidc-client-ts` 3.5.0. It found two gaps in FR-010, a log line that misses its code, a missing unit
test, three small code nits, and one overstated bound. The dispositions are the review's and are not reopened here. Review IDs (F1
to F10, S1 to S6, PROBE-1 to PROBE-5) are the review's own. Follow-up IDs (F1 to F15) are plan §Follow-ups' own.

**1. A refusal did not stand once a recoverable answer came between (S1, S2).** FR-010 guarded only the interactive branch, and
only while the verdict still *was* refused. A recoverable answer overwrote it first.
- **PROBE-1** (non-wall): the screen is refused (`User disabled`), then a renewal meets an outage, then the ladder's attempt is
  answered `Token is not active`, and the screen calls `signinRedirect`. This is new in this slice. On the merge base the same
  sequence ends refused, because every `invalid_grant` was refused there.
- **PROBE-2** (wall): the screen is refused (`invalid_client`, a revoked client), then a renewal meets an outage. The wall is
  mounted again, and the ladder sends the revoked client one more request before it is refused again. This is pre-existing
  (revision 2's out-of-slice finding, follow-up F9). On the merge base:
  `"remountedDuringOutage":true,"wallMountsAfterRefusal":1,"backToNotAuthorized":true,"ladderRequestsAgainstRevokedClient":1`.
- **A ladder success clears a refusal.** The ladder's success branch sets the verdict to `undefined`. Since FR-012 that also
  covers a renewal the ladder joined. In this slice the only renewal that can refuse the screen while a ladder attempt is out is the
  library's own, because it is not joined.

**Decision: refused is final for the life of the page (FR-010, strengthened).** Spec 051 FR-014 already decided this: "A screen MUST
NOT move from terminal back to recoverable without a successful sign-in." So it is not new policy, and no ADR is needed. The
not-authorized screen has no sign-in control, so a reload is the only way out. On reload the restart path asks the provider again
(spec 049). F9 moves into this slice.

**2. The logged cause was the class, not the code (F2, S4; FR-009).** `describeCause` reads `error` at the top level only. The
binding hands the cause over wrapped, with the code under `innerError` (premise 4a). So every answer reported through `auth.error`
logs `ErrorResponse`. That covers every renewal the hook starts, and the second of the two lines the library's own renewal
produces. PROBE-4, for a wall answered `invalid_client`, logged `"cause":"invalid_client"` and then `"cause":"ErrorResponse"`.
**Decision**: `describeCause` reads the code the way the classifier does. A cause with no code keeps its name (`TypeError`,
`ErrorTimeout`), which the phase-5 procedure reads.

**3. `classifyRenewalFailure` had no unit test of its own (F8).** It was covered only through the real binding. **Decision**: pure
unit cases in `identityFailure.test.ts`, as a characterisation guard, observed green on `2d86eb9f`. They also guard item 4's
refactor.

**4. Comments, and one duplicated walk (F6, F7, S6).** These are behaviour-preserving, and the existing tests cover them.
- The `requestTimeoutInSeconds` comment in `auth.ts` names that the silent timeout is derived from it, and that it now also bounds
  the code exchange (`oidc-client-ts.js:1195`).
- `descriptionOf` and `codeOf` become one walk over `innerError`. The cause-less guard gets back its one-line why: a caller with
  no cause must not pre-empt one on its way.
- `describeCause` gets a one-line why. It is the only place a cause becomes text, and the library's error keeps the posted form,
  refresh token included (`ErrorResponse.form`, `oidc-client-ts.js:473`).

**5. The bound holds up to the response headers (F1).** `fetchWithTimeout` clears its timer once `fetch` resolves
(`oidc-client-ts.js:704`). `postForm` then reads the body with no signal (`:784`). A body that stalls after its headers is
therefore unbounded, and single flight (FR-012) makes every caller wait on it. The review observed this: 12 s, one request. It
needs a mid-response stall with no connection reset, and develop has no bound anywhere. **Decision**: FR-004 says "up to the
response headers". The body is out of scope, as follow-up F13.

**6. Follow-ups.** F13 to F15 are new. F4, F6, F8 and F10 are extended (§Follow-ups).

**Phase-4a colours.**
- Items 1 and 2 are **red**: R12 to R16, observed on `2d86eb9f`.
- Item 3 is **characterisation**: observed green on `2d86eb9f`.
- Item 4 is **characterisation**: the existing tests, item 3's cases included, pass before and after it, unmodified.
- Item 5 is wording only.

**Unchanged**: FR-001 to FR-003, FR-005 to FR-008, FR-011 and FR-012; the log's transition names; `App.tsx`, the screens and
`apps/shared`. Review S5 (a missing scope would count as session-bound) is accepted, and it is unreachable (A4).

## Revision 3: two of the screen's own renewals overlapped

**The finding.** Under revision 2's design (`ac9fd6fb`), one adversarial case failed deterministically: *A wall whose token expires
while discovery hangs ends the renewal its expiry starts within the bound*. It failed with `requests the expiry started still out
after the bound: expected 1 to be +0`. The engineer's instrumented copy gave this timeline, relative to expiry:

1. The library's automatic renewal starts discovery at −3.0 s.
2. The hook's expiry renewal (FR-005) starts at +0.001 s.
3. At about +7 s, the library's request is aborted. Under FR-011 that raises `silentRenewError`, and the hook classifies it
   *recoverable*, as it should.
4. The ladder's first wait (2 s ±30 %) then fires an attempt at about +9.1 s, **while the expiry renewal is still out**. That attempt
   hangs, and is still out at the +12 s bound.

Two of the screen's own renewals are in flight at once. That breaks US3 scenario 2 ("at most one attempt from this screen is ever
in flight"), the property the adversarial StrictMode probe asserts in another setting.

**Revision 2 created it.** Before FR-011, the library retried its timeout 5 s later rather than raising it. That left the ladder
idle, and a 2 s gap after the expiry renewal's abort, which is how the reference fix passed. The case's expectation is right.
The design was wrong.

**The decision: the hook's renewals are single-flight (FR-012).** A renewal asked for while another of the hook's own is in flight
sends nothing, and receives that renewal's answer. A ladder attempt that receives another renewal's answer takes it as its own:
- `null` advances the attempt number, exactly as its own failure would;
- a user ends the ladder.

This is option (a) of the coordinator's brief, in its second form: the in-flight renewal's answer *is* the ladder's answer. The
schedule is unchanged, and no answer is waited for twice.

**How FR-012 meets FR-010 and R10.**
- **FR-010: no interaction.** Single flight changes how many requests are sent, not how an answer is classified. A joined renewal is
  one call to the provider's wrapper, so it produces one `auth.error` and one classification. A refusal is classified once, and
  FR-010's guard applies as before.
- **R10 is unchanged.** Its ladder starts with nothing of the hook's in flight, so it sends its own request. What R10 asserts, the
  hand-off of the library's timeout, does not move.

**The library's own automatic renewal is not joined.** It is not the hook's: its token request has no timeout (premise 3c), and
joining it would import that. The expiry renewal runs beside it by design (§Edge Cases).

**Rejected alternatives.**
- **Ignore `silentRenewError` while one of the hook's renewals is out** (the engineer tried this). It cannot work:
  `react-oidc-context` also turns the library's renew error into `auth.error` (`handleSilentRenewError`, source `renewSilent`), so
  the verdict arrived anyway. It also drops a cause, contrary to spec 051 FR-012, and it broke the `f01` guard.
- **Skip the ladder's attempt while a renewal is out, and re-arm.** The ladder advances only on its own attempt's answer, so a
  skipped attempt needs a second way to advance. Without one it stalls; with one it double-counts. Joining reuses the one answer
  there is.
- **Revert FR-011.** The case would pass only through the 2 s gap before the library's 5 s retry, which is timing, not a property.
  The flat 5 s retry beside the ladder would come back with it.

**Probed, not built.** A scratch single-flight wrapper ran on `ac9fd6fb`, applied in place and reverted afterwards. It wraps the
bounded renewal of plan §2a: while the promise it handed out is unsettled, it returns that promise, and it clears it on settling.
Under it both files passed: `Test Files  2 passed (2)`, `Tests  72 passed (72)`. That includes the failing case (14.8 s), the
`f01` guard, R10 and the StrictMode probe. This was one run under load, as a design check. The red-then-green evidence is phase
4's (T017, T018).

**Not blocked, and nothing for a human.** The fix is inside the hook, under rules already decided (US3, ADR-0133). No test
expectation changes.

## Revision 2: what the adversarial pass changed, and why

The adversarial pass (T005, `7e4e93ad`) ran a scratch implementation of revision 1's plan against 57 attacks. It found that the plan
missed one requirement and contradicted another. It also found two defects in the frozen red harness. Each finding is settled here.

1. **The bound did not cover discovery (high).** Before its first token request, a renewal on a page that has not yet asked the
   provider for anything fetches discovery (`MetadataService.getMetadata`, `oidc-client-ts.js:878`). That fetch is bounded by
   `requestTimeoutInSeconds`, which the kiosk does not set, so it has no abort signal. A screen restored from storage therefore
   starts its first renewal with an unbounded request, and during an outage every attempt asks again (an unanswered discovery is
   not cached). FR-004, SC-006 and SC-009 were not met in production. Revision 1's harness
   seeded `metadata`, so it never asked. Under revision 1's design, all four discovery probes stay red. A watchdog race of the kind
   spec 514 used for the console does not help here. The request stays out, the provider's navigator stays loading, and `App.tsx`
   stays on "Signing in…". **Decision**: the kiosk configures `requestTimeoutInSeconds` (FR-004, premise 3e), and hands a timed-out
   library renewal to the ladder rather than to the library's fixed 5 s retry (FR-011). This adds `apps/kiosk-web/src/app/auth.ts`
   to the production files (FR-008).
2. **An interactive answer overrode a standing refusal (medium).** Take a non-wall screen already on "no longer authorized", for
   example because the gateway's renewal was answered `User disabled`. Under revision 1's design, a late `Token is not active` from
   another renewal sent it to sign-in. **Decision**: adopted as FR-010. An interactive classification never replaces a *refused*
   verdict.
3. **A disabled account whose refresh token has expired (medium; measured, premise 1i).** Keycloak answers `Token is not active`,
   exactly as it answers a healthy account. Revision 1's distinction therefore holds only while the refresh token is alive. No
   client-side discriminator exists. **Decision**: not blocked. This is a marked assumption (A7), with the realm-side remedy filed
   for a human (F8). The reasoning is in A7.
4. **The frozen red file could not go green (blockers).**
   - R3 settled on "a redirect or the not-authorized screen". The correct outcome, "Session expired", is neither, so R3 timed out
     under a correct fix.
   - Every test's redirect spy resolved. A real redirect never returns: the page leaves. A spy that returns closes the provider's
     navigator, and `App.tsx` then shows "Reconnecting", which R2 asserts is absent.

   **Decision**: both are harness corrections, made by the test-writer and declared as such (T013). No assertion changes. With both
   corrected, the frozen file passed 14 of 14 under the reference fix with `f01`, and stayed red on unfixed code for the reasons plan §Tests
   gives (premise 4c).
5. **R8 cannot see a ladder keyed on the provider's state (test gap).** R8's 2 s bound equals the first wait. Every slow attempt is
   therefore aborted before a timer re-armed by a state change could fire, and the mutant passes. **Decision**: R8 stays, as the red
   for the fork on unfixed code. The guard for FR-007's dependency rule is the adversarial file's StrictMode probe, whose bound (5 s)
   is longer than the wait. That probe failed under the mutant.
6. **Out of slice.** These are filed as follow-ups F9 to F11, not built here: the pre-existing overwrite of *refused* by
   *recoverable* (spec 051 FR-014); "Signing in…" covering every bounded attempt; and the harness's `afterEach` spy-restore leak.

## The issue's premises, checked (2026-12-13, `origin/develop` at `71118f14`; re-checked 2026-12-14 at `83590b35`, where `apps/kiosk-web`, `apps/shared` and the lockfile are unchanged)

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
| 1i | *(revision 2)* Does the description still tell a disabled account apart once its refresh token has expired? | **No, measured** | See *Measurement for 1i and 1j* below. Once the refresh token's own expiry has passed, Keycloak answers before it reads the account. A disabled, a deleted, a signed-out and a healthy account all get the same byte-identical body, at both the idle limit and the max limit. `User disabled` comes back only while the refresh token is alive. With today's realm, a non-wall screen's automatic renewal at about 59 minutes always presents a refresh token that died at 30 minutes (1e). So on that path, a disabled operator's screen is answered `Token is not active`. |
| 1j | *(revision 2)* Is a revoked kiosk **client** (commissioning, spec 121, ADR-0160) answered the same way? | **No, measured** | A disabled client is answered `401 invalid_client` before the grant is read, whether the refresh token is alive or expired. `invalid_client` stays *refused* (FR-002), so the revocation of commissioning is untouched by this slice. |

**Measurement for 1i and 1j**. The lines below are verbatim; setup lines, `t=` stamps and the `raw answer:` labels are left out. The pinned `quay.io/keycloak/keycloak:26.6.4` ran as a throwaway container named
`kc-probe-3304`, started with `--rm` for each run and stopped (and so removed) after it, on 2026-12-13 between 23:41 and 23:48 local
time. The scratch realm `probe2` set `accessTokenLifespan` 600, `ssoSessionIdleTimeout` 30 and `ssoSessionMaxLifespan` 60. Each case
used a public client with direct grants, scope `openid`, and the refresh-token grant presented as a renewal presents it.

```
== asis realm (accessTokenLifespan 3600 as in smart-sentinel-eye-realm.json, idle/max at Keycloak defaults): mint
   {'expires_in': 3600, 'refresh_expires_in': 1800}
== 1. disabled, session alive, refresh token live
  {"error":"invalid_grant","error_description":"User disabled"}
    HTTP 400
== 2. disabled, then idle passed (refresh token exp passed: 11s ago)
  {"error":"invalid_grant","error_description":"Token is not active"}
    HTTP 400
== 3. control: enabled, idle passed
  {"error":"invalid_grant","error_description":"Token is not active"}
    HTTP 400
== 4. admin logout, then idle passed
  {"error":"invalid_grant","error_description":"Token is not active"}
    HTTP 400
== 5. deleted, then idle passed
  {"error":"invalid_grant","error_description":"Token is not active"}
    HTTP 400
== 6. disabled, then max passed (refresh token exp passed: 7s ago)
  {"error":"invalid_grant","error_description":"Token is not active"}
    HTTP 400
```

Case 6 kept the idle window alive by refreshing at 24 s and 43 s, disabled the account at 43 s, and refreshed at 72 s. That is past
the 60 s max, and 29 s after the last refresh. A second realm (`probe3`, idle 30 s) measured a revoked client and the sign-in form:

```
== A. client disabled, refresh token live
  {"error":"invalid_client","error_description":"Invalid client or Invalid client credentials"}
    HTTP 401
== B. idle passed, then client disabled
  {"error":"invalid_client","error_description":"Invalid client or Invalid client credentials"}
    HTTP 401
```

At the browser sign-in form (authorization-code flow, realm `probe4`), the disabled account's credentials gave `HTTP 200`, no
redirect and no authorization code. The page's visible text read "Sign in to your account Account is disabled, contact your
administrator." An enabled account in the same realm gave `HTTP 302` to the redirect URI with a `code`.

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
| 3d | Can a wall ever redirect? | **Yes, by three cause-less paths today** | (1) The expiry event during an untracked or hung renewal (3b). (2) For a stale stored grant, the library arms the expired event for about 1 s; if it fires before the restart attempt starts, the cause-less redirect wins. The probe hit this because it built the manager before rendering. In production the window is the first render, so it takes a main thread blocked for about a second, which is plausible on a weak kiosk device and not observed. (3) The gateway's 401 path, when a renewal succeeds but the retried request is still refused, or the renewal returns a user with no access token. That path calls `onSessionExpired` with no cause and no in-flight renewal. This slice closes (1) and (2) (FR-005; *revision 5 corrects a citation that read FR-007, the ladder's rule*). (3) is not an expiry, does not involve a slow provider, and is a follow-up (F4). *(Revision 5: a fourth route, the cause-less fallback beating a slow commit, is closed by FR-013.)* |
| 3e | *(revision 2)* Is a renewal's **discovery** request bounded? | **No; found by the adversarial pass and driven there** | A page that has not yet fetched discovery asks for it before its first token request. `MetadataService.getMetadata` passes `timeoutInSeconds: this._settings.requestTimeoutInSeconds` (`oidc-client-ts.js:878`). `apps/kiosk-web/src/app/auth.ts` sets neither that nor `metadata`, so the fetch has no signal. A screen restored from storage reaches this on its first renewal. A successful answer is cached for the page's lifetime (`:868-881`). A failed one is not, so during an outage every attempt asks again. The library derives `silentRequestTimeoutInSeconds` from `requestTimeoutInSeconds` when only the latter is set (`:2500`). The adversarial pass ran four discovery probes (in `7e4e93ad`'s file) under six variants (§5 of its run log). Passing the timeout to `signinSilent` (revision 1) left all four red. `requestTimeoutInSeconds: 10` turned all four green. `requestTimeoutInSeconds: 30` with a silent timeout of 10 left all four red. A hook-side timer race left all four red: the request stays out and the navigator stays loading. Seeding `metadata` also passed, but it hard-codes the provider's endpoints into the kiosk. |
| 3f | *(revision 2)* What does the library's automatic renewal do when a request it makes times out? | **Retries every 5 s, with no jitter and no limit, unless `maxSilentRenewTimeoutRetries` is set** | `SilentRenewService._tokenExpiring` (`:2850-2881`). On an `ErrorTimeout`, it re-arms a 5 s timer, and raises `silentRenewError` only once `maxSilentRenewTimeoutRetries` is defined and exceeded. With `0`, the first timeout is raised. Today the loop is unreachable: the library's refresh request has no timeout (3c), and discovery has none either (3e). Bounding discovery (FR-004) makes it reachable. Each screen would then ask an unreachable provider for discovery every 15 s (a 10 s timeout plus 5 s), beside the hook's own ladder: the flat, overlapping retry US3 removes. |

### The issue's note on the unit tests

| # | Question | Verdict | Evidence |
|---|---|---|---|
| 4a | Does `react-oidc-context`'s `signinSilent` reject on failure? | **No** | The navigator wrapper catches, dispatches `ERROR` with `{ ...normalizeError(error), source: 'signinSilent' }` (the original under `innerError`), and **returns `null`** (`react-oidc-context.js:170-192`). |
| 4b | Do the kiosk's unit tests use a double that rejects? | **Yes** | `useSessionExpiry.test.ts` builds `signinSilent: vi.fn(() => Promise.reject(…))` for every failure case. `App.test.tsx` does the same for the refused cases. ADR-0133 already recorded this class of gap ("the doubles rejected; the library resolves null"). **Consequence for this spec**: every red test drives the real provider over a real `UserManager`. No hand-built `AuthContextProps` is used for new behaviour. |
| 4c | *(revision 2)* Is the real-binding harness of `App.sessionExpiry.test.tsx` (`08a34cde`) faithful? | **Not in two places, found by the adversarial pass** | (1) Its settle helper waits for a redirect **or** the not-authorized screen (`:183-184`). R3's correct outcome, "Session expired", is neither, so under a correct fix R3 times out instead of asserting. (2) Its redirect spy is `mockResolvedValue()` (`:162`). A real `signinRedirect` never returns, because the page navigates away. A spy that returns lets the provider's wrapper dispatch `NAVIGATOR_CLOSE`, and `App.tsx` (`:73`) then shows "Reconnecting" over a screen that has, in reality, left. The adversarial file's spy already never resolves. With both corrected in a scratch copy, the file passed 14/14 under the reference fix with `f01`. On unfixed code it stayed 10 red and 4 green, with R2 red on `signinRedirect` called 0 times and R3 red on the missing *Session expired* heading. |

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
   `User disabled`, **Then** it shows the not-authorized screen and is not redirected (spec 051 US2, unchanged). Keycloak sends
   that answer only while the refresh token is alive. Once it has expired, a disabled account is answered `Token is not active`
   (premise 1i) and takes scenario 1. At the sign-in form the account is then refused by the provider (A7).
5. *(auth: wall)* **Given** a wall display, **When** its renewal is answered `invalid_grant` / `Token is not active`, **Then** it shows
   the not-authorized screen and is not redirected (unchanged: for an offline grant this means the grant itself is gone).
6. *(bad request: an answer nobody enumerated)* **Given** a non-wall screen, **When** its renewal is answered `invalid_grant` with any
   other description, `Session not active` included, **Then** it is classified exactly as today, *refused* (A3).
7. *(conflict: a standing refusal)* **Given** a non-wall screen already on the not-authorized screen, **When** a later renewal is
   answered `Token is not active`, **Then** it stays on the not-authorized screen and is not redirected (FR-010).
8. *(conflict: a standing refusal through an outage; revision 4, PROBE-1)* **Given** a non-wall screen refused with `User disabled`,
   **When** a later renewal meets an outage, and a renewal after that is answered `Token is not active`, **Then** it stays on the
   not-authorized screen and `signinRedirect` is never called. Both answers are logged and ignored (FR-010).
9. *(bad request: the log; revision 4)* **Given** a renewal answered with an OAuth error code (`invalid_grant`, `invalid_client`),
   **When** the hook logs its verdict, **Then** the logged cause is that code, whether the answer came through `auth.error` or the
   library's renew-error event. A cause with no code is logged by its error's name (FR-009).
10. *(bad request: a rejected ladder attempt; revision 6, CR-a)* **Given** a non-wall screen on "Reconnecting", **When** a
    ladder attempt's renewal rejects with `invalid_grant` / `Token is not active`, **Then** it starts one sign-in whose
    `returnTo` is the path it was showing, and the not-authorized screen does not appear (FR-014, R20). The pinned binding
    never rejects. This is the shape the hand-built doubles take.
11. *(auth: a rejected ladder attempt that must still refuse; revision 6)* **Given** a wall on "Reconnecting", or a non-wall
    screen, **When** a ladder attempt's renewal rejects with `Token is not active` on the wall, or `User disabled` on the
    non-wall screen, **Then** it shows "no longer authorized" and is not redirected (FR-002, G6).
12. *(conflict: the loop guard outlived; revision 6, CR-b)* **Given** a non-wall screen on "Session expired", because its
    session ended while the redirect guard was fresh, **When** the guard is older than 60 s and the provider's state changes
    in a way that carries no new answer, **Then** the screen stays on "Session expired" and does not redirect. Only *Sign in
    again*, or a new answer, can start a redirect (FR-015, R21).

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
   its configured request timeout, for discovery or for the token, **Then** that renewal ends, is classified *recoverable*, and the
   retry ladder takes over (ADR-0133).
4. *(auth: after a verdict)* **Given** a screen whose earlier renewal was already classified (recoverable or refused), **When** its
   token expires, **Then** expiry starts nothing and redirects nothing. The verdict stands.
5. *(happy: the gateway's renewal)* **Given** a refused request whose one renewal meets a hung provider, on a page that has not yet
   fetched discovery or on one that has, **When** the request timeout passes, **Then** the renewal resolves with no token instead of
   hanging the request forever.
6. *(conflict: the library's own retry)* **Given** a screen whose automatic renewal times out, **When** the timeout passes, **Then**
   the library raises the failure once, the hook classifies it *recoverable*, and the hook's ladder is the only thing that retries
   (FR-011).
7. *(conflict: a hand-off during the expiry renewal; revision 3)* **Given** a wall whose expiry renewal is still out, **When** the
   library's own renewal times out and the ladder's first wait passes, **Then** no second request is sent. The ladder takes the
   expiry renewal's answer as its first attempt's (FR-012).
8. *(auth: a revoked wall, the gateway renewal, a slow commit; revision 5)* **Given** a wall whose API request is refused, and
   whose gateway renewal is answered `invalid_client`, **When** the commit that carries the cause takes longer than 250 ms (400 ms
   in the test), **Then** the wall shows "no longer authorized" and `signinRedirect` is never called (FR-013, R17).
9. *(conflict: a restart, a slow commit; revision 5)* **Given** a wall restarting on its stored grant, **When** its restart attempt
   is refused (`invalid_grant`, its offline grant is gone) and the commit that carries the cause is slow, **Then** it shows "no
   longer authorized" and `signinRedirect` is never called (FR-013, R18).
10. *(conflict: the expiry renewal, a slow commit; revision 5)* **Given** a wall whose token expires while the library's own
    renewal hangs, **When** the renewal its expiry starts is refused and the commit that carries the cause is slow, **Then** it
    shows "no longer authorized" and `signinRedirect` is never called (FR-013, R19).
11. *(bad request: offline, a slow commit; revision 5)* **Given** a wall on any of those three paths, **When** the renewal meets an
    outage instead, and the commit that carries the cause is slow, **Then** the failure is classified *recoverable* and the wall
    is never sent to sign-in. On the gateway and expiry paths the wall stays mounted; on the restart path "Reconnecting" shows.
    This is the same fallback as scenarios 8 to 10, with a different cause. The evidence is the review's probes R3 and G2: they
    redirect at base and at head, and end recoverable under the fix (plan §Revision 5).
12. *(bad request: no cause at all; revision 5)* **Given** a renewal that resolves `null` with no cause ever following, **When**
    the commit that carries that `null` has run, **Then** the screen takes the cause-less path as before: one `signinRedirect`, or
    "Session expired" while the redirect guard is fresh. The pinned libraries cannot produce this; it is specified, and five
    existing cases guard it (SC-022).
13. *(conflict: a restart whose expiry fires first; revision 7, CR7-1)* **Given** a screen restarting on a stale stored grant,
    whose expired event fires before its restart attempt starts, **When** the renewal that the expiry starts is refused (a
    wall) or answered that the session ended (a non-wall screen), **Then** the stored grant is presented once: one token
    request and one verdict line. The outcome is unchanged: not authorized, or one sign-in (FR-017, R22).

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
   **Then** at most one attempt from this screen is ever in flight. That counts every renewal of the hook's own, not only the
   ladder's (FR-012).
3. *(bad request: a hung attempt)* **Given** an attempt the provider never answers, **When** its request timeout passes, **Then** the
   attempt ends and the ladder carries on, rather than stalling on it.
4. *(happy: unchanged)* **Given** a person presses *Try now*, **Then** the next attempt is immediate and the schedule restarts from the
   first wait, without a second loop (spec 051 FR-013).
5. *(auth: a revoked wall through an outage; revision 4, PROBE-2)* **Given** a wall refused with `invalid_client`, **When** a later
   renewal meets an outage or times out, **Then** the wall is not mounted again, the ladder does not start, and the revoked client
   gets no further token request (FR-010).
6. *(conflict: the library's renewal ends after the refusal; revision 4)* **Given** a wall refused while the library's own renewal
   is still out, **When** that renewal then fails, **Then** the screen stays on the not-authorized screen (FR-010).
7. *(conflict: a grant after the refusal; revision 4, amended in revision 7)* **Given** a wall whose ladder attempt, or a renewal
   the ladder joined, is still out, **When** another answer refuses the screen and that renewal is then granted, **Then** the
   screen stays on the not-authorized screen, the wall is not mounted again, and no `renewal→recovered` is logged (FR-010; R15
   as amended).
8. *(auth: a late 401 on a refused screen; revision 6, N-8, option (b))* **Given** a screen on "no longer authorized", **When**
   a request it sent before the refusal is answered `401`, **Then** one renewal is sent, joining any concurrent 401s. Its
   answer is logged and ignored, and the screen stays on "no longer authorized" (FR-010; R12, R13).
9. *(conflict: Try now during an attempt; revision 7, CR7-3)* **Given** a screen whose ladder attempt is still out, **When**
   *Try now* is pressed and that attempt then fails, **Then** the attempt number advances once, to 1, and the next wait is the
   first (FR-018, R23).
10. *(bad request: a rejected outage attempt; revision 7, T047-7)* **Given** a screen on "Reconnecting", **When** a ladder
    attempt's renewal rejects for an absent provider, **Then** the attempt number advances and nobody is sent to sign in (G7).

### Edge Cases

- **With today's realm, every non-wall screen reaches US1 at about 59 minutes** (premise 1e). After this slice that screen asks for a
  sign-in once an hour, where today it bricks once an hour. Making the session outlast the hour is the realm decision in #3391, not
  this slice.
- **The redirect starts up to 60 s before the access token expires**, because the automatic renewal runs 60 s early. The token is
  still valid, but the session behind it is over and the next renewal cannot succeed, so the remaining minute has no use. Accepted.
- **A stale stored grant on a slow first render**: the expiry event and the restart attempt race (premise 3d(2)). After this slice
  whichever starts first sends the one renewal, and neither redirects on the event itself. It never makes two attempts from the
  ladder at once (US3). *(Revision 7, FR-017: until revision 7 the hook could make one extra token request in that race, after
  the first was answered. Now the stored grant is presented once, and its answer alone decides.)*
- **The library's own automatic renewal keeps an unbounded token request** (premise 3c). It is the library's call and this slice does
  not replace it. The expiry renewal runs beside it, against the same refresh token. The realm does not rotate refresh tokens, so
  both are accepted. Its **discovery** request is now bounded (FR-004), and a timeout there is handed to the ladder (FR-011).
  *(Revision 6, review CR-c, accepted.)* Under rotation, the later of the two answers would be `invalid_grant` for a spent
  token. It would be ruled refused, and refused has been final since revision 4. Filed with F15.
- **The worst case is two timeouts, once per page.** A discovery that answers just inside the timeout, followed by a token request
  that hangs, ends after about 20 s. Discovery is cached once answered, so this can happen only on a page's first renewal. A discovery
  that hangs ends the renewal at the first timeout. *(Revision 4: each timeout runs up to the response headers. A body that stalls
  after them is not bounded; see Out of scope.)*
- **The sign-in callback's code exchange is now bounded too.** `requestTimeoutInSeconds` also bounds the authorization-code exchange
  after a redirect, which today has no timeout and would leave "Signing in…" up indefinitely. Keycloak answers it in milliseconds, so
  10 s changes nothing in normal operation.
- **A disabled operator's non-wall screen, past its refresh token, reaches the sign-in form** (premise 1i, A7). The provider refuses
  the account there with "Account is disabled, contact your administrator." With today's realm, this is what the hourly renewal
  meets. Within 30 minutes of the screen's last refresh, the same account is still answered `User disabled` and shut out.
- **A ladder attempt can be answered by a renewal that started before it** (FR-012). Its answer then arrives sooner than a request
  of its own would bring it, and the next wait is computed as usual. No request is added and none is skipped, so the herd behaviour of
  US3 is unchanged.
- **Recovery after the outage**: at the ceiling the worst wait is 39 s (30 s plus 30 % jitter). That is inside spec 051 SC-001's
  two-minute budget, which `retrySchedule.test.ts` already guards. Today's flat 2 s ladder recovers sooner, by spending about 15 times
  as many requests to do it.
- **A wall stays mounted on an expired token while it retries.** The provider keeps `isAuthenticated` true after expiry, and a wall
  with a recoverable verdict keeps showing (spec 439). Media already established continues. This is today's behaviour, and the design
  ADR-0133 chose.
- **A refusal outlasts a grant that arrives after it** *(revision 4; FR-010)*. Take an account re-enabled while a renewal is out, on
  a screen that was refused first. It stays on "no longer authorized" until a reload, even if that renewal is then granted. Spec 051
  FR-014 accepts this, and the restart path recovers the screen on reload.
- **After a refusal, the log records failed answers, not transitions** *(revision 4)*. A `renewal→recoverable` or
  `renewal→interactive` line after `renewal→refused` is an answer the screen ignored. *(Revision 7, review CR7-4: a grant the
  refused screen ignores is no longer logged at all. `renewal→recovered` now means that the screen recovered. Revision 6 had
  accepted the line and filed F16, which is withdrawn.)*
- **In a browser, a refused screen starts no new request; a late 401 after refused runs one renewal; its answer is logged and
  ignored** *(revision 4, corrected in revision 6)*. `App.tsx` renders the not-authorized screen in place of the router, so no
  page asks the gateway for anything new.
  - A later answer can come only from the library's own renewal already out at the refusal, or from a request already out
    whose 401 lands afterwards.
  - That 401 runs the gateway renewer, which sends one `refresh_token` request. The gateway's single flight joins concurrent
    401s into that one renewal. Its answer is logged and ignored (FR-010).
  - The tests reach the same branches by calling `renewSession()` directly (R12, R13).
  - *(Revision 6, review N-8.)* Revision 4 said a refused screen "starts nothing new", which that renewal contradicts. Option
    (b) of §Revision 6 item 3 keeps the renewal and corrects the sentence. Stopping it is follow-up F17.
- **A slow commit only delays a genuinely cause-less sign-in** *(revision 5; FR-013)*. The fallback runs one commit after a
  `null`, not 250 ms after it. On a fast device that is sooner than before; on a stalled one it is as late as the stall. It is
  never earlier than the cause.
- **A non-wall screen refused `User disabled` on a slow commit** *(revision 5)*. Until revision 5 it could reach the sign-in form
  by the same race (probe R4, at base and at head). After FR-013 it is shut out. The committed reds use a wall, where the harm is
  a credential prompt on an unattended display; the non-wall restart takes the same branch.
- **A spent session on a fresh guard stays on "Session expired"** *(revision 6; FR-015)*. Until revision 6, the first unrelated
  change of the provider's state after the guard went stale classified the same cause again, and redirected. Now only a person
  pressing *Sign in again*, or a new answer, starts a redirect. The library's automatic renewal reports a failure twice, raw
  and wrapped. On a fresh guard the second report logs its classification and a second `expired→final`, and changes nothing.
- ***Try now* while an attempt is out** *(revision 7; FR-018)*. The new attempt joins the request in flight, and acts on its
  answer once. If that request is answered before the new attempt starts, the new attempt sends its own. Either way the
  attempt number moves by one, and the next wait is the first. Through the screen this stays latent while "Signing in…"
  covers *Try now* during an attempt (F10). It is the hook's contract.
- **Two cause-less fallbacks can still redirect later with no verdict recorded** *(revision 7, reviews SEC-1 and CR7-6;
  pre-existing, the same at the merge base)*.
  - On a fresh guard, the cause-less path shows "Session expired" without recording a verdict. The mid-run fallback re-runs
    on each change of the provider's state, so once the guard is 60 s old it redirects, with no new answer.
  - The mid-run fallback calls synchronously, so in a commit that carries both a cause and its trigger, it acts before the
    cause is classified.
  - The security pass found the first reaches a wall only through F4's entries (PROBE-5 and the gateway's cause-less path).
    Both are folded into F4, with their red-test shapes.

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
- **FR-004 (US2)**: Every request a renewal sends to the provider MUST be abandoned at the provider's timeout, *up to the response
  headers*: discovery and the token request alike. *(Revision 4: a body that stalls after its headers is not bounded; see Out of
  scope.)*
  - The kiosk MUST configure that timeout once, as `requestTimeoutInSeconds: 10` in `oidcConfig`, and MUST leave
    `silentRequestTimeoutInSeconds` unset. The library then derives it from the same value (premise 3e), so discovery's bound can
    never exceed the token request's.
  - Every renewal the hook starts itself MUST pass `auth.settings.silentRequestTimeoutInSeconds` explicitly, so that the library
    cannot drop it (premise 3c). That covers the gateway renewer, the restart attempt, each ladder attempt, and the expiry renewal of
    FR-005.
  - A renewal that times out MUST be classified like any other failure. An `ErrorTimeout` is *recoverable*.
- **FR-005 (US2)**: When the access token expires, and no verdict stands and none of the hook's own renewals is in flight, the hook
  MUST start one bounded renewal and act on its classified outcome, the way the restart attempt does. It MUST NOT redirect on the
  expiry event itself.
- **FR-006 (US3)**: The attempt number MUST be reset to 1 only when the verdict **becomes** recoverable. A further recoverable failure
  advances it.
- **FR-007 (US3)**: At most one ladder attempt per screen MUST be in flight, and FR-012 widens this to every renewal of the hook's
  own. The ladder's schedule MUST be keyed on the verdict and the attempt number only, not on the identity of the provider's state
  object.
- **FR-008**: This slice MUST NOT change `apps/shared`, `apps/management-web`, `apps/management-cameras`, the realm file, the retry
  schedule's constants, the screens' text, or `App.tsx`. In `oidcConfig` it adds exactly the two settings of FR-004 and FR-011, and
  changes no client, scope, lifetime or storage. The production change is `apps/kiosk-web/src/app/useSessionExpiry.ts`,
  `apps/kiosk-web/src/app/identityFailure.ts` and `apps/kiosk-web/src/app/auth.ts`.
- **FR-009**: The interactive verdict MUST be written to the resilience log like the other two, with the cause's code, and its words
  MUST NOT reach the screen (spec 051 FR-009 and FR-010).
  - *(Revision 4)* The code MUST be read through the binding's wrapping (`innerError`), the way the classifier reads it, for every
    verdict. A cause with no code is logged by its outermost error's name (`TypeError`, `ErrorTimeout`).
  - `describeCause` stays the only place a cause becomes text. The library's error keeps the posted form, which includes the
    refresh token.
  - *(Revision 5, review F-B)* `describeCause` MUST return a string by construction. A name is used only when
    `typeof name === 'string'` and it is not empty; otherwise the cause is logged as `'unknown'`. No reachable cause changes what
    is logged.
  - *(Revision 6, review N-7)* A cause that is not an object MUST be logged as its `typeof` word, never as its own text. No
    reachable cause changes what is logged.
- **FR-010 (US1, US3; strengthened in revision 4)**: A *refused* verdict MUST be final for the life of the page (spec 051 FR-014).
  Once the screen is refused, none of these may move it off the not-authorized screen:
  - a later *recoverable* classification, whether from the gateway renewer, the library's own renewal, or a timeout;
  - a later *interactive* classification;
  - a ladder attempt's success, including the success of a renewal that started before the refusal and that the ladder joined
    (FR-012).

  Each failed answer is logged as it is today, `renewal→<verdict>` with its cause. A success is not logged: a refused screen
  has not recovered. *(Revision 7, review CR7-4: this said "or `renewal→recovered`". The line now comes after the refused
  guard, not before it.)* Nothing else changes: not the verdict, the state or the attempt number, and nothing redirects. The
  ladder does not run again. A reload is the only way out.
- **FR-011 (US2, US3)**: A library renewal that times out MUST be handed to the hook on its first timeout, not retried by the
  library: `maxSilentRenewTimeoutRetries: 0` in `oidcConfig`. The library then raises `silentRenewError` with the `ErrorTimeout`
  (premise 3f). The hook classifies it *recoverable*, and the ladder of ADR-0133 is the only retry.
- **FR-012 (US2, US3; revision 3)**: The hook MUST have at most one renewal of its own in flight. Its own renewals are the gateway
  renewer, the restart attempt, each ladder attempt, and the expiry renewal.
  - A renewal asked for while one is in flight MUST NOT send a request. It MUST receive the in-flight renewal's answer.
  - A ladder attempt answered this way MUST act on the answer as its own: `null` advances the attempt number, and a user ends the
    ladder.
  - The library's own automatic renewal is not one of the hook's, and MUST NOT be joined (premise 3c).
  - FR-005's guard is unchanged: expiry starts nothing while one of the hook's renewals is out.
- **FR-013 (US2; revision 5)**: When a cause exists, the cause MUST decide a failed renewal, however long the commit that carries
  it takes. This binds the three renewals of the hook's own that fall back when they resolve `null`: the restart attempt, the
  gateway renewer and the expiry renewal.
  - The cause-less fallback MUST run only after the commit that carries the `null`'s continuation has run its effects, and after
    any cause committed with it has been classified. It MUST NOT be scheduled on a timer.
  - The in-flight mark MUST stay held until the fallback runs, so that a cause-less caller in between (the gateway's
    `onSessionExpired`, an expiry) stands down as it does today.
  - The fallback MUST act at most once per `null`, and at least once per commit that carries one, however often the effect
    that runs it re-runs. *(Revision 6, review N-5: it said "once per null". Two `null`s batched into one commit get one
    fallback, and the second would stand down.)*

  So a wall that is refused, or offline, is never sent to sign-in by these paths because a commit was slow (ADR-0133), and
  neither is a non-wall screen refused `User disabled`. A `null` that no cause follows still takes the cause-less path, one commit
  later: one `signinRedirect`, or "Session expired" while the guard is fresh. The ladder's `null` advances the attempt number,
  has no fallback, and is unchanged.
- **FR-014 (US1; revision 6)**: Every classification of a failed renewal MUST use the screen's grant, as FR-001 does, on every
  path. That includes the ladder's rejection handler. A ladder attempt whose renewal rejects MUST be classified by
  `classifyRenewalFailure(cause, grant)`, and then:
  - **recoverable**: the attempt number advances, exactly as today, with no log line and no verdict write;
  - **refused or interactive**: it is handled like a cause from any other source. `renewal→<verdict>` is logged with the cause,
    FR-010's guard applies, and an interactive verdict takes FR-001's sign-in: one `signinRedirect` with `returnTo`, or
    "Session expired" while the guard is fresh. Either one stops the ladder (FR-003).

  The ladder's effect MUST keep FR-007's dependencies. Reaching that handling MUST NOT key the ladder on anything that changes
  with the provider's state.
- **FR-015 (US1; revision 6)**: The hook MUST classify each error object it reads from `auth.error` at most once, however often
  the effect that reads it re-runs.
  - The record of the last object classified MUST be written when the classification runs, not when it is queued. A
    classification that the effect's cleanup cancels is then still made by the effect's next run.
  - FR-013's ordering MUST hold. In the commit that carries a cause and a `null`, the cause is classified before the cause-less
    fallback runs.
  - Errors handed over by the library's renew-error event are not read from `auth.error`, and are unaffected. The binding's
    wrapped copy of the same failure is a different object, and it too is classified once.

  So a screen on "Session expired" stays there until a person presses *Sign in again* or a new answer arrives, however long it
  waits and whatever else the provider's state does (spec 011 FR-014).
- **FR-016** *(withdrawn in revision 6; not reused)*: it would have stopped a refused screen's renewer from renewing. The
  coordinator chose option (b) of §Revision 6 item 3: a late 401 after refused runs one renewal, logged and ignored, as R12 and
  R13 encode. Stopping that request is follow-up F17.
- **FR-017 (US2; revision 7)**: On a restart, the stored grant MUST be presented at most once before its answer decides,
  whichever starts first: the restart attempt or the renewal that the expiry starts.
  - A renewal started by the expiry event MUST count as the restart attempt. The restart attempt MUST NOT send a request
    afterwards, whatever that renewal's answer: a user, a cause, or a `null` with no cause.
  - The outcome is decided as FR-005 and FR-013 already say, through the same classification and the same cause-less fallback.
  - A mid-run expiry is unaffected: the restart attempt never runs on a page that has held a session.
- **FR-018 (US3; revision 7)**: Each ladder attempt's answer MUST be acted on once, by the newest attempt that awaits it.
  - An attempt that *Try now* replaces while its request is out MUST NOT act on that request's answer. The attempt that
    replaced it joins the request (FR-012) and acts on its answer. If the request is answered before the new attempt starts,
    the new attempt sends its own.
  - So a `null`, or a rejection classified *recoverable*, advances the attempt number once. A success logs `renewal→recovered`
    once and clears the verdict once. A rejection classified refused or interactive reaches `beginReauthentication` once.
  - An attempt is replaced only by the ladder scheduling a newer one. A change of verdict while an attempt is out does not
    replace it: its answer still meets FR-010's guard.
  - FR-007's dependencies MUST stay as they are. What records the newest attempt MUST NOT re-arm the ladder.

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
- **SC-006 (US2)**: the gateway's `renewSession()` against a hung token endpoint resolves `undefined` within the configured timeout. So
  does a `renewSession()` on a screen restored from storage whose discovery hangs, as configured for production. Both observed **red**
  before the change (neither settles).
- **SC-007 (US3)**: with jitter pinned, the reconnecting screen reaches "Attempt 3", and the wait before the third request is at least
  3.5 s (it is 2 s today). Observed **red** before the change.
- **SC-008 (US3)**: a provider that takes 2.5 s to fail never has two attempts from one screen in flight. Observed **red** before (2 in
  flight).
- **SC-009 (US3)**: a hung restart attempt and a hung ladder attempt are each aborted at the timeout, whether the token request or
  discovery hangs, and the ladder makes a further attempt. Observed **red** before (nothing is ever aborted).
- **SC-010**: every existing `apps/kiosk-web` test passes. The only edits to existing test files are the declared harness changes:
  - plan §Tests' completion: the hand-built `useAuth` doubles gain the `settings` the real context has;
  - revision 2's two corrections to the frozen red file (premise 4c);
  - one production setting read through by the adversarial file (T014).

  No assertion changes. *(Revision 4 adds cases to `App.sessionExpiry.adversarial.test.tsx` and `app/identityFailure.test.ts`: R12
  to R16, G5, and the classifier's unit cases. It edits no existing case or helper.)* *(Revision 5 declares one harness change
  in `App.sessionExpiry.adversarial.test.tsx`. The stand-in wall reads `useAuth()` and can stall its render on the commit that
  carries a cause, and `ReconnectingScreen` is wrapped so it can stall likewise while still rendering the real screen. Both are
  inert unless a test sets the stall. Revision 5 adds R17 to R19 and edits no assertion.)* *(Revision 6 declares rename-only
  and comment-only edits:*
  - *`App.sessionExpiry.adversarial.test.tsx`: N-1's rename and comments, and CR-f's comments;*
  - *`app/useSessionExpiry.test.ts`: I-1's comments.*

  *It adds R20 and G6 to `app/useSessionExpiry.test.ts`, and R21 to the adversarial file, and edits no assertion. R12 and R13
  are not touched (option (b), §Revision 6 item 3).)*

  *(Revision 7 adds R22 to the adversarial file, and R23 and G7 to `app/useSessionExpiry.test.ts`. It declares two edits:*
  - *`app/useSessionExpiry.test.ts`: the `{ timeout: 8_000 }` on `ladderRejecting`'s settle is dropped (T047-6). This is not
    an assertion edit;*
  - *`App.sessionExpiry.adversarial.test.tsx`: R15's two rows are amended, a behaviour-changing amendment decided by the
    CR7-4 disposition (§Revision 7 item 3). Their settle on `renewal→recovered` becomes a settle on the grant having arrived.
    One assertion is added, and every existing assertion is kept.*

  *No other committed case changes.)*
- **SC-011 (phase 5)**: on the dev stack, the procedure below shows US1, US2 and US3 in a real browser, step 4 included. Step 5
  (revision 4) is optional. R12 to R15 are what discharge FR-010.
- **SC-012 (US2, US3)**: as configured for production, a screen whose automatic renewal meets a hanging discovery raises
  `silentRenewError` within the timeout plus settling, and logs `renewal→recoverable`. It is not redirected, and its wall stays
  mounted once. Observed **red** before the change: no `silentRenewError` is ever raised.
- **SC-013 (US1; updated in revision 4)**: a non-wall screen already refused (`User disabled`) is not redirected by a later `Token
  is not active` answer. This holds in two cases:
  - the answer comes straight after the refusal: the `f01` guard, green before the change and red under revision 1's design;
  - a recoverable answer comes between them (R12, PROBE-1): red at `2d86eb9f`, `signinRedirect` called once.

  It guards FR-010.
- **SC-014 (US2, US3; revision 3)**: the adversarial case *A wall whose token expires while discovery hangs ends the renewal its
  expiry starts within the bound* passes. Observed **red** under revision 2's design (`ac9fd6fb`): `requests the expiry started
  still out after the bound: expected 1 to be +0`.
- **SC-015 (US3; revision 3)**: a refused request whose renewal is asked for while a ladder attempt is out sends no second token
  request, and resolves with that attempt's token (R11). Observed **red** under revision 2's design (two requests in flight).
- **SC-016 (US3; revision 4)**: a wall refused with `invalid_client`, whose next renewal meets an outage or times out, is not
  mounted again and is not redirected. Over the ladder's first wait at its longest, it makes no further token request (R13,
  PROBE-2). Observed **red** at `2d86eb9f`: the stand-in mounts again, and one further token request is made.
- **SC-017 (US3; revision 4)**: a wall refused while the library's own renewal is out stays not authorized when that renewal then
  fails (R14). Observed **red** at `2d86eb9f`: the not-authorized screen is gone.
- **SC-018 (US3; revision 4)**: a wall refused while a ladder attempt, or a renewal the ladder joined, is out stays not authorized
  when that renewal is granted (R15). Observed **red** at `2d86eb9f`: the stand-in mounts again.
- **SC-019 (FR-009; revision 4)**: every `renewal→*` line logged for an answer that carries an OAuth code names that code, on the
  `auth.error` path and the library's event alike (R16). Observed **red** at `2d86eb9f`: `ErrorResponse`. A cause with no code is
  logged as `TypeError` or `ErrorTimeout` (G5), green before and after. *(Revision 5: R16 and G5 also guard F-B, and pass before
  and after it, unmodified.)* *(Revision 6: they also guard N-7, and pass before and after it, unmodified.)*
- **SC-020 (revision 4)**: `classifyRenewalFailure`'s pure unit cases pass on `2d86eb9f`, and pass unmodified after the one-walk
  refactor (characterisation).
- **SC-021 (US2, FR-013; revision 5)**: with the render of the commit that carries the cause stalled by 400 ms, a wall ends not
  authorized and `signinRedirect` is never called, on each of three paths:
  - the gateway renewal answered `invalid_client` (R17);
  - the restart attempt answered `Token is not active` (R18);
  - the expiry renewal answered `Token is not active` (R19).

  Each is observed **red** three times at `ba8835b5`, with `signinRedirect` called once. With the fix reverted (the
  counterfactual), all three are red again. *(Revision 6, review N-6: this said "with the 250 ms wait put back on top of the
  fix". The counterfactual reverted the fix, and a wait added on top would probably have been green.)*
- **SC-022 (FR-013; revision 5)**: a renewal that resolves `null` with no cause still reaches the cause-less path. The five
  existing cases are green before and after the fix, unmodified (characterisation): `useSessionExpiry.test.ts`'s *a renewal that
  resolves null with no cause ever arriving still redirects once settled*, and `App.test.tsx`'s *Tries the stored grant first,
  then redirects when it yields nothing*, *Shows the session-expired screen instead of redirecting again while the loop guard is
  fresh*, *Retry on the session-expired screen clears the guard and starts a fresh sign-in* and *Keeps the session-expired screen
  distinct from the no-longer-authorized one*.
- **SC-023 (FR-013; revision 5)**: after the fix, the whole adversarial file passes five consecutive runs under the machine's load
  at the time, with zero failures, and the load average is recorded for each run. That includes the guard that failed at load
  about 99, *The restart attempt refused for a wall whose grant ended ends not authorized*.
- **SC-024 (US1, FR-014; revision 6)**: a non-wall screen on "Reconnecting" whose ladder attempt is rejected with
  `invalid_grant` / `Token is not active` calls `signinRedirect` once with `returnTo`, and does not end refused (R20).
  - Observed **red** three times at `c46db92a`: `signinRedirect` called 0 times, and the screen refused.
  - With the fix reverted, red again.
  - A wall's spent grant, and a disabled account, rejected the same way still end refused with no redirect (G6). Green before
    and after.
- **SC-025 (US1, FR-015; revision 6)**: a non-wall screen on "Session expired" for a spent session, whose redirect guard has
  then gone stale, is not redirected when the provider's state changes for an unrelated reason. It logs no second
  classification of that cause (R21).
  - This holds whether the cause came from one of the hook's own renewals, or from the library's automatic renewal, which
    reports it twice.
  - Observed **red** three times at `c46db92a`: `signinRedirect` called once.
  - With the fix reverted, red again.
- **SC-026** *(withdrawn in revision 6, with FR-016; not reused)*. Under option (b), R12 and R13 stay as committed and keep
  guarding FR-010 (SC-013, SC-016).
- **SC-027 (revision 6)**: SC-023, repeated after revision 6's fixes. The whole adversarial file passes five consecutive runs
  under the machine's load at the time, with zero failures, and the load average is recorded for each run.
- **SC-028 (US2, FR-017; revision 7)**: a restart whose expired event fires before its restart attempt sends one token request
  when that request is answered `Token is not active`, on a non-wall screen (interactive) and on a wall (refused). It logs one
  verdict line (R22).
  - Observed **red** three times at `54c9639c`: `expected 2 to be 1`.
  - With the fix reverted, red again.
  - Probe 2's three rows, the rest of the *Expiry* block and SC-022's five cases stay green throughout.
- **SC-029 (US3, FR-018; revision 7)**: *Try now* pressed while a ladder attempt is out, followed by that attempt's failure,
  leaves the attempt number at 1. This holds whether the attempt resolves `null` or rejects `TypeError` (R23).
  - Observed **red** three times at `54c9639c`: `expected 2 to be 1`.
  - With the fix reverted, red again.
  - A plain outage rejection still advances the attempt number from 1 to 2 with no redirect (G7). Green before and after.
- **SC-030 (US3, FR-010 as amended; revision 7)**: a wall refused while a ladder attempt, its own or a joined one, is out logs
  no `renewal→recovered` when that attempt is granted. It stays not authorized and is not mounted again (R15 as amended).
  - Observed **red** three times at `54c9639c`, on the added assertion.
  - With the fix reverted, red again. That discriminates only because FR-018 replaces an attempt on a newer schedule, not on a
    change of verdict (§Revision 7 item 2).
- **SC-031 (revision 7)**: SC-023, repeated after revision 7's fixes. The whole adversarial file passes five consecutive runs
  under the machine's load at the time, with zero failures, and the load average is recorded for each run.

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
4. **US2, discovery.** As step 3, but also route `**/.well-known/openid-configuration` with a handler that never fulfils, before the
   reload. The page has not fetched discovery yet, so the library's renewal asks for it first. Observe the discovery request aborted
   about 10 s after it starts. Then observe `renewal→recoverable` with cause `ErrorTimeout`, and the ladder's attempts asking for
   discovery again at growing gaps, with no request at a steady 5 s rhythm. The wall stays on its own origin throughout. (Before: one
   discovery request that never ends, and "Signing in…" or a redirect at expiry.)
5. *(Optional; revision 4, FR-010.)* **A refusal stands.** A refused screen starts nothing new (§Edge Cases), so the later answer
   has to come from a renewal already out.
   1. Sign a wall display in on `/wall/`. Route the token endpoint so that the first `refresh_token` request is held, and every
      later one is answered `401 {"error":"invalid_client","error_description":"Invalid client or Invalid client credentials"}`.
   2. Age `expires_at` to now + 65 s and reload. The library's own renewal starts about 5 s later and is held.
   3. Answer one gateway API call `401`, so that the hook's renewal is sent and refused. Observe "This screen is no longer
      authorized".
   4. Abort the held request (`route.abort('failed')`). Observe `renewal→recoverable` with cause `TypeError` in the resilience log.
   5. Wait out the ladder's first wait at its longest, plus settling (about 3.6 s). Over that time, observe no further token request,
      no navigation, and no layout grid.

   (At `2d86eb9f`: the grid comes back, a ladder attempt about 2 s later is answered `invalid_client`, and the screen goes back to
   "no longer authorized".)

   The non-wall variant is the same on `/kiosk/`, with `User disabled` in place of `invalid_client`, and `Token is not active` for
   every request after the abort. Observe no navigation to the provider. (At `2d86eb9f`: the page navigates to the authorization
   endpoint about 2 s after the abort.)

*(Revision 5 adds no step.)* A commit slower than 250 ms cannot be produced on demand in a browser without instrumenting the page,
and that instrumentation would be R17 to R19 again. They drive the real binding and the real library, and they discharge FR-013.

*(Revision 6 adds no step.)*
- R20's path is reachable only through a `signinSilent` that rejects, and a browser running the pinned binding never produces
  one.
- R21 needs the redirect guard to outlive 60 s, followed by a state change that carries no new answer. R21 drives that through
  the real binding and library, and discharges FR-015.

*(Revision 7 adds no step.)*
- R22 needs the expired event to fire before the restart attempt starts. In a browser that takes a main thread blocked for
  about a second at load, which cannot be produced on demand without instrumenting the page. R22 forces the order with the
  harness's gated store, through the real binding and library, and discharges FR-017.
- R23 needs *Try now* during an attempt, which the screen hides behind "Signing in…" (F10).
- R15 as amended drives a grant that arrives after a refusal, through the real binding and library, and discharges FR-010's
  amended logging.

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
  does not end with the session. *(Revision 4, review S5, accepted.)* A missing scope would count as session-bound. That cannot
  happen: `auth.ts` always sets the scope, and the library defaults it to `openid`.
- **A5**: **The bound is 10 s, configured once as `requestTimeoutInSeconds`** (revision 2). The library derives
  `silentRequestTimeoutInSeconds` from it (premise 3e), and the hook reads that from `auth.settings`. 10 s is the library's own
  default for the silent timeout, so the token request's bound is what it would have been if the library's argument spread did not
  drop it. Discovery's bound is new. Revision 1 read the bound from the provider and added nothing to `oidcConfig`. That left
  discovery unbounded, which is why this assumption changed.
- **A6**: **The gateway's cause-less path stays as it is.** When a renewal succeeds but the retried request is still refused, a wall can
  still be redirected (premise 3d(3)). Deciding what a wall shows there instead is a choice about the wall's posture and is left to a
  human (follow-up F4).
- **A7 (marked; revision 2)**: **A disabled operator's non-wall screen whose refresh token has expired goes to the sign-in form, where
  the provider refuses the account.** It is not shown "no longer authorized".
  - **No client-side discriminator exists** (premise 1i). Past the refresh token's expiry, Keycloak answers before reading the
    account, and four account states return the same body. The screen holds nothing else to ask with: the SSO session and its
    cookie have ended too.
  - **With today's realm this is the hourly path**, because the access token (3600 s) outlives the refresh token (1800 s).
  - **One route only** *(revision 4)*. A7 covers a screen that was not already refused. A screen shut out with `User disabled`
    stays shut out, even after its refresh token has expired and a later renewal is answered `Token is not active` (FR-010). At
    revision 3 a second route reached the form: through a recoverable answer in between (PROBE-1). Revision 4 closes that route.

  This slice accepts it, and does not block, for four reasons:
  1. **No wall is affected.** A wall's `invalid_grant` stays *refused* whatever its description (FR-002, G2).
  2. **Commissioning's revocation is unaffected.** A revoked client is answered `invalid_client` before the grant is read
     (premise 1j).
  3. **The form refuses the account** (measured: "Account is disabled, contact your administrator.", and no code).
  4. **The form is not new exposure.** A non-wall screen already offers sign-in whenever it is unauthenticated: that is ADR-0080's
     non-wall flow, which this slice does not change. The "no longer authorized" such a screen shows today was never knowledge,
     because every account received it at 59 minutes.

  The remedy is server-side, and a human decision: an access token shorter than the idle window means renewal meets a live refresh
  token, and the answer carries the account's state (#3391, follow-up F8). **If a human rules that a disabled operator's non-wall
  screen must never show the form, the issue takes `agent:blocked`**, because no kiosk-side change can deliver that.
- **A8 (revision 2)**: **Handing a timed-out library renewal to the ladder is not #3396's decision.** #3396 asks a human to set
  `maxSilentRenewTimeoutRetries` for the **console**, where a raised `silentRenewError` ends the console (spec 514). That trades
  availability against session hygiene. In the kiosk, a raised `ErrorTimeout` is classified *recoverable* (ADR-0133, decided), the
  screen keeps what it shows, and the ladder retries with backoff and jitter. Nothing ends, and only who retries changes. This slice
  also needs it: bounding discovery without the hand-off would itself start a flat 5 s retry against an unreachable provider
  (premise 3f), the herd US3 removes. The console's setting is untouched, and #3396 stays open (follow-up F12).
- **A9 (marked; revision 5)**: **The binding dispatches the cause before it resolves `null`.** In `react-oidc-context` 3.3.1
  (`:179-190`) the wrapper dispatches `ERROR`, then `NAVIGATOR_CLOSE`, then returns `null`. FR-013 rests on that order, not on a
  duration. A binding that resolved `null` first, and set the error in a later task, would let the fallback run before the cause
  arrived, and a wall would be redirected. The guard is the real binding itself: R17 to R19 and the slice's no-stall guards all
  drive it, so a binding upgrade that reversed the order is expected to turn them red. A bump of the binding runs them.

  *(Revision 6, review N-4: the ordering also rests on the scheduler.)*
  - **The dependency.** The error effect's microtask must not be cancelled and re-queued before it runs. The effect's cleanup
    cancels the classification it queued, and its next run queues a fresh one, which lands behind a fallback already queued.
    So suppose the passive effects of two commits were flushed with no microtask checkpoint between them, and the second commit
    changed `auth`. The fallback would then run before the cause.
  - **Why it cannot happen at the pinned versions.** `react` 19.3.1 requests a paint on every commit. `scheduler` 0.28.0's
    `shouldYieldToHost()` returns true while a paint is pending. So a microtask checkpoint always separates two commits' passive
    flushes.
  - **The probe.** The T012 reviewer injected a second renewal's `NAVIGATOR_INIT` between the cause's commit and its passive
    flush, with 0 ms and 20 ms stalls. Every run stayed refused, with no redirect (`probe3304/cancel.probe.test.ts`).
  - **FR-015 does not remove it.** Its ref is written when the classification runs, so a cancelled classification is still
    re-queued behind the fallback.
  - **The guard.** A bump of `react` or `scheduler` runs R17 to R19 and the block *A slow commit cannot let the cause-less
    fallback pre-empt the cause*.

## Out of scope

- **The realm's lifetimes** (#3391, human). With today's realm, US1 fires hourly on every non-wall screen (premise 1e).
- **Rewriting the hook as an explicit reducer state machine** (the issue's longer-term suggestion). None of the three defects needs
  it (plan §Alternatives).
- **The console**: #3303 / spec 514, and #3396.
- **#3394** (a WHEP 401 and "Session expired"; shared code) and **#3395** (the layout hub's `CloseOnAuthenticationExpiration`).
- **The library's own automatic renewal's token request being unbounded** (premise 3c). Reporting it upstream is follow-up F2.
- **Out-of-slice findings of the adversarial pass**:
  - "Signing in…" covering each bounded attempt, which hides *Try now*;
  - the harness's `afterEach` spy-restore leak.

  These are follow-ups F10 and F11. *(Revision 4: the third finding, recoverable overwriting a standing refusal (spec 051 FR-014, F9),
  is now in scope as FR-010.)*
- **The `.catch` branches the real binding never reaches** (the renewer's, the restart path's and the ladder's). They are left in
  place, since removing them is a refactor (follow-up F6). *(Revision 6: the ladder's now classifies with the grant (FR-014).
  The renewer's and the restart path's already did, through `beginReauthentication`.)*
- **A response body that stalls after its headers** *(revision 4, review F1)*.
  - The library's timeout ends when the headers arrive (`oidc-client-ts.js:704`), and `postForm` reads the body with no signal
    (`:784`). Single flight (FR-012) makes every caller of the hook's renewal wait on that body.
  - It needs a stall in mid-response with no connection reset, and develop has no bound at all.
  - Follow-up F13: a bound on the body read, or releasing the single-flight slot.

## Follow-ups

The full list, F1 to F19, is plan §Follow-ups.

Revision 7 changes these:
- **F4** *(extended; reviews SEC-1 and CR7-6, both pre-existing)*: two cause-less fallbacks can redirect later with no verdict
  recorded. Each gets a red test of R21's shape on the mid-run path (plan §Follow-ups).
- **F10** *(narrowed)*: the ladder's double advance after *Try now* is fixed here (FR-018). F10 keeps the UX finding: "Signing
  in…" covers *Try now* during an attempt.
- **F16** *(withdrawn; review CR7-4)*: a refused screen no longer logs `renewal→recovered`, so there is no line to annotate.
- **F18** *(new; review CR7-2, accepted; with the SEC-lead)*: a grant with no refresh token renews through the `prompt=none`
  iframe, and its `login_required` gives an endless ladder. It is unreachable with the shipped realm. The SEC-lead's probe goes
  with it.
- **F19** *(new; review T047-1)*: the load-sensitive cases: *Try now at the ceiling*'s 1 s margin, and
  `CellPageLabelAge.test.tsx`.
- **PR wording, not follow-ups** (reviews CR7-5 and SEC-2): "each error object once", not "acted on once"; and `describeCause`
  writes "`typeof` for non-object causes and names; OAuth codes verbatim and structured".

Revision 6 changes these:
- **F6** *(narrowed)*: the ladder's classifier is fixed here (FR-014). F6 keeps the rest: removing the `.catch` branches the
  real binding never reaches, and moving `useSessionExpiry.test.ts` off its rejecting double.
- **F15** *(extended; review CR-c)*: the expiry renewal can send a second `refresh_token` request while the library's unbounded
  renewal is pending. Under rotation, the later answer is ruled refused, and refused is final. Filed as one follow-up with F15's
  realm posture.
- **F16** *(new; review CR-d / N-3)*: `renewal→recovered` is logged on a screen that stays refused, as FR-010 requires. Add the
  screen's state to that line, so the log does not read as a recovery.
- **F17** *(new; review N-8; option (b) of §Revision 6 item 3)*: on a refused screen, a late 401's renewal sends one
  `refresh_token` request whose answer is logged and ignored. A refused client need not be asked again. The fix that was
  specified and withdrawn here: the renewer answers `undefined` while refused, with R12 and R13 rewritten as its reds, since
  they encode the current behaviour.

Revision 5 adds none: F-A and F-B are fixed here, and F-C is already F6.
Revision 4 changes these:
- **F9** is now in scope (FR-010).
- **F13** *(new; review F1)*: a body that stalls after its headers is unbounded, and single flight makes every caller wait on it.
  The fix is a bound on the body read, or releasing the slot.
- **F14** *(new; review F3)*: a code exchange slower than 10 s on first boot times out. The screen then gets a ladder that cannot
  succeed, because there is no grant to renew.
- **F15** *(new; review S3; human, realm posture)*: the design depends on the realm not rotating refresh tokens. With
  `revokeRefreshToken` on, a renewal the client aborts at 10 s after the provider has rotated the token strands the device.
- **F4** *(extended)*: PROBE-5. A wall whose renewal is answered `200` with `expires_in: 0` falls back to the cause-less path and
  redirects. This is pre-existing.
- **F6** *(extended; review F5)*: the ladder's `.catch` still classifies with `classifyIdentityFailure`, not
  `classifyRenewalFailure`. It is unreachable, as F6 records.
- **F8** *(extended; review Q1)*: in the comment on #3391, also record what is untested or out of reach: a disabled account with a
  live sign-in cookie; an administrator's sign-out, which is not a revocation; and an hourly credential prompt on non-wall screens.
- **F10** *(extended; review F4)*: the ladder advances twice if *Try now* runs it again while an attempt is out. A joined `null`
  then reaches two continuations. It is latent: "Signing in…" hides *Try now* during an attempt, so it becomes reachable only once
  F10 is fixed. *(Revision 7, review CR7-3: fixed in this slice after all (FR-018). The hook's contract has to hold whatever the
  screen shows.)*


**Amendment 2026-12-26 (#3446):** option (b) is superseded. A refused screen sends Keycloak nothing more: the registered renewer answers `undefined` without a request while the verdict is refused (plan §2l, now built). R12 and R13 were rewritten accordingly.

**Amendment 2026-12-26 (#3451):** assumption A3 is decided. On a session-bound (non-wall) grant `invalid_grant` / `Session not active`, an administrator's sign-out, is interactive and goes to sign-in like `Token is not active`. A wall and a grant that outlives the session stay refused; `User disabled` and every other refusal stay refused. Wherever this spec or plan records `Session not active` as refused or "unchanged (A3)", including plan rows G3 and the outcome table, this amendment supersedes it.
