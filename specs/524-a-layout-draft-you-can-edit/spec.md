# Feature Specification: A layout draft you can edit

**Feature Branch**: `fix/3313-layout-edit-draft` (cut from `origin/develop` at `6f320b46`, nothing stacked)

**Created**: 2026-12-14. **Revised**: 2026-12-14 (revision 2, a phase-6 return); 2026-12-14 (revision 3, the second phase-6
return); 2026-12-14 (revision 4, the third phase-6 return).

**Status**: Revision 4, ready for phase 4 (T034 onwards). No `[NEEDS CLARIFICATION]` markers remain. Judgement calls are marked
**[J1]**-**[J17]**; none of them is a product decision the specs leave open (see *Is anything deciding against this?*).

**Issue**: #3313. **Lane**: autonomous (ADR-0144), `agent:ready`.

**Input**: "management-web: layouts have no 'Edit draft'; a draft can only be published or discarded" (#3313).

**Phase 4a colour**: **red** (behaviour-changing).
- Revision 1: a new row action and a new route into the designer (R1-R7, E1; observed red on `develop`, T003-T005, T008).
- Revision 2: the designer's seed moves from the list row to the dialog's own read, a target that is no longer a draft blocks
  Save, and a not-a-draft refusal gets parity wording (R8-R14, red on `0c125e91`).
- Revision 3: the not-a-draft notice becomes a status region mounted before its text, a blocked Save is described by it, a
  Retry that recovers into it puts focus on it rather than on the blocked Save, and the designer is `aria-busy` while it waits
  for its seed (R15-R19, red on `0bc8624c`). A read without the target revision latching "not a draft" is characterisation
  (C4, green on `0bc8624c`).
- Revision 4: the notice's accessible name becomes its own text (R20, red on `2dbb7782`). Its other changes are comments and
  one cosmetic test edit.
- Everything that must not move is characterisation and stays green **unmodified**, except the edits declared in plan
  §Tests "Declared test edits". Revision 3 declares **none**: its tests are one new file. Revision 4 declares **one**: the
  two `@testing-library/react` imports of that file merged into one line, with no assertion touched.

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
- **Revision 3's accessibility precedents.**
  - **ADR-0166**: dialogs keep `role="alert"` / `role="status"` as "the one feedback convention".
  - **Spec 156**, *What announces it* (#2346): "a live region inserted into the DOM at the same instant as its content is not
    reliably announced", so the region is mounted for the life of the dialog in edit mode and its text changes. The component
    this dialog already uses does exactly that (`ChainRecoveryNotice.tsx:305-312`).
  - **Spec 429** US1 and **spec 471** (`PageHeading.tsx:8-12`): when a read the operator retried succeeds and the Retry control
    unmounts, focus lands on a script-focusable (`tabIndex={-1}`) element that orients the operator, never on `<body>`, and with
    no new Tab stop.
  - **This dialog's own camera notices**: `CameraFilterField.tsx:51-63` describes a control by an always-mounted region with a
    constant id. `useCameraPicker.ts:84` with `GridDesigner.tsx:300` sets `aria-describedby` only while the notice exists.
  - **The overlay twin's wait**: `OverlayDraftForm.tsx:210`, `:247` sets `aria-busy={readOnly || undefined}` around the editor
    while it waits for its seed (spec 305 should-fix 4), pinned by `OverlayDraftFormHost.test.tsx:354-364`.
- **Revision 4's naming rule** comes from the standards, not from a repo decision.
  - WAI-ARIA 1.2 gives `status` the name source "author", so its content does not name it, and an author may name it.
  - Accname 1.2 §2B and §2F name an element reached through `aria-labelledby` from its content. A self-reference is such an
    element, and both engines checked in [J16] compute it that way.
  - The repo's one `aria-labelledby` (`TileViewReadout.tsx:13`) points at a heading. None references itself, so this is the
    first such use ([J16]).

**No new ADR is needed.** Every decision is already made by a spec or ADR listed above. Revision 1 applies spec 152's row action
to the twin row that spec 038 FR-014 says must not diverge. Revision 2 applies spec 305 FR-003's seed rule to the layout
dialog. Revision 3 applies the accessibility precedents above to the notice and the wait revision 2 added. Revision 4 gives the
notice revision 3 made focusable the name ARIA does not give it, by the standard mechanism.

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

## Revision 3: what the second phase 6 found, and what changes

Phase 6 on revision 2 (`/code-review high` CR2-1 to CR2-4 against `8b2ac3eb`; the T024 delta review D1-D7) found no blocker. "The
code closes the lost update on every path traced." The orchestrator decided the dispositions (`_lane/review_3313.md`,
"Dispositions for revision 2 (orchestrator)"); this revision implements them.

| Finding | What it showed | Revision 3 |
|---|---|---|
| **CR2-1 (important) and D4** | "This revision is no longer a draft." is a plain `<p>`, inserted with its text: nothing announces it. A Retry whose read recovers into a revision that left draft runs `onReadRecovered`, which moves focus onto a Save that `notDraft` has blocked (`LayoutEditorDialog.tsx:149`, `:157`). | **Fixed, red first.** The notice is a `role="status"` region mounted from the open, and its text changes (FR-020, R15). A blocked Save is described by it (FR-021, R16). A Retry that recovers into a revision that left draft lands on the notice, not on Save (FR-022, R17). |
| **D5** | The designer is disabled while it waits for its seed, but nothing says it is busy. | **Fixed, red first.** The fieldset is `aria-busy` while a seed can still come (FR-023, R18, R19). |
| **D3** | A read that does not contain the target revision latches "not a draft" for the open. In the narrow race where the first fresh read predates the revision, Save stays blocked although a later read has the draft. That fails safe. | **[J8] kept.** C4 pins the latch (characterisation, green). The race goes into the seed-timing follow-up (O10). |
| **D2 / CR2-2** (pre-existing, made more reachable) | Later reads advance the version under tiles from an older read. After `_STALE` and Reload, a Save replaces the other writer's change with no 409. Revision 2 stated the invariant as if the tiles and the version always came from one read (*Key entities*, SC-004, FR-004, plan *Summary*). | **Docs.** The invariant, SC-004, FR-004 and the plan's summary now say the tiles and the version start from the same read, and that later reads advance the version only. The `useDraftSeed` doc comment says the same (T029). The behaviour is spec 305 FR-003's on both twins, so changing it is a product choice: follow-up **O9**, filed without `agent:ready`. |
| **D7** | Comment drift: `useSaveGate.ts:26-29` says the chain read is "the only thing blocking Save" and carries history; `:79` names `draftReady` but describes its negation; `LayoutsPage.tsx:183-185` is a ragged reflow. | **Docs** (T029). |
| **CR2-3, CR2-4** | `reset(seed)` runs in a passive effect after the fieldset unlocks, so an input made in between is overwritten. E1 checks `#tile-0-camera` before the seed lands. | **Follow-up O10, together with D3's race.** jsdom's `act` flushes passive effects, so no red can be observed here. |
| **D1, D6** | Evidence: M9 run as a partial mutant; mutant lines under the wrong headings. | Resolved by the orchestrator (M9 re-run literally; a Corrections section in `green_3313_rev2.txt`). No change here. |
| **O7** | The shared `ChainRecoveryNotice` announces "The layout was read. Save is available." after a recovered read, even when the read shows the revision left draft. | **Cannot be handled in the dialog** ([J15]). It stays follow-up O7, filed at PR time. |
| **T009's cold-stack failure** | On a fresh worktree, E1 failed at sign-in on its first run on both stacks (Vite's dependency optimizer). Reruns were green. | Follow-up **O11**. |

