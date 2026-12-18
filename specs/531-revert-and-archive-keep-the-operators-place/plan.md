# Implementation Plan: Overlays: a confirmed Revert or Archive keeps the operator's place

**Spec**: [spec.md](./spec.md) | **Issue**: #3471 | **Branch**: `fix/3471-overlay-focus-after-action` (from `773982fb`)

## Summary

`OverlaysPage` remembers which row's Revert or Archive was confirmed. A no-deps effect waits until the list no longer shows that
row with a live revision. It then forgets the row and, if focus is free, focuses the row's name, or the page heading if the row
has gone.

The mechanism is `OverlayLayerList`'s removed-row focus (`OverlayLayerList.tsx:43-51`): a `Map` of row elements kept by ref
callbacks, a pending value set in the handler, and a no-deps effect. The free-focus rule is `RetryBanner`'s
(`RetryBanner.tsx:48-51`), extended to a confirmation that is closing.

One production file changes, and one test file is added. Nothing in `apps/shared` changes, so ADR-0109 contention is nil.

## Technical context

- **Where**: `apps/management-web/src/features/overlays/OverlaysPage.tsx`.
- **Reused, unchanged**:
  - `useHeadingFocus` (`features/useHeadingFocus.ts`) and its `focusHeading`;
  - `chainView` (`features/chainView.ts`);
  - `ArchiveConfirmation` and `useConfirmTarget`;
  - `ConfirmDialog` (`apps/shared/src/ui/primitives/ConfirmDialog.tsx`).
- **Timing facts the design rests on** (`773982fb`):
  - `ConfirmDialog` captures the pre-open element in a layout effect (`:57-62`) and focuses it again in `onCloseAutoFocus`
    (`:83-86`).
  - Radix's `FocusScope` fires that in a `setTimeout(0)` after unmount (`@radix-ui/react-focus-scope` 1.3.1,
    `dist/index.mjs:109-116`). In a browser the unmount waits for the 160 ms exit animation (`tokens.css:291`). In jsdom it is
    immediate.
  - RTK Query invalidates `OverlayList` on `fulfilled` **and** on `rejectedWithValue` (`rtk-query.modern.mjs:1938`). So a refused
    request re-reads the list too.
  - jsdom 31, like a browser, sends `document.activeElement` to `<body>` when the focused node, or an ancestor of it, is removed
    (`Node-impl.js:521-528`). `focus()` on a detached node does nothing (`helpers/focusing.js:27`).
- **Tests**: Vitest, Testing Library and user-event in jsdom, through `src/test/overlaysPageHarness.tsx` (unchanged). Playwright
  in phase 5 only.

## Constitution and ADR check

| Gate | Status |
|---|---|
| §II, §III (DDD, bounded contexts) | N/A. No domain, application or contract code changes. |
| §IV latency budget | N/A (spec, *Latency budget*). |
| §V spec-driven | This spec. Every task cites its IDs. |
| §VIII trust boundaries | Unchanged. Focus is not a boundary. |
| §Testing, two colours | **Red**: FR1-FR3. **Guard** (green before and after): FG1. **Characterisation**: every existing test, unmodified. |
| ADR-0150 | Condition waits only. No fixed-count settle. The 10 s bound in `setup.ts` is not tuned. |
| ADR-0151 | The in-flight window is untouched. The effect acts only after the row has lost the button. |
| ADR-0036 | One production file. No refactor folded in: there is no hook extraction for one caller (F1). |
| ADR-0109 | No `apps/shared`, harness or e2e change. |
| ADR-0144 | No ADR, no constitution change, no suppression. |

## Bounded context, layers and messaging

- **Bounded context**: OverlayDesigner. **It does not change.** The change sits in the console's UI layer only.
- **Entities and value objects**: none. The invariant relied on is already enforced: at most one revision is Published, and
  Revert and Archive both end it (`Revision.Revert`; `Overlay.ArchiveRevision`).
