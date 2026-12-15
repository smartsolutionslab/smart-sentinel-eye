# Implementation Plan: A layout draft you can edit

**Spec**: [spec.md](./spec.md) | **Tasks**: [tasks.md](./tasks.md) | **Issue**: #3313 | **Branch**: `fix/3313-layout-edit-draft`

**Revision 2** (phase-6 return, 2026-12-14). Revision 1 shipped the row action at `f542d86b`; phase 6 found it loses updates
(spec *Revision 2*). Sections marked **(revision 2)** are new or replace revision 1's; the rest stands.

**Revision 3** (second phase-6 return, 2026-12-14). Revision 2 closed the lost update; its phase 6 found no blocker. It found an
unannounced notice, focus moved onto a blocked Save, and no busy state (spec *Revision 3*). Sections marked **Revision 3** are
new; revision 2's stand, except the summary's D2 sentence, amended in place (marked).

**Revision 4** (third phase-6 return, 2026-12-14). Revision 3's delta review found no blocker. It found that the notice focus
lands on has no name, which T032 then observed in Chromium (spec *Revision 4*). Sections marked **Revision 4** are new. Earlier
ones stand, except §Risks' O7 row, which is widened in place (marked).

## Summary

**Revision 1** added an **Edit draft** button to the layout row whenever the chain holds a draft. It opens the existing
`LayoutEditorDialog` in edit mode on that draft's revision number, grid and tiles, without branching. Save runs the dialog's
existing edit path: one `PATCH /layouts/{id}/revisions/{n}` with the chain version the dialog re-reads. It mirrors spec 152 US1
on the overlay row, so the twin rows agree again (spec 038 FR-014).

**Revision 2** closes the lost update revision 1 introduced. The dialog seeds the designer **once per open from its own first
fresh read** of the target revision, so the designer's tiles and the version start from the same read (spec 305 FR-003; worded
in revision 3, D2: revision 2 said "the tiles a save carries", which a later read falsifies). Later reads update the version
only. Save waits for the seed; the designer cannot be changed before it; a target that a fresh read shows is no longer a draft
blocks Save with a notice; a not-a-draft refusal gets overlays' wording and Reload. Plus the phase-6 test and comment fixes. No
backend, `apps/shared`, `GridDesigner` or overlay change.

**Revision 3** tells assistive technology what revision 2 shows on screen. All four changes are in `LayoutEditorDialog.tsx`:
- the not-a-draft notice becomes a `role="status"` region mounted from the open;
- Save is described by it while it blocks Save;
- a Retry that recovers into "not a draft" focuses the notice instead of the blocked Save;
- the designer is `aria-busy` while a seed can still come.

Three files get comment-only corrections (D2, D7). No test file is edited; the tests are one new file.

**Revision 4** names that notice. One attribute in `LayoutEditorDialog.tsx`, `aria-labelledby` on the notice's own id, makes its
accessible name its text, so a focus move onto it carries the sentence. Two comments become accurate (E3-3, E3-4). The
revision-3 test file gets one appended red (R20) and one declared cosmetic edit (E3-7).

## Technical context

| | |
|---|---|
| Language / framework | TypeScript 5, React 19, Redux Toolkit 2.14 / RTK Query (ADR-0074, ADR-0075) |
| App | `apps/management-web` (operator console) |
| Bounded context | LayoutComposition, **UI only**. The service is not touched. |
| Testing | Vitest + RTL (`pnpm --filter management-web test`), with real RTK Query where freshness is the subject (`createApiStore` + a `fetch` stub, as `LayoutEditorDialogChainRetention.test.tsx`); Playwright against the Aspire stack (`e2e/layouts.spec.ts`) |
| Performance | Not on any latency path (§IV N/A) |
| Constraints | No `src/**`, no `apps/shared/**`, no overlay file, no `GridDesigner.tsx`, no `test/layoutsPageHarness.tsx`; dialog changes limited to §Code change "Revision 2", "Revision 3" and "Revision 4". Revision 3: no existing test file and no `e2e/**` file changes. Revision 4: one test file (`LayoutEditorDialogNotDraft.test.tsx`), no `e2e/**` file |

## Constitution check

| Principle | Status |
|---|---|
| §II DDD and value objects | N/A. No domain code. |
| §III Bounded-context isolation | Holds. One app talks to one context's API through the gateway. No project reference changes. |
| §IV Latency budget | **N/A.** The change is console only: no kiosk-web or shared render code, no service, no message. A draft reaches no wall until it is published, and publishing is unchanged. |
| §V Spec-driven | This spec. It references specs 038, 152, 266, 273 and 305, and ADR-0043, -0113, -0119, -0121, -0143, -0150 and -0151. |
| §VII Observability | Unchanged. The `PATCH` and the chain read are already traced through the gateway. |
| §VIII Trust boundaries | Unchanged. The same endpoint, scope (`sse.layouts.write`) and fab guard. The client adds no new input path; the grid and tiles go through the dialog's existing resolver and the server's existing validation. |
| §Testing | Revision 1: red R1-R7, E1; characterisation C1, G1-G9. Revision 2: red R8-R14; characterisation C2, C3 and every fixture-edited suite (observed green on `0c125e91` before the fix). Revision 3: red R15-R19; characterisation C4 (observed green on `0bc8624c` before the fix); no test edits. Revision 4: red R20; one declared cosmetic edit, observed green on its own before R20 exists. Every test edit is declared (§Tests "Declared test edits"). |

**No ADR is needed and none is written** (lane rule). If review concludes that Edit (new draft) should be suppressed while a
draft is open (spec O1), that reverses spec 038 FR-003 and belongs to a human, not to this slice.

## Alignment notes

- **Spec 038 `contracts/row-actions.md`** still lists five actions per row. Spec 152 added a sixth to overlays without amending
  it. This spec adds the same sixth to layouts, which restores the twin rule (FR-014) the overlay change had broken. The
  contract's targets, confirmations and badge rules are all unchanged. The contract file is not edited (spec O5).
- **Spec 152 is the precedent for the row action; spec 305 is the precedent for the seed (revision 2).** Revision 1 took spec 152
  alone and deferred spec 305's seed rule as O2. Phase 6 showed the deferral loses updates, so revision 2 takes it: FR-003 (seed
  once from the read; later reads update the version only), FR-007 / plan step 3 (a non-draft target: notice, no Save), and
  should-fix 4 (no editing before the seed). Two deliberate differences, both because a dialog is not a route:
  - a not-a-draft read **after** the seed also blocks Save (spec [J8]; spec 305 plan step 5 refrained only because its notice
    replaces the editor);
  - a seed needs a **fresh** read, not merely a defined `currentData` (spec [J6]; R9 and R10 are the reasons).
- **Revision 3 follows the repo's accessibility precedents** (spec *Governing decisions*):
  - ADR-0166's `role="status"`, kept mounted as spec 156 requires (#2346);
  - spec 429's script-only focus target after a recovered read;
  - this dialog's own `aria-describedby` pattern for a conditional notice;
  - the overlay twin's `aria-busy` while it waits for its seed.

  One deliberate difference from the twin: `aria-busy` stops once no seed can come (spec [J13]), a state the twin's page never
  reaches.
- **Revision 4 follows the standards, not a repo precedent.** WAI-ARIA 1.2 gives `status` its name from the author, and accname
  1.2 names an element reached through `aria-labelledby` from its content. The repo has no self-referencing `aria-labelledby`
  yet, so this is the first (spec [J16]). The overlay twin has no such gap: its `NotDraftNotice` is a plain paragraph with no
  role and no `tabIndex`, which replaces the editor and is never a focus target (`OverlayEditPage.tsx:234-242`).

## Messaging

None. `Layout.EditDraft` raises no domain event (`Layout.cs:203-213`), so no integration event and no kiosk effect. A draft is
invisible to walls until `Publish`, which is unchanged.

## Code change

### Revision 1 (`72ebd81a` and `0c2f7f6d`, reviewed at `f542d86b`; unchanged by revision 2)

1. **`LayoutsPage.tsx`**: `onEditDraft` beside `onEdit` (`:129-136`), writing nothing; an inline **Edit draft** button between
   Publish and Edit (new draft) (`:259-264`), `disabled={disabled}` ([J2]); the inline-actions comment covers both edits. The
   target is captured in state **at click time**, so a background list refetch never changes it. `onEdit` is not refactored.
2. Not changed: `apps/shared/src/api/layouts.api.ts` (`editDraftRevision` already sends `If-Match`); `onEdit`, the Edit (new
   draft) gate and its comment (FR-006).
3. **`layoutEditTarget.ts`**: comment only.
4. **`useLayoutChain.ts`**: comment only. `refetchOnMountOrArgChange` is load-bearing (C1 pins it).

Detail: Appendix A.

### Revision 2

All in `apps/management-web/src/features/layouts/`. Short *why* comments only; no spec, task or issue numbers in source.

#### 5. `layoutEditor/useDraftSeed.ts` (new): the seed and the not-a-draft verdict

```ts
export function useDraftSeed(
  editTarget: LayoutEditTarget | undefined,
  read: { currentChain: Layout | undefined; chainFetching: boolean; chainFailed: boolean; requestId: string | undefined },
): { seed: LayoutRevision | undefined; notDraft: boolean };
```

Invariants (each has a red test and a mutant, §Tests):

1. **Per open.** State is keyed on `` `${layoutIdentifier}/${revisionNumber}` ``; `editTarget === undefined` is no open. A key
   change resets everything (FR-019). The page always passes through `undefined` between opens.
2. **Settled** = `currentChain !== undefined && !chainFetching && !chainFailed`.
3. **The read at the open does not count.** On the render a key becomes current, record `openedOn = settled ? requestId :
   undefined`. A warm reopen renders the cached read once, settled, before RTK dispatches the forced refetch (`initiate` runs in
   an effect, `@reduxjs/toolkit` 2.14 `dist/query/react/rtk-query-react.modern.mjs:94`, `:217-238`; `requestId` is set when a
   request starts, `dist/query/rtk-query.modern.mjs:1000`). A read in flight at the open is not settled, so `openedOn` stays
   `undefined` and that read counts when it lands (a pending request is never duplicated, `:886`).
4. **Fresh** = `settled && (openedOn === undefined || requestId !== openedOn)`. A test double with no `requestId` is fresh at its
   first settled render, which keeps every mocked suite's meaning.
5. **On a fresh read**, `target = currentChain.revisions.find((r) => r.revisionNumber === editTarget.revisionNumber)`:
   - `target?.state !== 'Draft'` → `notDraft = true`, latched for the open (a revision never returns to Draft; an absent revision
     counts, spec [J8]);
   - otherwise, if there is no seed yet → `seed = target`, latched for the open. Never replaced (FR-015).