### Corrections to revision 2's record

- **Two gate commands named paths that do not exist.** T021's "unmodified" check named `apps/management-web/e2e`, and T023's
  frozen-path check named `apps/management-web/e2e/support` and `apps/management-web/playwright.config.ts`. The suite lives at
  the repo root: `e2e/` and `playwright.config.ts`. Those parts of both checks were therefore vacuous.
  - Re-run with the real paths at `0bc8624c`, `git diff 64b0270c..0bc8624c -- e2e playwright.config.ts` and
    `git diff 0c125e91..0bc8624c -- e2e/support playwright.config.ts` are both empty. So the claims hold, although the commands
    as written could not have shown otherwise.
  - Revision 3's gates use the real paths.
- **T009's scratch evidence did not survive the 16:37Z reboot.** `verification.md` *Screenshots* and *How* point at
  `/private/tmp/claude-502/s/913320375710/scratchpad/verify3313/`, which no longer exists: the scripts, the screenshots and
  `r2_after_left_draft.txt` are gone. The quoted outputs in `verification.md` and `_lane/verify_3313.md` are what remains. Any
  revision-3 phase-5 script is written afresh (T032).

---

## Revision 4: what the third phase 6 found, and what changes

The phase-6 delta review of revision 3 (T033, frontend-reviewer, `0bc8624c..213ffd97`) found no blocker. T032 then read
Chromium's accessibility tree and observed its main finding. The orchestrator decided the dispositions (`_lane/review_3313.md`,
"Dispositions → revision 4"); this revision implements them.