- **Messaging**: unchanged. A confirmed Revert or Archive still raises `OverlayRevisionArchivedDomainEvent`, which becomes
  `OverlayRevisionArchivedV1`.
- **Boundary rules**: no cross-context reference and no `Shared.Contracts` change.

## Design

### `OverlaysPage.tsx`

All line numbers are at `773982fb`.

1. **Imports** (`:25`): `import { type ComponentRef, useEffect, useRef, useState } from 'react';`.
2. **After `visible`** (`:109`), add the remembered row, the row-name map and the effect:

   ```tsx
   const rowNames = useRef(new Map<string, ComponentRef<'h2'>>());
   const [focusAfterAction, setFocusAfterAction] = useState<{ overlayIdentifier: string } | null>(null);
   const settledFocus = useRef<{ overlayIdentifier: string } | null>(null);
   useEffect(() => {
     if (focusAfterAction === null || settledFocus.current === focusAfterAction) return;
     const { overlayIdentifier } = focusAfterAction;
     const row = visible.find((chain) => chain.overlayIdentifier === overlayIdentifier);
     if (row !== undefined && chainView(row.revisions).live !== undefined) return;
     settledFocus.current = focusAfterAction;
     if (!focusIsFree()) return;
     const rowName = rowNames.current.get(overlayIdentifier);
     if (rowName === undefined) focusHeading();
     else rowName.focus();
   });
   ```

   - At most one short *why* comment, with no spec or issue number. A suitable why: Revert and Archive take the live revision,
     and with it the button that held focus.
   - A fresh object on every confirm is what lets a second Revert of the same row act again (`settledFocus` compares identity).
3. **The row's name** (`:178`):

   ```tsx
   <h2
     ref={(element) => {
       if (element === null) rowNames.current.delete(chain.overlayIdentifier);
       else rowNames.current.set(chain.overlayIdentifier, element);
     }}
     tabIndex={-1}
     className="text-lg font-medium focus:outline-none"
   >
     {chain.name}
   </h2>
   ```

   This is the same ref-callback shape as `OverlayLayerList.tsx:93-96` and `ShellLayout.tsx:73-79`. `focus:outline-none` is
   [J1].
4. **The Archive confirmation's `onConfirm`** (`:337`) and **the Revert confirmation's `onConfirm`** (`:398`): add, as the first
   statement inside the `confirm(...)` callback:

   ```tsx
   setFocusAfterAction({ overlayIdentifier: target.overlayIdentifier });
   ```

   Nothing else in either callback changes. **The Discard draft confirmation is not touched** (F1).
5. **Beside `containsRevisionIn`** (`:416`), add:

   ```tsx
   function focusIsFree(): boolean {
     const active = document.activeElement;
     return (
       active === null || active === document.body || active.closest('[role="alertdialog"][data-state="closed"]') !== null
     );
   }
   ```

   This needs one *why* comment, because the third clause is invisible otherwise: a confirmation that is still closing holds
   focus, and when it unmounts it returns focus to a button that may already be gone.

### Two shapes the lint refuses (measured, not guessed)

A throwaway copy of the page, deleted, was linted while planning:

| Shape | Result |
|---|---|
| The remembered row as a **ref**, written inside the callback passed to `revertFor.confirm(...)` | `react-hooks/refs`: *"Cannot access refs during render … Passing a ref to a function may read its value during render"*, once for each of the two callbacks |
| `useRef(new Map<string, HTMLHeadingElement>())` | `no-undef`: *"'HTMLHeadingElement' is not defined"*. This eslint config declares `HTMLElement` but not `HTMLHeadingElement`. |
| The design above (state set in the callback; refs written only in the effect and in ref callbacks; `ComponentRef<'h2'>`) | `eslint`, `tsc` and `prettier --check`: clean |

So the remembered row is **state**, and only its *settled* marker is a ref. A suppression is not an option (ADR-0144).

### Overlap with #3472

