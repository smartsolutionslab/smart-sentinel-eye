# Implementation Plan: A layout draft you can edit

**Spec**: [spec.md](./spec.md) | **Tasks**: [tasks.md](./tasks.md) | **Issue**: #3313 | **Branch**: `fix/3313-layout-edit-draft`

## Summary

Add an **Edit draft** button to the layout row whenever the chain holds a draft. It opens the existing `LayoutEditorDialog` in
edit mode on that draft's revision number, grid and tiles, without branching. Save then runs the dialog's existing edit path: one
`PATCH /layouts/{id}/revisions/{n}` with the chain version the dialog re-reads. The change is about twenty lines in one file. It
mirrors spec 152 US1 on the overlay row, so the twin rows agree again (spec 038 FR-014). No backend, shared-package or
dialog-behaviour change.

## Technical context

| | |
|---|---|
| Language / framework | TypeScript 5, React 19, Redux Toolkit 2.14 / RTK Query (ADR-0074, ADR-0075) |
| App | `apps/management-web` (operator console) |
| Bounded context | LayoutComposition, **UI only**. The service is not touched. |
| Testing | Vitest + RTL (`pnpm --filter management-web test`); Playwright against the Aspire stack (`e2e/layouts.spec.ts`) |
| Performance | Not on any latency path (§IV N/A) |
| Constraints | No `src/**`, no `apps/shared/**`, no `OverlaysPage` change; `LayoutEditorDialog` behaviour unchanged |

## Constitution check

| Principle | Status |
|---|---|
| §II DDD and value objects | N/A. No domain code. |
| §III Bounded-context isolation | Holds. One app talks to one context's API through the gateway. No project reference changes. |
| §IV Latency budget | **N/A.** The change is console only: no kiosk-web or shared render code, no service, no message. A draft reaches no wall until it is published, and publishing is unchanged. |
| §V Spec-driven | This spec. It references spec 038, spec 152, spec 266, spec 273 and ADR-0043, -0113, -0119, -0121, -0143 and -0151. |
| §VII Observability | Unchanged. The `PATCH` is already traced through the gateway. |
| §VIII Trust boundaries | Unchanged. The same endpoint, scope (`sse.layouts.write`) and fab guard. The client adds no new input path; the grid and tiles go through the dialog's existing resolver and the server's existing validation. |
| §Testing | Red for the new action (R1-R7, E1). Characterisation for what must not move (G1-G9, C1). |

**No ADR is needed and none is written** (lane rule). If review concludes that Edit (new draft) should be suppressed while a
draft is open (spec O1), that reverses spec 038 FR-003 and belongs to a human, not to this slice.

## Alignment notes

- **Spec 038 `contracts/row-actions.md`** still lists five actions per row. Spec 152 added a sixth to overlays without amending
  it. This spec adds the same sixth to layouts, which restores the twin rule (FR-014) the overlay change had broken. The
  contract's targets, confirmations and badge rules are all unchanged. The contract file is not edited (spec O5).
- **The precedent is spec 152, not spec 305.** Spec 152 is the change that added Edit draft. On a dialog (which the layout
  designer still is), it opened the editor with no write and saved through the existing `PATCH` with the version re-read
  (FR-001, FR-002, FR-011, FR-012). Spec 305 later moved the overlay editor to a route and, with it, seeded from the route's own
  read. That second step is O2/R1 here and is not taken.

## Messaging

None. `Layout.EditDraft` raises no domain event (`Layout.cs:203-213`), so no integration event and no kiosk effect. A draft is
invisible to walls until `Publish`, which is unchanged.

## Code change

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

## Concurrency (ADR-0043, ADR-0113)

| Layer | What happens on the new path | Where |
|---|---|---|
| Cross-request (`If-Match`) | The dialog reads `GET /layouts/{id}` (`refetchOnMountOrArgChange`, `currentData`). Save sends `ifMatch(currentChain.version)`. The handler refuses `layout.Version != expectedVersion` with `LAYOUT_REVISION_STALE` (409). | `useLayoutChain.ts:37`, `useLayoutEditorForm.ts:76`, `layouts.api.ts:149`, `EditDraftRevisionCommandHandler.cs:88-91` |
| In-transaction (EF token) | Unchanged server-side backstop. | ADR-0113 |
| Not a draft any more | `LAYOUT_REVISION_NOT_DRAFT` (409). The dialog shows the server's detail. | `EditDraftRevisionCommandHandler.cs:101-103` |
| Client arithmetic | None. The row's `chain.version` is **not** passed to the dialog (spec 152 FR-012). | |
| Save before the read | Blocked: `isEdit && (currentChain === undefined \|\| chainFetching \|\| chainFailed)`. | `useSaveGate.ts:76-77` |
| Retry | None: `PATCH` gets one attempt (ADR-0143). | |