6. **Adjusted during render**, with `useState` and a `setState` only when the state differs: React's "adjusting state when a prop
   changes" pattern, as `OverlayEditPage.tsx:100-113`. Not a ref (`react-hooks/refs` forbids reading one in render); not an
   effect (one render would commit the unseeded state, and `react-hooks/set-state-in-effect` would need a suppression, which
   the lane may not add). Pure: no I/O, no `Date.now()`.

One short *why* comment is warranted at `openedOn` (the warm-reopen render), and nothing else.

#### 6. `layoutEditor/useLayoutChain.ts`

- Also return `requestId`, from the same `useGetLayoutQuery` result (it is the query sub-state's own field; `LayoutsPage.tsx:72`
  already reads it from `useListLayoutsQuery`). No other code change.
- **Comment (FR7)**: `:5-9` says the re-read is needed because "the list may simply be behind", which is the premise that let the
  tiles come from the list. Replace with a line or two: this read is both the seed and the `If-Match` version, because tiles from
  anywhere else, under a version from here, overwrite whatever that source had missed (ADR-0113). The `currentData` and
  `refetchOnMountOrArgChange` paragraphs stay.

#### 7. `layoutEditor/useLayoutEditorForm.ts`

- New input `seed: LayoutRevision | undefined`.
- Edit-mode `defaultValues`: grid and tiles from `seed` when defined (`{ rows: seed.gridRows, cols: seed.gridCols }`,
  `seed.tiles`), otherwise from `editTarget`; the name from `editTarget`. Memo dependencies `[editTarget, seed]`.
- The existing reset effect (`:60-62`) then resets the form once per open, when the seed lands, and never on a later read. Correct its
  comment in the same line.
- Submit unchanged: `version: currentChain.version` is the latest read (FR-015).

#### 8. `layoutEditor/useSaveGate.ts`

- New **required** input `draftReady: boolean` (the name is fixed: T016 writes it into `LayoutEditorDialogSubmitGuard.test.tsx`'s
  fixture before the fix).
- `saveBlocked = isLoading || knownCameras.size === 0 || (isEdit && (currentChain === undefined || chainFetching || chainFailed ||
  !draftReady))`. One short comment line for the new term. The long existing comment is not rewritten.

#### 9. `LayoutEditorDialog.tsx`

- Destructure `requestId` from `useLayoutChain`; call `useDraftSeed(editTarget, { currentChain, chainFetching, chainFailed,
  requestId })`.
- Pass `seed` to `useLayoutEditorForm`, and `draftReady: seed !== undefined && !notDraft` to `useSaveGate`.
- **FR-017**: wrap `<GridDesigner …/>` in `<fieldset disabled={isEdit && seed === undefined} className="min-w-0">` (Tailwind's
  preflight already removes the border, margin and padding). `CameraFilterField` and the buttons stay outside it ([J7]).
- **FR-016**: render `{isEdit && notDraft && <p className="text-sm text-fg-muted">This revision is no longer a draft.</p>}` beside
  `ChainRecoveryNotice`. A plain paragraph, as `OverlayEditPage.tsx:235-243`. Not `role="alert"`: the four dialog suites query
  `getByRole('alert')` / `queryByRole('alert')` fourteen times, and the recovery notice owns the dialog's alert.
- **FR-018**, inline (spec [J9]): `const notDraftRefusal = problemCode(error) === 'LAYOUT_REVISION_NOT_DRAFT';` The fallback is
  `CONFLICT_FALLBACK` when `staleConflict`, `'This revision is no longer a draft. Reload to see its current state.'` when
  `notDraftRefusal`, else `'Could not save the layout. Try again.'`; `offerReload={staleConflict || notDraftRefusal}`. Adjust the
  comment at `:64-67` by one line to cover the not-a-draft case.

#### 10. `LayoutsPage.tsx` (comment only, CR6)

Drop `(spec 266 Q4 default)` from the comment at `:183-186`. `onEditDraft` is unchanged: its grid and tiles are now what the
disabled designer shows until the read seeds it.

#### 11. `layoutEditor/layoutEditTarget.ts` (comment only)

The grid and tiles are what the designer shows until the dialog's own read seeds it.

#### Edit (new draft) under revision 2

`onEdit` branches, then sets the target with the branch's revision number and the baseline's grid and tiles. The dialog's read is
cold: the branch's invalidation lands while nobody subscribes, which evicts the entry, and `refetchOnMountOrArgChange` forces a
read regardless. That read holds the new draft, which the server copied verbatim from the baseline (`Layout.cs:175-183`), so the
seed equals what the designer already showed. The operator sees no change; the designer is disabled for one read.

In the harness suites (G1, G2) the mocked read is `chain()`, which holds revision 1 only, so a dialog opened through Edit (new
draft) on revision 2 never seeds: it shows the notice, a disabled designer with the baseline's tiles, and Save unavailable. No
harness test saves, and none reads the notice; G2 counts the pickers, which are still rendered. The harness is not edited.

### Revision 3

Items 12-15 are in `LayoutEditorDialog.tsx` only, in one commit (C3). Item 16 is comment-only, in a later commit (D3). Short
*why* comments only; no spec, task or issue numbers in source.

#### 12. The notice is a status region mounted from the open (FR-020, [J11])

Replace `{isEdit && notDraft && <p className="text-sm text-fg-muted">This revision is no longer a draft.</p>}` with a region that
exists for the whole edit-mode open, in the same place (after the fieldset, before `ChainRecoveryNotice`):

```tsx
const NOT_DRAFT_NOTICE_ID = 'layout-not-draft-notice';
…
{isEdit && (
  <p
    id={NOT_DRAFT_NOTICE_ID}
    ref={notDraftNoticeRef}
    role="status"
    tabIndex={-1}
    className={notDraft ? 'text-sm text-fg-muted focus:outline-none' : 'sr-only'}
  >
    {notDraft && 'This revision is no longer a draft.'}
  </p>
)}
```

- The id is fixed: R15-R17 read it (`document.getElementById`, as `LayoutEditorDialogCameraFilter.test.tsx:63`).
- `isEdit` is constant within an open (the page passes `undefined` between opens, and Radix remounts the content per open), so
  the region is mounted before the read can answer.
- `sr-only` while empty: no extra `gap-4` row on every edit open, and still in the accessibility tree (never `hidden`).
- `focus:outline-none` as `PageHeading.tsx:12`: a script-only focus target, not a control.
- One short *why* comment: the region exists before its text because one inserted with its text is not reliably announced.

#### 13. Save is described by the notice while it blocks Save (FR-021)

`<Button ref={saveRef} … aria-describedby={notDraft ? NOT_DRAFT_NOTICE_ID : undefined}>`. `Button` spreads the rest of its props
onto the element (`Button.tsx:148`), so no primitive changes. It is absent, not empty, otherwise, as
`useCameraPicker.ts:84` does for the tile pickers.

#### 14. A Retry that recovers into "not a draft" focuses the notice (FR-022, [J12])

```tsx
const notDraftNoticeRef = useRef<ComponentRef<'p'>>(null);
…
onReadRecovered={() => (notDraft ? notDraftNoticeRef.current?.focus() : saveRef.current?.focus())}
```

- `ComponentRef<'p'>`, not `HTMLParagraphElement`, for the reason `useSaveGate.ts:30-33` gives (`no-undef`).
- **Why `notDraft` is current inside the callback**: `useDraftSeed` derives `notDraft` during the render in which the read
  settles. `ChainRecoveryNotice`'s effect lists `onReadRecovered` as a dependency and runs after that commit, so the closure it
  calls belongs to that render.
- One short *why* comment, for example `// A Save blocked for good is no place to land; the reason is.`

#### 15. The designer is busy while a seed can still come (FR-023, [J13])

```tsx
const awaitingSeed = isEdit && seed === undefined;
…
<fieldset disabled={awaitingSeed} aria-busy={(awaitingSeed && !notDraft) || undefined} className="min-w-0">
```

`disabled` is unchanged in meaning (FR-017): the designer stays unchangeable while it is not a draft and has no seed.

#### 16. Comment-only corrections (D2, D7), commit D3

All three edits change comments only; no code line changes.

- **`layoutEditor/useDraftSeed.ts:21-24` (D2).** The doc comment says the tiles "match the version Save sends". That is true only
  until a later read. Replace it with two or three lines, keeping the render-phase reason, for example:
  ```ts
  /**
   * Seeds the designer once per open from the dialog's own first fresh read, so its tiles and the version start from one read.
   * Later reads move the version only, never the tiles (ADR-0113). Adjusts state during render, as `OverlayEditPage`: an
   * effect would commit one unseeded render.
   */
  ```
- **`layoutEditor/useSaveGate.ts:26-29` (D7).** "Spec 156 (issue #2372). The chain read is the only thing blocking Save (FR-002,
  …)" is history, and it is false: `isLoading`, the camera term and `draftReady` also block Save. Replace it with one or two
  lines on why `saveRef` exists, for example: `// Retry is clicked in order to Save, so a read Retry recovers hands focus here —
  // unless it shows the revision left draft (the dialog then focuses its notice).`
- **`layoutEditor/useSaveGate.ts:79` (D7).** "`draftReady`: no seed yet, or the read shows the revision is no longer a draft."
  describes the **negation**, and "shows" hides the latch. Replace it with
  ``// `!draftReady`: no seed yet, or a read has shown the revision is no longer a draft.``
  *Assumption, marked*: D7's verbatim text is not in the review record, only its line numbers. This is the drift those lines
  show. If the reviewer meant something else, T033 says so.
- **`LayoutsPage.tsx:183-185` (D7).** Reflow the ragged comment without changing its words:
  ```
  // Discard draft, Revert and Archive move behind one "More actions"
  // trigger per row. Publish, Edit draft and Edit (new draft) stay
  // inline, below.
  ```

### Revision 4

Item 17 is the behaviour, in `LayoutEditorDialog.tsx` only, one commit (C4). Item 18 is comment-only, in a later commit (D4).
Short *why* comments only; no spec, task or issue numbers in source.

#### 17. The notice names itself (FR-024, spec [J16]), commit C4

Add one attribute, with one *why* line, to the notice `<p>` (`LayoutEditorDialog.tsx:156-164`). Nothing else in the element or
the file changes:

```tsx
<p
  id={NOT_DRAFT_NOTICE_ID}
  ref={notDraftNoticeRef}
  role="status"
  // A status is not named by its content, so it names itself: focus on it then carries the sentence.
  aria-labelledby={NOT_DRAFT_NOTICE_ID}
  tabIndex={-1}
  className={notDraft ? 'text-sm text-fg-muted focus:outline-none' : 'sr-only'}
>
```