#3472 (the error notice, queued after this slice) will touch:
- `OverlaysPage.tsx:106` (`mutationError`);
- probably the mutation call sites, if it resets the other mutations' errors when one starts;
- `LayoutsPage.tsx:108` and `layoutsPageHarness.tsx`.

| | This slice | #3472 |
|---|---|---|
| `OverlaysPage.tsx` hunks | imports; after `:109`; `:178`; one line in each of the Archive and Revert `onConfirm` callbacks; after `:416` | `:106`; maybe the same two `onConfirm` callbacks, and the Publish and branch call sites |
| Behaviour | acts only once the row has **lost** its live revision, which means success | the notice's content after a **failure** |
| `LayoutsPage.tsx`, layouts harness | untouched | changed |

- **Textual overlap**: possible in the two `onConfirm` callbacks and in the import line. This slice lands first, and #3472
  rebases.
- **Semantic overlap**: none.
  - A refused Revert or Archive keeps its button and focus exactly as today.
  - If #3472 later moves focus to the notice, focus on the notice is "not free" here, so the two cannot fight.

## Tests

**Colour key**:
- **red**: observed failing on `773982fb` unfixed, and green after the fix;
- **guard**: green before and after, unmodified;
- **char**: an existing test, unmodified, that keeps its colour.

### New: `apps/management-web/src/features/overlays/OverlaysPageFocusAfterAction.test.tsx`

**Harness rules.**
- **Imports.** Import `../../test/overlaysPageHarness` **first** (its `vi.mock` must load before the page). Use its
  `listOverlaysMock`, `revertMock`, `archiveMock`, `mutationState`, `chain`, `response` and `renderPage`. **The harness is not
  edited.**
- **A list the test can replace.** A module-level `{ chains, listeners }`, read through `useSyncExternalStore` in a module-level
  `function useListedOverlays()`. It returns `{ data: response(chains), isLoading: false, isFetching: false, error: undefined,
  refetch: vi.fn() }`. `land(chains)` replaces it inside `act`. This is the `LayoutsPageEditDraft.test.tsx:23-35, 54-57` pattern.
  Measured: `listOverlaysMock.mockImplementation(useListedOverlays)` passes this eslint config.
- **`beforeEach`**:
  - `revertMock.mockClear()` and `archiveMock.mockClear()`;
  - `mutationState.publish`, `.archive`, `.branch` and `.revert` each reset to `{ isLoading: false }`;
  - `listOverlaysMock.mockReset()`, then `.mockImplementation(useListedOverlays)`;
  - the list set to `{P}`.
- **Chains.** `{P}` is revision 4 Published, name `Line-1 Title`, built from the harness's `chain()`. It lands as `{D}` (revision 4
  Draft, `publishedAt: null`) after a Revert, and as `{A}` (revision 4 Archived) after an Archive.
- **"Confirm from the row"**, one helper:
  1. Capture the row button (`/^revert$/i` or `/^archive$/i`).
  2. `user.click` it.
  3. `user.click` the same-named button inside `getByRole('alertdialog')`.
  4. `await waitFor(() => expect(button).toHaveFocus())`.

  Step 4 is the dialog's restore. It is today's behaviour (ADR-0151), so it passes on unfixed code. **It is not the red.**
- **The assertion** comes after `land(...)`: **one** `waitFor` whose callback asserts **both** that the row button is gone and that
  the target has focus.
  - Once the button is gone, the dialog's late restore can only aim at a detached node, so nothing can move focus afterwards.
  - The default 10 s bound applies. On unfixed code each red therefore takes about 10 s. Do not shorten it (`setup.ts`: a third
    number would be tuning).
