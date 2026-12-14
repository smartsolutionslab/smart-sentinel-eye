# Feature Specification: A layout draft you can edit

**Feature Branch**: `fix/3313-layout-edit-draft` (cut from `origin/develop` at `6f320b46`, nothing stacked)

**Created**: 2026-12-14

**Status**: Ready for plan. No `[NEEDS CLARIFICATION]` markers remain. Judgement calls are marked **[J1]**-**[J4]**; none of
them is a product decision the specs leave open (see *Is anything deciding against this?*).

**Issue**: #3313. **Lane**: autonomous (ADR-0144), `agent:ready`.

**Input**: "management-web: layouts have no 'Edit draft'; a draft can only be published or discarded" (#3313).

**Phase 4a colour**: **red** (behaviour-changing). A new row action and a new route into the designer. The existing Edit (new
draft), Publish and Discard draft behaviour is covered by characterisation tests that must stay green **unmodified**.

**Governing decisions**:
- **Spec 038** (chain-derived row actions): FR-003 keeps **Edit (new draft)** offered while a draft is open; FR-014 makes the
  layout and overlay rows *deliberate twins* — "a fix applied to one is a divergence". `contracts/row-actions.md` defines
  `draft` as the **newest** Draft.
- **Spec 152** (an overlay draft you can edit, #2364, `c1342e71`) is the precedent. It added **Edit draft** to the overlay row,
  opening the editor on the existing draft with no write first (FR-001, FR-002), saving through the existing `PATCH
  …/revisions/{n}` with an `If-Match` version **re-read from the server**, never the version the page held (FR-011, FR-012).
  It recorded the layout row's identical hole as out of scope and "worth its own issue" (*Contradictions*, item 5). This is
  that issue.
- **Spec 266** Q4 (layout row actions: Publish and Edit (new draft) inline; Discard draft, Revert, Archive behind **More
  actions**). **Spec 273** [J1] (overlays' Edit draft keeps native `disabled`, because its handler sends nothing).
- **ADR-0043, ADR-0113** (two-layer optimistic concurrency), **ADR-0119** (`_STALE` vocabulary), **ADR-0121** (an archived
  chain is recovered by branching), **ADR-0151** (a disable that keeps the operator's place), **ADR-0143** (`PATCH` is not
  retried), **ADR-0074/0075** (management-web, RTK Query), **ADR-0036** (smallest change), **ADR-0139/0144** (red first, the
  lane), **ADR-0109** (`[P]` markers), **ADR-0037** (phases).

**No new ADR is needed.** Every decision is already made by a spec or ADR listed above. This slice applies spec 152's decision to
the twin row that spec 038 FR-014 says must not diverge.

**Latency budget (§IV): N/A.** The change is in `apps/management-web` (the operator console) only. No file that runs on a wall,
no shared render path, no service and no message is touched. A layout draft is not on any kiosk until it is published, and
publishing is unchanged.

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
| Spec 305 | Moved the overlay editor to a route. Never mentions layouts. | **Not relevant**: the layout designer stays a dialog. |
| ADRs (`grep -rn "Edit draft" docs/adr`) | No match. | **Nothing.** |

**Not blocked.**

---

## The issue's claims, checked (`origin/develop` at `6f320b46`)

| # | Claim in #3313 | Verdict | Evidence |
|---|---|---|---|
| 1 | The only editor entry on `LayoutsPage` is `onEdit`, which always branches | **True** | `LayoutsPage.tsx:117-127`: `onEdit` calls `branchDraft` (`:118`) and opens the dialog only on its result. The only other `LayoutEditorDialog` is the create instance (`:363`), opened by **New layout** (`:133`). `setEditTarget` has one call site (`:120`). |
| 2 | `OverlaysPage` has "Edit draft"; `LayoutsPage` does not | **True** | `OverlaysPage.tsx:225-235` (`draft !== undefined`, navigates to the draft's own edit route, sends nothing). No "Edit draft" string exists under `apps/management-web/src/features/layouts/`. |
| 3 | A freshly created layout can only be published or discarded | **True** | A new layout is `{D}`. `chainView` gives `live = undefined`, `fullyArchived = false` (`chainView.ts:74-87`), so the Edit (new draft) gate `live !== undefined \|\| fullyArchived` (`LayoutsPage.tsx:256`) is false. The row offers Publish (`:234-249`) and, under More actions, Discard draft (`:179-193`). Pinned today by `LayoutsPageArchive.test.tsx:326`: `['{D}', [rev(1, 'Draft')], ['Publish', 'Discard draft']]`. |
| 4 | "Edit (new draft)" while a draft is open branches a second draft from the live revision and orphans the first | **True, with one correction: hidden, not lost** | Edit (new draft) is offered on `{P, D}` (spec 038 FR-003, the comment at `:250-255`). The server branches from `CurrentPublishedOrNull() ?? NewestWhenFullyArchivedOrNull()` (`Layout.cs:178`), so the new draft copies the **live** revision, not the open draft, and takes number `Max + 1` (`:183`). The chain is now `{P, D, D}`. Every row action reads `draft`, the **newest** Draft (`chainView.ts:76`), so the older draft is reachable by no action. It is not deleted: once the newer draft is discarded or published, it becomes the newest Draft again and the row targets it. **The real damage**: any edits saved into the first draft are absent from the second one's designer, which opens on the live revision's grid and tiles. |
| 5 | Cancelling the editor after a branch leaves a draft nobody can reopen | **True** | `onEdit` branches before the dialog opens (`:118`). Cancel calls `onOpenChange(false)`, which clears `editTarget` (`:366-368`) and writes nothing. The branched draft stays on the server. The row is now `{P, D}`, and no action opens that draft in the designer: Publish publishes it as it is, Discard draft deletes it, and Edit (new draft) branches another (claim 4). The same is true after a **successful** save: a second correction to the same draft is impossible. |
| 6 | (Not in the issue) the backend can already edit a draft in place | **True. No backend work** | `PATCH /layouts/{id}/revisions/{n}` (`LayoutEndpoints.cs:132-145`, scope `sse.layouts.write`) → `EditDraftRevisionCommandHandler` refuses a stale `If-Match` (`:88-91`, `LAYOUT_REVISION_STALE`, 409) and a non-draft (`:101-103`, `LAYOUT_REVISION_NOT_DRAFT`, 409) → `Layout.EditDraft` replaces the grid and tiles in place (`Layout.cs:203-213`). The client mutation `editDraftRevision` sends `If-Match` (`layouts.api.ts:145-156`). `LayoutEditorDialog` in edit mode already saves through it with the re-read version (`useLayoutEditorForm.ts:72-76`, `useLayoutChain.ts:37`). **Only the row is missing.** |

---

## User Scenarios & Testing

### User Story 1: An operator edits a layout draft that already exists (Priority: P1)

*As a fab operator with an open layout draft, I can reopen the wall designer on that draft, change its grid or tiles, and save
onto the same draft, so that a correction does not cost publishing an unfinished wall, discarding the work, or burying it under
a second draft.*

This is the issue's scenario and the smallest shippable slice: one row action, wired to a dialog, mutation and endpoint that
already exist.

**Why P1, and the only story**: it closes all of claims 3-5 as observed by the operator. It needs no backend, no shared-package
and no dialog change.

**Independent test**: create a layout, click **Edit draft** on its row, change the grid, save. The row still reads `v1 · Draft`
and now summarises the new grid. See *Independent end-to-end test procedure*.

### Acceptance scenarios

#### Happy path

```gherkin
Scenario: A freshly created layout offers Edit draft
  Given a layout chain whose only revision is draft v1
  Then its row offers "Publish" and "Edit draft" as buttons
  And "More actions" offers "Discard draft"

Scenario: Edit draft opens the designer on the draft, not on the live revision
  Given a layout chain with published v1 (1x1, camera LIVE) and draft v2 (1x2, cameras A and B)
  When the operator clicks "Edit draft" on that row
  Then the "Edit layout" dialog opens
  And it shows two tiles, holding cameras A and B
  And it shows no Name field
  And no request has been sent: no branch, no edit, no publish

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

#### Conflict

```gherkin
Scenario: Another writer moved the chain while the designer was open
  Given the designer is open on draft v2 from "Edit draft"
  When saving is refused with 409 LAYOUT_REVISION_STALE
  Then the dialog stays open with the operator's grid and tiles intact
  And the refusal shows the server's detail, or the conflict fallback, and a "Reload" control
  And the words "Try again" do not appear

Scenario: The draft was published or discarded underneath the operator
  Given the designer is open on draft v2 from "Edit draft"
  When saving is refused with 409 LAYOUT_REVISION_NOT_DRAFT
  Then the dialog stays open and shows the server's detail
```

Both are `LayoutEditorDialog`'s existing edit-mode behaviour, already pinned by `LayoutEditorDialogChainRecovery.test.tsx`,
`LayoutEditorDialogGaps.test.tsx:103-121` and `LayoutEditorDialog.test.tsx`. This spec does not change them. They apply to the new
entry because it opens the same dialog in the same mode.

#### Bad request

```gherkin
Scenario: Save waits for the version
  Given the designer has just opened from "Edit draft"
  And the dialog's read of the chain has not answered, is re-reading, or failed
  Then "Save draft" is unavailable and a submit sends nothing

Scenario: An invalid grid is refused before any request
  Given the designer is open from "Edit draft"
  When the tiles violate the grid rules
  Then a validation message is shown and no edit request is sent
```

Existing behaviour (`useSaveGate.ts:76-77`, `LayoutEditorDialogSaveGate.test.tsx`, `createGridDesignerResolver('edit')`),
unchanged.

#### Auth

```gherkin
Scenario: The edit goes through the gateway as the operator
  Given an operator signed in with sse.layouts.write
  When the draft is saved
  Then PATCH /layout-composition/layouts/{id}/revisions/{n} carries the operator's bearer token and If-Match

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

Scenario: Edit (new draft) is unchanged
  Given a chain with a published revision
  When the operator clicks "Edit (new draft)"
  Then a branch request is sent with the chain's version
  And the designer opens on the live revision's grid and tiles, as today
```

---

## Requirements

### Functional requirements

- **FR-001**: The layout row MUST offer an **Edit draft** action whenever `chainView(chain.revisions).draft` is defined: the
  shapes `{D}`, `{A,D}`, `{D,D}`, `{P,D}` and `{P,D,D}`. It MUST NOT be offered when there is no draft. (Spec 152 FR-001.)
- **FR-002**: Activating it MUST open the existing `LayoutEditorDialog` in edit mode against that draft's `revisionNumber`, seeded
  with **that draft's** `gridRows`, `gridCols` and `tiles` and the chain's name, **with no request of any kind first**. (Spec 152
  FR-002.)
- **FR-003**: The draft acted on MUST be the **newest** Draft, the same one Publish and Discard draft act on. (Spec 038
  `contracts/row-actions.md`, spec 152 Decision 1.)
- **FR-004**: Saving MUST go through the existing `editDraftRevision` mutation, exactly once per Save, carrying the chain version
  **re-read by the dialog** (`useLayoutChain`), never the version the row held and never computed by the client. (Spec 152
  FR-011, FR-012; ADR-0113.) This is the dialog's existing behaviour. The new entry MUST reach it unchanged.
- **FR-005**: Edit draft MUST be unavailable while any mutation on the page is in flight (the row's existing `disabled`
  expression), using native `disabled`, as `OverlaysPage`'s Edit draft does ([J2]).
- **FR-006**: **Edit (new draft)** MUST stay exactly as it is: the same gate, the same branch request, the same seed from `live ??
  newest`. That includes still offering it while a draft is open. (Spec 038 FR-003, research §8; `OverlaysPage.tsx:236-259` does
  the same.)
- **FR-007**: Publish, Discard draft, Revert and Archive MUST be unchanged in condition, target, placement and confirmation.
- **FR-008**: Edit draft MUST be an inline button between **Publish** and **Edit (new draft)**, not a **More actions** item
  ([J1]).

### Non-negotiable non-changes

- **FR-009**: No file under `src/` changes. The endpoint, handler, domain method, error catalogue and migration exist and are
  correct (claim 6).
- **FR-010**: `apps/shared/**` does not change. `layouts.api.ts` already exports everything needed.
- **FR-011**: `LayoutEditorDialog.tsx`, `GridDesigner.tsx` and the `layoutEditor/` hooks do not change behaviour. Two **comments**
  that the new entry makes false are corrected (plan §Code change, items 3 and 4). No `RetryEveryMethod()` and no
  `Idempotency-Key` (ADR-0143: one attempt per human Save; ADR-0142 covers creates and rotations, and this is neither).
- **FR-012**: `OverlaysPage` and its tests do not change.

### Key entities

No new entity, value object or contract. The UI relies on two invariants the server already enforces: only a **Draft** revision
can be edited in place (`LAYOUT_REVISION_NOT_DRAFT`), and every write names the **chain version** it was built on
(`LAYOUT_REVISION_STALE`).

---

## Out of scope (recorded, not absorbed)

| # | What | Why not here | Disposition |
|---|---|---|---|
| O1 | Suppressing **Edit (new draft)** while a draft is open, which would close the `{P, D, D}` route of claim 4 | Spec 038 FR-003 requires it to stay. Research §8 calls removing it "a finding to raise, not absorb". Overlays keeps it too. With Edit draft present, the operator now has the right action beside it. | Candidate follow-up for a human (a product decision). |
| O2 | Seeding the designer from the dialog's own chain read instead of the list row (residual R1 below) | Changes the dialog's seed for **both** entries. Ten of the dialog's thirteen test suites mock the chain read as a chain with no `revisions`, so they would all need new fixtures. Spec 305 made this change for overlays together with a route move. | Candidate follow-up. |
| O3 | Naming the revision in the dialog description ("Editing draft v{n} of {name}"), as spec 152 Decision 2 did for overlays | Dialog copy is accurate for both entries as it is ("Adjust the grid and tiles, then save the draft."). Changing it touches the branch path and `LayoutsPage.test.tsx:187`. | Optional parity follow-up. |
| O4 | `LAYOUT_REVISION_NOT_DRAFT` getting its own wording and a Reload, as spec 152 FR-015 did for overlays | The dialog shows the server's detail today, and that is accurate. This is a dialog change. | Optional parity follow-up. |
| O5 | Updating spec 038's `contracts/row-actions.md` (still lists five actions) | Specs are records of their time. Spec 152 did not amend it either. | None. Plan §Alignment records the supersession. |

### Residual R1: seed and version come from two reads

The designer is seeded from the **list** row's draft. The `If-Match` version comes from the **dialog's** chain read. If another
operator writes the draft **after this page's list read and before this dialog's chain read**, and the page has not refetched in
between (it refetches on focus and after its own mutations), the designer shows the older tiles under the newer version, and
Save overwrites the other operator's edit with no 409.

- **Covered**: two designers open on the same draft at once. The second Save carries a version the first Save moved, and it is
  refused with `LAYOUT_REVISION_STALE`.
- **Not covered**: the stale-list window above.

This is **the same window the shipped Edit (new draft) path already has** in the same dialog (seed from the list's live
revision, version from the re-read). It is the same window spec 152 US1 shipped with for overlays, before spec 305 seeded from
the read. Closing it is O2. **[J4]**

---

## Independent end-to-end test procedure

Against the real Aspire stack through the gateway (ADR-0103, ADR-0106). This is the only level that proves the wiring: every
component test in this area mocks the API hooks, and **no existing Playwright test exercises the layout `PATCH` at all**
(`grep -rn "save draft" e2e` finds only overlay specs).

1. Boot the AppHost. Sign in to management-web as an operator. Register a camera.
2. **Layouts → New layout**. Name `E2E Layout Edit <stamp>`, 1×1, tile 0 = that camera, **Save as draft**. The row reads `v1 ·
   Draft` and `1 tile, 1×1`.
3. **The row offers Edit draft.** On `develop` it does not; this is the observable that fails before the fix.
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

**Latency**: none measured and none claimed. Not on the §IV path.

---

## Locked tech choices

| Concern | Choice |
|---|---|
| Where the change lives | `apps/management-web/src/features/layouts/LayoutsPage.tsx`, plus two comment corrections in `layoutEditor/`, a new component test file, one changed shape table and one appended Playwright test |
| Data access | Existing RTK Query hooks only (ADR-0075): `useEditDraftRevisionMutation`, `useGetLayoutQuery` (inside the dialog) |
| Editor | Existing `LayoutEditorDialog`, edit mode, unchanged |
| Concurrency | `If-Match` from the dialog's server re-read (ADR-0043, ADR-0113); no client arithmetic |
| Retry | Default: `PATCH` gets one attempt (ADR-0143) |
| UI primitives | Existing `Button` (ADR-0077); native `disabled` per spec 273 [J1] (ADR-0151) |
| Tests | Vitest + RTL (ADR-0052, ADR-0053 sentence names); Playwright against the Aspire stack (ADR-0103) |

---

## Judgement calls (marked, not buried)

- **[J1] Inline, between Publish and Edit (new draft).** Spec 266 Q4 kept the forward actions inline (Publish, Edit (new draft))
  and moved the ones that retract or destroy (Discard draft, Revert, Archive) behind More actions. Edit draft is a forward,
  non-destructive action, and on `{D}` it is the row's main one. Overlays renders it as a direct button in the same relative
  order. A reviewer who prefers the menu moves one entry; nothing else depends on it.
- **[J2] Native `disabled`.** Spec 273 [J1]'s reasoning applies unchanged. The handler sends nothing, so this control is never the
  one in flight, and focus is never on it when the row disables. It is a copy of `OverlaysPage.tsx:228`.
- **[J3] Dialog copy unchanged** (O3): title `Edit layout`, submit `Save draft`.
- **[J4] Seed from the list row** (R1): it mirrors the shipped branch path and spec 152 US1. Closing the window is O2. Sending
  the row's version instead would close it for this entry alone, but spec 152 FR-012 forbids "reusing the version the page
  held", and `useLayoutChain` states the same rule. Two version rules in one dialog is the worse trade.

## Success criteria

- **SC-001**: Every shape holding a draft offers Edit draft, and no other shape does. This is asserted shape by shape in the
  exhaustive table.
- **SC-002**: From a `{D}` row, one click opens the designer on the draft and one Save persists onto revision 1. This is observed
  end to end, with one `PATCH`, `If-Match` present, and no `POST …/draft`.
- **SC-003**: Every existing LayoutsPage and LayoutEditorDialog test passes **unmodified**, except the shape table's declared
  edit.