- A line comment between JSX attributes has a precedent in the same file (`:175`, on `onReadRecovered`). The comment line is
  111 columns at its indentation.
- It is unconditional. Setting it only while `notDraft` is equivalent, because an empty region's name is empty either way
  ([J16]).
- `NOT_DRAFT_NOTICE_ID` is the constant the region's `id` and Save's `aria-describedby` already use. There is no new string.

**Checked before choosing.** Run in the scratchpad on 2026-12-14 against this worktree's installed packages, with
`node_modules` unchanged. The scripts are throwaway and not committed. They use the notice's markup and Save as revision 3
renders them, with and without `aria-labelledby` on the notice. Empty is the `sr-only` state; with text is the latched state,
focused.

*Chromium 156.0.8078.4* (Playwright 1.64.1's build, the one the repo's `chromium` project runs, since it sets no `channel`),
CDP `Accessibility.getFullAXTree`:

```
labelledby=false text=false {"notice":{"ignored":false,"name":"","nameSources":["relatedElement:aria-labelledby=null","attribute:aria-label=null","attribute:title=null"],"live":"polite","atomic":true},"save":{"name":"Save draft","description":null}}
labelledby=false text=true {"notice":{"ignored":false,"name":"","nameSources":["relatedElement:aria-labelledby=null","attribute:aria-label=null","attribute:title=null"],"live":"polite","atomic":true,"focused":true},"save":{"name":"Save draft","description":"This revision is no longer a draft."}}
labelledby=true text=false {"notice":{"ignored":false,"name":"","nameSources":["relatedElement:aria-labelledby=null","attribute:aria-label=null","attribute:title=null"],"live":"polite","atomic":true},"save":{"name":"Save draft","description":null}}
labelledby=true text=true {"notice":{"ignored":false,"name":"This revision is no longer a draft.","nameSources":["relatedElement:aria-labelledby=\"This revision is no longer a draft.\"","attribute:aria-label=null","attribute:title=null"],"live":"polite","atomic":true,"focused":true},"save":{"name":"Save draft","description":"This revision is no longer a draft."}}
```

- The `labelledby=false text=true` line reproduces T032's (b) exactly: the same empty name and the same three name sources.
- The `labelledby=true` lines are the fix. The name is the sentence when latched and `""` when empty. The node is in the tree
  either way, `live` and `atomic` are unchanged, and Save's description is the sentence once.

*M30 at markup level* (`getPartialAXTree`, an empty notice carrying the attribute):

```
sr-only {"ignored":false,"role":"status","ignoredReasons":[]}
hidden {"ignored":true,"role":"none","ignoredReasons":["notRendered"]}
```

This is the counterfactual T032 could not run on its stack: a `hidden` empty notice drops out of the tree, and an `sr-only` one
does not. It shows the markup, not the app.

*`dom-accessibility-api` 0.6.3* in jsdom 31, the library and DOM behind jest-dom's `toHaveAccessibleName` and
`toHaveAccessibleDescription`:

```
labelledby=false text=false { noticeName: '""', saveDescription: '""', saveName: '"Save draft"' }
labelledby=false text=true { noticeName: '""', saveDescription: '"This revision is no longer a draft."', saveName: '"Save draft"' }
labelledby=true text=false { noticeName: '""', saveDescription: '""', saveName: '"Save draft"' }
labelledby=true text=true { noticeName: '"This revision is no longer a draft."', saveDescription: '"This revision is no longer a draft."', saveName: '"Save draft"' }
```

So R20 is red on `2dbb7782` by assertion, receiving `""`, and green after item 17. R16's description assertion is unaffected.

#### 18. Comment-only corrections (E3-3, E3-4), commit D4

Every changed line is a comment line, and no code line moves. Each replacement is given in full, and every line is at most 120
columns (measured).

- **`layoutEditor/useSaveGate.ts:26-27` (E3-3).** "Shows" described one read, but the dialog checks the latch:
  ```ts
    // Retry is clicked in order to Save, so a read Retry recovers hands focus here, unless
    // a read has shown the revision is no longer a draft (the dialog then focuses its notice).
  ```
  Lines 28-31 (the `ComponentRef` reason) are unchanged.
- **`layoutEditor/useDraftSeed.ts:21-25` (E3-4, spec [J17]).** Replace the doc comment with:
  ```ts
  /**
   * Seeds the designer once per open, from the dialog's first fresh read that holds the revision as a draft. No later
   * read re-seeds it, and any fresh read can latch `notDraft`. The version Save sends follows every read, outside this
   * hook (ADR-0113). Adjusts state during render, as `OverlayEditPage`: an effect would commit one unseeded render.
   */
  ```
  The lines measure 116, 117 and 114 columns. The wording differs from the disposition's on purpose ([J17]): "later reads
  can only latch `notDraft`" is false where C4 goes, because there a later read gives the first seed.
- **`layoutEditor/useDraftSeed.ts:37` ([J17]).** Reflow it without changing a word. The line is 126 columns and was added on
  this branch:
  ```ts
    // A warm reopen renders the cached read once, settled, before the forced re-read starts:
    // that read is not the dialog's own.
  ```

**Proof that D4 is comment-only**: the hunk check (every `+`/`-` line is a comment line) and a **bundle hash**. `pnpm --filter
management-web build` runs at C4 and at D4, and each `dist/` is hashed the way revision 3 did it: sha256 over the sorted
per-file sha256 list (`_lane/green_3313_rev3.txt`, "Bundle"). The two must be identical, and so must the per-file listings. If
they differ, build C4 twice: identical C4 builds mean D4 changed the output, which is a stop; unequal C4 builds mean the build
is not deterministic, which is reported, not assumed away.

### What is deliberately not changed

- `GridDesigner.tsx`, `TileSpanFields.tsx`, `tileView/**`: the designer is disabled from outside.
- `apps/shared/**`: `problemCode`, `CONFLICT_FALLBACK`, `ChainRecoveryNotice` and `Dialog` are used as they are (O4, O6, O7).
  Revision 3 checked whether `ChainRecoveryNotice` lets the dialog stop "Save is available." locally. It does not (spec [J15]).
- `test/layoutsPageHarness.tsx` and the five suites that share it.
- Overlays, including `OverlayEditPage`'s seed (O8).

## Concurrency (ADR-0043, ADR-0113)

| Layer | What happens on the edit path (revision 2) | Where |
|---|---|---|
| Seed | The first fresh read of the target revision, once per open. The version at that moment comes from the same read. | `useDraftSeed` (new), `useLayoutEditorForm` |
| Cross-request (`If-Match`) | The dialog reads `GET /layouts/{id}` (`refetchOnMountOrArgChange`, `currentData`). Save sends `ifMatch(currentChain.version)`, the latest read. The handler refuses `layout.Version != expectedVersion` with `LAYOUT_REVISION_STALE` (409). | `useLayoutChain.ts`, `useLayoutEditorForm.ts:76`, `layouts.api.ts:149`, `EditDraftRevisionCommandHandler.cs:88-91` |
| In-transaction (EF token) | Unchanged server-side backstop. | ADR-0113 |
| Not a draft | A fresh read showing it: notice, Save blocked. A refusal (`LAYOUT_REVISION_NOT_DRAFT`, 409): Reload offered, and the refusal's own refetch then shows the notice. | `useDraftSeed`, `LayoutEditorDialog.tsx`; `EditDraftRevisionCommandHandler.cs:101-103` |
| Client arithmetic | None. The row's `chain.version` is **not** passed to the dialog (spec 152 FR-012). | |
| Save before the seed | Blocked: `isEdit && (currentChain === undefined \|\| chainFetching \|\| chainFailed \|\| !draftReady)`. | `useSaveGate.ts` |
| Retry | None: `PATCH` gets one attempt (ADR-0143). | |

**Walk-throughs, two operators on one draft at version 4** (revision 3 adds nothing here; see the note after the table):

| Case | Revision 1 (`f542d86b`) | Revision 2 |
|---|---|---|
| A and B both have the designer open; B saves (version 5); A saves | A sends `If-Match 4` → 409 `_STALE`, Reload, grid kept. **Correct.** | Unchanged. |
| B saves before A clicks Edit draft; A's list still shows the pre-B tiles | A's designer shows the list's tiles; A's read answers version 5; A's save is accepted. **B's edit is lost.** | A's designer is disabled until its read answers version 5, then seeds from it, showing B's tiles. A's save carries them. **Fixed** (R8, procedure step 10). |
| A saves, then re-clicks Edit draft while A's own post-save refetch is in flight | The designer seeds from the list (pre-save); the version comes from the post-save read. **A's own edit is reverted.** | The read in flight at the open seeds when it lands, with A's saved tiles. **Fixed** (R9). |
| A opened and cancelled; B saves; A reopens within 60 s | The list (if behind) seeds; the version is fresh. **B's edit is lost.** | The cached read from A's previous open does not seed; the forced refetch does. **Fixed** (R10). |
| After a `_STALE` refusal A clicks Reload, then Save | Version updated; A's tiles kept; the save reapplies A's change over B's. | Unchanged, by design (spec 305 FR-003; the server's advice "Re-read it and reapply the change"). Revision 3 files whether it should stay that way, for both twins (spec O9). |

Revision 3 changes nothing in this table: it renders the same verdicts differently, and sends nothing new. Neither does
revision 4: it names one element.

## Tests

Phase 4a colour: **red** for new behaviour; **characterisation (green)** for everything it must not move. The test-writer writes
all of them first and runs them on the unfixed code. The engineer receives the verbatim output and may not edit any test.

### Revision 1 (C1 at `cab46d05`; R1-R7 and E1 at `03fb1a72`; fix at `72ebd81a`, comments `0c2f7f6d`)

Fixtures, steps and the trap in R7's table: Appendix B.

| ID | File | Test | Colour |
|---|---|---|---|
| R1 | `LayoutsPageEditDraft.test.tsx` | `Offers Edit draft on a layout whose only revision is an open draft` | red on `develop` |
| R2 | same | `Opens the designer on the draft's grid and tiles, not the live revision's` | red on `develop` |
| R3 | same | renamed in revision 2 (below) | red on `develop` |
| R4 | same | `Saves onto the same draft once, with the version read back from the server, and never branches` | red on `develop` |
| R5 | same | `Edits the newest of two open drafts` | red on `develop` |
| R6 | same | renamed in revision 2 (below) | red on `develop` |
| R7 | `LayoutsPageArchive.test.tsx` | the shape table: `ACTION_LABELS` gains `'Edit draft'`; `{D}`, `{P,D}`, `{A,D}`, `{D,D}`, `{P,D,D}` gain it | five rows red on `develop` |
| E1 | `e2e/layouts.spec.ts` | `operator edits a saved layout draft in place, onto the same revision` | red on `develop` (T008, observed) |
| C1 | `LayoutEditorDialogChainRetention.test.tsx` | `Re-reads the version when reopened on the same layout with nothing invalidated, and keeps Save unavailable until it answers` | characterisation; M6 red |
| G1-G9 | `LayoutsPage.test.tsx`; `LayoutsPageArchive.test.tsx` outside the table; `LayoutsPageOneChain`, `LayoutsPageUnavailable`, `LayoutsPageRefusals`, `LayoutsPageRetryRecovery`, `LayoutsPageFocusRefetch`; the 13 `LayoutEditorDialog*.test.tsx`; `GridDesigner*`, `gridDesignerModel`, `tileView/*`; `features/overlays/**`; `e2e/layouts.spec.ts` (existing three), `e2e/in-flight-focus.spec.ts` L1/L3, `e2e/kiosk-overlay-tile-view-matches-the-wall.spec.ts` | characterisation |