- **Not used**:
  - the real store with a stubbed `fetch` (the spec 317/429 pattern). Whether the re-read lands before or after the dialog's
    restore would then be set by Node's task scheduling, not by the test. The replaceable list fixes order A.
  - `findBy*` for the dialog. It opens synchronously after the awaited click (spec 523's rule).

| ID | `it(...)` | Colour | Steps after "confirm from the row" | Expected red on `773982fb` |
|---|---|---|---|---|
| **FR1** | `After a confirmed Revert, focus moves to the overlay's name once its Revert button has gone` | red | `land([{D}])`. In one `waitFor`: no `button` `/^revert$/i`, and `getByRole('heading', { level: 2, name: 'Line-1 Title' })` has focus. | `expect(element).toHaveFocus()` · `Expected element with focus: <h2 …>` · `Received element with focus: <body …>` |
| **FR2** | `After a confirmed Archive, focus moves to the overlay's name once its Archive button has gone` | red | Confirm with `/^archive$/i`. `land([{A}])`. In one `waitFor`: no `button` `/^archive$/i`, and the `<h2>` has focus. | As FR1 |
| **FR3** | `When a confirmed Revert takes the overlay out of the filtered list, focus moves to the page heading` | red | First `user.click` the filter `button` named `Published`, then confirm Revert. `land([{D}])`. In one `waitFor`: no `heading` of level 2, and `getByRole('heading', { level: 1, name: 'Overlays' })` has focus. | As FR1, expecting `<h1 …>` |
| **FG1** | `Focus the operator moved elsewhere before the list re-read stays where they put it` | guard | Confirm Revert. Then `act(() => newOverlay.focus())` on `button` `New overlay`, then `land([{D}])`. `waitFor` until there is no Revert button, then `expect(newOverlay).toHaveFocus()`. | Green: nothing moves focus today. |

**What counts as the red.** For FR1-FR3 the red is the `toHaveFocus` failure that names `<body>` as the received element, with
the precondition (step 4) passing. These are not the red asked for:
- the step-4 wait timing out;
- an import or mock error;
- `useListedOverlays` never being used (the row never changes);
- a lint error;
- a red in FG1.

Fix the test and re-run.

### Considered and dropped: an order-B test

The variant: the list lands inside `revertMock`'s call, so the re-read beats the dialog's restore. It was measured on the planning
probe:
- red on unfixed code, and green on the design;
- **no counterfactual turns it red that does not also turn FR1-FR3 red.**

jsdom unmounts the dialog at once, so "a closing confirmation still holds focus" cannot occur, and the variant duplicates FR1.
Order B is observed in a real browser instead (*Phase 5*, step 6).

### Characterisation and guards: existing tests, unmodified, green before and after

- `features/overlays/OverlaysPageRevert.test.tsx` (spec 523), the whole file. In particular these keep the in-flight and
  dismiss behaviour fixed:
  - *Escape on the revert confirmation sends nothing and returns focus to Revert*;
  - *Confirming closes the confirmation*;
  - *Clicking Revert while another change is in flight …*.

  Its static list never loses the live revision, so the new effect never acts there.
- `OverlaysPageArchive.test.tsx`, `OverlaysPageChainActions.test.tsx`, `OverlaysPageUnavailable.test.tsx`,
  `OverlaysPageRefusals.test.tsx`, `OverlaysPage.test.tsx`, `OverlaysPageNavigation.test.tsx`, `OverlaysPageFocusRefetch.test.tsx`.
- `OverlaysPageRetryRecovery.test.tsx`, which asserts the page heading takes focus after a recovered read. The new effect does
  nothing without a remembered row.
- Every `features/layouts/*` test, as the untouched page's guard. `apps/shared`'s `ConfirmDialog.test.tsx` is not touched.
- **e2e, phase 5 on the stack**: `e2e/in-flight-focus.spec.ts` O1 (`:625-662`) and **O5** (`:664-705`). O5 asserts the Archive
  button keeps focus, `aria-disabled="true"`, while the request is held, and that Enter then opens nothing. The effect does not act
  until the row has lost the button, after release, so O5 is untouched. L3 (`:558-623`) is on the untouched layouts page.
- Every other e2e flow that archives an overlay clicks rather than keys (`kiosk-reconciliation.spec.ts:92-95`,
  `support/archive-e2e-overlays.teardown.ts:122-135`), so focus position cannot change its outcome.

### Declared test edits

**None.** One new file. No existing assertion, helper, mock, harness or fixture changes.

### Counterfactuals (phase 4, after green: scratch edits, never committed)

Each was observed on the planning probe, with the predicted reds.

| M | Edit | Must turn red |
|---|---|---|
| **M1** (the gate) | Delete the `live !== undefined` early return, so the effect acts at the confirm render. It focuses the name, then the dialog's restore takes focus back to the still-present button. | FR1, FR2, FR3 |
| **M2** (the fallback) | `if (rowName === undefined) return;` instead of `focusHeading()` | FR3 only |
| **M3** (the free check) | Delete `if (!focusIsFree()) return;` | FG1 only |
| **M4** (Archive wiring) | Remove `setFocusAfterAction` from the Archive `onConfirm` | FR2 only |
| **M5** (script focus) | Remove `tabIndex={-1}` from the row's `<h2>` | FR1, FR2 |

**M-B (the closing-dialog clause) has no RTL counterfactual.** jsdom cannot hold a closing dialog open. It is observed in phase
5, step 6, and optionally falsified in step 7. If a mutant leaves its named tests green, that is a finding: report it with the
output, and do not adjust the test.

### Measured while planning (a probe, not phase 4a's evidence)

The four tests above, plus the dropped order-B variant, were run from a throwaway file in this worktree. It is deleted. They ran
against the unchanged page and against a throwaway copy that carries this design.

| Run | Result |
|---|---|
| Unchanged page | FR1, FR2, FR3 and the order-B variant fail on `toHaveFocus`, `Received element with focus: <body>`. FG1 passes. |
| The design | All five pass. |
| M1-M5 | Exactly the reds in the table above |

**This does not replace phase 4a.** The test-writer writes the committed file, observes its red on unfixed code, and quotes it
(ADR-0139). The probe only shows that the plan's expectations are reachable.

### Runs

```sh
pnpm install --frozen-lockfile
pnpm --filter @smart-sentinel-eye/management-web exec vitest run src/features/overlays/OverlaysPageFocusAfterAction.test.tsx
pnpm --filter @smart-sentinel-eye/management-web test
pnpm --filter @smart-sentinel-eye/management-web lint
pnpm --filter @smart-sentinel-eye/management-web typecheck
pnpm format:check
```

There is no e2e or `lint:e2e` change, and no shard-list change.

## Commit plan (ADR-0030; each commit builds, lints and typechecks on its own)

1. `test(management-web): a confirmed overlay revert or archive leaves focus in the row (red)`. The new test file only. It builds,
   and it leaves FR1-FR3 red until commit 2 ("Builds" is not "passes", CLAUDE.md).
2. `fix(management-web): a confirmed overlay revert or archive keeps the operator's place`. `OverlaysPage.tsx` only.
3. `docs(spec): 531 …`: the ticks and `verification.md`.

## Phase 5: the lowest-cost real observation

**Who and how.**
- The **verifier**, not the architect, takes the lane's stack lock (`.claude/worktrees/_lane/stack.lock`, the `mkdir` lock, owner
  line written only after its own `mkdir` succeeds). It releases the lock at the end.
