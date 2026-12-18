# Feature Specification: Overlays: a confirmed Revert or Archive keeps the operator's place

**Feature Branch**: `fix/3471-overlay-focus-after-action` (cut from `origin/develop` at `773982fb`, nothing stacked)

**Created**: 2026-12-18

**Status**: Drafted for review. No `[NEEDS CLARIFICATION]` markers remain. Judgement calls are marked **[J1]**-**[J3]** and
assumptions **[ASSUMPTION]**. Nothing here waits on a human decision.

**Issue**: #3471. **Lane**: autonomous (ADR-0144), `agent:ready`. **Base**: `773982fb`.

**Input**: "Overlays: a confirmed Revert or Archive leaves keyboard focus on the page body" (#3471). Found in spec 523's phase-6
review (#3322).

**Phase 4a colour**: **red** (behaviour-changing: focus moves where it did not move before). Everything that must not move is
characterisation. It stays green **unmodified**, and no existing test file is edited (plan, *Declared test edits*: none).

**Governing decisions**:
- **ADR-0151** (a disable that keeps the operator's place) covers the **in-flight window only**. A control made unavailable by
  activating it uses `aria-disabled` and keeps focus. That is why, after Confirm, focus is back on the row's Revert or Archive
  button while the request runs (`e2e/in-flight-focus.spec.ts` O5, `:664-705`). This spec covers what happens **after** the
  request succeeds and the list re-reads. ADR-0151 is silent on that.
- **ADR-0150** (waiting is a condition, not a count): every new test waits on a condition, against the 10 s failure bound in
  `apps/management-web/src/test/setup.ts`.
- **Spec 523** (#3322) put Revert behind `ArchiveConfirmation`. Its FR-007 (focus returns to the opener on Cancel and Escape)
  stays as it is. Its phase 5 logged the symptom this spec fixes (*The issue's claims*, row 6).
- **The console's existing focus patterns**, which this slice reuses rather than inventing a new one:
  - `useHeadingFocus` and `PageHeading` (`features/useHeadingFocus.ts:5-9`, `features/PageHeading.tsx:10-16`): a heading that
    is focusable by script only, with `tabIndex={-1}`. `RetryBanner`'s `onRecovered` moves focus there.
  - `OverlayLayerList`'s removed-row focus (`apps/shared/src/ui/composites/OverlayLayerList.tsx:43-51`): "A removed row takes the
    focused button with it." It keeps a `Map` of row elements through ref callbacks, sets a pending ref in the handler, and runs
    a no-deps effect that waits for the list to change and then focuses.
  - `RetryBanner`'s `focusIsFree` (`RetryBanner.tsx:48-51`): "Never pull focus out of something the operator opened while the
    read was in flight."
- ADR-0077 (Radix primitives in `apps/shared/ui`; `ConfirmDialog` is Radix's alert dialog). ADR-0075 (RTK Query; mutations
  unchanged). ADR-0036 (smallest change). ADR-0139 and ADR-0144 (red first, two colours, the lane). ADR-0053 (test names).
  ADR-0109 (`[P]`, contention). ADR-0108 (e2e against a live stack). **ADR-0079: N/A** (no form).

**New ADR needed**: **No.** This applies three existing console patterns to one page. If follow-up F1 turns it into a rule for
every row action on every list page, that rule would sit beside ADR-0151, and F1 would be the point to consider one. Writing it
is not this slice's job (ADR-0144).

**Latency budget (§IV): N/A.** No leg. Only the management console's focus handling changes. No request, event, message or
kiosk code path moves, and no figure is claimed.

## The issue's claims, checked (`773982fb`)

"Observed" means a throwaway Vitest probe on this base, deleted afterwards (plan, *Measured while planning*). It used the page
harnesses, with a list mock that the test can replace mid-run.

| # | Claim in #3471 | Verdict | Evidence |
|---|---|---|---|
| 1 | The control that opened the confirmation is the row's Revert or Archive button, and it is not rendered once there is no live revision | **True** | Both buttons are gated on `live !== undefined` (`OverlaysPage.tsx:266`, `:289`). A confirmed Revert makes the live revision a Draft. A confirmed Archive makes it Archived. At most one revision is Published, so after either one the chain has no `live` (`chainView.ts:75`). |
| 2 | `ConfirmDialog`'s focus restore has nothing to land on | **True in effect, but two orders are hidden behind it** | The dialog returns focus to the element focused when it opened (`ConfirmDialog.tsx:57-62`, `:83-86`). Radix does this in a `setTimeout` after unmount, and the unmount waits for the 160 ms exit animation (`--duration-exit`, `tokens.css:291`). **Order A**: the restore lands first, on the button, which is `aria-disabled` while the request runs (ADR-0151, O5). The list then re-reads after success and removes the button, and nothing moves focus. **Order B**: the re-read lands while the dialog is still closing, so the restore targets a detached node and `focus()` does nothing. Both end on `<body>`. Order A was observed. Order B was observed in jsdom only in its collapsed form, where the dialog unmounts at once (plan, *Measured while planning*). |
| 3 | Layouts does not have the problem: More actions stays, because Discard draft remains | **True for Revert, false for Archive** | **Observed** on `{P}`. After Revert the row is `{D}`, More actions stays and keeps focus. After Archive the row is `{A}`: `moreActions` is empty (`LayoutsPage.tsx:192-238`), the `DropdownMenu` and its trigger are not rendered (`:292-301`), and focus is on `<body>`. Discard draft on `{D}` empties the menu the same way. That case was checked by reading only. → F1. |
| 4 | Under the "Published" filter, both pages drop the row entirely | **True** | The filter runs client-side over the chain list (`OverlaysPage.tsx:109`, `LayoutsPage.tsx:111`). After a Revert or Archive the chain contains no Published revision. |
| 5 | It is pre-existing: it happened with one-click Revert too | **True** | Before spec 523, Revert had no dialog. The button kept focus, unavailable, and the re-read then removed it. |
| 6 | Spec 523's phase 5: 50 ms after an overlay Confirm, the Revert button existed but did not hold focus | **Consistent with order B, not proven** | `specs/523-revert-asks-first/verification.md:254-257`: one sample, about 240 ms after the click, on a machine at load ~54. The 160 ms exit animation was most likely still running, with focus inside the closing dialog. Where focus actually was was not recorded. Phase 5 here records a focus trace instead of a sample. |
| 7 | Suggested direction: the row's name or its first remaining action; the list heading if the row has gone | **Adopted: the row's name** | *The focus target*, below. |
| 8 | Acceptance: pinned in `OverlaysPageRevert.test.tsx`, plus an Archive counterpart, using condition waits | **Adopted in substance, in a new sibling file** | [J3]. Spec 523's file is a characterisation guard here and stays unmodified. |

## The focus target

After a successful Revert or Archive on an overlay row, once the list has re-read:

- **If the row is still listed, focus goes to the row's name**, its `<h2>`. It is made focusable by script only (`tabIndex={-1}`),
  as `PageHeading` is, so no Tab stop is added.
- **If the row has left the list** (for example under the "Published" filter), **focus goes to the page heading** "Overlays",
  through the existing `focusHeading` (`useHeadingFocus`).
- **If the operator has put focus somewhere else** in the meantime, it stays there.

**Why the row's name:**
- It is present for every chain shape the row can take after either action: `{D}`, `{D, D}`, `{A}` and `{A, D}`.
- It is inert, so a stray key press on it does nothing.
- It announces the overlay's name, which tells a screen-reader user where they are.
- The next Tab goes to the row's first remaining action, because that is DOM order. The operator keeps their place in the list,
  which is the WCAG 2.4.3 concern the issue raises.

**Why not the alternatives:**
- **The first remaining action** is Publish after a Revert, and Edit (new draft) after an Archive.
  - Focusing Publish puts the action that undoes the Revert under the key the operator has just pressed twice (Revert, then
    Confirm).
  - Edit (new draft) branches a draft and navigates away.
  - The control's identity also changes with the chain's shape, so the code and its tests would branch on that shape.
- **Always the page heading** loses the operator's place in the list, which is the complaint in the issue.
- **The `<li>`** has no name of its own. A screen reader would read the whole row's content.

## Scope

| Page and action | Loses focus today | In this slice |
|---|---|---|
| Overlays: Revert (confirmed) | Yes, always (the button needs `live`) | **Yes** |
| Overlays: Archive (confirmed) | Yes, always | **Yes** |
| Overlays: Discard draft (confirmed) | Yes, except on `{D, D}` | No → F1 |
| Overlays: Publish (one click) | Yes, except on `{D, D}` | No → F1 |
| Layouts: Revert | No (More actions stays), unless a filter drops the row | No → F1 (the filtered case) |
| Layouts: Archive | Yes on a chain with no open draft (**observed**), or when a filter drops the row | No → F1 |
| Layouts: Discard draft | Yes on `{D}` (by reading) | No → F1 |
| Layouts: Publish (one click) | Yes, except on `{D, D}` (by reading) | No → F1 |

**Why Layouts' Archive is not included, although it has the defect.** The brief allowed it only if the change stayed small.
- **It would be a partial fix.** Archive is one of three paths on that page through the same disappearing More-actions trigger
  (Archive on `{P}`, Discard draft on `{D}`, and any action under a filter that drops the row). Fixing Archive alone fixes one of
  the three.
- **The trigger condition differs.** The page would need its own copy of the mechanism, or the mechanism lifted into a hook.
  Lifting it is a design step taken for a second caller, and F1 is where that caller arrives.
- **It overlaps #3472.** `LayoutsPage.tsx` and `layoutsPageHarness.tsx` are the files #3472 changes. Keeping Layouts out of this
  slice keeps the two slices further apart.

## User Scenarios & Testing

### User Story 1: A keyboard or screen-reader operator who confirms a Revert or Archive keeps their place (Priority: P1)

An operator on the Overlays page reverts or archives an overlay with the keyboard and confirms it. While the request runs,
focus stays on the button, which is unavailable, as it does today (ADR-0151). When the list re-reads and the button has gone,
focus moves to that overlay's name. Their next Tab reaches the row's first remaining action. If the row has left the filtered
list, focus moves to the page heading. Focus never ends on `<body>`.

**Why this priority**: this is the whole defect, and it is one story and one slice. Today the operator's next Tab starts at the
top of the document. A screen reader announces nothing.

**Independent test**: one new RTL file, `OverlaysPageFocusAfterAction.test.tsx`. It renders the real page with the real Radix
`AlertDialog` (through `ConfirmDialog`). The list is a mock that the test replaces after the dialog has given focus back, which
is order A. The test asserts where focus ends. Phase 5 then drives both orders in a real browser on the stack, including order
B, which jsdom cannot produce (plan, *Phase 5*).

**Acceptance scenarios** (overlay "Line-1 Title" has revision 4 Published and is shown on kiosks; the operator holds
`sse.overlays.write`)

```gherkin
Scenario: a confirmed Revert leaves focus on the overlay's name (happy path)
  Given the operator activates Revert for "Line-1 Title" and confirms with "Revert"
  And focus has returned to the row's Revert button while the request runs
  When the request succeeds and the list re-reads with revision 4 as a Draft
  Then the row no longer offers Revert or Archive
  And focus is on the heading "Line-1 Title", not on <body>
  And the next Tab reaches the row's first remaining action

Scenario: a confirmed Archive leaves focus on the overlay's name (happy path)
  Given the operator confirms Archive for "Line-1 Title"
  When the request succeeds and the list re-reads with revision 4 Archived
  Then focus is on the heading "Line-1 Title", not on <body>

Scenario: the row leaves the filtered list (the row is gone)
  Given the list is filtered to "Published"
  When a confirmed Revert of "Line-1 Title" succeeds and the list re-reads
  Then the row is no longer listed
  And focus is on the page heading "Overlays", not on <body>

Scenario: the operator moved on before the list re-read (no unexpected context change)
  Given a confirmed Revert of "Line-1 Title" is in flight
  And the operator moves focus to "New overlay"
  When the request succeeds and the list re-reads
  Then focus is still on "New overlay"

Scenario: the list re-reads while the confirmation is still closing (the other order)
  Given the confirmation's exit animation is still running when the request succeeds and the list re-reads
  When the confirmation finishes closing
  Then focus is on the heading "Line-1 Title", not on <body>

Scenario: the chain changed since the page loaded (conflict, unchanged)
  Given another operator changed "Line-1 Title" after this page loaded
  When the operator confirms Revert
  Then the service refuses with 409, and the page reports it with Reload, as it does today
  And Revert is still offered, and focus stays on it, as it does today

Scenario: activating Revert while another change is in flight (bad request: a second submit, unchanged)
  Given a publish, archive, branch or revert on the page is in flight
  When the operator activates Revert
  Then no confirmation opens, nothing is sent, and focus stays on the unavailable Revert button

Scenario: an operator without write scope (auth, unchanged)
  Given an operator without sse.overlays.write
  When they confirm Revert or Archive
  Then the service refuses with 403, and the page's existing fault notice reports it
  And the row still offers the action, so focus stays on its button, as it does today

Scenario: dismissing the confirmation (unchanged, spec 523 FR-007)
  Given the revert or archive confirmation
  When the operator chooses Cancel or presses Escape
  Then nothing is sent, and focus returns to the button that opened it
```

*Auth*: unchanged. Scope enforcement stays on the server (`OverlayEndpoints.cs`, `Scope.Sse.Overlays.Write`). Focus handling is
not a trust boundary.

### Edge cases

- **The re-read lands while the confirmation is still closing** (order B, a fast stack). The restore then aims at a detached
  button and does nothing. When the dialog unmounts, focus falls from inside it to `<body>`, and no render of the page follows.
  So the page counts focus inside a **closing** confirmation (`[role="alertdialog"][data-state="closed"]`) as free, and moves it
  when the re-read lands. jsdom cannot produce this state, because Radix unmounts at once without an animation. Phase 5, step 6
  observes it.
- **An open confirmation is not free.** After a success and before the re-read, the operator can open another row's dialog,
  because rows are available again. Focus inside an **open** alertdialog is not free and is left alone.
- **A refused request** (409, 403, 5xx). The list still re-reads, because RTK invalidates on `rejectedWithValue` too. The row
  keeps its live revision and its button, so focus stays on the button as today. The remembered row stays pending, and it acts
  only if a later read shows the row has lost its live revision while focus is free. That happens when another operator reverted
  it, which is what a 409 usually means, and then moving focus to the row's name is the right outcome. A later confirm replaces
  it.
- **Another operator re-publishes in between.** The row still offers the button. Focus stays where the restore put it, and the
  remembered row waits.
- **A screen reader in order B.** Focus moves while the closing dialog still hides the page from assistive technology
  (`aria-hidden` on siblings, until it unmounts about 160 ms later). The announcement may come late. This is not observable here
  and is recorded as residual R1.
- **StrictMode in development** runs effects and ref callbacks twice on mount. Both are idempotent here.

## Requirements

- **FR-001**: After a confirmed Revert or Archive on an overlay row succeeds, once the list no longer shows that row with a live
  revision, focus MUST be on that row's name (`<h2>`) if the row is still listed.
- **FR-002**: If the row is no longer listed, focus MUST be on the page heading "Overlays".
- **FR-003**: Focus MUST be moved only while it is free:
  - on `<body>` or nowhere;
  - or inside a confirmation that is closing.

  Focus the operator has put on any other element, including inside an open dialog, MUST stay where it is.
- **FR-004**: The in-flight window and dismissal MUST NOT change. After Confirm, focus returns to the Revert or Archive button and
  stays there while the request runs (ADR-0151, e2e O5). Cancel and Escape return focus to the opener (spec 523 FR-007).
- **FR-005**: The row's name MUST be focusable by script only (`tabIndex={-1}`). No Tab stop is added.
- **FR-006**: Every request MUST be unchanged: the same mutation, target and version, sent exactly once.
- **FR-007**: These MUST NOT change:
  - `apps/shared`: `ConfirmDialog`, `DropdownMenu`, `RetryBanner`, the API slices;
  - `ArchiveConfirmation`, `useConfirmTarget`, `useHeadingFocus`, `PageHeading`, `chainView`;
  - `LayoutsPage.tsx`, any harness, any e2e file;
  - the kiosk, the backend and the contracts.
- **FR-008**: The new-behaviour tests MUST be observed failing on unfixed code for the reason plan §Tests gives, and quoted in the
  PR (ADR-0139). The guard and every existing test MUST be green before and after, and unmodified.

### Non-negotiable non-changes

- Discard draft and Publish keep today's focus behaviour (F1).
- A refused Revert or Archive keeps today's focus behaviour. The fault notice's content and order are #3472's, not this slice's.

## Success criteria

- **SC-001**: On `773982fb`, FR1-FR3 fail on `toHaveFocus` with `Received element with focus: <body>`, and FG1 passes. After the
  fix all four pass, and every pre-existing management-web test passes unmodified.
- **SC-002**: Counterfactuals M1-M5 (plan §Tests) each turn their named tests red.
- **SC-003**: On the Aspire stack (phase 5), with the keyboard:
  - after a confirmed Revert and after a confirmed Archive, focus ends on the row's name, and one Tab later on the row's first
    remaining action;
  - under the "Published" filter, focus ends on the page heading;
  - both orders end on the row's name: a held request (order A), and a lengthened exit animation (order B);
  - each action sends exactly one write.
- **SC-004**: The management-web `test`, `lint` and `typecheck`, and `pnpm format:check`, are clean.

## Independent end-to-end test procedure

1. On the stack, as the operator, publish an overlay.
2. With the keyboard, focus its Revert button, then press Enter, Tab and Enter (confirm).
3. Wait until the row reads `v1 · Draft`.
4. `document.activeElement` is the row's `<h2>`. One Tab reaches the row's Publish button.
5. Repeat with Archive on a second published overlay. Focus ends on its `<h2>`, and one Tab reaches Edit (new draft).
6. Under the "Published" filter, repeat the Revert. The row leaves, and focus ends on the "Overlays" `<h1>`.

Plan §Phase 5 is the full procedure, with both orders forced.

## Locked tech choices

React 19 + TypeScript + Vite (ADR-0074). RTK Query (ADR-0075). Radix `AlertDialog` through `ConfirmDialog` (ADR-0077).
Vitest + Testing Library + user-event in jsdom for the new tests. Playwright in phase 5 only (ADR-0108). No new dependency.

## Out of scope (recorded, not absorbed)

| # | Item | Why not here | Follow-up |
|---|---|---|---|
| 1 | The same defect elsewhere: Layouts Archive on a chain with no open draft (**observed**), Layouts Discard draft on `{D}`, any Layouts row action under a filter that drops the row, Overlays Discard draft, Publish on both pages | *Scope*, above | **F1**, for the orchestrator to file after merge. When a second page adopts the mechanism, lift it into a hook in `features/`. That is a refactor, with these tests as its characterisation. |
| 2 | The error notice shows an older mutation's error (#3472) | Queued after this slice, on the same pages | #3472. Overlap: plan, *Overlap with #3472* |
| 3 | A visible focus ring on the row's name | [J1] | Reviewer's call; no test depends on it |
| 4 | Other list pages (rules, system variables, cameras, walls) | Not inspected | Part of F1's survey |

### Residuals (stated, not fixed)

- **R1**: in order B, a screen reader may announce the move late, because the closing dialog keeps the page `aria-hidden` until
  it unmounts.
- **R2**: the closing-dialog clause depends on Radix setting `data-state="closed"` on the content while it animates out.
  `ConfirmDialog`'s own exit animation already depends on that attribute (`data-[state=closed]:animate-surface-exit`). If a Radix
  upgrade changed it, order B would regress to `<body>`, and only a real browser would notice (phase 5, step 6).
- **R3, closed in phase 6**: a refused Revert or Archive used to leave its intent pending, so a later change to the same row by
  another operator could still move focus there. Now a refused action drops its own intent, and never a newer one. FR4 pins
  this, and counterfactual M8 turns it red.

## Judgement calls (marked, not buried)

- **[J1]** The row's name gets `focus:outline-none`, as `PageHeading` does, so it shows no ring when script focuses it. That
  mirrors the console's one script-focused heading. Dropping the class would let the browser show its default `:focus-visible`
  ring to keyboard users. That is arguably better, but it is a design-system question this slice does not answer.
  **Phase 6 verdict: keep it.**
  - `tabIndex={-1}` adds no tab stop, and the next Tab lands on a `Button` that has its own ring.
  - The class matches the console's other script-only focus targets (`PageHeading`, `WallsPage`, `AuditPage`).
  - The better end state, for all four sites, is `focus-visible:outline-*` with the `focus-ring` token. That belongs to F1 or its own
    follow-up.
- **[J2]** "The button has gone" is read from the list itself: the row is no longer listed, or `chainView(...).live` is
  undefined. It is not read from the DOM. That is the same condition that renders both buttons, in the same file, so the two
  cannot drift apart unnoticed: M1 turns FR1-FR3 red.
- **[J3]** The new tests go in a new sibling file, not in `OverlaysPageRevert.test.tsx` as the issue words it. The brief makes
  spec 523's file a characterisation guard that stays unmodified. The new file also needs a list that the test can replace, which
  none of the existing overlay page tests have.

## Assumptions

- **[ASSUMPTION A1]** "Focus is free" mirrors `RetryBanner`'s rule (nothing focused, or `<body>`), plus a confirmation that is
  closing. Nothing else counts.
- **[ASSUMPTION A2]** Moving focus to the row's name is not a WCAG 3.2.2 "unexpected change of context". It restores a place that
  the operator's own action removed, and it never takes focus from an element the operator chose (FR-003).
- **[ASSUMPTION A3]** The board gate. #3471 carries `agent:ready`, and the lane picks only from Project #13, so it is presumed to
  be on the board. This session's `gh` token lacks `read:project` and could not confirm the card. The orchestrator holds that
  scope.
