# Feature Specification: Revert asks before it takes a live layout or overlay off the walls

**Feature Branch**: `fix/3322-revert-confirmation`

**Created**: 2026-12-14

**Status**: Q1 answered by the owner on 2026-12-17: **A, every Revert asks first**. Phase 4 resumes. The rest of this status paragraph records the gate as it stood.

*Before the answer:* **Blocked at the phase-1 gate on Q1**, a product decision. Q1 carries the one `[NEEDS CLARIFICATION]` marker in this
spec. The plan and tasks are drafted for answer A, so the lane can resume at phase 4 once Q1 is answered. Under answer B they are
void and #3322 closes as by design. Assumptions are marked **[ASSUMPTION]**.

**Issue**: #3322. **Lane**: autonomous (ADR-0144), `agent:ready`.

**Input**: "management-web: Revert takes a live layout or overlay off the walls in one click, with no confirmation" (#3322).

**Governing decisions**:
- **Spec 036** (archive confirmations) built the confirmation that Archive uses. It excluded Revert by name, and gave a reason
  (`spec.md:237-239`): *"Publishing, reverting and deleting a draft are not in scope, and reverting in particular is
  recoverable."* Its rule was irreversibility: *"All four confirm, because none is recoverable"* (`:205`). SC-001 counts one-click
  *irreversible* operations (`:173`). FR-011 requires one shared confirmation behaviour.
- **Spec 037** (ADR-0121) made Archive recoverable and kept its confirmation. US3 (`:125-153`) and FR-011 (`:243-246`) base it on
  the wall alone: the confirmation must keep stating the kiosk consequence. The page comment records the same reason
  (`LayoutsPage.tsx:294-297`): *"What is still true, and still worth asking about, is that the wall goes out of service and kiosks
  are sent away at once."* Its edge case on Revert (`:201-203`) says Revert sends kiosks away and is left *"Untouched"*. The scope of
  that sentence is what the commands do, not the console.
- **Spec 038** (chain-derived row actions): the row-action contract `contracts/row-actions.md:35` lists Revert as offered when
  `live` exists, targeting `live`, **"Confirms? no"**. FR-005 and FR-006 added Discard draft's confirmation through
  `ArchiveConfirmation`'s `verb` prop.
- **Spec 266** Q4 moved Revert into the layouts row's "More actions" menu, directly above Archive, with the same handler body.
- **Spec 273** and ADR-0151: an unavailable control keeps focus. `e2e/in-flight-focus.spec.ts:558-616` (L3) pins Revert's in-flight
  focus, and it encodes the one-click Revert.
- ADR-0077: Radix primitives live in `apps/shared/ui`. `ConfirmDialog` is Radix's alert dialog, so the Radix keyboard and focus
  behaviour applies. ADR-0075: RTK Query, with the mutations unchanged. **ADR-0079: N/A.** A confirmation has no form input, so React
  Hook Form and Zod do not apply.
- ADR-0036 (smallest change), ADR-0139 and ADR-0144 (red first, two colours, the lane), ADR-0053 (test names), ADR-0150 (wait on
  conditions), ADR-0108 (e2e runs against a live `aspire run` stack).

**No new ADR is needed under either answer.** Q1 is a product decision about one console action. It is not an architectural
decision, and nothing here touches a boundary, a contract or a context.

**Latency budget (§IV): N/A.** Only the console changes. The budget starts at event arrival. The confirmation runs before the
request is sent, and the request, the domain event, the integration event and the kiosk's reaction are byte-for-byte what they are
today. No leg is touched.

## The issue's claims, checked (2026-12-14, `origin/develop` at `6f320b46`)

The aggregates, the domain-event handlers and both pages are unchanged since the review commit `397f8ad2`.

| # | Claim in #3322 | Verdict | Evidence |
|---|---|---|---|
| 1 | `Layout.Revert` and `Overlay.Revert` raise the same `*RevisionArchived` event as Archive | **True, and unconditionally** | `Layout.cs:245-253` raises `LayoutRevisionArchivedDomainEvent` at `:251` after `Revision.Revert` (`Revision.cs:96-105`), which accepts Published only. `ArchiveRevision` raises the same event at `:277`, only when the target was Published (`:273`). The overlay twin is the same: `Overlay.cs:184-192` raises at `:190`, and `ArchiveRevision` (`:200-220`) raises at `:216`. Each domain event has one handler, which publishes `LayoutRevisionArchivedV1` or `OverlayRevisionArchivedV1` (`LayoutRevisionArchivedDomainEventHandler.cs:17-31`, `OverlayRevisionArchivedDomainEventHandler.cs:19-37`). Nothing in either event records which command raised it. |
| 2 | So a live revision leaves the walls | **True, by the same path as Archive** | The kiosk re-reads on an archived frame for its layout (`LayoutGrid.tsx:100-104`). With no Published revision, it calls `handleUnavailable` (`:111-116`), which navigates to `/` (`:66-72`). After a Revert the chain has no Published revision: at most one revision is Published, and Revert has just made it a Draft. An overlay's archived event takes it off the cells that use it, and the reverted revision is the last one published (spec 520). |
| 3 | Archive asks first and warns about kiosks | **True on both pages** | Layouts: `LayoutsPage.tsx:206-222` → `archiveFor.ask`, and the dialog at `:302-323` says *"Kiosks showing this layout will be sent away from it immediately."* Overlays: `OverlaysPage.tsx:282-300` and `:322-343` say *"Kiosks using this overlay will stop showing it."* |
| 4 | Revert does not ask | **True on both pages** | `LayoutsPage.tsx:194-205`: the menu item's `onSelect` calls `revertRevision` directly. `OverlaysPage.tsx:260-275`: the inline button's `onClick` does the same, after the `disabled` guard. |
| 5 | A mis-click in the "More actions" menu | **True for layouts; overlays have no menu** | On layouts, Revert is the item directly above Archive in the same menu (spec 266 Q4). On overlays, Revert is an inline button between Edit (new draft) and Archive, which is just as easy to mis-click. |
| 6 | The suggested fix: route Revert through `ArchiveConfirmation` with the kiosk warning | **Feasible with no change to the component** | `ArchiveConfirmation.tsx:58-89` already takes `verb`, which sets the title and the confirm label. Discard draft uses it (`LayoutsPage.tsx:335-361`). |
| 7 | (Not in the issue) Only a live revision can be reverted | **True. "Every Revert" and "every Revert of a live revision" are the same set** | Both pages offer Revert only when `live !== undefined`, and it always targets `live.revisionNumber` (`LayoutsPage.tsx:194`, `:202`; `OverlaysPage.tsx:260`, `:268`; spec 038 contract `:35`). The server refuses any other target (`Revision.Revert`). Archive's condition is identical, so mirroring it exactly means every Revert asks. |
| 8 | (Not in the issue) A spec already decided this | **Yes, twice → Q1** | Spec 036 `:237-239`, and spec 038 `contracts/row-actions.md:35`. See Q1. |

## Q1: Does Revert ask first? Answered 2026-12-17: **A**, every Revert asks first. (Spec 036 excluded Revert as recoverable; spec 037 later kept Archive's confirmation for the wall alone.)

**What the record says.**
1. Spec 036 excluded reverting on purpose, and said why: it is recoverable. The rule was irreversibility.
2. Spec 037 then made Archive recoverable and kept its confirmation. The reason it gives is the wall, not irreversibility.
3. Spec 037 knew that Revert sends kiosks away, and left Revert "untouched". The scope of that sentence was what the commands do.
4. Spec 038's contract was written after spec 037. It records Revert as "Confirms? no". It records the current state; it does not argue it again.

**Why the lane cannot settle it.** Spec 036's reason still holds literally: a reverted revision can be published again. So adding a
confirmation means two things. It takes spec 037's reason, "a live wall goes out of service", as the trigger for asking. And it
applies that trigger to an action that two specs said does not ask. That is a product decision. ADR-0144 lets the lane implement
decisions, not make them. #3322's `agent:ready` was applied to the reviewer's description, and that description does not mention
spec 036's exclusion.

**Options.**
- **A (recommended): every Revert asks**, with Archive's dialog and Archive's kiosk sentence. Revert and Archive now differ in what
  is left afterwards (a draft, or an archived revision), not in what the wall does, and both are recoverable. The reason spec 036
  gave for exempting Revert no longer separates the two. **The plan and tasks are drafted for A**, with the wording below (FR-005).
  The human may change the wording when answering.
- **B: Revert stays one click.** Close #3322 as by design. Record the criterion beside spec 038's contract row: irreversible
  operations ask, and a wall consequence alone does not. This stops the next review from filing it again.

Everything below assumes **A**.

## User Scenarios & Testing

### User Story 1: A live layout or overlay leaves the walls only after the operator confirms (Priority: P1)

An operator opens the layouts or overlays list and chooses Revert on a chain whose revision is live on kiosks. They are asked
first, in the same dialog Archive uses. The dialog names the layout or overlay and the revision, and says that kiosks lose it at
once. Cancel or Escape sends nothing, and the walls are untouched (an alert dialog ignores a click outside). Confirming sends the same request Revert sends
today, exactly once.

**Why this priority**: this is the whole defect. It is one story and one slice. Today, one mis-click on either page blanks every
kiosk showing that layout, or strips that overlay from every cell that uses it.

**Independent test**: two new RTL files, one per page. They render the real page, with the real Radix `AlertDialog` (through
`ConfirmDialog`) and the real `DropdownMenu`, over the existing mocked RTK hooks. They assert that the revert and archive mutations
are not called, then that they are called (count and arguments), along with the dialog's text and focus. One existing e2e test (L3)
is amended to confirm first; it is the real-browser proof against the stack. Phase 5 then watches both pages on the stack (plan
§Phase 5).

**Acceptance scenarios** (layouts shown; overlays are identical, with "overlay", `sse.overlays.write` and the sentence *"Kiosks
using this overlay will stop showing it."*)

```gherkin
Background:
  Given an operator holding sse.layouts.write for the fab
  And layout "Line-1" whose revision 4 is Published and shown on kiosks

Scenario: choosing Revert asks first and sends nothing (happy path, first half)
  When the operator chooses Revert for "Line-1"
  Then a confirmation titled "Revert revision 4 of Line-1?" is shown
  And it says the layout goes out of service, that revision 4 becomes a draft, and that kiosks showing it are sent away immediately
  And no request has been sent

Scenario: confirming sends today's request exactly once (happy path, second half)
  Given the revert confirmation for revision 4 of "Line-1"
  When the operator confirms with "Revert"
  Then exactly one POST .../layouts/{id}/revisions/4/revert is sent, carrying the chain's version
  And no archive request is sent

Scenario: dismissing sends nothing
  Given the revert confirmation
  When the operator chooses Cancel or presses Escape (a click outside does nothing: an alert dialog ignores it)
  Then no request is sent
  And revision 4 stays Published, and kiosks keep showing it
  And focus returns to the control that opened the confirmation

Scenario: a live revision under an open draft still reverts the live one (conflict between targets)
  Given "Line-1" has revision 4 Published and revision 5 Draft
  When the operator confirms Revert
  Then the request names revision 4, not 5

Scenario: the chain changed since the page loaded (conflict, unchanged)
  Given another operator changed "Line-1" after this page loaded
  When the operator confirms Revert
  Then the service refuses with 409, and the page reports it with Reload, as it does today

Scenario: activating Revert while another change is in flight (bad request: a second submit)
  Given a publish, archive, branch or revert on the page is in flight
  When the operator activates Revert
  Then no confirmation opens and nothing is sent

Scenario: an operator without write scope (auth, unchanged)
  Given an operator without sse.layouts.write
  When they confirm Revert
  Then the service refuses with 403, and the page's existing fault notice reports it
  And the confirmation adds no check of its own
```

*Auth*: scope enforcement stays on the server: `RequireAuthorization(Scope.Sse.Layouts.Write)` at `LayoutEndpoints.cs:149`, and
`Scope.Sse.Overlays.Write` at `OverlayEndpoints.cs:155`. The dialog adds no gate, and none is wanted: a confirmation is not a trust
boundary.

### Edge cases

- **Two dialogs at once.** Not reachable. Each action has its own `useConfirmTarget`, and the open alert dialog is modal, so
  nothing behind it can be clicked.
- **The confirmation is left open while the list refetches.** The target holds the revision number and version captured when the
  dialog opened, as Archive's does. A stale version is refused with 409 (spec 012 / ADR-0113). Unchanged.
- **Confirm twice.** The first confirm clears the target, so the dialog closes. `ConfirmDialog`'s `pending` guard refuses a second
  click while a request is in flight (`ConfirmDialog.tsx:117-125`). Same as Archive.
- **After a Revert under an open draft** (`{P, D}` → `{D, D}`), Publish targets the newer draft (spec 038), so the reverted revision
  cannot be republished from the row. This already happens today. The wording therefore says "until a draft is published" and does
  not promise "publish it again" (*Out of scope*, row 3).

## Requirements

- **FR-001**: Activating Revert on the layouts row (the "More actions" item) or on the overlays row (the inline button) MUST open a
  confirmation and MUST NOT send a request.
- **FR-002**: Dismissing the confirmation (Cancel or Escape) MUST send nothing. A click outside does nothing, because Radix AlertDialog blocks outside dismissal. *(Corrected at phase 6.)*
- **FR-003**: Confirming MUST send, exactly once, the request Revert sends today: the same mutation, the chain's identifier, the
  live revision's number and the chain's version. It MUST NOT send an archive.
- **FR-004**: The confirmation MUST be `ArchiveConfirmation` with `verb="Revert"`. That gives the title *"Revert revision N of
  NAME?"* and the confirm label *"Revert"*, with the shared behaviour spec 036 FR-011 requires. There is no new component, and no
  change to `ArchiveConfirmation`, `ConfirmDialog`, `DropdownMenu`, `useConfirmTarget` or `chainView`.
- **FR-005**: The body MUST state only consequences checked against the code (spec 036's rule):
  - that the layout or overlay goes out of service until a draft is published;
  - that the revision becomes a draft, and its tiles or label are kept;
  - Archive's kiosk sentence for that page, word for word.

  It MUST NOT say "archive", "cannot be undone", or that the layout or overlay is brought back "by editing it". The last is
  Archive's route back, and after a Revert the row does not offer it. The wording is in plan §Copy.
- **FR-006**: Revert MUST be offered exactly when it is today (a live revision exists), and MUST target that revision. While the
  row is unavailable, activating it MUST open no confirmation. The existing `disabled` guard runs before the dialog opens.
- **FR-007**: Keyboard and focus follow Radix through `ConfirmDialog`: focus starts on Cancel, Escape dismisses, and focus returns
  to the control that opened the dialog. On layouts that is the "More actions" trigger (`DropdownMenu.tsx`'s focus hand-off); on
  overlays it is the Revert button.
- **FR-008**: No backend, contract, API-slice, kiosk or `apps/shared` change. The Archive and Discard draft confirmations are
  unchanged.
- **FR-009**: The new-behaviour tests MUST be observed failing on unfixed code, for the reasons plan §Tests gives, and quoted in
  the PR (ADR-0139). The guards MUST be green before and after, unmodified. The one exception is the e2e test L3: it encodes the
  one-click Revert, so it is amended to confirm first and keeps every assertion it has. This follows spec 036 SC-006's precedent.

## Success criteria

- **SC-001**: The layouts and overlays rows have two one-click actions that take a live revision off the walls. After this slice
  they have none.
- **SC-002**: On `6f320b46`, LR1-LR5 and OR1-OR5 fail for the reasons plan §Tests gives, and LG1 and OG1 pass. After the fix all
  twelve pass, and every pre-existing management-web test passes unmodified.
- **SC-003**: The counterfactuals in plan §Tests (M1-M5) each turn their named tests red.
- **SC-004**: On the Aspire stack, for both pages, Revert followed by Cancel sends zero `POST …/revert` and the row still reads
  Published. Revert followed by confirm sends exactly one and the row reads Draft. The amended L3 passes.
- **SC-005**: `pnpm --filter @smart-sentinel-eye/management-web test`, `lint` and `typecheck`, the root `lint:e2e` and
  `typecheck:e2e`, and `pnpm format:check` are clean.

## Assumptions

- **[ASSUMPTION A1]** The Revert dialog's `pending` is `reverting`, as Archive's is `archiving`. It closes on confirm, because
  `useConfirmTarget.confirm` clears the target, exactly as Archive's does.
- **[ASSUMPTION A2]** The overlay wording keeps Archive's "the label is kept". A shapes-only overlay (spec 300) makes "label" loose
  in both dialogs. That is mirrored here, not fixed.
- **[ASSUMPTION A3]** The layouts menu item keeps its default styling. Spec 266 styled only Archive as `danger`, and the
  confirmation is the protection asked for.

## Out of scope (noted, not changed)

| # | Item | Why it is not in this slice | Severity |
|---|---|---|---|
| 1 | `ArchiveConfirmation`'s name and its `verb` doc comment (`:16-29`). The comment says both verbs archive a revision server-side. Revert does not archive; it raises the archived event. | A third caller makes the name less apt. Renaming it touches four pages and is a refactor (ADR-0036: don't mix it with a fix). | Low. Own issue if wanted (F1). |
| 2 | Publish also changes what the walls show. | Not asked for. Spec 036 excluded it. It replaces the live revision rather than blanking the wall. | Low. |
| 3 | After `{P, D}` → Revert → `{D, D}`, the reverted revision cannot be republished from the row: Publish targets the newer draft. | This already happens today, and spec 038 records `{D, D}` as reachable. The wording avoids promising otherwise. | Low. F2: check whether it is already filed. |
| 4 | Revert's menu item variant (`danger`). | Styling is not the protection asked for. | Negligible. |