| Finding | What it showed | Revision 4 |
|---|---|---|
| **E3-1 (important)** | The notice is focused after a Retry that recovers into "not a draft", but it has no accessible name. `status` takes no name from its content. T032 observed it in Chromium: the focused node is `role: status`, `name: ""`, and its name sources are `aria-labelledby`, `aria-label` and `title`, all absent (`verification.md`, *Revision 3 delta*, (b)). Focus may also cancel the polite announcement, so the last thing said can be O7's false "Save is available." | **Fixed, red first.** The notice names itself (`aria-labelledby` on its own id), so its name is its text, and empty while it is empty (FR-024, R20, [J16]). A focus move onto it then carries the sentence even if the announcement is cut short. |
| **E3-2 (evidence)** | Nothing yet showed that the empty notice stays in the accessibility tree. | **Done in T032**: `ignored: false` and `live: polite` for the empty `sr-only` notice in Chromium. M30's counterfactual (a `hidden` notice drops out) was not observed on the stack. It is now observed at markup level (plan §Code change 17, *Checked before choosing*). |
| **E3-3 (nit)** | `useSaveGate.ts:26-27` says "unless it shows the revision left draft", but the dialog checks the latch, not this read. | **Docs** (D4): "unless a read has shown the revision is no longer a draft". |
| **E3-4 (nit)** | The `useDraftSeed.ts:22-24` doc comment says later reads "move the version only". The hook never moves the version, and later reads can latch `notDraft`. Line 22 is 125 columns wide. | **Docs** (D4), within 120 columns. The wording is deliberately not the disposition's: see [J17]. |
| **E3-5 (nit, low confidence)** | WebKit and Gecko may rebuild the accessibility object when `sr-only` is toggled. Only Chromium was checked. | **Accepted.** Recorded under *Not covered* in T041's verification note, or in the PR if T041 is skipped. [J11]'s bare-`aria-live` alternative is reconsidered only on evidence. |
| **E3-6 (nit)** | On the refusal path the same sentence is announced twice. | **Folded into O7.** |
| **E3-7 (nit)** | `LayoutEditorDialogNotDraft.test.tsx` imports from `@testing-library/react` on two lines. | **A declared test edit**: one import line. No assertion changes. |
| **E3-8 (pre-existing)** | `ChainRecoveryNotice` calls `onReadRecovered` without `RetryBanner`'s `focusIsFree` guard. | **Folded into O7** (`apps/shared`). |
| **T032: O7 is wider than recorded** | "The layout was read. Save is available." is announced while Save is blocked on path (a1) as well: after a refused Save's own re-read, and again after Reload. It is not only on (b). | **O7's record is widened** (*Out of scope*). Still `apps/shared`, still filed at PR time. |

T033 was asked four questions ([J11], [J12], [J13] and plan §Code change 16's reading of `useSaveGate.ts:79`). It raised no
finding against [J11] (E3-5 is accepted), [J13] or `:79`, so that assumption stands. On [J12] it kept the focus target and found
the target unnamed, which is E3-1.

### Corrections to revision 3's record

- **O7 named too few paths.** Revision 3 recorded the false sentence after a Retry's read or an unrequested re-read. T032 also
  heard it after Reload's read, which is a requested one. *Out of scope* O7 and plan §Risks now name all three.
- **Plan §Verification "Revision 3" expected a brief focus on the dialog container** between Retry and the notice (Radix's
  FocusScope). T032 recorded none: focus went from Retry to the notice 0.8 ms apart. The end state is the one specified, so
  nothing changes.
- **T033's record holds a frontend-reviewer delta review only.** T033's role named `/code-review` too, and the review record
  holds no `/code-review` pass for revision 3. That is recorded here, not re-run. Revision 4's own review is a short frontend
  delta review (T042).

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

#### Accessibility: the notice, a blocked Save, and the wait (revision 3)

```gherkin
Scenario: The notice is announced, from a region that was there before the read answered
  Given the designer has just opened from "Edit draft" and its read has not answered
  Then the dialog holds an empty status region for the notice
  When the read answers with revision 2 no longer a draft
  Then that same region says "This revision is no longer a draft."

Scenario: A blocked Save says why
  Given the designer has seeded from draft v2
  Then "Save draft" carries no description
  When a later read shows revision 2 is no longer a draft
  Then "Save draft" is described by "This revision is no longer a draft."

Scenario: A Retry that recovers into a revision that left draft lands on the notice
  Given the dialog's read of the chain was refused, and "Retry" has focus
  When the operator activates "Retry" and the read answers with revision 2 no longer a draft
  Then focus is on the notice, not on "Save draft"
  And the notice is not a Tab stop

Scenario: A Retry that recovers into a draft still lands on Save
  Given the dialog's read of the chain was refused, and "Retry" has focus
  When the operator activates "Retry" and the read answers with draft v2
  Then focus is on "Save draft"

Scenario: The designer says it is busy while it waits for its seed
  Given the designer has just opened from "Edit draft" and its read has not answered
  Then the designer is marked busy and cannot be changed
  When the read answers with draft v2
  Then the designer is not marked busy and can be changed

Scenario: A designer that will never seed is not marked busy
  Given the designer has just opened from "Edit draft" and its read has not answered
  When the read answers with revision 2 no longer a draft
  Then the designer is not marked busy, and still cannot be changed

Scenario: A read without the revision counts as not a draft for the rest of the open
  Given the designer has just opened on revision 2
  When the read answers with a chain that holds no revision 2
  Then the dialog says "This revision is no longer a draft." and "Save draft" is unavailable
  When a later read shows revision 2 as a draft
  Then the notice stays, "Save draft" stays unavailable, and a click sends nothing
```

The fourth scenario is existing behaviour (`LayoutEditorDialogChainRecovery.test.tsx:192`, `:224`), unchanged, and it guards
FR-022 from the other side. The last scenario is existing behaviour too: FR-016's "or is absent" and "stays for that open". C4
pins it ([J8], D3). **Auth**: no change. The notice, the description, the focus move and the busy state are client rendering
only; the existing *Auth* scenarios stand.

#### Accessibility: the notice's name (revision 4)

```gherkin
Scenario: The notice is named by its own sentence, and has no name while it is empty
  Given the designer has just opened from "Edit draft" and its read has not answered
  Then the notice has no accessible name
  When the read answers with revision 2 no longer a draft
  Then the notice's accessible name is "This revision is no longer a draft."
  And "Save draft" is still described by "This revision is no longer a draft.", once
```

Together with the third revision-3 scenario (focus lands on the notice), this is what a screen reader is given on focus: the
sentence, not a bare "status". The last line is existing behaviour (R16, unmodified): the name must not double the description
Save takes from the notice. **Conflict, bad request**: none; revision 4 sends nothing new. **Auth**: no change, as above.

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
  FR-011, FR-012; ADR-0113.) After revision 2 the grid and tiles start from the dialog's first fresh read (FR-013), and so
  does the version. Later reads advance the version only (FR-015). *(Wording amended in revision 3, D2.)*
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
  *(Amended 2026-12-24, #3464: a later read moves the version only while it still holds the draft the designer was seeded
  from. If the stored draft has changed, Save stays refused until the operator chooses Reload, which asks before it discards
  unsaved edits and then re-seeds the designer. This supersedes the residual R1 and the scenario note above.)*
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

