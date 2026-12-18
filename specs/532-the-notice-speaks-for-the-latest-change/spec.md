# Feature Specification: Layouts and Overlays: the fault notice speaks for the operator's latest change

**Feature Branch**: `fix/3472-revert-failure-notice` (cut from `origin/develop` at `773982fb`). Phase 4 starts after #3471
(spec 531, PR #3486) has merged, on this branch rebased onto it.

**Created**: 2026-12-18

**Status**: Drafted for review. No `[NEEDS CLARIFICATION]` markers remain. Judgement calls are marked **[J1]**-**[J4]** and
assumptions **[ASSUMPTION]**. Nothing here waits on a human decision.

**Issue**: #3472. **Lane**: autonomous (ADR-0144), `agent:ready`. Found in spec 523's phase-6 review (#3322).

**Input**: "Layouts and Overlays: an earlier publish or archive error hides a later Revert failure" (#3472).

**Phase 4a colour**: **red** (behaviour-changing: the notice shows a different refusal, or none, where it showed the old one).
Everything that must not move is characterisation. It stays green **unmodified**. No existing test file is edited. Two harness
edits are declared (plan, *Declared test edits*).

**Governing decisions**:
- **ADR-0075** (RTK Query). Each page holds four mutation hooks. Every hook keeps its own last result, so an old refusal stays in
  its hook until that same mutation runs again. The fix reads RTK's own record of when each one started. No API slice changes.
- **ADR-0113** (optimistic concurrency). A refusal is routine. The notice's Reload link exists because of it, and it must follow
  the refusal the notice shows.
- **The console's existing rule for whose failure a notice shows**, which this slice applies rather than inventing a new one:
  - `RetryBanner` reports the list query's **latest** attempt. A later successful read clears it.
  - The editor dialogs show the error of the action in hand (`isEdit ? editState : createState`, `LayoutEditorDialog.tsx:52`,
    `OverlayDraftForm.tsx:118`). They reset both mutations so that "a refused save's banner must never survive into a later mount
    of this form for a different target" (`useUnmountMutationReset.ts`, `useResetMutationsOnClose.ts`).
  - A single RTK mutation already behaves this way on its own: running it again clears its old error.
- **Spec 523** (Revert asks first) and **spec 531** (#3471, focus after a confirmed Revert or Archive). Both leave the notice
  alone. Spec 531's non-changes say: *"The fault notice's content and order are #3472's, not this slice's."*
- ADR-0036 (smallest change), ADR-0139 and ADR-0144 (red first, two colours, the lane), ADR-0053 (test names), ADR-0109 (`[P]`,
  contention), ADR-0108 (e2e against a live stack), ADR-0150 (waits are conditions). **ADR-0079: N/A** (no form).

**New ADR needed**: **No.** This applies the console's existing rule to two pages. Follow-up F1 would apply it to two more. If
it ever becomes a rule for every console notice, that rule might deserve an ADR, and writing one is not the lane's job
(ADR-0144).

**Latency budget (§IV): N/A.** No leg. Only the management console decides which stored error it renders. No request, event,
message or kiosk code path moves, and no figure is claimed.

## The issue's claims, checked (`773982fb`)

"Probed" means a throwaway Vitest file and a throwaway copy of the design in this worktree, both deleted afterwards (plan,
*Measured while planning*).

| # | Claim in #3472 | Verdict | Evidence |
|---|---|---|---|
| 1 | The notice shows one mutation error, picked in a fixed order with publish first | **True on both pages** | `LayoutsPage.tsx:108` and `OverlaysPage.tsx:106`: `publishState.error ?? archiveState.error ?? branchState.error ?? revertState.error`. |
| 2 | An earlier publish or archive refusal keeps its error state | **True** | An RTK mutation hook keeps its last result until it runs again or is reset (`buildHooks.ts:2302-2358`). Neither page calls `reset`. |
| 3 | A later refused Revert is hidden behind it | **True, and wider than Revert** | Revert is last in the chain, so any earlier refusal hides it. Branch is hidden by publish and archive, and archive by publish. Discard draft runs the archive mutation, so it shares archive's place. **Probed**: with a refused publish and a later refused revert, the notice reads `publish refused Reload`. |
| 4 | (Not in the issue) A later **success** does not clear an older refusal either | **True** | A refused publish followed by a successful revert leaves the publish refusal on screen, under *"Could not apply that change."* **Probed.** → [J1] |
| 5 | `layoutsPageHarness.tsx:57` pins the revert state to `{ isLoading: false }`, so no RTL test can produce a layouts revert refusal | **True, and archive and branch are pinned too** | `layoutsPageHarness.tsx:55-57` return fixed `{ isLoading: false }` literals. The overlays harness has all four as mutable state (`overlaysPageHarness.tsx:28-36`). |
| 6 | The suggested direction: show the most recent mutation's error, or reset the others when one starts | **Adopted: the most recent**, read from RTK's `startedTimeStamp` | [J2]. Both suggestions produce the same behaviour, [J1]. |

## The rule

**The notice speaks for the change the operator started last.**
- If that change was refused, the notice shows its refusal, with Reload when it is a conflict.
- If it succeeded, or is still running, the notice shows nothing.
- An older refusal never comes back on its own.

Stated in terms of refusals, which is how the code reads it: **the notice shows the most recent refusal, unless a change has
started since.**

**[J1] Why the latest change, and not merely the latest refusal.** The issue's acceptance asks only for the latest refusal. Both
rules satisfy it, and they differ only when a later change has succeeded or is still running.
- The notice's own fallback sentence is *"Could not apply that change."* Under "latest refusal only", a refused publish followed
  by a successful revert would tell the operator that the revert failed.
- Both of the issue's suggested directions produce the latest-change rule. Resetting the others when a mutation starts clears
  them on success too.
- It is the console's existing rule (*Governing decisions*): `RetryBanner`, the editor dialogs, and RTK's own per-mutation
  lifecycle all report the latest attempt.
- The code is the same size either way.

## Scope

| Page | Has the defect | In this slice |
|---|---|---|
| Overlays | Yes (claim 1) | **Yes** |
| Layouts | Yes (claim 1) | **Yes**, with the harness gap closed (claim 5) |
| Rules (`RulesPage.tsx:82`, publish and archive) | Same class, two mutations | No → F1 |
| System variables (`SystemVariablesPage.tsx:89`, set value and archive) | Same class, two mutations | No → F1 |

**One slice covers both pages.** They have the same four mutations, the same chain and the same notice. The rule lives in one
pure function beside `chainView.ts`, which both rows already share for the same reason: if two copies drifted, the two pages
would disagree. **Nothing in `apps/shared` changes**, so there is no ADR-0109 contention.

## User Scenarios & Testing

### User Story 1: An operator whose latest change was refused sees why that change was refused (Priority: P1)

An operator works down the Layouts or Overlays list. A publish is refused, and the notice says why. They go on and revert
another revision, and that is refused too. The notice now gives the revert's reason, with Reload if it is a conflict. If the revert
had succeeded, the notice would be gone. If it is still running, the notice is empty until the answer arrives.

**Why this priority**: this is the whole defect, and it is one story and one slice. Today the operator reads an old reason for a
new failure. They act on it, for example by reloading for a stale conflict that is not the one that stopped them. Or they never
learn what blocked the revert.

**Independent test**: two new RTL files, one per page. They render the real page through the existing harness, with the four
mutation states set the way RTK leaves them after a sequence of changes, and assert on the rendered alert. Phase 5 then drives
real refusals from the real server on the stack, on both pages (plan, *Phase 5*).

**Acceptance scenarios** (layouts shown; overlays are identical, with `sse.overlays.write` and `OVERLAY_REVISION_STALE`)

```gherkin
Background:
  Given an operator holding sse.layouts.write for the fab
  And layout "Line-1" with revision 1 Published and revision 2 Draft, so the row offers Publish and Revert

Scenario: a revert refused after a refused publish (happy path: the issue)
  Given the operator's publish of revision 2 was refused as stale, and the notice gives that reason
  When the operator confirms Revert of revision 1 and the service refuses it as stale
  Then the notice gives the revert's reason
  And it no longer gives the publish's reason

Scenario: a revert refused after a refused archive
  Given the operator's archive of revision 1 was refused
  When the operator confirms Revert and it is refused
  Then the notice gives the revert's reason, not the archive's

Scenario: a change that succeeds after a refusal clears the notice
  Given the operator's publish was refused, and the notice gives that reason
  When the operator confirms Revert and it succeeds
  Then no notice is shown

Scenario: while the later change runs, the old refusal is not shown
  Given the operator's publish was refused
  When the operator confirms Revert and the request is still in flight
  Then no notice is shown until the revert is answered

Scenario: the latest refusal is the publish (order, not priority)
  Given the operator's revert was refused
  When the operator then publishes and the publish is refused
  Then the notice gives the publish's reason, not the revert's

Scenario: a later refusal that is not a conflict (auth)
  Given the operator's publish was refused as stale, so the notice offers Reload
  When the operator confirms Revert and the service refuses it with 403
  Then the notice gives the 403's reason
  And it offers no Reload, because that refusal is not a conflict

Scenario: one refusal on its own (conflict, unchanged)
  Given no earlier change on the page was refused
  When the operator confirms Revert and the service refuses it as stale
  Then the notice says the layout changed since the page loaded and offers Reload, as it does today
```

*Bad request*: a 400 refusal follows the same rule as any other. The existing *"Offers no reload for a refusal that is not a
conflict"* test pins how one is worded, and that does not change.

*Auth*: scope enforcement stays on the server (`LayoutEndpoints.cs`, `OverlayEndpoints.cs`). The page only decides which stored
refusal to render. This is not a trust boundary.

### Edge cases

- **Two changes started in the same millisecond.** This cannot happen on these pages. Every row action is unavailable while any
  of the four mutations is in flight (`disabled = publishing || archiving || branching || reverting`, `OverlaysPage.tsx:174`,
  `LayoutsPage.tsx:187`), and the next one waits for a human. Which refusal would win a tie is deliberately not pinned: no
  test sets equal timestamps, because production cannot reach that state (phase 6).
- **Discard draft** runs the archive mutation. A refused discard therefore counts as the archive's refusal, as it does today.
- **The page remounts.** RTK gives each mounted hook a fresh, unstarted state, so no refusal survives navigation. Unchanged.
- **Reload.** It re-reads the list and touches no mutation, so the notice stays until the next change starts. Unchanged.
- **Layouts' editor dialog.** Its create and edit mutations report inside the dialog, not in this notice. Unchanged.
- **A screen reader.** The notice is `role="alert"`. When its text changes, or it appears again after being cleared, the new
  text is announced. That is the intent: today a second refusal announces nothing new.

## Requirements

- **FR-001**: On the Layouts and Overlays pages, when any of the publish, archive (including Discard draft), branch and revert
  mutations has been refused, the fault notice MUST show the refusal of the one that **started** most recently.
- **FR-002**: When a mutation has started since that refusal, whether it has succeeded or is still in flight, the notice MUST
  show nothing.
- **FR-003**: The notice's wording, its Reload link (offered exactly when the shown refusal is a conflict) and its styling MUST
  be unchanged. Only the choice of which refusal it shows moves.
- **FR-004**: When only one mutation has been refused, the notice MUST render exactly as today.
- **FR-005**: The two pages MUST decide through one shared function in `apps/management-web/src/features/`, not two copies.
- **FR-006**: The layouts page harness MUST let a test set the archive, branch and revert mutation states, as the overlays
  harness already does.
- **FR-007**: These MUST NOT change:
  - every request (mutation, target, version, count);
  - the in-flight `disabled` rule, and spec 531's focus handling;
  - `apps/shared`: `FaultNotice`, `problemDetail`, the API slices;
  - `RulesPage.tsx` and `SystemVariablesPage.tsx` (F1);
  - every existing test file, every e2e file, the kiosk, the backend and the contracts.
- **FR-008**: The new-behaviour tests MUST be observed failing on unfixed code, for the reason plan §Tests gives, and quoted in
  the PR (ADR-0139). The guards and every existing test MUST be green before and after, and unmodified.

## Success criteria

- **SC-001**: With the two harness edits applied and the pages unfixed, LN1-LN5 and ON1-ON5 fail for the reasons plan §Tests
  gives, and LG1, LG2 and OG1 pass. After the fix all thirteen pass. Every pre-existing management-web test passes unmodified,
  including spec 531's `OverlaysPageFocusAfterAction.test.tsx`.
- **SC-002**: Counterfactuals M1-M5 (plan §Tests) each turn their named tests red.
- **SC-003**: On the Aspire stack (phase 5), on both pages, the server's own stale refusals show up in the notice in the order
  they happened. A refused publish, then a refused revert, leaves the revert's detail on screen. A refused publish, then a
  successful revert, leaves no notice.
- **SC-004**: The management-web `test`, `lint` and `typecheck`, and `pnpm format:check`, are clean.

## Independent end-to-end test procedure

1. On the stack, as the operator, make a layout whose row offers Publish and Revert: revision 1 Published, revision 2 Draft.
2. Make the next publish carry a stale `If-Match`, so the server refuses it. The notice names that version.
3. Make the next revert carry a different stale `If-Match`, and confirm Revert. The notice now names the revert's version, and the
   publish's version is gone.
4. Refuse a publish again, then confirm a revert that is allowed through. The notice disappears, and the row reads Draft.
5. Repeat on the Overlays page.

Plan §Phase 5 is the full procedure.

## Locked tech choices

React 19 + TypeScript + Vite (ADR-0074). RTK Query 2.14.0, mutation hooks unchanged (ADR-0075). Vitest + Testing Library in jsdom
for the new tests. Playwright in phase 5 only (ADR-0108). No new dependency.

## Out of scope (recorded, not absorbed)

| # | Item | Why not here | Follow-up |
|---|---|---|---|
| 1 | The same defect on `RulesPage.tsx:82` and `SystemVariablesPage.tsx:89` | Not in the issue. Two more pages, each with its own harness and tests | **F1**: adopt `latestRefusal` there. No existing issue was found. |
| 2 | `LayoutsPageRefusals.test.tsx:16-24` says its tests inject through publish because publish is first in the chain. That stops being true. | The file is a characterisation guard here and stays unmodified. Its assertions still hold. | **F2**: trim the sentence the next time that file is touched (F1 touches it). |
| 3 | The notice does not say which row or which action was refused | Not asked for. A stale refusal's detail names the layout or overlay identifier. | None |

### Residuals (stated, not fixed)

- **R1**: the rule reads RTK's `startedTimeStamp`. The RTL tests set it the way RTK does. Phase 5 is the observation that the real
  library sets it as assumed, and the type checker would catch the field disappearing. A change in its meaning in a later RTK
  release would reach only the stack, not these tests (plan, *Considered and dropped*).
- **R2** (phase 6): `startedTimeStamp` is wall-clock time (`Date.now()`); RTK's monotonic `seq` is not stored on a mutation. If the
  system clock steps backward between two operator actions, for example an NTP step on a 24/7 console, a later refusal or success
  can rank below an earlier refusal. The notice then shows the older refusal, which is the behaviour before this fix. It never
  shows nothing where a refusal is due. No code change.
- **R3** (phase 6, for F1): "an older refusal never comes back on its own" holds only while no page calls a mutation's `reset()`.
  A reset returns the hook to the uninitialized state, with no timestamp, so an older refusal would show again. No page calls
  `reset` today (Layouts, Overlays, Rules, SystemVariables). F1 must keep this in mind when it adopts `latestRefusal`.

## Judgement calls (marked, not buried)

- **[J1]** The latest change, not merely the latest refusal (*The rule*).
- **[J2]** The order comes from RTK's `startedTimeStamp`, read off each hook's state. It is not taken from a reset at each call
  site, or from a page-local "last action" state. Either of those would add a line to five call sites per page, including the
  two `onConfirm` callbacks that spec 531 changes. A reset would also throw in every existing test that clicks, because the harness
  states have no `reset`. Reading an RTK timestamp has a precedent: the kiosk's `useLayoutData.ts:11` reads `fulfilledTimeStamp`.
  `fulfilledTimeStamp` itself cannot order refusals, because RTK sets it on success only (`buildSlice.ts:520`, and the rejected
  case at `:523-532` sets neither field).
- **[J3]** The function lives in `apps/management-web/src/features/latestRefusal.ts`. It has two callers from day one, so it is not
  speculative, and keeping it local to the console keeps `apps/shared` out of the change.
- **[J4]** The function is written as "the most recent refusal, unless a change has started since". In that form a state with no
  timestamp needs no branch of its own. An unstarted RTK state has neither a timestamp nor an error. Today's harness tests set
  an error with no timestamp, and they keep today's result unmodified (FR-004). Counterfactual M5 shows those tests pin it.

## Assumptions

- **[ASSUMPTION A1]** The board gate. #3472 carries `agent:ready`, and the lane picks only from Project #13, so it is presumed to
  be on the board. This session's `gh` token returns no `projectItems` (no `read:project` scope) and could not confirm the card.
  The orchestrator holds that scope.
- **[ASSUMPTION A2]** #3471 merges before phase 4, as the brief says. At the time of writing its PR #3486 is open, and red on the
  unrelated e2e flake #3482. If it has not merged when phase 4 starts, phase 4 proceeds on `origin/develop` as it is. The two
  slices share no line (plan, *Overlap with #3471*).