**Walk-through, two operators on one draft**: A and B both open Edit draft on v2 at chain version 4. B saves (version 5). A
saves with If-Match 4 and gets 409 `LAYOUT_REVISION_STALE`, with Reload, "Try again" absent, and A's grid kept. **Correct.**

**The residual (spec R1)**: B saves *before A opens the dialog*, while A's list still shows the pre-B tiles. A's dialog reads
version 5, seeds from the stale row, and A's Save is accepted. The shipped Edit (new draft) path has the same window (its seed is
the list's live revision). Spec O2 closes it for both. It is recorded for review, not absorbed.

## Tests

Phase 4a colour: **red** for new behaviour; **characterisation (green)** for everything it must not move. The test-writer writes
all of them first and runs them on the unfixed code. The engineer receives the verbatim output and may not edit them.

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

### Existing e2e impact (checked, none breaks)

| Spec | Interaction with a layout row | Effect of an extra inline `Edit draft` |
|---|---|---|
| `in-flight-focus.spec.ts:508-556` (L1) | `{D}` row; Publish is held in flight; asserts Publish keeps focus and `aria-disabled` | Edit draft goes natively `disabled` during the hold. Focus is on Publish, not on it, so nothing blurs. After the publish the row is `{P}` and Edit draft unmounts. **Unaffected.** |
| `in-flight-focus.spec.ts:558-616` (L3) | `{P}` row; More actions → Revert | No draft, so no Edit draft. **Unaffected.** |
| `kiosk-overlay-tile-view-matches-the-wall.spec.ts:104` | clicks `/edit \(new draft\)/i` on a published wall | The regex does not match "Edit draft". **Unaffected**, even if a leftover draft adds the button. |
| `layouts.spec.ts` (3 tests) | Publish, `/Published/` badge, race refusal | Never clicks an edit control. **Unaffected.** |
| `archive-e2e-layouts.teardown.ts` | More actions → Archive menu items | No inline-button lookup. **Unaffected.** |
| `kiosk-content-security-policy.spec.ts:31`, `kiosk-overlay-tile-view…:85` | `listitem … getByRole('button').click()` | The **kiosk** picker's list, not `LayoutsPage`. **Unaffected.** |

`grep -rn "edit" e2e/layouts.spec.ts` returns nothing, and no e2e locator anywhere matches a bare `/edit/i` on a layout row. The
Revert-style trap (an e2e encoding the old behaviour, as `in-flight-focus.spec.ts` would have for #3322) does not arise: no e2e
asserts that a draft row lacks an edit action.

## Verification (phase 5)

Run the spec's *Independent end-to-end test procedure* twice, one Aspire stack at a time (take the lane's stack lock; `docker ps`
first):

1. **Develop half**: on the tests-only commit (or `origin/develop`), run E1 and quote its red (the `Edit draft` locator timeout).
   By hand, observe claims 3 and 5: a `{D}` row offers Publish and More actions only; Edit (new draft) → Cancel leaves `{P, D}`
   with no route back into the designer.
2. **Fix half**: on the fix commit, run E1 green, then procedure steps 1-9 by hand.
3. From the Aspire dashboard, record the trace of step 8: one `PATCH /layout-composition/layouts/{id}/revisions/1`, with
   `If-Match`, answered 200; no `POST …/draft`.
4. **Conflict, by hand**: two browser contexts open Edit draft on the same draft. The first saves. The second's save is refused
   `LAYOUT_REVISION_STALE`, with Reload, and its grid is kept.

The verification note quotes both halves. **§IV: N/A — console only.** Not covered: residual R1, which is the subject of O2.

## Risks

| Risk | Mitigation |
|---|---|
| R1 stale-seed window | Recorded and scoped (spec). Same as the shipped branch path. Follow-up O2. |
| The shape table edited blind (the `ACTION_LABELS` trap) | The R7 gate is "exactly five rows red". M4 and M7. |
| `refetchOnMountOrArgChange` removed later as "redundant" (its comment said so) | Comment corrected (item 4), C1 pins it, M6 proves C1 discriminates. |
| A test-writer reuses `layoutsPageHarness` and gets a permanently blocked Save | Stated above, with the reason. R4's gate is that `editDraftMock` is **called**, so a blocked Save fails R4 for the wrong reason, visibly. |
| `LayoutsPage.tsx` is already past the 300-line advisory (ADR-0084) | Advisory only; about 20 lines added. Not split here (that would be a refactor mixed into a fix). |