#### Revision 3: what a screen reader is told, and where focus goes

- **FR-020**: In edit mode the notice MUST be a `role="status"` region with the id `layout-not-draft-notice`. It is mounted from
  the open, whatever the read says. It is empty until FR-016's "not a draft" latches, and then holds "This revision is no longer
  a draft.". It MUST NOT be inserted together with its text, and it MUST NOT be `role="alert"`. While empty it MUST take no
  layout space and MUST stay in the accessibility tree: `sr-only`, never `hidden` or `display: none`. (ADR-0166; spec 156 and
  #2346; `ChainRecoveryNotice.tsx:305-312`.) ([J11])
- **FR-021**: While the notice holds its text, Save MUST carry `aria-describedby="layout-not-draft-notice"`. Otherwise Save
  MUST carry no `aria-describedby`. (`useCameraPicker.ts:84` with `GridDesigner.tsx:300`.)
- **FR-022**: When a read the operator started with **Retry** succeeds and shows the revision is no longer a draft, focus MUST
  move to the notice, never to Save. The notice MUST be focusable by script only (`tabIndex={-1}`), not a Tab stop. When the
  recovered read leaves the revision a draft, focus moves to Save, as today. Reload and unrequested re-reads move no focus, as
  today (`ChainRecoveryNotice` calls `onReadRecovered` for Retry only). (Spec 429 US1, `PageHeading.tsx:8-12`; spec 156
  FR-005.) ([J12])
- **FR-023**: In edit mode the designer's fieldset MUST carry `aria-busy="true"` exactly while it waits for a seed that can still
  come: no seed yet, and "not a draft" not latched. Otherwise it MUST carry no `aria-busy` attribute. FR-017's `disabled` is
  unchanged: the designer stays unchangeable while it is not a draft and unseeded. (`OverlayDraftForm.tsx:210`, `:247`.)
  ([J13])

FR-016's "or is absent" and "stays for that open" clauses are unchanged. Revision 3 pins them as characterisation: C4, D3.

#### Revision 4: the notice's name

- **FR-024**: In edit mode the notice's accessible name MUST equal its text. Once FR-016 latches "not a draft", the name is
  "This revision is no longer a draft."; while the region is empty, the name is empty. The mechanism is
  `aria-labelledby="layout-not-draft-notice"`, the notice's own id. The sentence MUST stay written once: no `aria-label`
  carrying a copy of it, and never a constant name that would call an empty region "not a draft". FR-020 to FR-023 are
  unchanged: the same role, the same id, `sr-only` while empty, the same description on Save, and the same focus move. (WAI-ARIA
  1.2 `status`, name from author; accname 1.2 §2B, §2F.) ([J16])

### Non-negotiable non-changes

- **FR-009**: No file under `src/` changes. The endpoint, handler, domain method, error catalogue and migration exist and are
  correct (claim 6).
- **FR-010**: `apps/shared/**` does not change. `layouts.api.ts` already exports everything needed; `problemDetail.ts` already
  exports `problemCode`, `isStaleConflict`, `problemDetail` and `CONFLICT_FALLBACK`.
- **FR-011** (amended in revisions 2, 3 and 4): `GridDesigner.tsx` does not change. `LayoutEditorDialog.tsx` and the
  `layoutEditor/` hooks change only as plan §Code change "Revision 2", "Revision 3" and "Revision 4" list: FR-013 to FR-018;
  then FR-020 to FR-023, in `LayoutEditorDialog.tsx` alone, with revision 3's comment-only edits; then FR-024, in
  `LayoutEditorDialog.tsx` alone, with revision 4's comment-only edits. No `RetryEveryMethod()` and no
  `Idempotency-Key` (ADR-0143: one attempt per human Save; ADR-0142 covers creates and rotations, and this is neither).
- **FR-012**: `OverlaysPage`, `OverlayEditPage`, `OverlayDraftForm` and their tests do not change.

### Key entities

No new entity, value object or contract. The UI relies on two invariants the server already enforces: only a **Draft** revision
can be edited in place (`LAYOUT_REVISION_NOT_DRAFT`), and every write names the **chain version** it was built on
(`LAYOUT_REVISION_STALE`). Revision 2 adds one client-side invariant, worded in revision 3 as it actually holds: **the designer's
tiles and the version start from the same read, the dialog's first fresh read. That holds until a later read. Later reads advance
the version only, never the tiles** (FR-015). A save after a later read, such as a Reload after `_STALE`, therefore carries tiles
older than its version. That is spec 305 FR-003's behaviour on both twins, and changing it is O9.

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
| O7 | The shared `ChainRecoveryNotice` announces "The layout was read. Save is available." after a recovered read, whatever else blocks Save. *(Widened in revision 4.)* The recovered read can be a Retry's, an unrequested re-read's (such as a refused Save's own refetch) or Reload's. T032 heard it in Chromium on path (a1), after a refused Save's re-read and after Reload, and on path (b), after Retry (`verification.md`, *Revision 3 delta*). It was already false when no camera is known. From revision 2 it is also false after a read that shows the target is not a draft. After revision 3 a screen reader on these paths hears the notice (status and focus, FR-020, FR-022) **and** this sentence. From revision 4 the focus move itself carries the true sentence (FR-024). Two related findings are folded in: on the refusal path the not-a-draft sentence is announced twice, by the refusal alert and by the notice (E3-6); and the component calls `onReadRecovered` without `RetryBanner`'s `focusIsFree` guard (E3-8). | `apps/shared/src/ui/composites/ChainRecoveryNotice.tsx:200-203`, `:239-242`. **Checked in revision 3: the dialog cannot fix it locally** ([J15]). | Follow-up, `apps/shared`, **filed at PR time**. |
| O8 | (Suspected, not verified) `OverlayEditPage` seeds from the first defined `currentData` (`OverlayEditPage.tsx:107`), with no settled or fresh check. On a warm or in-flight cache entry that is a previous read: the variants R9 and R10 pin here. | FR-012: overlays do not change in this slice. | Candidate follow-up for the twin (spec 038 FR-014 asks the twins to agree). |
| O9 | **The twins' later-read lost update** (CR2-2, D2). After the seed, every later read advances the version and keeps the tiles (FR-015, spec 305 FR-003). After `LAYOUT_REVISION_STALE` and Reload (or the overlay twin's equivalent), Save then replaces the other writer's change with no 409. Two operators can now share one layout draft, so the path is more common than when spec 305 accepted it. | It needs a product choice that the specs have not made. Options include: re-seed on Reload and discard the operator's edits; block Save until the operator has seen the other writer's version; or show both. Spec 038 FR-014 requires one answer for both twins. | **Follow-up issue, filed without `agent:ready`.** |
| O10 | **Seed timing** (CR2-3, CR2-4) and **D3's stale-read race**. `reset(seed)` runs in a passive effect after the commit that unlocks the fieldset (`useLayoutEditorForm.ts:61`), so an input made in between is overwritten. E1 checks `#tile-0-camera` before the seed lands. A first fresh read that predates the target revision latches "not a draft" for the open, which fails safe (C4 pins it). In that race a later read that holds the draft still seeds the designer (`useDraftSeed.ts:46-48`), which then unlocks while Save stays blocked *(found in revision 4, [J17])*. | jsdom's `act` flushes passive effects, so the first cannot be observed red at unit level. The third is the latch C4 characterises; a fix declares an edit to C4. | **One follow-up issue, filed at PR time.** |
| O11 | **E1 fails at sign-in on a cold console.** On a fresh worktree, Vite's dependency optimizer took 3.5 min, logged "optimized dependencies changed. reloading", then "Failed to fetch dynamically imported module …virtual:mf:__mfe_internal__shell__…". E1's first run failed at sign-in on both T009 stacks; the reruns passed (`verification.md`, *Deviations (fix half)*). | The e2e harness or the Vite config (dependency pre-bundling or warm-up), not this slice. | **Follow-up issue, filed at PR time** (no `agent:ready` until someone reproduces it on purpose). |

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
has been told, and that is the designed outcome (spec 305 FR-003, ADR-0113). Revision 3 records whether that design should stay
as a product question for both twins (O9). Revision 2's own wording of the invariant overstated it (*Revision 3*, D2).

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
11. **What a screen reader is given (revision 3).** In Chromium, read the accessibility tree through CDP
    (`Accessibility.getFullAXTree`), because Playwright's own matchers compute names and descriptions themselves.
    - **(a) The read already shows the revision left draft.** A's list is held, as in step 10. B publishes the draft, and A
      clicks **Edit draft**. Expected:
      - a node with role `status` and live `polite` holds "This revision is no longer a draft.";
      - Save's node has that sentence as its description;
      - the designer's group carries no `busy`;
      - the notice is visible.
    - **(b) A Retry that recovers into a revision that left draft.** A's dialog `GET …/layouts/{id}` is answered 503 until
      Retry, and B publishes in between. Expected: after Retry, the focused node is the notice, not Save.
    - **(c) A normal Edit draft open.** Expected: no `busy` on the designer once Save is available, an empty `status` node, and
      no extra gap above the buttons (screenshot).
    - **Revision 4 adds three expectations to the same cases:**
      - in (b), the focused node's name is "This revision is no longer a draft.", with `aria-labelledby` as its source (on
        revision 3 it was `""`, observed);
      - in (c), the empty notice's name is empty and it is still `ignored: false`;
      - in (a) and (b), Save's description is the sentence once, not twice.