- Never stop a stack you did not start. If no stack can be run, the note says so in those words.
- Boot from a throwaway worktree at the branch head, as spec 523's `verification.md` did:
  `dotnet run --no-build --project src/AppHost/SmartSentinelEye.AppHost.csproj -- PersistentStack=false
  ScenarioSimulator=false`, after `pnpm install` and `dotnet build`.
- Sign in through `e2e/support/sign-in.ts`'s `signInAsOperator`. Warm the cold console once first (#3460).

**Scripts.**
- Throwaway Playwright specs in the scratchpad, copied into the throwaway worktree's `e2e/` (`zz-verify3471-*.spec.ts`), run with
  `--project=chromium --no-deps`. None is committed.
- Each overlay comes from `createOverlayDraft`, then the row's Publish, with a run-suffixed name that does not start with `E2E`.
- A `page.on('request')` listener counts every write (any non-GET/HEAD/OPTIONS under `/api/`).
- **Focus trace.** `page.evaluate` installs a 20 ms `setInterval` that pushes `{ t, tag, role, name }` of
  `document.activeElement` into `window.__focusTrace`. The script dumps it after each step. It replaces spec 523's single 50 ms
  sample.
- **Keyboard only** for every Revert and Archive: `button.focus()`, Enter (the dialog opens with focus on Cancel), Tab
  (Confirm), Enter.