### Revision 2: red (must be observed failing on `0c125e91` by assertion)

`0c125e91` carries revision 1's fix (`f542d86b`) plus documents only. Every fixture these tests rely on is the one commit A1
puts in place (below).

| ID | File | Test (sentence name, ADR-0053) | Fixture and steps | Asserts | Red on `0c125e91` because |
|---|---|---|---|---|---|
| R8 | `LayoutsPageEditDraft.test.tsx` | `Opens the designer on the draft as the dialog reads it, and saves those tiles, when the list is behind` | list `liveWithDraft` at v4 (draft v2: A, B); read: published v1 + draft v2 **B, A** at v7. Click Edit draft, then Save draft | tile pickers hold B then A; `editDraftMock` called once with `{ L, revisionNumber: 2, version: 7, grid: 1×2, tiles: [B@0,0, A@0,1] }` | the designer seeds from the row: the first picker holds A (`toHaveValue`) |
| R9 | `LayoutEditorDialogChainRetention.test.tsx` | `Seeds from the re-read, not the cached chain, when the designer is reopened while its own save is still being read back` | GET #1: v7, draft 1 at 1×1. Open on `targetFor(A)`; wait for Save; choose `1×2`, put the camera in tile 1, Save; PATCH #1 answers. `waitFor` GET #2 (the invalidation's refetch), **held**. Close; reopen on a fresh 1×1 `targetFor(A)` (the list is behind). Save is `aria-disabled="true"`. Resolve GET #2: v8, draft 1 at 1×2 | `waitFor` two tile pickers; Save available; its PATCH carries `If-Match: "8"` and `grid: { rows: 1, cols: 2 }` | the reopen seeds from the 1×1 target: one picker |
| R10 | same | `Seeds from the re-read, not the chain cached at the last open, when the designer is reopened on the same draft` | GET #1: v7, draft 1 at 1×1. Open, wait for Save, close with nothing written and nothing invalidated. Reopen on a 1×1 target; GET #2 (the forced refetch) **held**, then resolved: v8, draft 1 at 1×2 | `waitFor` two tile pickers; PATCH carries `"8"` and grid 1×2 | one picker |
| R11 | `LayoutsPageEditDraft.test.tsx` | `Blocks Save and says so when the dialog's read shows the draft has already left draft` | list `liveWithDraft` at v4; read: published v1 + **archived** v2 at v7. Click Edit draft | "This revision is no longer a draft." is shown; Save draft is `aria-disabled="true"`; a click calls no mutation | no such text (`getByText` cannot find it) |
| R12 | same | `Blocks Save and says so when a later read shows the draft left draft while the designer was open, keeping the operator's edits` | read: published v1 + draft v2 (A, B) at v7. Click Edit draft; put A in tile 1. The read becomes archived v1 + **published** v2 at v8 | the notice is shown; Save `aria-disabled="true"`; tile 1 still holds A; a click calls no mutation | no such text |
| R13 | `LayoutEditorDialogGaps.test.tsx` | `Offers Reload, and does not say Try again, when a save is refused because the revision is no longer a draft` | `editError = { status: 409, data: { title: 'LAYOUT_REVISION_NOT_DRAFT' } }` (no detail); `renderDialog(EDIT_TARGET)` | the alert contains `This revision is no longer a draft. Reload to see its current state.`, a `Reload` button inside it, and no `Try again` | the alert reads `Could not save the layout. Try again.` |
| R14 | `LayoutEditorDialogChainRetention.test.tsx` | `Keeps the designer unchangeable until the dialog's own read of the draft has answered` | open on `targetFor(A)` with GET #1 **held** | every tile picker and the `1×2` radio are `toBeDisabled()`; resolve GET #1 (v7, draft 1 at 1×1); `waitFor` them `toBeEnabled()`, the picker holding the camera | they are enabled at once |

Notes for the test-writer:
- R8, R11, R12 and C2 need the page suite's read to change per test and, for R12 and C2, mid-test. Make the read mock a small
  subscribable state (`useSyncExternalStore`, as `LayoutEditorDialogChainRecovery.test.tsx:37-50`), changed inside `act`.
- R9 and R10 drive the **real** `useGetLayoutQuery`: the windows they pin are RTK behaviour (a pending refetch keeps
  `currentData`; a warm reopen renders the cached read once). A mock would only restate the assumption.
- "Tile pickers" are `getAllByRole('combobox', { name: /camera/i })`, as the file's existing assertions count them; the camera
  filter is not a combobox. `ChainRetention`'s camera mock has one camera; a 1×2 grid holds it twice (E1 does the same).
- Read a PATCH's body in the `fetch` stub (`await request.clone().json()`), and its `If-Match` as the file already does.
- Wait on conditions (`waitFor`, `findBy…`), never on a count of ticks (ADR-0150).

### Revision 2: characterisation (observed green on `0c125e91`, unmodified after)

| ID | File | Test | Asserts | Guards against |
|---|---|---|---|---|
| C2 | `LayoutsPageEditDraft.test.tsx` | `Keeps the operator's edits when the chain is read again after the designer has seeded, and saves them under the newer version` | read v7 (draft v2: A, B); click Edit draft; put A in tile 1; the read becomes v8 (draft v2: B, B); pickers hold A, A; Save sends `{ revisionNumber: 2, version: 8, grid 1×2, tiles [A, A] }` | M8 (re-seed on a later read). Green on `0c125e91` because revision 1 never seeds from any read. |
| C3 | same | `Lays out a live layout with a draft as Publish, Edit draft, Edit (new draft), More actions` | the `{P,D}` row's buttons, by accessible name in DOM order: `['Publish', 'Edit draft', 'Edit (new draft)', 'More actions for Line-1']` | M17. FR4: R7 cannot, because the table sorts. |

### Declared test edits (revision 2)

Made in commit A1 (or A2 for E1), **before** any red test and before the fix, and observed green on `0c125e91`. After that,
every one passes unmodified. A reviewer checks commit A1's diff against this table hunk by hunk. Nothing outside it changes.