**Latency**: none measured and none claimed. Not on the §IV path.

---

## Locked tech choices

| Concern | Choice |
|---|---|
| Where the change lives | `apps/management-web/src/features/layouts/`: `LayoutsPage.tsx` (the row, revision 1; one comment, revision 2), `LayoutEditorDialog.tsx` and `layoutEditor/` (the seed, the gate and the notice, revision 2); `LayoutEditorDialog.tsx` again (the notice's region, Save's description, the focus move and the busy state, revision 3), with comment-only edits in `useDraftSeed.ts`, `useSaveGate.ts` and `LayoutsPage.tsx`; `LayoutEditorDialog.tsx` once more (one attribute, the notice's name, revision 4), with comment-only edits in `useDraftSeed.ts` and `useSaveGate.ts`. Tests beside them; one Playwright test |
| Data access | Existing RTK Query hooks only (ADR-0075): `useEditDraftRevisionMutation`, `useGetLayoutQuery` (inside the dialog), its `currentData` and `requestId` |
| Seed | Once per open, from the first fresh read, in a new `layoutEditor/useDraftSeed.ts` ([J5], [J6]); React's "adjusting state when a prop changes" pattern, as `OverlayEditPage.tsx:100-113` |
| Editor | Existing `LayoutEditorDialog`, edit mode; `GridDesigner` unchanged, wrapped by the dialog in a disabled `fieldset` until the seed ([J7]) |
| Concurrency | `If-Match` from the dialog's server re-read (ADR-0043, ADR-0113); grid and tiles seeded from the first fresh one of those reads, and later reads move the version only (amended in revision 3, D2); no client arithmetic |
| Accessibility (revision 3) | An always-mounted `role="status"` notice (ADR-0166, spec 156); `aria-describedby` on Save while blocked by it; script-only focus on it after a Retry recovery (spec 429); `aria-busy` on the designer while waiting (`OverlayDraftForm.tsx:210`). All in `LayoutEditorDialog.tsx`; no `apps/shared` change |
| Accessibility (revision 4) | The notice names itself, `aria-labelledby` on its own id (WAI-ARIA 1.2, accname 1.2 §2B and §2F), so its name is its text and the sentence is written once. In `LayoutEditorDialog.tsx`; no `apps/shared` change |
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
- **[J11] (revision 3) `role="status"`, not `aria-live` without a role, and not `role="alert"`.** The repo uses both live-region
  forms:
  - `role="status"`: ADR-0166 names it, with `role="alert"`, "the one feedback convention" for dialogs. Spec 156 used it for
    this exact dialog family, and `ChainRecoveryNotice.tsx:310` renders it in this dialog today.
  - A bare `aria-live="polite"`: `CameraFilterField.tsx:61` (in this dialog, from before ADR-0166) and `RetryBanner.tsx:24-26`.
    `RetryBanner` gives its reason: "several pages already query an unscoped `status` and must keep finding exactly one".

  That reason does not apply here. The dialog already holds one `status`, which suites address by test id. No layout suite and
  no e2e queries an unscoped `status` while the edit dialog is open: the three unscoped queries under `features/layouts` render
  `TileView` alone, and `e2e/in-flight-focus.spec.ts:348` is a camera page. So the ADR's form wins.

  `role="alert"` stays rejected, for revision 2's reasons. The notice reports a state, not a failure of the operator's act. The
  dialog's alert belongs to `ChainRecoveryNotice`, and fourteen alert queries in the dialog suites assume one.

  The region is the visible notice itself, not a hidden twin of it. While empty it is `sr-only`, so it does not add a gap to the
  form's `gap-4` column on every edit-mode open; `sr-only` clips it but keeps it in the accessibility tree, as
  `ChainRecoveryNotice`'s region is. A conditional class, as `OverlayDraftForm.tsx:210` does; no `empty:` variant, which has
  no precedent here.
- **[J12] (revision 3) After a Retry recovers into "not a draft", focus goes to the notice.** "Stays put" is not available:
  `ChainRecoveryNotice` unmounts Retry the moment its read succeeds (`chainArmActive` goes false, `:301`). Focus then falls to
  `<body>`, which is spec 429's D1 defect, and Radix's FocusScope moves it to the dialog container
  (`@radix-ui/react-focus-scope` 1.3.1's `MutationObserver`), which orients nobody.
  - **Cancel** was considered and rejected: it puts the operator on an action they did not choose, one keypress from closing the
    dialog.
  - The notice is what spec 429 and spec 471 do for a recovered read: script-only focus on the text that orients the operator,
    with no new Tab stop. Here that text also explains why Save is gone. The next Tab continues in DOM order to whatever follows
    the notice.
  - **Scoped to "not a draft"**: it is the only block this slice adds that cannot clear within the open (FR-016 latches it). The
    other blocks are a re-read in flight and cameras not yet known, and Save becomes available where the operator already is.
    The camera case's wording problem is O7's.
- **[J13] (revision 3) `aria-busy` stops when no seed can come.** The overlay twin never meets this state: its page replaces the
  editor with `NotDraftNotice`. Here the designer stays on screen, disabled. "Busy" would then promise an update that will not
  happen in this open, so `aria-busy` is `seed === undefined && !notDraft` in edit mode, while `disabled` stays
  `seed === undefined`. The attribute is absent, not `"false"`, when not busy (`aria-busy={… || undefined}`, as the twin and
  `Button.tsx:137` do).
- **[J14] (revision 3) The tests are one new self-contained file, and no existing suite is edited.** Every existing suite that
  could host them would need a declared fixture edit:
  - `LayoutEditorDialogChainRecovery.test.tsx` pins every read to a Draft (`EDIT_DRAFTS`, a `const` mapped into every read);
  - the page suite's read can neither fail nor be retried;
  - `LayoutEditorDialogChainRetention.test.tsx` drives real RTK, which buys nothing for rendering that depends only on the
    read's state.

  A new file keeps "unmodified" literal (no declared edits). Precedents: revision 1's `LayoutsPageEditDraft.test.tsx`; spec
  156's `LayoutEditorDialogChainRecovery.test.tsx`. The test handle is the region's id, read with `document.getElementById`, as
  `LayoutEditorDialogCameraFilter.test.tsx:63` reads this dialog's other always-mounted region. One attribute then serves both
  `aria-describedby` and the test.
- **[J15] (revision 3) O7 cannot be fixed in the dialog.**
  - `ChainRecoveryNotice`'s props are `noun`, `readFailed`, `reReading`, `onReRead`, `backendError`, `offerReload` and
    `onReadRecovered` (`:4-19`). None of them controls the announcement, and the sentence is a literal at `:200-203` and
    `:239-242`.
  - The only lever the dialog has is not to mount the component while "not a draft". That would also remove its always-mounted
    `status` region (#2346). It would remove the refusal alert and its Reload, which is FR-018's own path (a `NOT_DRAFT` refusal's
    refetch latches "not a draft"). And it would remove Retry for a read that fails later. That trades one wrong sentence for
    lost controls.
  - Feeding the component a doctored `reReading` to hide the falling edge would desynchronise its per-fetch origin refs
    (`:109-110`).

  So O7 stays in `apps/shared`, which the dispositions do not open. Revision 3 gives the screen reader the true state twice: the
  notice is announced and focused, and Save is described by it.
- **[J16] (revision 4) The notice names itself with `aria-labelledby`.** The reviewer proposed it. It is checked here against
  the alternatives, and for side effects.
  - **Alternatives.**
    - A constant `aria-label` with the sentence names the empty region "not a draft" on every normal open. That is false, and
      M32 pins against it.
    - `aria-label={notDraft ? sentence : undefined}` works, but it writes the sentence a second time, and the two copies can
      drift apart.
    - Moving focus to a different element changes revision 3's [J12] target, and R15 and R17 pin that target. It is a larger
      change for the same result.
    - Dropping `role="status"` for a bare `aria-live` would reverse [J11], and that is the reason against it. (A focused `<p>`
      without a role is usually read by its content, so the name is not what it would lose. ARIA 1.2 also prohibits naming a
      `paragraph`.) *(Corrected after T042, E4-3.)*
    - The self-reference is one attribute and keeps one source for the text. Setting it only while `notDraft` is equivalent,
      because an empty region's name is empty either way. It is set unconditionally, because the condition adds nothing.
  - **Observed before choosing** (plan §Code change 17 quotes the outputs), on the notice's markup with and without the
    attribute:
    - **Chromium 156**, the build the repo's Playwright runs, through CDP. Without the attribute the name is `""`, with the
      same three name sources T032 recorded. With it, the name is the sentence, from `aria-labelledby`. Empty, the name is
      `""` and the node is still `ignored: false`. `live: polite` and `atomic: true` are unchanged. Save's description is the
      sentence once.
    - **`dom-accessibility-api` 0.6.3**, the library jest-dom's matchers use, gives the same names and description. Its source
      handles the self-reference on purpose (`accessible-name-and-description.mjs:417-428`).
  - **Side effects, and what stays unknown.**
    - **The announcement may read the sentence twice.** ARIA 1.2's `aria-atomic` says an atomic region is presented whole,
      "including the author-defined live region label if one exists". `status` is atomic by default, and Chromium reports
      `atomic: true`. A screen reader that applies that clause may announce the label and then the content, which here are
      the same sentence. Revision 3's unnamed region could not do this, so it is new. ARIA scopes the clause to an
      *explicitly* set `aria-atomic`, so a role default may or may not trigger it, depending on the screen reader. Any fix that
      names the region has this property; only a different, non-live focus target would avoid it, and [J12] and R15/R17 pin
      the target. Accepted: a sentence read twice is the kind of double reading plan §Risks already accepts for focus, and it
      is better than focus on an unnamed "status". Not observable in the tree, and no real screen reader is run (T041,
      *Not covered*).
    - **On the Retry path the double readings coincide** (T042, E4-3). In one effect pass the text is inserted, which is
      announced. The notice is focused, which is announced by name and role. And the shared notice queues O7's "The layout
      was read. Save is available." So a screen reader may say the sentence up to three times and then O7's false line.
      Accepted for the same reasons, on a path that is rare. O7's own follow-up is where the last line is fixed.
    - Save's description does not double. A node reached through `aria-describedby` is already in a traversal, so its own
      `aria-labelledby` is not followed again. Observed in both engines above; R16 pins it, unmodified.
    - No test or e2e queries a `status` by name (`grep`: only unscoped `getByRole('status')` in suites that do not render this
      dialog, and camera pages in e2e). The repo has no axe and no `jsx-a11y`, so no rule changes its verdict.
- **[J17] (revision 4) The `useDraftSeed` comment does not use the disposition's wording.** E3-4 asked for "later reads never
  re-seed, they can only latch `notDraft`". That is false in the case C4 exercises. A first fresh read without the revision
  latches `notDraft`, and a later read that holds the draft then **seeds** the designer (`seed ??= target`,
  `useDraftSeed.ts:48`). That is the first seed, not a re-seed. The comment therefore says the seed comes from the first fresh
  read that holds the revision as a draft, that no later read re-seeds it, and that any fresh read can latch `notDraft`. The
  consequence (the designer unlocks while Save stays blocked) belongs to D3's race and is added to O10, not fixed here. The
  same file's `:37` comment also runs past 120 columns (126) and was added on this branch (revision 2), so D4 reflows it
  without changing a word. `LayoutEditorDialog.tsx:200` (122) predates the branch and is left alone.

## Success criteria

- **SC-001**: Every shape holding a draft offers Edit draft, and no other shape does. This is asserted shape by shape in the
  exhaustive table, and the `{P,D}` order by DOM position.
- **SC-002**: From a `{D}` row, one click opens the designer on the draft and one Save persists onto revision 1. This is observed
  end to end, with one `PATCH`, an `If-Match` of the form `"N"`, no `POST …/draft` and no alert.
- **SC-003**: Every existing LayoutsPage and LayoutEditorDialog test passes **unmodified**, except the edits declared in plan
  §Tests "Declared test edits" (revision 1's shape-table edit; revision 2's fixture, wait-mechanism, rename and comment edits).
- **SC-004** (amended in revision 3, D2): The designer's tiles never come from the list, or from a read cached at the open. They
  come from the first fresh read, the same read whose version the dialog then holds. Pinned by R8, R9 and R10, and observed end
  to end by procedure step 10 on the fix, against the same probe losing the edit on `f542d86b`. Revision 2 worded this as "never
  carries tiles from a read older than its version", which a later read falsifies (FR-015, O9).
- **SC-005**: A target that is no longer a draft offers no Save in the dialog, before or after the seed (R11, R12), and a
  not-a-draft refusal offers Reload, never "Try again" (R13).
- **SC-006** (revision 3): The not-a-draft state is given to assistive technology:
  - it is announced from a region mounted before its text (R15);
  - it describes the blocked Save (R16);
  - it receives focus when a Retry recovers into it (R17), while a Retry that recovers into a draft still focuses Save
    (`LayoutEditorDialogChainRecovery.test.tsx:192`, unmodified);
  - the designer is `aria-busy` exactly while a seed can still come (R18, R19);
  - *(revision 4)* it is named by its own text, and unnamed while it is empty (R20), without doubling Save's description (R16).

  Observed in Chromium's accessibility tree by procedure step 11, if the orchestrator takes the phase-5 delta (T032, observed;
  the name was `""`). Revision 4's name is observed by T041 if a stack can be had. Otherwise the markup-level observation in
  plan §Code change 17 stands, and the stack observation is recorded as not covered.
- **SC-007** (revision 3): Revision 3 edits no existing test file. `git diff --name-status 0bc8624c..HEAD` over test and e2e
  files lists exactly one added file. C4 is green before the fix and unmodified after it.
- **SC-008** (revision 4): Revision 4 touches exactly one test file, `LayoutEditorDialogNotDraft.test.tsx`. Its one declared
  edit (the import merge) is observed green on its own before R20 exists. R20 is appended after it, and nothing in the file
  changes after that. `git diff --name-status 2dbb7782..HEAD` over test and e2e files prints exactly one `M` line. The docs
  commit leaves the production bundle byte-identical.