**Steps.**
1. **Characterisation, e2e**: `pnpm test:e2e e2e/in-flight-focus.spec.ts -g "Overlays"`. O1 and O5 pass, unmodified.
2. **Revert, natural timing**:
   1. Confirm Revert on overlay A.
   2. Wait for the badge `v1 · Draft`, then 1 s.
   3. Record the trace and the final `activeElement`. Expected: the row's `<h2>` named A.
   4. Press Tab and record the focused element. Expected: the row's Publish.
   5. Writes: exactly 1 (`POST …/revisions/1/revert` → 200).
3. **Archive, natural timing**: as step 2 on overlay B, waiting for `Archived`. Expected: B's `<h2>`, then Tab reaches Edit (new
   draft). Writes: 1.
4. **The row leaves**: click the filter `Published`, then confirm Revert on overlay C. The row disappears. Expected final focus:
   `<h1>` "Overlays". Writes: 1.
5. **Order A, forced**:
   1. Hold the revert `POST` for overlay D at the route (the `holdWrites` shape of `in-flight-focus.spec.ts:32-47`).
   2. Confirm.
   3. Assert that the dialog is gone, and that Revert is focused with `aria-disabled="true"` (ADR-0151, unchanged).
   4. Release.
   5. Expected final focus: D's `<h2>`.
6. **Order B, forced**:
   1. `page.addStyleTag({ content: '[role="alertdialog"][data-state="closed"] { animation-duration: 3s !important; }' })`.
   2. Confirm Revert on overlay E.
   3. When the badge reads `v1 · Draft`, record `page.getByRole('alertdialog').count()`. Expected **1**: the dialog is still
      closing, so the re-read landed inside the window. If it is 0, lengthen to 6 s once and repeat, then record.
   4. Wait for the dialog to unmount.
   5. Expected final focus: E's `<h2>`. The trace should show focus moving out of the closing dialog.
7. **Optional, M-B on the stack.** In the throwaway worktree, delete the `closest(...)` clause from `focusIsFree`. Vite's dev
   server reloads the page. Re-run step 6 on a fresh overlay F. Expected final focus: `<body>`. Restore the line and record both
   results. Skip this if it is not cheap, and say so.
8. **The note**: write `specs/531-revert-and-archive-keep-the-operators-place/verification.md`, with:
   - each step's final focus and the post-Tab focus;
   - the write counts;
   - the trace excerpts around each move;
   - step 6's `alertdialog` count;
   - the E1 result line;
   - the stack's PIDs and the lock times.

   No screenshots: the moved focus has no ring ([J1]). No kiosk tab: the server is unchanged. **§IV: N/A, console only.** Then stop
   the stack you started and release the lock.

**Not observable here, said in advance**: screen-reader announcement timing in order B (R1); browsers other than Chromium.

## Risks

- **Order B on a slow machine.** At load ~54, spec 523's run saw a 190 ms round trip. Step 6 forces the order, so the
  observation does not depend on the machine.
- **The `data-state` dependency (R2).** It is shared with `ConfirmDialog`'s own CSS, so a Radix change would break that first and
  visibly.
- **Lint on the test file.** Measured clean for `mockImplementation(useListedOverlays)` with `useSyncExternalStore`. If a rule
  version changes, the fix is a named hook expression, never a suppression.
- **#3472 rebase.** It is small and textual (*Overlap with #3472*).