| File | Where | Edit | Kind | Why |
|---|---|---|---|---|
| `LayoutsPageEditDraft.test.tsx` | `useGetLayoutQuery` mock; `showing` | The read becomes a subscribable state. `showing(revisions)` sets the list (v4) and the read (v7) to the same revisions; a test may then replace the read. | fixture | The dialog seeds from its read; `layout([], READ_VERSION)` could never seed. |
| same | R4 | Body and assertion unchanged; its read now carries draft v2 (through `showing`). | fixture, **CR2's rewrite** | R4 asserted the list's tiles under the read's version with a read that knew no revision: the defect. It now asserts the read's tiles, which equal the list's. The case where they differ is R8. |
| same | R2, R3, R5 | Bodies unchanged; reads through `showing`. | fixture | R5's read must hold both drafts. |
| same | R3 | Renamed `Opening the designer from Edit draft sends no branch, edit or publish`. | rename (FR7) | The dialog does send its chain read. |
| same | R6 | Renamed `Edit draft is natively disabled, not aria-disabled, while a publish is in flight on the page`. | rename (FR7) | `disabled` is page-wide; the mutation in flight is a publish. |
| `LayoutEditorDialogChainRetention.test.tsx` | `chainOf` | Carries the target's draft (revision 1, Draft, 1×1, `CAMERA_ID`) by default, with an optional grid-and-tiles parameter for R9, R10, R14. Existing call sites unchanged. | fixture | The cross-layout test and C1 save after the read. |
| same | C1 | `await act(async () => { await Promise.resolve(); })` becomes `await waitFor(() => expect(layoutACalls).toBe(2))`. Every assertion unchanged. | wait mechanism (FR6, ADR-0150) | |
| `LayoutEditorDialogGaps.test.tsx` | `useGetLayoutQuery` mock | `currentData` gains `revisions: [revision 2, Draft, 1×1, CAMERA]` (`EDIT_TARGET`'s draft). | fixture | Two edit-mode tests read the chain; without `revisions` the seed's lookup throws. |
| `LayoutEditorDialog.test.tsx` | `useGetLayoutQuery` mock | `data` and `currentData` gain `revisions: [revision 2, Draft, 1×2, A with OVERLAY_X, B]` (the `edit` describe's target). | fixture | Two edit tests save. The mock ignores its argument: the `Conflict copy` target (1×1) then seeds 1×2, and the banner test's `OTHER_TARGET` (revision 4) finds no revision and shows the notice with its 1×1 placeholder. Neither reads the designer beyond what still holds (one picker holding `CAMERA_B`; no `role="alert"` from the notice). |
| `LayoutEditorDialogChainRecovery.test.tsx` | mock factory | The read carries `revisions: [the target's draft]`, mapped in the factory (`state.data && { ...state.data, revisions: [...] }`). `ChainQueryState`, the data literals and the `toStrictEqual` on `chainQueryState.data` stay as they are. | fixture | Retry and Reload tests save after the read. |
| `LayoutEditorDialogSaveGate.test.tsx` | mock factory | Same mapping. | fixture | Its tests save. |
| `LayoutEditorDialogChainAnnouncement.test.tsx` | mock factory | Same mapping. | fixture | No test here saves, but every read must carry `revisions`. |
| `LayoutEditorDialogSubmitGuard.test.tsx` | `open` | Gains `draftReady: true`. Compiles before the fix (a spread property is not excess-checked) and satisfies the new required input after it. | fixture (type) | `useSaveGate`'s new input (§Code change 8). |
| `e2e/layouts.spec.ts` | E1 | The handler pushes the `PATCH` **request object** synchronously; headers are read after the save with `await patches[0]!.allHeaders()`. | wait mechanism (CR4, FR5) | The asynchronous push raced `toHaveLength(1)`. |
| same | E1 | `if-match` truthy → `toMatch(/^"\d+"$/)`. | assertion strengthened (FR5) | |
| same | E1 | `await expect(page.getByRole('alert')).toHaveCount(0)` after the save and after the reload. | assertion added (FR5) | |
| same | E1 | Remove `// The only e2e that sends a layout PATCH: …` (a claim about the suite) and `// The row offers no way back into the designer on develop; …` (history). The `aria-disabled` *why* comment stays. | comment only (CR5, FR5) | CLAUDE.md comment rule. |

**Not edited, checked**: `LayoutEditorDialogChainRead.test.tsx` (its read is `revisions: []`; the dialog shows the notice; the
test counts GETs only); `LayoutEditorDialogCameraFilter`, `…Retention`, `…TileView`, `…Token`, `…TokenIdentity` (create mode:
no seed, no gate, no disabled designer); `test/layoutsPageHarness.tsx` and its five suites (see §Code change, "Edit (new draft)
under revision 2"); R1, R7; everything in G1-G9 not named above.

### Counterfactuals (revision 2)

Applied to commit C one at a time, run against `LayoutsPageEditDraft`, `LayoutsPageArchive`, the 13 `LayoutEditorDialog*`
suites, then reverted with `git checkout -- <file>`. Each must turn **at least** its predicted tests red, by assertion. Record the
**actual** set, extras included. A predicted test that stays green: stop and report; do not strengthen a test after the fact
without saying so in the PR.

| ID | Mutant | Predicted reds |
|---|---|---|
| M1 | `LayoutsPage`: Edit draft calls `onEdit(chain, draft)` (branch, then open) | R3, R4 |
| M2 | `LayoutsPage`, at the call site: `onEditDraft(chain, { ...(live ?? draft), revisionNumber: draft.revisionNumber })` | **none: equivalent by design** ([J10]). A red here means the row's tiles still reach what is saved or seen after the read: report it. |
| M2′ | The same call-site mutant on **`f542d86b`** (throwaway worktree, revision 1's tests) | R2 and R4, by assertion; R5 green. Corrects T007's record (FR2: it ran as a `ReferenceError`). |
| M3 | `LayoutsPage`: target `chain.revisions.find((r) => r.state === 'Draft')` | R5 |
| M4 | `LayoutsPage`: gate `draft !== undefined && live === undefined` | every page test on a `{P,D}` fixture (R2, R3, R4, R8, R11, R12, C2, C3), R7 `{P,D}` and `{P,D,D}` |
| M5 | `LayoutsPage`: `unavailable={disabled}` for Edit draft | R6 |
| M6 | `useLayoutChain`: drop `refetchOnMountOrArgChange` | C1, R10, `LayoutEditorDialogChainRead`'s reopen test |
| M7 | `LayoutsPage`: gate `draft !== undefined \|\| live !== undefined` | R7 `{P}`, `{P,A}` |
| M8 | `useDraftSeed`: seed from every fresh Draft read (no latch) | C2 |
| M9 | `useLayoutEditorForm`: ignore `seed` (grid and tiles from `editTarget` only) | R8, R9, R10 |
| M10 | `useDraftSeed`: `openedOn` always `undefined` | R10 |
| M11 | `useDraftSeed`: drop `settled` from *fresh* | R9, R10 |
| M12 | `useSaveGate`: drop `!draftReady` | R11, R12 |
| M13 | `LayoutEditorDialog`: drop the not-a-draft notice | R11, R12 |
| M14 | `useDraftSeed`: set `notDraft` only while there is no seed | R12 |
| M15 | `LayoutEditorDialog`: drop the fieldset's `disabled` | R14 |
| M16 | `LayoutEditorDialog`: revert FR-018 (`offerReload={staleConflict}`; the old fallback) | R13 |
| M17 | `LayoutsPage`: render Edit draft after Edit (new draft) | C3. R7 stays green: FR4's finding, demonstrated. |

Revision 1's table (T007) stands for M1, M3-M7 as run on `f542d86b`; M4's actual reds there were R2, R3, R4 and R7's two rows,
not R7 alone. Its M2 row is superseded by M2′.

### Revision 3: one new file

**New file** `apps/management-web/src/features/layouts/LayoutEditorDialogNotDraft.test.tsx`, self-contained (spec [J14]). It
imports no harness and edits no other suite. The fixture is built from these sources:

- **`layouts.api`**: `useGetLayoutQuery` is a `useSyncExternalStore` over
  `readState: { data: Layout | undefined; isError: boolean; isFetching: boolean }`, as
  `LayoutEditorDialogChainRecovery.test.tsx:37-73`.
  - It returns `{ data, currentData: data, isLoading: false, isError, isFetching, refetch: refetchMock }`, with **no
    `requestId`**, so every settled read is fresh (spec [J6]'s test-double rule).
  - `refetchMock` sets `{ ...readState, isError: false, isFetching: true }` and returns `Promise.resolve()`, as ChainRecovery's
    `beginReRead`.
  - `useEditDraftRevisionMutation` returns `[editDraftMock, { isLoading: false, error: undefined, reset: vi.fn() }]`, and
    `useCreateLayoutDraftMutation` the same shape.
- **`cameras.api`**: `useListAllCameraChoicesQuery` returns cameras A and B with `complete: true` (ChainRecovery `:92-120`).
  The camera term then never blocks Save, so it cannot confound R16 or R17.
- **`overlays.api`**: `useListOverlaysQuery` returns `{ data: { chains: [], published: [] }, isLoading: false }`.
- **`EDIT_TARGET`**: layout L, revision 2, `Rolling Mill`, 1×2 [A, B].
- **Reads**, as full `Layout` objects:
  - `draftRead(v)`: published v1 (1×1, A) and draft v2 (1×2, A, B);
  - `leftDraftRead(v)`: archived v1 and published v2 (1×2, A, B);
  - `withoutRevision(v)`: published v1 only.
- **`beforeEach`**: the read is in flight (`{ data: undefined, isError: false, isFetching: true }`), and the mocks are cleared.
- **Render**: `<Provider store={store}><LayoutEditorDialog open onOpenChange={() => {}} editTarget={EDIT_TARGET} /></Provider>`.
- **Handles**:
  - `notice = () => document.getElementById('layout-not-draft-notice')`, as `LayoutEditorDialogCameraFilter.test.tsx:63`;
  - `save = () => screen.getByRole('button', { name: /^save draft$/i })`;
  - `gridChoice = () => screen.getByRole('radio', { name: '1×2' })`, as R14.
- Read changes go inside `act`. Waits are on conditions (`waitFor`, `findBy…`, ADR-0150), never on a tick count.

#### Revision 3: characterisation (observed green on `0bc8624c`, unmodified after)

Written, run and committed (A3) **before** any red. It uses only queries that exist on `0bc8624c`: no id handle.

| ID | Test (sentence name, ADR-0053) | Steps and asserts | Green on `0bc8624c` because | Guards against |
|---|---|---|---|---|
| C4 | `Counts a read without the revision as no longer a draft, and keeps Save blocked when a later read shows it as a draft` | `withoutRevision(7)` → `findByText('This revision is no longer a draft.')`; Save `aria-disabled="true"`; a click calls no `editDraftMock`. Then `draftRead(8)` → the text is still shown; Save still `aria-disabled="true"`; a click still calls nothing | `useDraftSeed.ts:44` latches `notDraft` for an absent target, and `draftReady` is `seed !== undefined && !notDraft` | M28, M29. D3: the latch fails safe, and O10 may change it deliberately, declaring the edit |

#### Revision 3: red (must be observed failing on `0bc8624c` by assertion)

Appended to the same file in commit B3, after A3.

| ID | Test (sentence name, ADR-0053) | Steps | Asserts | Red on `0bc8624c` because |
|---|---|---|---|---|
| R15 | `Announces that the revision is no longer a draft from a status region that was there before the read answered` | Render with the read in flight; capture `region = notice()`. Then `leftDraftRead(7)` | `region` is not null, has `role="status"` and is `toBeEmptyDOMElement()`. After the read: `waitFor` `notice()` `toHaveTextContent('This revision is no longer a draft.')`, and `notice()` **`toBe(region)`**: the same node, so the text was inserted into a mounted region | `region` is null (`expect(region).not.toBeNull()`) |
| R16 | `Describes Save by the notice while the revision is no longer a draft, and not while it is a draft` | `draftRead(7)`; `waitFor` Save `aria-disabled="false"`. Then `leftDraftRead(8)`; `waitFor` Save `aria-disabled="true"` | While a draft: Save `not.toHaveAttribute('aria-describedby')`. After: `toHaveAttribute('aria-describedby', 'layout-not-draft-notice')` and `toHaveAccessibleDescription('This revision is no longer a draft.')` | Save has no `aria-describedby` after the second read |
| R17 | `Moves focus to the notice, not to the blocked Save, when a read the operator retried shows the revision is no longer a draft` | Start from a refused read (`{ data: undefined, isError: true, isFetching: false }`, set before render). Click **Retry**; it keeps focus. Then `{ data: leftDraftRead(7), isError: false, isFetching: false }` | In this order: Save `not.toHaveFocus()`; `notice()` `toHaveFocus()`; `notice()` `toHaveAttribute('tabindex', '-1')` | Save has focus: `onReadRecovered` focuses it (`LayoutEditorDialog.tsx:157`). The first assertion fails, naming Save |
| R18 | `Marks the designer busy until the dialog's own read of the draft has seeded it` | Render with the read in flight. Then `draftRead(7)` | Before: `gridChoice().closest('[aria-busy="true"]')` not null, and `gridChoice()` `toBeDisabled()`. After: `waitFor` `gridChoice()` `toBeEnabled()`; `gridChoice().closest('[aria-busy]')` is null (the twin's assertions, `OverlayDraftFormHost.test.tsx:354-364`) | No ancestor carries `aria-busy`, so the first assertion fails |
| R19 | `Stops marking the designer busy when the read shows the revision is no longer a draft, and keeps it unchangeable` | Render with the read in flight. Then `leftDraftRead(7)` | Before: `closest('[aria-busy="true"]')` not null. After: `findByText('This revision is no longer a draft.')`; `closest('[aria-busy]')` is null; `gridChoice()` still `toBeDisabled()` | As R18, at the first assertion |

R18 and R19 fail at the same first assertion, but they differ after it. M26 separates them.

### Declared test edits (revision 3)

**None.** No existing test file and no `e2e/**` file changes. Checked against every suite that renders the edit dialog:
- R11 and R12 find the text with `findByText`, which still matches the region's text node.
- R13 reads the alert, and the region is not an alert.
- No layout suite queries an unscoped `status` while the edit dialog is open (spec [J11]).
- No layout suite asserts on Save's description, or on `aria-busy`.
- Every focus assertion on a Retry recovery (`LayoutEditorDialogChainRecovery.test.tsx:224`,
  `LayoutEditorDialogSaveGate.test.tsx:349`, `LayoutEditorDialogChainAnnouncement.test.tsx:276`, `:316`, `:328`) reads a Draft,
  or concerns Retry itself.
- `LayoutEditorDialog.test.tsx`'s banner test and `LayoutEditorDialogChainRead.test.tsx` reach "not a draft" but assert neither
  focus nor the notice.

The gate is literal: `git diff --name-status 0bc8624c..HEAD -- '*.test.ts' '*.test.tsx' e2e` prints exactly
`A	apps/management-web/src/features/layouts/LayoutEditorDialogNotDraft.test.tsx`. After commit B3, the file is not touched again
within revision 3. Revision 4 adds one declared edit and R20 to it (§Tests "Revision 4").

### Counterfactuals (revision 3)

Each mutant is applied to commit D3, one at a time, and run against `src/features/layouts` (36 files):
`pnpm --filter management-web exec vitest run src/features/layouts`. Revert each with `git checkout -- <file>`. Every predicted
test must go red **by assertion**. Record the **actual** red set, extras included.

| ID | Mutant (file) | Predicted reds |
|---|---|---|
| M18 | `LayoutEditorDialog`: render the region only while `notDraft` (`{isEdit && notDraft && <p id=… role="status">…}`), the #2346 mistake | R15 |
| M19 | `LayoutEditorDialog`: drop `role="status"` from the region | R15 |
| M20 | `LayoutEditorDialog`: drop Save's `aria-describedby` | R16 |
| M21 | `LayoutEditorDialog`: Save's `aria-describedby` always `'layout-not-draft-notice'` | R16, at the "while a draft" assertion |
| M22 | `LayoutEditorDialog`: `onReadRecovered={() => saveRef.current?.focus()}` (revision 2's callback) | R17 |
| M23 | `LayoutEditorDialog`: `onReadRecovered` always focuses the notice | `LayoutEditorDialogChainRecovery.test.tsx` `Retry keeps focus while the re-read is in flight, and hands it to Save when it succeeds` (at `:224`), and the `LayoutEditorDialogSaveGate.test.tsx` test whose Retry recovery asserts Save's focus (at `:349`). Both are unmodified, and they guard FR-022's other half. ChainAnnouncement's focus assertions concern Retry, not a recovery, and stay green |
| M24 | `LayoutEditorDialog`: drop the region's `tabIndex={-1}` | R17 (`focus()` on a non-focusable `<p>` moves nothing) |
| M25 | `LayoutEditorDialog`: drop the fieldset's `aria-busy` | R18, R19 |
| M26 | `LayoutEditorDialog`: `aria-busy={awaitingSeed \|\| undefined}` (no `!notDraft`) | R19 |
| M27 | `LayoutEditorDialog`: `aria-busy={isEdit \|\| undefined}` (never cleared) | R18, R19 |
| M28 | `useDraftSeed`: un-latch: `notDraft = target?.state !== 'Draft'` on every fresh read | C4 (its second half) |
| M29 | `useDraftSeed`: an absent revision is not "not a draft" (`target !== undefined && target.state !== 'Draft'`) | C4 (its first half) |
| M30 | `LayoutEditorDialog`: `'hidden'` instead of `'sr-only'` while empty | **None, equivalent at unit level by construction**: jsdom applies no stylesheet. This is FR-020's half that only Chromium can show (procedure step 11c, T032). Run it and record that nothing goes red. If something does, report it. |

M28 and M29 are also run in T026 against `0bc8624c` (C4 must already discriminate before any red exists, as T002 did with M6 for
C1). In T030 they are re-run on D3.

### Revision 4: one declared edit, then one red, in the revision-3 file

Both go into `LayoutEditorDialogNotDraft.test.tsx`; no other test or e2e file changes. Its fixture, handles and `readSettles`
are reused as they are.

#### Declared test edit (revision 4), commit A4

| File | Edit | Why it is not an assertion change |
|---|---|---|
| `LayoutEditorDialogNotDraft.test.tsx:1-2` | `import { act, cleanup, render, screen } from '@testing-library/react';` and `import { waitFor } from '@testing-library/react';` become `import { act, cleanup, render, screen, waitFor } from '@testing-library/react';` (E3-7) | The same five bindings from the same module, in one statement. `git diff 2dbb7782..<A4>` is exactly that hunk, and the file's six tests are green on it, unmodified, before R20 exists |

#### Revision 4: red (must be observed failing on `2dbb7782` by assertion), commit B4

Appended as the file's last `it`, after A4.

| ID | Test (sentence name, ADR-0053) | Steps | Asserts, in this order | Red on `2dbb7782` because |
|---|---|---|---|---|
| R20 | `Names the notice by its own sentence once the revision is no longer a draft, and leaves it unnamed while it is empty` | `renderDialog()` with the read in flight. Then `readSettles(leftDraftRead(7))`; `waitFor` `notice()` `toHaveTextContent('This revision is no longer a draft.')` | Before the read: `notice()` `not.toHaveAccessibleName()`. After the text has arrived, outside the `waitFor`: `notice()` **`toHaveAccessibleName('This revision is no longer a draft.')`** | `status` takes no name from content and the notice has no naming attribute, so `dom-accessibility-api` computes `""` (the probe above). The last assertion fails, receiving an empty name. The first is green on `2dbb7782`; it exists for M32 |

- R17 pins that focus lands on this node, and R20 pins the node's name. Together they are the name of the focused node that E3-1
  is about. R20 does not drive the Retry path, because the name does not depend on how the text got there.
- The name assertion stays outside the `waitFor` so that its red is one assertion failure, not a timeout (ADR-0150: the wait is
  on the text, which is the condition).

Expected count: the file goes from 6 tests to 7, the layout suites (`src/features/layouts`) from 36 files and 235 tests to 36
and 236, and management-web from 107 files and 797 tests to 107 and 798.

#### Counterfactuals (revision 4)

Each mutant is applied to commit D4, one at a time, and run against `src/features/layouts` (36 files, 236 tests) with
`pnpm --filter management-web exec vitest run src/features/layouts`. Revert each with `git checkout -- <file>`. Record the
**actual** red set, extras included.

| ID | Mutant (`LayoutEditorDialog.tsx`) | Predicted reds |
|---|---|---|
| M31 | Remove `aria-labelledby={NOT_DRAFT_NOTICE_ID}` from the notice (the gate's required mutant) | R20, at `toHaveAccessibleName('This revision is no longer a draft.')`, receiving `""` |
| M32 | Replace it with a constant `aria-label="This revision is no longer a draft."` (a name the empty region would carry too) | R20, at its first assertion, `not.toHaveAccessibleName()`. R16 stays green: `dom-accessibility-api` reads a described element from its content |

M31 is the revision-3 code, so the red under M31 must match R20's red on B4 word for word apart from line numbers.

### Existing e2e impact (checked, none breaks)

| Spec | Interaction | Effect of revision 1 and 2 |
|---|---|---|
| `in-flight-focus.spec.ts:508-556` (L1) | `{D}` row; Publish held in flight; Publish keeps focus and `aria-disabled` | Edit draft goes natively `disabled` during the hold; focus is on Publish. After the publish the row is `{P}`. **Unaffected.** |
| `in-flight-focus.spec.ts:558-616` (L3) | `{P}` row; More actions → Revert | No draft, no Edit draft. **Unaffected.** |
| `kiosk-overlay-tile-view-matches-the-wall.spec.ts:104` | Edit (new draft), then **Open tile view** inside the designer | The designer is disabled until its read answers; Playwright's actionability check waits for the button to be enabled. **Unaffected.** |
| `layouts.spec.ts` (3 tests) | Publish, `/Published/` badge, race refusal | Never opens an edit. **Unaffected.** |
| `layouts.spec.ts` E1 | Edit draft, radio, pickers, Save | Click and `selectOption` wait for enabled. Step 1's checked-option text is the same before and after the seed. |
| `archive-e2e-layouts.teardown.ts` | More actions → Archive | **Unaffected.** |

## Verification (phase 5)

T008 (the develop half) is done and recorded in [verification.md](./verification.md). T009 (the fix half) runs two stacks, one
at a time, under the lane's stack lock. The **before** stack is a throwaway worktree at commit B: its `apps/` and `src/` equal
`f542d86b`'s apart from test files, so it is revision 1's code with revision 2's tests. The **after** stack is commit C.

0. On the before stack: E1 green (its revision-2 edits are characterisation), and step 4's probe.
1. On C: E1 green, and the whole of `e2e/layouts.spec.ts`.
2. Spec procedure steps 1-9 by hand; step 8's trace from the dashboard (one `PATCH …/revisions/1`, `If-Match` `"N"`, 200; no
   `POST …/draft`).
3. Two contexts editing one open draft: the second save is refused `LAYOUT_REVISION_STALE` with Reload and keeps its grid. Then
   Reload and Save: the reapply is accepted (the designed outcome; recorded, not a finding).
4. **Spec procedure step 10, the lost-update probe, on C and on the before stack (`f542d86b`'s code).** A's list is held at its pre-B view by
   replaying A's own list response for later list GETs (`page.route` on the list URL only; the dialog's `GET …/layouts/{id}`
   passes through), and the probe asserts A's row still reads the pre-B summary before A clicks Edit draft. On C, A's designer
   shows B's grid and the layout keeps it. On `f542d86b`, A's designer shows the stale grid and B's edit is lost, with no 409.

The verification note quotes both halves and both probe runs. **§IV: N/A — console only.**

### Revision 3: a phase-5 delta, after stack only (T032), recommended

**Why the unit tests are not enough.**
- jsdom has no accessibility tree and applies no stylesheet. R15-R19 pin the DOM contract: the region exists before its text,
  the role, the `aria-describedby`, `document.activeElement` and `aria-busy`.
- They cannot show FR-020's `sr-only` half: M30 is equivalent at unit level by construction.
- They cannot show what Chromium exposes.
- They cannot show the order of the focus move in a real browser. There Radix's FocusScope `MutationObserver` runs as a microtask
  after Retry unmounts, *before* React's passive effect, and briefly focuses the dialog container. Under RTL's `act` the effect
  is flushed first. The end state should be the same, the notice; only a browser shows that it is.

**What to run.**
- **One stack**, at D3, booted from a throwaway worktree. T030's mutants run in the branch worktree at the same time, and Vite
  would serve them. Take the lane's stack lock. No before stack: the reds are pinned at unit level, and T009 recorded the before
  behaviour of the left-draft paths.
- **Warm the console first.** Load management-web once and wait out Vite's first dependency optimisation. This is the cold-start
  failure T009 hit on both stacks (spec O11).
- **One throwaway script**, `zz-verify3313-a11y.spec.ts`, written afresh: T009's scripts were lost in the reboot. Run it with
  `--project=chromium --no-deps`. It covers spec procedure step 11 (a)-(c), reading the tree through
  `page.context().newCDPSession(page)` and `Accessibility.getFullAXTree`, and logs:
  - the `status` node's name or text and its `live` property;
  - Save's `description`;
  - the designer group's `busy`;
  - the focused node after Retry.
- (a) and (b) reuse T009's mechanisms: a list-URL `page.route` replay for A's held list, and B publishing from a second
  context. (b) adds a `page.route` on A's `GET …/layouts/{id}` that answers 503 until A clicks Retry.
- Screenshots: (a) the visible notice; (c) a normal open, with no gap above the buttons.
- Then E1 once (the edit path with the region mounted), and stop the stack.

**Cost.** About four minutes to boot and two to run, plus the lock wait (T009 waited 24 min). **Worth it**: it is the only
observation of the change a screen-reader user gets, and the only evidence for FR-020's `sr-only` half. If the orchestrator
declines it, the PR says `Phase 5 delta: skipped — <reason>`, and SC-006's "observed in Chromium" is recorded as not covered.

### Revision 4: a phase-5 delta (T041), recommended, with a fallback when no stack can be had

**Needed? Yes, a small one.** E3-1 was *observed* in the app in Chromium (T032 (b): `name: ""`), and R20 proves the fix only
under `dom-accessibility-api`. The markup probe in §Code change 17 shows that Chromium names this markup. It does not show that
the app renders it, focuses it and names it in one run. A rerun of T032's probe at D4 shows all three, and costs one probe run
on a stack.

**What to run.**
- **The same throwaway-worktree method as T032.** One stack at D4, booted from `.claude/worktrees/3313-after4` (detached at D4),
  under the lane's stack lock, with the console warmed first. Remove the worktree afterwards.
- **T032's probe, reused.** `zz-verify3313-a11y.spec.ts` still exists in
  `/private/tmp/claude-502/s/913320375710/scratchpad/verify3313r3/scripts/`, but the scratchpad does not survive a reboot. If it
  is gone, write it afresh from verification.md's *How*. Add two soft expects, and change nothing else:
  - in (b), the focused notice's `name.value` is `This revision is no longer a draft.`, with its `name.sources` logged;
  - in (c), the empty notice's `name.value` is `''`.

  Every other expectation stays as T032 wrote it: (a1), (a2) and (b) already assert that Save's description is exactly the
  sentence, which catches a doubled description. Never commit the probe.
- **No E1, and no before stack.** Revision 4 changes one attribute. The probe exercises the edit path itself. T032 recorded the
  before state, `name: ""`.

**If no stack can be had.** Stack time is unreliable on this machine: another project's test fixture (Yumney's
`AspireFixture.CleanupStaleContainersAsync`) runs `docker rm -f` on every `usvc-dev` container whenever one of its runs starts
(ledger, 19:19Z; T032 lost two boots to it). Make **two boot attempts at most**, and never keep retrying while holding the lock.
If neither produces a probe run:
- record `Phase 5 delta (revision 4): not covered — <reason>` in verification.md and the PR;
- quote §Code change 17's markup observation and R20 as what stands.

That evidence is weaker: the markup was written by hand from the source, not rendered by the app. Say so rather than present it
as the app's tree.

**§IV: N/A — console only.**

## Risks

| Risk | Mitigation |
|---|---|
| The freshness rule leans on two RTK 2.14 behaviours (a request id per request; the forced refetch dispatched in an effect) | R9 and R10 drive real RTK, and M10/M11 prove they discriminate. An upgrade that changes either turns them red instead of reopening the window. |
| Fixture edits blur "unmodified" | Every edit is in the declared table; commit A1 carries them alone and is observed green on `0c125e91` before any red or fix; T023 checks its diff against the table. |
| The harness's Edit (new draft) dialogs now show the not-a-draft notice (the mock never holds the branched revision) | Recorded (§Code change). No harness assertion reads it; editing the shared harness would touch five guard suites. |
| `ChainRecoveryNotice` announces "Save is available" after a read that shows the target is not a draft | Pre-existing shared wording, already false when no camera is known. O7. |
| The overlay twin may keep the windows R9 and R10 close here | O8, suspected and recorded; overlays are out of scope (FR-012). |
| `LayoutsPage.tsx` is past the 300-line advisory; `LayoutEditorDialog.tsx` grows by about 20 lines | Advisory only (ADR-0084). Not split here. |
| The shape table edited blind (revision 1's `ACTION_LABELS` trap) | R7's gate was "exactly five rows red" (T004, met). M4 and M7. |
| (Revision 3) Focusing a `role="status"` region can make some screen readers read its sentence twice: once as the announcement and once on focus | Accepted. Spec 429's recovered heading has the same shape alongside its own "Loaded." announcement; twice is better than silence, or than landing on a blocked Save. The Retry path is rare (a refused read, then a revision that left draft meanwhile). |
| (Revision 3) The `sr-only` swap is invisible to jsdom (M30) | T032 reads Chromium's tree and takes a screenshot of a normal open. |
| (Revision 3; *widened in revision 4*) `ChainRecoveryNotice` still says "Save is available." while "not a draft" blocks Save. That happens on a Retry recovery (path (b)) and, as T032 observed, on path (a1): after a refused Save's own re-read and after Reload | O7, filed at PR time, with E3-6 and E3-8 folded in. The notice is announced and focused, and Save's description states the truth ([J15]). From revision 4 the focus move itself carries the sentence (FR-024) |
| (Revision 4) A screen reader may speak the notice's name as well as its content when the region announces, reading the sentence twice. ARIA 1.2's `aria-atomic` presents an atomic region "including the author-defined live region label if one exists", and `status` is atomic by default | Accepted, as the focus double reading above is (spec [J16]). Any fix that names the region has this property; only a different, non-live focus target would avoid it, and [J12] pins the target. Not observable in the tree; no real screen reader is run (T041, *Not covered*). On the Retry path the two double readings coincide with O7's queued line, so the sentence may be said up to three times and then O7's false line (T042, E4-3) |
| (Revision 4) The self-reference is the repo's first, and a later edit could drop `role="status"` and leave a name on a `paragraph`, which ARIA prohibits | R15 goes red if the role is dropped (M19), and R20 goes red if the name is (M31). A comment on the attribute says why it is there |
| (Revision 4) Only Chromium is observed; WebKit and Gecko may treat the `sr-only` toggle differently (E3-5) | Accepted in phase 6. Recorded as not covered |
| (Revision 3) D7's `:79` correction rests on reading the line, not on the reviewer's verbatim text | Marked as an assumption in §Code change 16; T033's delta review confirms it. |

---

## Appendix A: revision 1's code change, as executed in T006

Kept verbatim from revision 1 so T002-T007 stay resolvable. Superseded where §Code change "Revision 2" says so (item 4's comment is
rewritten by item 6).

### 1. `apps/management-web/src/features/layouts/LayoutsPage.tsx` (the behaviour)

**(a)** A handler beside `onEdit` (`:117-127`). It writes nothing, so it is synchronous:

```tsx
const onEditDraft = (chain: Layout, draft: LayoutRevision) =>
  setEditTarget({
    layoutIdentifier: chain.layoutIdentifier,
    revisionNumber: draft.revisionNumber,
    name: chain.name,
    grid: { rows: draft.gridRows, cols: draft.gridCols },
    tiles: draft.tiles,
  });
```

`onEdit` is **not** refactored to share this. Both literals map a revision to a seed, but merging them changes the shape of a
path whose behaviour this slice must leave alone. A reviewer who wants one mapper can have it in a follow-up, under the same
characterisation tests.

**(b)** An inline button between Publish (`:234-249`) and Edit (new draft) (`:250-270`):

```tsx
{draft !== undefined && (
  <Button variant="secondary" disabled={disabled} onClick={() => onEditDraft(chain, draft)}>
    Edit draft
  </Button>
)}
```

- `draft` is `chainView`'s **newest** Draft (`:171`), the same one Publish and Discard draft target (FR-003).
- `disabled`, not `unavailable` ([J2], spec 273 [J1], `OverlaysPage.tsx:228`). One short *why* comment is allowed, for example
  `// Native: it sends nothing, so it is never the control in flight (ADR-0151).` It is needed because its neighbours do the
  opposite.

**(c)** The comment at `:174-177` says "Publish and Edit (new draft) stay inline". Correct it to cover both edits, and drop its
spec number while the line is being touched (CLAUDE.md comment rule).

**Invariant, by construction**: the target is captured in state **at click time**, not derived from `chains` on each render.
The list refetches on focus (`:73-75`) and after every layout mutation. A target derived from the list would re-seed the open
designer from a background refetch and wipe the operator's edits. Storing it in state is what `onEdit` already does. Keep it.

### 2. What is deliberately not changed

- `LayoutEditorDialog.tsx`, `useLayoutEditorForm.ts`, `useSaveGate.ts`, `GridDesigner.tsx`: the edit mode already does
  everything FR-002 and FR-004 require. It hides the Name field, seeds from `editTarget`, re-seeds when the target changes
  (`useLayoutEditorForm.ts:59-62`), PATCHes with `currentChain.version` (`:72-76`), and keeps Save unavailable until the version
  is read (`useSaveGate.ts:76-77`).
- `apps/shared/src/api/layouts.api.ts`: `editDraftRevision` already sends `If-Match` (`:145-156`).
- `onEdit`, the Edit (new draft) gate (`:256`) and its comment (`:250-255`): FR-006.

### 3. `apps/management-web/src/features/layouts/layoutEditor/layoutEditTarget.ts` (comment only)

Its doc comment says "The page branches a new draft off the Published chain first". With Edit draft that is false for one of the
two callers. Replace it with a short statement of the contract: the draft the dialog saves onto, and the grid and tiles it opens
with. No type change.

### 4. `apps/management-web/src/features/layouts/layoutEditor/useLayoutChain.ts` (comment only)

Two sentences become false:

- "The page branches a new draft before opening this dialog…". The re-read is still right, but now for two reasons: a branch is a
  write, and the list may be behind.
- **"kept even though the only path into this dialog already re-fetches without it"**. Edit draft is a path that writes nothing,
  so nothing invalidates the chain before the dialog opens. A reopen on the same layout within the 60 s `keepUnusedDataFor`
  window now re-reads **only because of** `refetchOnMountOrArgChange`. The option goes from belt-and-braces to load-bearing. The
  comment must say so in a line or two, and C1 (below) pins it.

No code change in either file.


## Appendix B: revision 1's test design, as executed in T002-T005 and T007

Kept verbatim from revision 1. R3 and R6 are renamed, and R2-R5's read fixture is replaced, by §Tests "Declared test edits".
The counterfactual table's M2 row is superseded by M2'; M4's actual reds were R2, R3, R4 and R7's two rows.

### Red: new behaviour (must be observed failing on the unfixed code, by assertion)

**New file** `apps/management-web/src/features/layouts/LayoutsPageEditDraft.test.tsx`. It is self-contained and does **not**
import `test/layoutsPageHarness.tsx`. That harness mocks `useListCamerasQuery` but not `useListAllCameraChoicesQuery`, so the
dialog it opens never knows a camera and Save stays blocked (`useSaveGate.ts:77`, `knownCameras.size === 0`). Changing the
harness would change the environment of six guard suites. Build the mocks from these sources:

- `layouts.api`: copy the harness's mock (`layoutsPageHarness.tsx:34-61`). Change `useGetLayoutQuery` so it returns a chain for
  the same `layoutIdentifier` at **version 7** (`currentData` and `data`). The list fixture uses **version 4**, so the two
  versions differ.
- `cameras.api`: `useListAllCameraChoicesQuery` returns the fixture's cameras (as `LayoutEditorDialog.test.tsx:91-97`), plus the
  harness's `useListCamerasQuery`.
- `overlays.api`: `useListOverlaysQuery` returns an empty published list (as `LayoutEditorDialogChainRetention.test.tsx:84-94`).
- A mutable `mutationState.publish`, as in the harness, for R6.

Fixtures: layout `L`; cameras `LIVE`, `A`, `B` (GUID strings); `liveWithDraft` = published v1 (1×1, `LIVE`) + draft v2 (1×2, `A`
at (0,0), `B` at (0,1)), list version 4.

| ID | Test (sentence name, ADR-0053) | Fixture | Asserts | Red on develop because |
|---|---|---|---|---|
| R1 | `Offers Edit draft on a layout whose only revision is an open draft` | `{D}` | `getByRole('button', { name: /^edit draft$/i })` | no such button |
| R2 | `Opens the designer on the draft's grid and tiles, not the live revision's` | `liveWithDraft` | after the click: one `dialog`; title `Edit layout`; no `/^name$/i` field; exactly two `combobox` named `/camera/i`, with values `A` and `B` | no such button |
| R3 | `Sends no request when Edit draft opens the designer` | `liveWithDraft` | after the click: `branchMock`, `editDraftMock`, `publishMock` not called | no such button |
| R4 | `Saves onto the same draft once, with the version read back from the server, and never branches` | `liveWithDraft` | click Edit draft, then `/^save draft$/i`; `waitFor` `editDraftMock` called **exactly once** with `{ layoutIdentifier: L, revisionNumber: 2, version: 7, grid: { rows: 1, cols: 2 }, tiles: [A@0,0 1×1 null, B@0,1 1×1 null] }`; `branchMock` not called | no such button |
| R5 | `Edits the newest of two open drafts` | draft v1 (1×1, `A`) + draft v2 (1×2, `A`,`B`) | Save sends `revisionNumber: 2`, `grid {1,2}` | no such button |
| R6 | `Edit draft carries native disabled, not aria-disabled, while another mutation on the row is in flight` | `{D}`, `mutationState.publish = { isLoading: true }` | `toBeDisabled()`; not `aria-disabled="true"` | no such button |

**Changed file** `LayoutsPageArchive.test.tsx`, the shape table (`:325-345`, `:385`). This is a declared, behaviour-changing
edit, the same edit spec 152 T005 made on the overlay twin (`OverlaysPageChainActions.test.tsx:229-246`):

| ID | Edit | Red on develop |
|---|---|---|
| R7 | `ACTION_LABELS` gains `'Edit draft'`. The expectations for `{D}`, `{P,D}`, `{A,D}`, `{D,D}` and `{P,D,D}` gain `'Edit draft'`. `{P}`, `{A}` and `{P,A}` are **not** edited. | the five draft-holding rows; the other three stay green |

**The trap**: the table filters offered labels through `ACTION_LABELS.includes(label)` (`:363`, `:373`). Adding `'Edit draft'` to
the expectations alone fails for the wrong reason. Adding it to `ACTION_LABELS` alone makes the new button invisible to the
assertion, and the table passes on both develop and the fix. Both edits are required, and the gate is that **exactly** the five
draft-holding rows are observed red.

**Playwright**, appended to `e2e/layouts.spec.ts`:

| ID | Test | Red on develop because |
|---|---|---|
| E1 | `operator edits a saved layout draft in place, onto the same revision` | `row.getByRole('button', { name: /^edit draft$/i })` never resolves |

Steps: `signInAsOperator`; `registerCameraViaList` (an unserved `rtsp://10.0.5.9x/stream`); Layouts → New layout, name `E2E
Layout Edit ${Date.now()}`, `#tile-0-camera` = the camera, Save as draft, heading visible. The row shows `v1 · Draft` and `1 tile,
1×1`. Record requests with `page.on('request')`, keeping `PATCH …/layouts/{id}/revisions/{n}` and `POST …/layouts/{id}/draft`.
Then:

1. Click **Edit draft**. The `dialog` is visible, `#layout-name` has count 0, and `#tile-0-camera`'s checked option reads the
   camera's name.
2. Choose radio `1×2`. Select the camera in `#tile-0-camera` and `#tile-1-camera`.
3. Wait for Save draft to reach `aria-disabled="false"`, then click it. The dialog closes.
4. The row shows `2 tiles, 1×2` and `v1 · Draft`.
5. Exactly one recorded `PATCH`, to `…/revisions/1`, whose `allHeaders()` include `if-match`. Zero recorded `POST …/draft`.
6. `page.reload()`. The row still shows `2 tiles, 1×2`.

Use `test.setTimeout(FIRST_WRITE_TEST_TIMEOUT_MS)` and `FIRST_WRITE_TIMEOUT_MS`, as the file's other write tests do. The layout is
left as a draft. `archive-e2e-layouts.teardown.ts` leaves draft-only chains alone by design (`:30`, `:80`), so no teardown change
is needed.

**Why an e2e is warranted**:

- It is the issue's literal scenario.
- **No Playwright test exercises the layout `PATCH` today.** `save draft` appears only in overlay specs. Component tests mock every
  hook.
- Spec 152 set the precedent (T007, `e2e/overlays.spec.ts:253`).

### Characterisation: observed green before the change, unmodified after

| ID | File | Pins | Why it matters here |
|---|---|---|---|
| G1 | `LayoutsPage.test.tsx` (all) | Edit (new draft) branches with the chain version and opens `Edit layout` (`:149`); Publish fires (`:76`); summaries | FR-006, FR-007 |
| G2 | `LayoutsPageArchive.test.tsx`, **everything except the shape table** | archive confirmation; recovering an archived chain by branching (`:187`, `:200`); `{P,A}` seeds from the PUBLISHED revision (`:238`) | FR-006 (spec 037/038 seed rule) |
| G3 | `LayoutsPageOneChain.test.tsx` (all) | `{P,D}`: Publish and Edit (new draft) inline, Discard draft/Revert/Archive in the menu (`:75`, `:90`); Archive targets live and Discard targets the draft (`:133`) | FR-007, FR-008 (Edit draft is added inline; nothing moves) |
| G4 | `LayoutsPageUnavailable.test.tsx` (all) | L1/L2/L3 `aria-disabled` plus guards | FR-005 must not leak `disabled` onto its neighbours |
| G5 | `LayoutsPageRefusals`, `LayoutsPageRetryRecovery`, `LayoutsPageFocusRefetch` | fault notice, revocation fallback, focus refetch | untouched surroundings |
| G6 | All 13 `LayoutEditorDialog*.test.tsx`, especially `LayoutEditorDialog.test.tsx` `Pre-loads the branched draft grid + tiles and PATCHes on save` and `LayoutEditorDialogChainRecovery.test.tsx` | the edit-mode save, version, stale and Reload behaviour the new entry reuses | FR-004, FR-011 |
| G7 | `GridDesigner*.test.tsx`, `gridDesignerModel.test.ts`, `tileView/*.test.ts(x)` | the designer | FR-011 |
| G8 | `features/overlays/**/*.test.tsx` | the twin | FR-012 |
| G9 | `e2e/layouts.spec.ts` (existing three tests), `e2e/in-flight-focus.spec.ts` L1/L3, `e2e/kiosk-overlay-tile-view-matches-the-wall.spec.ts` | the existing e2e paths | see *Existing e2e impact* |

**One new characterisation test**, appended to `LayoutEditorDialogChainRetention.test.tsx`. That file drives the real
`useGetLayoutQuery`; its existing tests are not edited.

| ID | Test | Green on develop, red when |
|---|---|---|
| C1 | `Re-reads the version when reopened on the same layout with nothing invalidated, and keeps Save unavailable until it answers` | the first GET of `LAYOUT_A` answers v7. Open on `targetFor(LAYOUT_A)`, wait for v7. Close (`open={false}`, `editTarget={undefined}`), **with no `invalidateTags`**. Reopen on the same target; the second GET is held. Assert: a second GET was sent; Save draft is `aria-disabled="true"`; a click sends no `PATCH` with `If-Match: "7"`. Resolve with v8. Save becomes available, and a click sends `If-Match: "8"`. **Red if `refetchOnMountOrArgChange` is removed** (M6): no second GET, and the click PATCHes `"7"`. |

This is the reopen path Edit draft creates, and the only mechanism behind it (plan §Code change, item 4). The existing `Reads the
CURRENT version … after branchDraftRevision has invalidated it` says in its own comment that it is reached "because the
invalidated entry was evicted, not because of `refetchOnMountOrArgChange`". So nothing pins the option today.

### Counterfactuals (applied to the fixed code, one at a time, then reverted)

| ID | Mutant | Must turn red |
|---|---|---|
| M1 | Edit draft calls `onEdit(chain, draft)` (branch, then open) | R3, R4 |
| M2 | seed from `live ?? draft` (revision number still the draft's) | R2, R4 |
| M3 | target `chain.revisions.find((r) => r.state === 'Draft')` instead of `chainView`'s `draft` | R5 |
| M4 | gate `draft !== undefined && live === undefined` (hide it beside Edit (new draft)) | R7 `{P,D}`, `{P,D,D}` |
| M5 | `unavailable={disabled}` instead of `disabled={disabled}` | R6 |
| M6 | drop `refetchOnMountOrArgChange` from `useLayoutChain.ts:37` | C1 |
| M7 | gate `draft !== undefined \|\| live !== undefined` | R7 `{P}`, `{P,A}` |

A mutant that turns nothing red means its guard is too weak: stop and report it. Do not strengthen the test after the fact
without saying so in the PR.

