# Feature Specification: A layout draft you can edit

**Feature Branch**: `fix/3313-layout-edit-draft` (cut from `origin/develop` at `6f320b46`, nothing stacked)

**Created**: 2026-12-14. **Revised**: 2026-12-14 (revision 2, a phase-6 return).

**Status**: Revision 2, ready for phase 4 (T012 onwards). No `[NEEDS CLARIFICATION]` markers remain. Judgement calls are marked
**[J1]**-**[J10]**; none of them is a product decision the specs leave open (see *Is anything deciding against this?*).

**Issue**: #3313. **Lane**: autonomous (ADR-0144), `agent:ready`.

**Input**: "management-web: layouts have no 'Edit draft'; a draft can only be published or discarded" (#3313).

**Phase 4a colour**: **red** (behaviour-changing).
- Revision 1: a new row action and a new route into the designer (R1-R7, E1; observed red on `develop`, T003-T005, T008).
- Revision 2: the designer's seed moves from the list row to the dialog's own read, a target that is no longer a draft blocks
  Save, and a not-a-draft refusal gets parity wording (R8-R14, red on `0c125e91`).
- Everything that must not move is characterisation and stays green **unmodified**, except the edits declared in plan
  §Tests "Declared test edits".

**Governing decisions**:
- **Spec 038** (chain-derived row actions): FR-003 keeps **Edit (new draft)** offered while a draft is open; FR-014 makes the
  layout and overlay rows *deliberate twins* — "a fix applied to one is a divergence". `contracts/row-actions.md` defines
  `draft` as the **newest** Draft.
- **Spec 152** (an overlay draft you can edit, #2364, `c1342e71`) is the precedent for the row action. It added **Edit draft**
  to the overlay row, opening the editor on the existing draft with no write first (FR-001, FR-002), saving through the existing
  `PATCH …/revisions/{n}` with an `If-Match` version **re-read from the server**, never the version the page held (FR-011,
  FR-012). It recorded the layout row's identical hole as out of scope and "worth its own issue" (*Contradictions*, item 5).
  This is that issue.
- **Spec 305** (#2350) is the precedent for the seed (revision 2). FR-003: the editor "seeds the form **once**, from the first
  successful read of the chain … Later refetches … update the If-Match version only and **never reseed** the form". FR-007 and
  plan steps 3-5: a target that is not a draft shows "This revision is no longer a draft." with no Save. Its should-fix 4: the
  editor is read-only until the seed lands.
- **Spec 266** Q4 (layout row actions: Publish and Edit (new draft) inline; Discard draft, Revert, Archive behind **More
  actions**). **Spec 273** [J1] (overlays' Edit draft keeps native `disabled`, because its handler sends nothing).
- **ADR-0043, ADR-0113** (two-layer optimistic concurrency), **ADR-0119** (`_STALE` vocabulary), **ADR-0121** (an archived
  chain is recovered by branching), **ADR-0151** (a disable that keeps the operator's place), **ADR-0143** (`PATCH` is not
  retried), **ADR-0150** (waiting is a condition, not a count), **ADR-0074/0075** (management-web, RTK Query), **ADR-0036**
  (smallest change), **ADR-0139/0144** (red first, the lane), **ADR-0109** (`[P]` markers), **ADR-0037** (phases).

**No new ADR is needed.** Every decision is already made by a spec or ADR listed above. Revision 1 applies spec 152's row action
to the twin row that spec 038 FR-014 says must not diverge. Revision 2 applies spec 305 FR-003's seed rule to the layout
dialog.

**Latency budget (§IV): N/A.** The change is in `apps/management-web` (the operator console) only. No file that runs on a wall,
no shared render path, no service and no message is touched. A layout draft is not on any kiosk until it is published, and
publishing is unchanged.

---

## Revision 2: what phase 6 found, and what changes

Phase 6 (`/code-review high` CR1-CR6, frontend-reviewer FR1-FR8, against `f542d86b`) returned the slice with one blocker. The
dispositions were decided by the orchestrator (`_lane/review_3313.md`, "Dispositions → spec 524 revision 2"); this revision
implements them.

| Finding | What it showed | Revision 2 |
|---|---|---|
| **CR1/FR1 (blocker)** | **Lost update.** Edit draft seeded the designer from the list row and sent `If-Match` from the dialog's fresh read. A draft changed after the list loaded was overwritten with no 409. The list refreshes only on focus and after this page's own mutations; nothing pushes, so the window is unbounded. Variant: an operator who re-clicks Edit draft during their own post-save refetch reverts their own edit. Revision 1's R1/J4 excused this as "the same window Edit (new draft) has". That was false (see *Residual R1*). | **Fixed, red first.** The designer is seeded **once**, from the dialog's first fresh read of the target revision (FR-013, FR-014). Later reads update the version only (FR-015). Save waits for the seed (FR-016). The designer cannot be changed before the seed (FR-017). R8, R9, R10, R14; C2. |
| **CR2** | R4 encodes the defect: the list's tiles under the read's version, with a read that carries no revision. | R4's read fixture carries the draft; its body and assertion are unchanged (a declared fixture edit, plan §Tests). The discriminating case is the new R8. |
| **CR3/FR3** | A target already published or discarded keeps Save offered; discovering it takes two refusals (`_STALE`, then `LAYOUT_REVISION_NOT_DRAFT` with no Reload and "Try again"). | **Fixed, red first.** A fresh read that shows the target is not a draft blocks Save and shows "This revision is no longer a draft." (FR-016, R11, R12). The not-a-draft refusal gets overlays' wording and Reload (FR-018, R13). The stale fallback's "Reload to see their version" is a shared constant → follow-up O4 ([J9]). |
| **FR2** | M2 was run as a `ReferenceError` crash, not a wrong seed (R5 went red). | M2 is re-specified at the call site and re-run on `f542d86b` to correct the record (expected R2 and R4 red by assertion, R5 green). On revision 2 it is equivalent by design ([J10]). Every mutant records its **actual** reds. |
| **FR4** | Nothing pins FR-008's button order: the shape table sorts. | C3 pins the `{P,D}` DOM order. |
| **CR4/CR5/FR5** | E1 records the PATCH asynchronously; `if-match` is only truthy-checked; no zero-alert check; a history comment and a suite-claim comment. | E1 captures the request synchronously, checks `if-match` against `/^"\d+"$/`, expects zero alerts, and drops both comments. |
| **FR6** | C1 waits a fixed number of microtasks. | C1 waits on `waitFor` (ADR-0150); its assertion is unchanged. |
| **CR6/FR7** | `(spec 266 Q4 default)` history in a rewritten comment; the `useLayoutChain.ts:6-7` comment states the false premise; R3 and R6 are misnamed. | Comments corrected; R3 and R6 renamed. |
| **FR8** | Closing the designer drops focus to `<body>`: the shared `Dialog` has no Trigger and no `onCloseAutoFocus`. | **Follow-up issue** (O6). It is in `apps/shared`, outside this slice. |

---

## Is anything deciding against this?

Checked because #3322 (spec 523) was blocked today on a row-action decision specs 036 and 038 had already made.

| Source | What it says about editing a layout draft | Verdict |
|---|---|---|
| Spec 038 `contracts/row-actions.md` | Lists five actions for both rows; no Edit draft on either. Written before spec 152; it decides what each existing action targets, not that no sixth may exist. FR-014: both rows change together. | **Not against.** Spec 152 added the sixth to overlays; FR-014 asks for layouts to follow. |
| Spec 038 FR-003, research §8 | Edit (new draft) stays offered while a draft is open, and that is the route to `{P, D, D}`, "observed, not fixed … a finding to raise, not absorb". | **Constrains the fix**: Edit (new draft) is not suppressed (see FR-006). |
| Spec 152 *What this is not* + *Contradictions* item 5 | "Not a fix for layouts. `LayoutsPage` has the same hole … Out of scope … Worth its own issue." | **For.** It names this gap as a defect. |
| Spec 266 Q4 | Which layout row actions are inline and which are in the menu. Edit draft did not exist on layouts. | **Not against.** Placement follows the split it drew ([J1]). |
| Spec 273 [J1] | Overlays' Edit draft keeps native `disabled`. | **For**, applied identically ([J2]). |
| Spec 305 FR-003, FR-007, plan steps 3-5 | Moved the overlay editor to a route, and with it seeded the form once from the route's own read, never re-seeding; a non-draft target shows a notice and no Save. Never mentions layouts. | **For revision 2**: the seed rule the blocker fix applies. One deliberate difference, after the seed ([J8]). |
| ADRs (`grep -rn "Edit draft" docs/adr`) | No match. | **Nothing.** |

**Not blocked.** The seed-from-read change needs no product decision: spec 305 already made it for the twin editor.

---

## The issue's claims, checked (`origin/develop` at `6f320b46`)

| # | Claim in #3313 | Verdict | Evidence |
|---|---|---|---|
| 1 | The only editor entry on `LayoutsPage` is `onEdit`, which always branches | **True** | `LayoutsPage.tsx:117-127`: `onEdit` calls `branchDraft` (`:118`) and opens the dialog only on its result. The only other `LayoutEditorDialog` is the create instance (`:363`), opened by **New layout** (`:133`). `setEditTarget` has one call site (`:120`). |
| 2 | `OverlaysPage` has "Edit draft"; `LayoutsPage` does not | **True** | `OverlaysPage.tsx:225-235` (`draft !== undefined`, navigates to the draft's own edit route, sends nothing). No "Edit draft" string exists under `apps/management-web/src/features/layouts/`. |
| 3 | A freshly created layout can only be published or discarded | **True** | A new layout is `{D}`. `chainView` gives `live = undefined`, `fullyArchived = false` (`chainView.ts:74-87`), so the Edit (new draft) gate `live !== undefined \|\| fullyArchived` (`LayoutsPage.tsx:256`) is false. The row offers Publish (`:234-249`) and, under More actions, Discard draft (`:179-193`). Pinned today by `LayoutsPageArchive.test.tsx:326`: `['{D}', [rev(1, 'Draft')], ['Publish', 'Discard draft']]`. Observed on a live stack (T008). |
| 4 | "Edit (new draft)" while a draft is open branches a second draft from the live revision and orphans the first | **True, with one correction: hidden, not lost** | Edit (new draft) is offered on `{P, D}` (spec 038 FR-003, the comment at `:250-255`). The server branches from `CurrentPublishedOrNull() ?? NewestWhenFullyArchivedOrNull()` (`Layout.cs:178`), so the new draft copies the **live** revision, not the open draft, and takes number `Max + 1` (`:183`). The chain is now `{P, D, D}`. Every row action reads `draft`, the **newest** Draft (`chainView.ts:76`), so the older draft is reachable by no action. It is not deleted: once the newer draft is discarded or published, it becomes the newest Draft again and the row targets it. **The real damage**: any edits saved into the first draft are absent from the second one's designer, which opens on the live revision's grid and tiles. |
| 5 | Cancelling the editor after a branch leaves a draft nobody can reopen | **True** | `onEdit` branches before the dialog opens (`:118`). Cancel calls `onOpenChange(false)`, which clears `editTarget` (`:366-368`) and writes nothing. The branched draft stays on the server. The row is now `{P, D}`, and no action opens that draft in the designer: Publish publishes it as it is, Discard draft deletes it, and Edit (new draft) branches another (claim 4). The same is true after a **successful** save: a second correction to the same draft is impossible. Observed on a live stack (T008). |
| 6 | (Not in the issue) the backend can already edit a draft in place | **True. No backend work** | `PATCH /layouts/{id}/revisions/{n}` (`LayoutEndpoints.cs:132-145`, scope `sse.layouts.write`) → `EditDraftRevisionCommandHandler` refuses a stale `If-Match` (`:88-91`, `LAYOUT_REVISION_STALE`, 409) and a non-draft (`:101-103`, `LAYOUT_REVISION_NOT_DRAFT`, 409) → `Layout.EditDraft` replaces the grid and tiles in place (`Layout.cs:203-213`). The client mutation `editDraftRevision` sends `If-Match` (`layouts.api.ts:145-156`). `LayoutEditorDialog` in edit mode already saves through it with the re-read version (`useLayoutEditorForm.ts:72-76`, `useLayoutChain.ts:37`). |
| 7 | (Phase 6, against `f542d86b`) Edit draft as revision 1 shipped it loses updates | **True** | The seed is the row's draft (`LayoutsPage.tsx:129-136`), the version is the dialog's read (`useLayoutEditorForm.ts:76`), and the form never looks at the read's tiles (`:39-46`). The two reads disagree whenever the list is behind; the server cannot tell, because the version it receives is current. |

---

## User Scenarios & Testing

### User Story 1: An operator edits a layout draft that already exists (Priority: P1)

*As a fab operator with an open layout draft, I can reopen the wall designer on that draft, change its grid or tiles, and save
onto the same draft, so that a correction does not cost publishing an unfinished wall, discarding the work, or burying it under
a second draft — and so that my save never silently replaces a change someone else made to that draft.*

This is the issue's scenario and the smallest shippable slice: one row action, wired to a dialog, mutation and endpoint that
already exist, with the dialog's seed taken from the same read as its version.

**Why P1, and the only story**: it closes claims 3-5 as observed by the operator. Revision 2 is not a second story: without it,
the story's own action loses updates (claim 7), so it cannot ship apart from it. It needs no backend and no shared-package
change.

**Independent test**: create a layout, click **Edit draft** on its row, change the grid, save. The row still reads `v1 · Draft`
and now summarises the new grid. Then the two-operator probe: a second operator's save is never overwritten through a stale
list. See *Independent end-to-end test procedure*.

### Acceptance scenarios

#### Happy path

```gherkin
Scenario: A freshly created layout offers Edit draft
  Given a layout chain whose only revision is draft v1
  Then its row offers "Publish" and "Edit draft" as buttons
  And "More actions" offers "Discard draft"

Scenario: A live layout with a draft lays its actions out in order
  Given a layout chain with published v1 and draft v2
  Then its row's buttons are, in order, "Publish", "Edit draft", "Edit (new draft)" and "More actions"

Scenario: Edit draft opens the designer on the draft, not on the live revision
  Given a layout chain with published v1 (1x1, camera LIVE) and draft v2 (1x2, cameras A and B)
  When the operator clicks "Edit draft" on that row
  Then the "Edit layout" dialog opens
  And it shows two tiles, holding cameras A and B
  And it shows no Name field
  And nothing is written: no branch, no edit, no publish

Scenario: Saving writes onto the same draft, once, with the version read back from the server
  Given the designer is open on draft v2 from "Edit draft"
  And the row was listed at chain version 4
  And the dialog's own read of the chain answers version 7
  When the operator clicks "Save draft"
  Then exactly one edit request is sent
  And it targets revision 2 of that layout, with version 7, the draft's grid and its tiles
  And no branch request is ever sent
  And the dialog closes

Scenario: The newest of two open drafts is the one edited
  Given a chain holding draft v1 and draft v2 and nothing published
  When the operator clicks "Edit draft" and saves
  Then the edit request targets revision 2

Scenario: A draft branched and then cancelled can be reopened
  Given a chain with published v1 and no draft
  When the operator clicks "Edit (new draft)" and then cancels the designer
  Then the row offers "Edit draft"
  And clicking it opens the designer on revision 2
```

#### Conflict: the list is behind (revision 2)

```gherkin
Scenario: The draft changed after the list loaded
  Given the row lists draft v2 as cameras A then B, at chain version 4
  And the dialog's read answers draft v2 as cameras B then A, at chain version 7
  When the operator clicks "Edit draft"
  Then the designer shows cameras B then A
  And "Save draft" sends cameras B then A under version 7
  And the row's cameras A then B are never sent

Scenario: The operator reopens the draft while their own save is still being read back
  Given the operator saved draft v2 as a 1x2 grid
  And the row still lists it as 1x1, and the dialog's re-read of the chain is still in flight
  When the operator clicks "Edit draft" again
  Then "Save draft" is unavailable and the designer cannot be changed
  When the re-read answers the 1x2 draft at version 8
  Then the designer shows the 1x2 grid
  And "Save draft" sends the 1x2 grid under version 8

Scenario: The operator reopens the draft after someone else changed it
  Given the operator opened and cancelled "Edit draft" on draft v2, read as 1x1 at version 7
  And another operator then saved draft v2 as 1x2
  When the operator clicks "Edit draft" again within the cache window
  Then the designer is not seeded from the chain read at the last open
  When the dialog's re-read answers the 1x2 draft at version 8
  Then the designer shows the 1x2 grid and "Save draft" sends it under version 8

Scenario: A later read never replaces the operator's edits
  Given the designer has seeded from the read of draft v2 at version 7
  And the operator has changed a tile
  When the chain is read again and answers version 8, with draft v2 still a draft
  Then the designer still shows the operator's change
  And "Save draft" sends the operator's tiles under version 8
```

#### Conflict: someone else wrote while the designer was open

```gherkin
Scenario: Another writer moved the chain while the designer was open
  Given the designer is open on draft v2 from "Edit draft"
  When saving is refused with 409 LAYOUT_REVISION_STALE
  Then the dialog stays open with the operator's grid and tiles intact
  And the refusal shows the server's detail, or the conflict fallback, and a "Reload" control
  And the words "Try again" do not appear
```

Existing behaviour, pinned by `LayoutEditorDialogChainRecovery.test.tsx`, `LayoutEditorDialogGaps.test.tsx` and
`LayoutEditorDialog.test.tsx`. Reload re-reads the version only and does not re-seed (FR-015), so a second Save reapplies the
operator's change over the other writer's, knowingly: that is spec 305 FR-003 and the server's own advice ("Re-read it and
reapply the change", `EditDraftRevisionErrors.cs:85-88`).

#### Conflict: the target is no longer a draft (revision 2)

```gherkin
Scenario: The draft left draft before the designer opened
  Given the row lists draft v2
  And the dialog's read shows revision 2 as no longer a draft
  When the operator clicks "Edit draft"
  Then the dialog says "This revision is no longer a draft."
  And "Save draft" is unavailable, and a click sends nothing

Scenario: The draft left draft while the designer was open
  Given the designer has seeded from draft v2 and the operator has changed a tile
  When a later read shows revision 2 as no longer a draft
  Then the dialog says "This revision is no longer a draft."
  And "Save draft" is unavailable, and a click sends nothing
  And the designer still shows the operator's change

Scenario: A save refused because the revision left draft offers Reload
  Given the designer is open on draft v2
  When saving is refused with 409 LAYOUT_REVISION_NOT_DRAFT and no detail
  Then the refusal says "This revision is no longer a draft. Reload to see its current state."
  And it offers "Reload"
  And the words "Try again" do not appear
```

#### Bad request

```gherkin
Scenario: Save waits for the seed
  Given the designer has just opened from "Edit draft"
  And the dialog's own read of the draft has not answered, is re-reading, or failed
  Then "Save draft" is unavailable and a submit sends nothing

Scenario: The designer cannot be changed before the read answers
  Given the designer has just opened in edit mode
  And the dialog's own read of the draft has not answered
  Then the grid-size choices and the tile pickers are disabled
  When the read answers
  Then they are enabled, showing the draft as read

Scenario: An invalid grid is refused before any request
  Given the designer is open from "Edit draft"
  When the tiles violate the grid rules
  Then a validation message is shown and no edit request is sent
```

The first and last are existing behaviour (`useSaveGate.ts:76-77`, `LayoutEditorDialogSaveGate.test.tsx`,
`createGridDesignerResolver('edit')`), widened by FR-016. The second is new (FR-017).

#### Auth

```gherkin
Scenario: The edit goes through the gateway as the operator
  Given an operator signed in with sse.layouts.write
  When the draft is saved
  Then PATCH /layout-composition/layouts/{id}/revisions/{n} carries the operator's bearer token and an If-Match of the form "N"

Scenario: A caller without the scope is refused, and told so
  Given the endpoint requires sse.layouts.write
  When the server answers 403
  Then the dialog stays open and shows the refusal, and the row is unchanged
```

No new scope, endpoint or authorization decision. The `PATCH` already requires `Scope.Sse.Layouts.Write`
(`LayoutEndpoints.cs:134`). Row visibility does not depend on scope today for any layout action, and this one follows suit.

#### Regression

```gherkin
Scenario: Every chain shape keeps what it offered, and every shape with a draft gains Edit draft
  Then {D}, {A,D} and {D,D} offer Publish, Discard draft and Edit draft
  And {P,D} and {P,D,D} offer Publish, Discard draft, Edit draft, Edit (new draft), Revert and Archive
  And {P}, {A} and {P,A} offer exactly what they offer today, with no Edit draft

Scenario: Edit (new draft) is unchanged for the operator
  Given a chain with a published revision
  When the operator clicks "Edit (new draft)"
  Then a branch request is sent with the chain's version
  And the designer opens on the live revision's grid and tiles, as today
```

Edit (new draft) now also seeds from the dialog's read (FR-013 applies to every edit-mode open). Its read holds the branched
draft, which the server copied verbatim from the same live revision the row showed, so the operator sees no difference (plan
§Code change, "Edit (new draft)").

---

## Requirements

### Functional requirements

- **FR-001**: The layout row MUST offer an **Edit draft** action whenever `chainView(chain.revisions).draft` is defined: the
  shapes `{D}`, `{A,D}`, `{D,D}`, `{P,D}` and `{P,D,D}`. It MUST NOT be offered when there is no draft. (Spec 152 FR-001.)
- **FR-002** (amended in revision 2): Activating it MUST open the existing `LayoutEditorDialog` in edit mode against that draft's
  `revisionNumber`, with the chain's name, **with no write first**. Until the dialog's own read answers, the designer shows the
  row's draft and cannot be changed (FR-017); the seed is then the read's (FR-013). (Spec 152 FR-002, spec 305 FR-003.)
- **FR-003**: The draft acted on MUST be the **newest** Draft, the same one Publish and Discard draft act on. (Spec 038
  `contracts/row-actions.md`, spec 152 Decision 1.)
- **FR-004**: Saving MUST go through the existing `editDraftRevision` mutation, exactly once per Save, carrying the chain version
  **re-read by the dialog** (`useLayoutChain`), never the version the row held and never computed by the client. (Spec 152
  FR-011, FR-012; ADR-0113.) After revision 2 the grid and tiles it carries start from the **same** read (FR-013).
- **FR-005**: Edit draft MUST be unavailable while any mutation on the page is in flight (the row's existing `disabled`
  expression), using native `disabled`, as `OverlaysPage`'s Edit draft does ([J2]).
- **FR-006**: **Edit (new draft)** MUST stay exactly as it is on the page: the same gate, the same branch request, the same
  `editTarget` built from `live ?? newest`. That includes still offering it while a draft is open. (Spec 038 FR-003, research
  §8; `OverlaysPage.tsx:236-259` does the same.) In the dialog it gets FR-013 to FR-017 like every edit-mode open.
- **FR-007**: Publish, Discard draft, Revert and Archive MUST be unchanged in condition, target, placement and confirmation.
- **FR-008**: Edit draft MUST be an inline button between **Publish** and **Edit (new draft)**, not a **More actions** item
  ([J1]). Pinned by DOM order, not only by the set of labels (C3).

#### Revision 2: the seed, and a target that is no longer a draft

- **FR-013**: In edit mode the designer MUST be seeded **once per open**, from the **first fresh read** (FR-014) of the target,
  using that read's revision `editTarget.revisionNumber`: its `gridRows`, `gridCols` and `tiles`. The chain name stays the
  target's. (Spec 305 FR-003.)
- **FR-014**: A read is **fresh** for an open when it has settled (the dialog's `currentChain` is defined, not fetching, not
  failed) **and** it is not the cached read that had already settled at the moment the dialog opened. A read still in flight at
  the open counts once it settles. ([J6])
- **FR-015**: Reads after the seed MUST update the `If-Match` version only. They MUST NOT re-seed the designer, so the
  operator's edits survive Retry, Reload and the refetch a refused save starts. (Spec 305 FR-003.)
- **FR-016**: In edit mode Save MUST be unavailable, and a submit MUST send nothing, until the designer is seeded (FR-013) and
  whenever a fresh read shows the target revision is not a Draft or is absent. While a fresh read shows it is not a Draft, the
  dialog MUST show "This revision is no longer a draft." (spec 305 FR-007's wording). Once shown for an open, it stays for that
  open (a revision never returns to Draft). The designer and the operator's edits stay on screen. ([J8])
- **FR-017**: In edit mode the designer's controls (grid-size choices, tile pickers, span fields, tile-view buttons) MUST be
  unchangeable until the seed lands. The camera filter and Cancel stay usable. (Spec 305 should-fix 4.) ([J7])
- **FR-018**: A save refused with `LAYOUT_REVISION_NOT_DRAFT` MUST offer **Reload** and, when the server sends no detail, say
  "This revision is no longer a draft. Reload to see its current state." It MUST NOT say "Try again". (Overlays'
  `describeSaveRefusal`, `overlayDraftForm/describeSaveRefusal.ts:15-36`.) The stale and name-taken wordings are unchanged.
  ([J9])
- **FR-019**: A dialog closed and reopened on any target MUST start a new open: FR-013 to FR-016 apply afresh, with nothing
  carried over from the previous open.

### Non-negotiable non-changes

- **FR-009**: No file under `src/` changes. The endpoint, handler, domain method, error catalogue and migration exist and are
  correct (claim 6).
- **FR-010**: `apps/shared/**` does not change. `layouts.api.ts` already exports everything needed; `problemDetail.ts` already
  exports `problemCode`, `isStaleConflict`, `problemDetail` and `CONFLICT_FALLBACK`.
- **FR-011** (amended in revision 2): `GridDesigner.tsx` does not change. `LayoutEditorDialog.tsx` and the `layoutEditor/`
  hooks change only as plan §Code change "Revision 2" lists, to deliver FR-013 to FR-018. No `RetryEveryMethod()` and no
  `Idempotency-Key` (ADR-0143: one attempt per human Save; ADR-0142 covers creates and rotations, and this is neither).
- **FR-012**: `OverlaysPage`, `OverlayEditPage`, `OverlayDraftForm` and their tests do not change.

### Key entities

No new entity, value object or contract. The UI relies on two invariants the server already enforces: only a **Draft** revision
can be edited in place (`LAYOUT_REVISION_NOT_DRAFT`), and every write names the **chain version** it was built on
(`LAYOUT_REVISION_STALE`). Revision 2 adds one client-side invariant: **the tiles a save carries start from the same read as the
version it carries.**

---

## Out of scope (recorded, not absorbed)

| # | What | Why not here | Disposition |
|---|---|---|---|
| O1 | Suppressing **Edit (new draft)** while a draft is open, which would close the `{P, D, D}` route of claim 4 | Spec 038 FR-003 requires it to stay. Research §8 calls removing it "a finding to raise, not absorb". Overlays keeps it too. With Edit draft present, the operator now has the right action beside it. | Candidate follow-up for a human (a product decision). |
| O2 | Seeding the designer from the dialog's own read | **Taken in revision 2** (FR-013 to FR-017). Revision 1 deferred it; phase 6 showed revision 1 loses updates without it. | Done. |
| O3 | Naming the revision in the dialog description ("Editing draft v{n} of {name}"), as spec 152 Decision 2 did for overlays | Dialog copy is accurate for both entries as it is ("Adjust the grid and tiles, then save the draft."). Changing it touches the branch path and `LayoutsPage.test.tsx:187`. | Optional parity follow-up. |
| O4 | The stale fallback `CONFLICT_FALLBACK` says "Reload to see their version". Neither twin re-seeds on Reload, so neither shows their version. | It is one constant in `apps/shared/src/api/problemDetail.ts:74-75`, used by both twins and by `LayoutsPage`'s fault notice; it appears only when the server sends no detail, and the server always does. The not-a-draft half of revision 1's O4 is **taken** (FR-018). | Follow-up, `apps/shared` ([J9]). |
| O5 | Updating spec 038's `contracts/row-actions.md` (still lists five actions) | Specs are records of their time. Spec 152 did not amend it either. | None. Plan §Alignment records the supersession. |
| O6 | **FR8**: closing the designer drops focus to `<body>`. The shared `Dialog` (`apps/shared/src/ui/primitives/Dialog.tsx`) has no Trigger and no `onCloseAutoFocus`, so Radix has nowhere to return focus. Pre-existing on both layout entries and on the create dialog. | `apps/shared`, outside the lane's scope for this slice. | **Follow-up issue** (decided in phase 6); filed at T011. |
| O7 | The shared `ChainRecoveryNotice` announces "The layout was read. Save is available." after an unrequested re-read, whatever else blocks Save. It was already false when no camera is known; from revision 2 it is also false after a read that shows the target is not a draft. | `apps/shared/src/ui/composites/ChainRecoveryNotice.tsx:200-203`, `:239-242`. | Follow-up, `apps/shared`. |
| O8 | (Suspected, not verified) `OverlayEditPage` seeds from the first defined `currentData` (`OverlayEditPage.tsx:107`), with no settled or fresh check. On a warm or in-flight cache entry that is a previous read: the variants R9 and R10 pin here. | FR-012: overlays do not change in this slice. | Candidate follow-up for the twin (spec 038 FR-014 asks the twins to agree). |

### Residual R1, rewritten on the true premise

Revision 1 said the stale-list window was "the same window the shipped Edit (new draft) path already has". **That premise was
false**, and revision 1's [J4] rested on it.

- **Edit (new draft) has no stale-seed window.** Its seed is the live (or newest archived) revision, and a non-draft revision's
  grid and tiles never change: only a Draft can be edited (`Revision.cs:113-119`). Its branch `POST` sends the list's
  `chain.version` as `If-Match`, and the server refuses a stale one before branching (`BranchDraftRevisionCommandHandler.cs:33`).
  So a list that is behind gets the branch refused, and a branch that succeeds copied exactly what the row showed.
- **Edit draft had one.** Its seed is a Draft, which other operators can change, and it writes nothing before opening, so
  nothing checks the list's view. The version came from a fresh read; the tiles did not.

**Revision 2 closes it** (FR-013, FR-014). Not covered by revision 2, and not a seed window: after a `LAYOUT_REVISION_STALE`
refusal, Reload updates the version only, so a second Save replaces the other writer's change with the operator's. The operator
has been told, and that is the designed outcome (spec 305 FR-003, ADR-0113).

---

## Independent end-to-end test procedure

Against the real Aspire stack through the gateway (ADR-0103, ADR-0106). This is the only level that proves the wiring: the
component tests in this area mock or stub the API.

1. Boot the AppHost. Sign in to management-web as an operator. Register a camera.
2. **Layouts → New layout**. Name `E2E Layout Edit <stamp>`, 1×1, tile 0 = that camera, **Save as draft**. The row reads `v1 ·
   Draft` and `1 tile, 1×1`.
3. **The row offers Edit draft.** On `develop` it does not; this is the observable that fails before the fix (T008, observed).
4. Click it. The **Edit layout** dialog opens with no Name field, and tile 0 already holds the camera.
5. Choose **1×2** and assign the camera to both tiles. Wait for **Save draft** to become available, then click it. The dialog
   closes.
6. The row reads `v1 · Draft` (the same revision, not a new one) and `2 tiles, 1×2`.
7. Reload the page. The row still reads `2 tiles, 1×2`: it was persisted, not cached.
8. The Aspire dashboard trace shows one `PATCH /layout-composition/layouts/{id}/revisions/1` carrying `If-Match`, answered 200,
   and **no** `POST …/draft`.
9. Publish it. The row is `{P}`: Edit draft is gone, Edit (new draft) is offered. Click **Edit (new draft)**, then **Cancel**.
   The row is `{P, D}` and offers **Edit draft**. Click it: the dialog opens on revision 2 with the published 1×2 grid (claim
   5, fixed).
10. **Two operators, one draft (revision 2).** Operator A and operator B are two browser contexts. A creates a 1×1 draft and
    keeps the Layouts list open; A's list is then held at that view. B opens **Edit draft** on the same layout, makes it 1×2,
    and saves. A's row still reads `1 tile, 1×1`. A clicks **Edit draft**: the designer shows B's 1×2 grid. A saves. The
    layout reads `2 tiles, 1×2`: B's edit survived. **The same probe on `f542d86b` loses B's edit**: A's designer shows 1×1,
    A's save is accepted, and the layout reads `1 tile, 1×1`.

**Latency**: none measured and none claimed. Not on the §IV path.

---

## Locked tech choices

| Concern | Choice |
|---|---|
| Where the change lives | `apps/management-web/src/features/layouts/`: `LayoutsPage.tsx` (the row, revision 1; one comment, revision 2), `LayoutEditorDialog.tsx` and `layoutEditor/` (the seed, the gate and the notice, revision 2). Tests beside them; one Playwright test |
| Data access | Existing RTK Query hooks only (ADR-0075): `useEditDraftRevisionMutation`, `useGetLayoutQuery` (inside the dialog), its `currentData` and `requestId` |
| Seed | Once per open, from the first fresh read, in a new `layoutEditor/useDraftSeed.ts` ([J5], [J6]); React's "adjusting state when a prop changes" pattern, as `OverlayEditPage.tsx:100-113` |
| Editor | Existing `LayoutEditorDialog`, edit mode; `GridDesigner` unchanged, wrapped by the dialog in a disabled `fieldset` until the seed ([J7]) |
| Concurrency | `If-Match` from the dialog's server re-read (ADR-0043, ADR-0113); grid and tiles from the same read; no client arithmetic |
| Retry | Default: `PATCH` gets one attempt (ADR-0143) |
| UI primitives | Existing `Button` (ADR-0077); native `disabled` per spec 273 [J1] (ADR-0151) |
| Tests | Vitest + RTL (ADR-0052, ADR-0053 sentence names), with real RTK Query where freshness is the subject; Playwright against the Aspire stack (ADR-0103) |

---

## Judgement calls (marked, not buried)

- **[J1] Inline, between Publish and Edit (new draft).** Spec 266 Q4 kept the forward actions inline (Publish, Edit (new draft))
  and moved the ones that retract or destroy (Discard draft, Revert, Archive) behind More actions. Edit draft is a forward,
  non-destructive action, and on `{D}` it is the row's main one. Overlays renders it as a direct button in the same relative
  order. A reviewer who prefers the menu moves one entry; nothing else depends on it.
- **[J2] Native `disabled`.** Spec 273 [J1]'s reasoning applies unchanged. The handler sends nothing, so this control is never the
  one in flight, and focus is never on it when the row disables. It is a copy of `OverlaysPage.tsx:228`.
- **[J3] Dialog copy unchanged** (O3): title `Edit layout`, submit `Save draft`.
- **[J4] (rewritten in revision 2) Seed and version from one read.** Revision 1 seeded from the list and argued the window was
  shared with Edit (new draft); that was false (*Residual R1*). Sending the row's version instead would also have closed the
  window for Edit draft, but spec 152 FR-012 forbids "reusing the version the page held", and a read the dialog already makes is
  the natural single source. Spec 305 FR-003 made the same choice for overlays.
- **[J5] The seed lives in a new `layoutEditor/useDraftSeed.ts`, called by the dialog.** Not in `LayoutsPage`: the page holds no
  read of the chain, and adding one would be a second subscription with its own freshness problem. Not inside
  `useLayoutEditorForm`: the same verdict also feeds the Save gate and the notice, and the form hook would then own the read's
  freshness as well as the form. The dialog already composes the read and the form; the seed sits between them.
- **[J6] "Fresh" excludes the cached read present at the open, keyed on RTK's `requestId`.** `OverlayEditPage` seeds from the
  first defined `currentData`. In the layout dialog that would reopen the blocker twice: a reopen during the operator's own
  post-save refetch shows the pre-save chain as `currentData` while `isFetching` is true (R9), and a reopen inside the 60 s
  cache window shows the previous open's read, settled, for the render before RTK dispatches the forced refetch (RTK 2.14
  dispatches `initiate` in an effect, `rtk-query-react.modern.mjs:94`, `:217-238`) (R10). Requiring "settled" closes the first.
  Recording the `requestId` of a read already settled at the open, and not seeding from that request, closes the second. A
  test double that supplies no `requestId` seeds from its first settled read, which keeps every mocked suite's meaning.
- **[J7] Before the seed, the row's draft is shown but cannot be changed**, as spec 305's read-only placeholder. Not hidden: the
  harness's Edit (new draft) tests (G1, G2) open a dialog whose mocked read never carries the branched revision, and G2 counts
  the pickers; hiding them would force an edit to a harness five guard suites share. The mechanism is native `disabled` on a
  `fieldset` around `GridDesigner`. ADR-0151's concern, blurring a focused control, cannot arise: the fieldset is disabled only
  from the open until the seed, the dialog opens with focus on the camera filter outside it, and nothing re-disables it within
  an open.
- **[J8] Not a draft: blocks Save on any fresh read, before or after the seed, and keeps the designer.** Spec 305 plan step 5
  checks only before the seed, because there the notice *replaces* the editor and would discard typing. In the dialog the notice
  sits beside the designer, so that reason does not apply, and checking later reads turns FR3's "two refusals to discover" into
  at most one (the refusal's own refetch shows it). It also makes FR-018's "Reload to see its current state" true. An absent
  revision counts as not a draft; in production it is unreachable (revisions are never deleted; Discard draft archives,
  `LayoutsPage.tsx:358-365`).
- **[J9] The not-a-draft refusal mirrors overlays; the stale fallback does not change.** FR-018 copies `describeSaveRefusal`'s
  not-a-draft arm (three lines, inline in the dialog, not a new file). The stale fallback "Reload to see their version" is
  `CONFLICT_FALLBACK` in `apps/shared`; overlays shows the very same constant, so mirroring overlays cannot fix it, and changing
  it is outside the lane's scope. It appears only when the server sends no detail; the server's detail ("Re-read it and
  reapply the change") is accurate under FR-015. → O4.
- **[J10] M2 is equivalent on revision 2, by design.** M2 changes what the row hands the dialog. After revision 2 that only
  decides what the designer shows, disabled, until the read seeds it, so no test can see it and none should. It is re-run on
  `f542d86b` to correct revision 1's record (FR2).

## Success criteria

- **SC-001**: Every shape holding a draft offers Edit draft, and no other shape does. This is asserted shape by shape in the
  exhaustive table, and the `{P,D}` order by DOM position.
- **SC-002**: From a `{D}` row, one click opens the designer on the draft and one Save persists onto revision 1. This is observed
  end to end, with one `PATCH`, an `If-Match` of the form `"N"`, no `POST …/draft` and no alert.
- **SC-003**: Every existing LayoutsPage and LayoutEditorDialog test passes **unmodified**, except the edits declared in plan
  §Tests "Declared test edits" (revision 1's shape-table edit; revision 2's fixture, wait-mechanism, rename and comment edits).
- **SC-004**: A save from Edit draft never carries tiles from a read older than its version. Pinned by R8, R9 and R10, and
  observed end to end by procedure step 10 on the fix, against the same probe losing the edit on `f542d86b`.
- **SC-005**: A target that is no longer a draft offers no Save in the dialog, before or after the seed (R11, R12), and a
  not-a-draft refusal offers Reload, never "Try again" (R13).
