# Implementation Plan: Revert asks before it takes a live layout or overlay off the walls

**Spec**: [spec.md](./spec.md) | **Issue**: #3322 | **Branch**: `fix/3322-revert-confirmation`

> **Drafted for spec Q1 answer A.** Q1 is open. Under answer B this plan is void.

## Summary

Each page gets a third `useConfirmTarget` and a third `ArchiveConfirmation`, with `verb="Revert"`. This is the same pattern spec 038
used for Discard draft. The Revert control stops calling the mutation and calls `revertFor.ask(...)` with the target it sends
today. The dialog's `onConfirm` sends that request unchanged. Two production files change. No shared component, hook, API slice,
backend, contract or kiosk file changes.

## Technical context

- **Where**: `apps/management-web/src/features/layouts/LayoutsPage.tsx` and `apps/management-web/src/features/overlays/OverlaysPage.tsx`.
- **Reused, unchanged**: `ArchiveConfirmation` (`features/ArchiveConfirmation.tsx`), `ConfirmDialog` (Radix `AlertDialog`,
  `apps/shared/src/ui/primitives/ConfirmDialog.tsx`), `DropdownMenu` (`apps/shared/src/ui/primitives/DropdownMenu.tsx`; its
  `onSelect` hands focus to the trigger before a dialog opens) and `useConfirmTarget` (`features/useConfirmTarget.ts`).
- **Tests**: Vitest, Testing Library and user-event in jsdom (`apps/management-web/vite.config.ts:132-144`, `src/test/setup.ts`). The
  page harnesses are `src/test/layoutsPageHarness.tsx` and `src/test/overlaysPageHarness.tsx`. Playwright e2e runs against a live
  stack (ADR-0108).

## Constitution and ADR check

| Gate | Status |
|---|---|
| §II DDD and value objects, §III bounded contexts | N/A. No domain, application or contract code changes. |
| §IV latency budget | N/A (spec, *Latency budget*). |
| §V spec-driven | This spec. Every task cites this spec's IDs. |
| §VIII trust boundaries | Unchanged. The scope check stays on the server. A dialog is not a boundary. |
| §Testing, two colours | **Red** for LR1-LR5 and OR1-OR5. **Characterisation** for harness change H1. Guards LG1 and OG1 are green before and after. The e2e amendment E1 is described under §Tests. |
| ADR-0077 | Reuses the Radix-based primitives. No new design-system component. |
| ADR-0036 | Two production files. No refactor is folded in (spec *Out of scope*, row 1). |
| ADR-0144 | No ADR and no constitution change. Q1 goes to a human. |

## Bounded context, layers and messaging

- **Bounded contexts**: LayoutComposition and OverlayDesigner. **Neither changes.** The change sits in the console's UI layer only.
- **Entities and value objects**: none added or changed. The invariant this relies on is already enforced:
  `Revision.Revert` accepts only a Published revision (`LayoutComposition/Domain/Layout/Revision.cs:96-105`, and its OverlayDesigner
  twin at `:104-113`).
- **Messaging**: unchanged. A confirmed Revert still raises `LayoutRevisionArchivedDomainEvent` or
  `OverlayRevisionArchivedDomainEvent`. Those become `LayoutRevisionArchivedV1` or `OverlayRevisionArchivedV1` through the outbox, then
  the layout hub's archived frame.
- **Boundary rules**: no cross-context reference and no `Shared.Contracts` change, so NetArchTest is unaffected.

## Design

### `LayoutsPage.tsx`

1. Beside `archiveFor` (`:46-51`), add `revertFor = useConfirmTarget<{ layoutIdentifier; name; revisionNumber; version }>()`, with
   the same shape as `archiveFor`.
2. In the Revert menu entry (`:194-205`), `onSelect` becomes `() => revertFor.ask({ layoutIdentifier: chain.layoutIdentifier,
   name: chain.name, revisionNumber: live.revisionNumber, version: chain.version })`. `label`, `disabled` and its position in
   the menu do not change.
3. The comment at `:174-177` says each menu entry keeps "the same handler body each has always had". This change makes that false
   for Revert. Remove that clause, and nothing else (CLAUDE.md comment rule: trim what breaks in the lines you touch).
4. After the Discard draft dialog (`:335-361`), add:

   ```tsx
   <ArchiveConfirmation
     verb="Revert"
     subject={revertFor.target === null ? null : `revision ${revertFor.target.revisionNumber} of ${revertFor.target.name}`}
     onCancel={revertFor.cancel}
     pending={reverting}
     onConfirm={revertFor.confirm((target) => {
       void revertRevision({
         layoutIdentifier: target.layoutIdentifier,
         revisionNumber: target.revisionNumber,
         version: target.version,
       });
     })}
   >
     {/* §Copy, layout */}
   </ArchiveConfirmation>
   ```

   At most one short *why* comment, with no spec or issue number. A suitable why: Revert raises the same archived event as Archive,
   so the wall goes dark the same way.

### `OverlaysPage.tsx`

1. Beside `archiveFor` (`:44-49`), add `revertFor`, keyed by `overlayIdentifier`.
2. In the Revert button (`:260-275`), `onClick` keeps `if (disabled) return;` **first**, then calls `revertFor.ask({...})` with the
   fields it sends today. `variant`, `unavailable`, the label and the position do not change.
3. After the Discard draft dialog (`:355-381`), add the overlay twin of the block above, using `revertRevision({ overlayIdentifier,
   revisionNumber, version })`.

### Copy

Each claim here was checked against the code. Q1's answer may amend the words. If it does, the assertions in LR4 and OR4 change
with them, before phase 4a.

| Page | Title (from `verb` + `subject`) | Body |
|---|---|---|
| Layout | `Revert revision {n} of {name}?` | `<p>This takes the layout out of service until a draft is published. Revision {n} becomes a draft, and <strong>the tiles are kept</strong>.</p>` `<p>Kiosks showing this layout will be sent away from it immediately.</p>` |
| Overlay | `Revert revision {n} of {name}?` | `<p>This takes the overlay out of service until a draft is published. Revision {n} becomes a draft, and <strong>the label is kept</strong>.</p>` `<p>Kiosks using this overlay will stop showing it.</p>` |

How each claim was checked:
- **"out of service until a draft is published"**: after a Revert the chain has no Published revision (claim 2), and only Publish
  creates one.
- **"becomes a draft"**: `Revision.Revert` sets the state to Draft.
- **"tiles / label are kept"**: `Revision.Revert` touches only the state and `PublishedAt`.
- **The kiosk sentences**: word for word from Archive (`LayoutsPage.tsx:322`, `OverlaysPage.tsx:342`). They are true for the same
  reason (claim 2).

The body says nothing like Archive's "bring it back later **by editing it**". After a Revert the row offers Publish and Discard
draft, not Edit (spec 038 contract, `{D}` and `{D, D}`).

## Tests

**Colour key**: **red** = observed failing on `6f320b46`, unfixed, and green after the fix. **guard** = green before and after,
unmodified. **char** = characterisation (every existing test keeps its colour across the change).

All the new tests use the `{P, D}` chain: revision 4 Published and revision 5 Draft, identifier `1111…`, version 0. A target swap
between the live revision and the draft then changes the request. On a `{P}` chain the swap would send the same request and could
not be seen. Each test calls `revertMock.mockClear()` and `archiveMock.mockClear()` in `beforeEach`, because the harness mocks are
module-level and nothing clears them.

### H1 (char): hoist the overlay revert mock

In `src/test/overlaysPageHarness.tsx`, add `export const revertMock = vi.fn(async () => ({ data: 1 }))` and use it in
`useRevertOverlayRevisionMutation`, which today returns an inline anonymous `vi.fn` that nothing can assert on. This mirrors spec 273's
hoist in `layoutsPageHarness.tsx:15-18`. Run the overlays tests before and after: every one keeps its colour.

### New: `apps/management-web/src/features/layouts/LayoutsPageRevert.test.tsx`

"Choose Revert" means: click the "More actions" button, then the `menuitem` named `/^revert$/i`.

| ID | `it(...)` | Colour | Steps and assertions, in this order | Expected red on `6f320b46` |
|---|---|---|---|---|
| LR1 | `Choosing Revert asks first and sends nothing` | red | Choose Revert. `expect(revertMock).not.toHaveBeenCalled()`, **then** `getByRole('alertdialog')` has the text `Revert revision 4 of Line-1?`. | Vitest's assertion that the spy was not called: it was called once. |
| LR2 | `Cancelling the revert confirmation sends nothing` | red | Choose Revert. Click Cancel inside `getByRole('alertdialog')`. `revertMock` not called. `queryByRole('alertdialog')` is gone. | `Unable to find an accessible element with the role "alertdialog"`. |
| LR3 | `Confirming sends the revert once, for the live revision, and archives nothing` | red | Choose Revert. In the dialog, `revertMock` is not called yet. Click the dialog's `/^revert$/i` button. `revertMock` is called once, with `{ layoutIdentifier: '1111…', revisionNumber: 4, version: 0 }`. `archiveMock` is not called. | No alertdialog (as LR2). |
| LR4 | `The revert confirmation says the layout leaves the walls and claims nothing that does not apply` | red | The dialog contains `/out of service/i`, `/becomes a draft/i`, `/tiles are kept/i` and `/kiosks showing this layout will be sent away from it immediately/i`. It does not contain `/archive/i`, `/cannot be undone/i`, `/by editing it/i` or the identifier `1111…`. | No alertdialog. |
| LR5 | `Escape on the revert confirmation sends nothing and returns focus to More actions` | red | Choose Revert. The dialog's Cancel button has focus (if it is not immediate, poll it as a condition, ADR-0150). Press `{Escape}`. The dialog is gone, the "More actions" trigger has focus, and `revertMock` is not called. | No alertdialog. |
| LG1 | `Choosing Revert while another change is in flight opens no confirmation and sends nothing` | guard | `mutationState.publish = { isLoading: true }`, reset in `beforeEach`. Open the menu and click Revert. `queryByRole('alertdialog')` is null and `revertMock` is not called. | Green: the disabled item never fires `onSelect`. |

### New: `apps/management-web/src/features/overlays/OverlaysPageRevert.test.tsx`

"Click Revert" means: the row's inline button named `/^revert$/i`. The chain name is `Line-1 Title`.

| ID | `it(...)` | Colour | Assertions | Expected red on `6f320b46` |
|---|---|---|---|---|
| OR1 | `Clicking Revert asks first and sends nothing` | red | As LR1. Title `Revert revision 4 of Line-1 Title?`. | The spy was called once. |
| OR2 | `Cancelling the revert confirmation sends nothing` | red | As LR2. | No alertdialog. |
| OR3 | `Confirming sends the revert once, for the live revision, and archives nothing` | red | As LR3, with `{ overlayIdentifier: '1111…', revisionNumber: 4, version: 0 }`. | No alertdialog. |
| OR4 | `The revert confirmation says the overlay leaves the walls and claims nothing that does not apply` | red | As LR4, with `/label is kept/i` and `/kiosks using this overlay will stop showing it/i`. | No alertdialog. |
| OR5 | `Escape on the revert confirmation sends nothing and returns focus to Revert` | red | As LR5. After Escape, the Revert button has focus. | No alertdialog. |
| OG1 | `Clicking Revert while another change is in flight opens no confirmation and sends nothing` | guard | `mutationState.publish = { isLoading: true }`. `fireEvent.click` on Revert. No alertdialog, and `revertMock` is not called. | Green: `if (disabled) return;`. |

**What counts as the red.** For LR2-LR5 and OR2-OR5, the missing `alertdialog` *is* the behaviour being absent. It is not a harness
fault. Use `getByRole`, not `findByRole`: the dialog opens synchronously after the awaited click, and `findByRole` would wait out the
10 s deadline in `setup.ts` for each of the eight. Any other failure is not the red asked for: an import error, a mock that was not
wired, a missing `revertMock` export, a timeout, or a red in LG1 or OG1. Fix the harness and re-run.

**Why LG1 exists.** `LayoutsPageUnavailable.test.tsx` ("Opens the menu but sends no revert while the trigger is unavailable")
stays green and unmodified. After the fix it no longer tells a disabled item from an enabled one, because an enabled Revert now
sends nothing either until it is confirmed. LG1 restores that check by asserting that no dialog opens.

### Guards: existing tests, unmodified, green before and after

- `LayoutsPageArchive.test.tsx` and `OverlaysPageArchive.test.tsx`, whole files: the Archive and Discard draft confirmations, their
  wording, their targets, and the chain-shape tables. The shape tables are also the check that **Revert is offered exactly when
  today**.
- `LayoutsPageOneChain.test.tsx`: the menu contents and the Archive focus return.
- `OverlaysPageChainActions.test.tsx`: the overlay shape table.
- `LayoutsPageUnavailable.test.tsx`, `OverlaysPageUnavailable.test.tsx`, `LayoutsPageRefusals.test.tsx`,
  `OverlaysPageRefusals.test.tsx`: unavailable controls and refusal banners. A refused revert is reported as it is today.
- `apps/shared` `ConfirmDialog.test.tsx` and `DropdownMenu.test.tsx`: those primitives are not touched.

### E1: amend `e2e/in-flight-focus.spec.ts` L3 (`:558-616`)

The test clicks the Revert menu item and then expects `count() === 1`, so it encodes the one-click Revert. It **cannot** pass after
the fix unless it is amended. Insert after the `menuitem` click at `:594`:

```ts
const confirmation = page.getByRole('alertdialog');
await expect(confirmation).toBeVisible();
await confirmation.getByRole('button', { name: /^revert$/i }).click();
```

Nothing else changes: not the name, not `holdWrites`, not the focus assertions, not the re-open with Enter, and not the final
`count() === 1`. Overlay Archive's O5 (`:657-698`) already has this shape.

- **Colour**: red on `6f320b46` by construction, because no dialog appears. Observing it there needs a stack. The RTL reds observe
  the same absent dialog cheaply, so E1 is observed green in phase 5, and red only if a stack is already up in phase 4a.
- **Who edits it**: the test-writer, in phase 4a. The engineer may not edit tests.
- The test count is unchanged, so no shard-list change is needed.

### Is a new Playwright case warranted? No.

- The new behaviour is client-side gating of an unchanged request. The RTL files observe ask, cancel, confirm, the target, the
  wording and the focus return, through the real Radix `AlertDialog` and `DropdownMenu`.
- jsdom cannot observe the real browser blurring a control that becomes disabled during the in-flight window. That is already
  covered: by L3 for the layouts menu path (amended by E1), and by O5 for an overlay inline button behind the same `ConfirmDialog`.
- A new e2e case would cost a full-stack run in a CI shard and prove nothing the twelve RTL tests and E1 do not.

### Counterfactuals (phase 4, after the fix: scratch edits, never committed)

| M | Edit | Must turn red |
|---|---|---|
| M1 (route) | Revert's `onConfirm` calls `archiveRevision` | LR3, OR3 |
| M2 (target) | `revertFor.ask` passes the draft's number (`draft.revisionNumber`) | LR3, OR3 |
| M3 (cancel) | `onCancel={revertFor.confirm(run)}`, so dismissing sends | LR2, LR5, OR2, OR5 |
| M4 (guard) | Remove `disabled` from the layouts Revert entry, and `if (disabled) return;` from the overlays Revert handler | LG1, OG1 |
| M5 (copy) | Put Archive's body inside the Revert dialog | LR4, OR4 |

If a mutant leaves its named tests green, that is a finding. Report it with the output; do not adjust the test.

### Runs

```sh
pnpm install --frozen-lockfile
pnpm --filter @smart-sentinel-eye/management-web exec vitest run src/features/layouts/LayoutsPageRevert.test.tsx src/features/overlays/OverlaysPageRevert.test.tsx
pnpm --filter @smart-sentinel-eye/management-web test
pnpm --filter @smart-sentinel-eye/management-web lint
pnpm --filter @smart-sentinel-eye/management-web typecheck
pnpm lint:e2e && pnpm typecheck:e2e
pnpm format:check
```

## Phase 5: the lowest-cost real observation

This needs the Aspire stack (`aspire run` from the worktree), under the lane's shared-stack lock. Never stop a stack you did not
start. If no stack can be run, the verification note says so in those words.

1. **E1 on the stack**: `pnpm test:e2e e2e/in-flight-focus.spec.ts -g "Revert"`. It must pass: the dialog, then confirm, then
   exactly one `POST …/revert`, with focus held on the trigger and the trigger unavailable.
2. **An ad-hoc Playwright script** (in the scratchpad, not committed), signed in as the operator, once for layouts and once for
   overlays:
   1. Create and publish a fresh chain, using the `e2e/support` helpers (`createPublishedLayout`; `createOverlayDraft`, then
      Publish).
   2. Count requests matching `/revisions/\d+/revert$/` (method `POST`) with `page.on('request')`.
   3. Activate Revert. Expect the alert dialog with the title `Revert revision N of NAME?` and the kiosk sentence, and a count of 0.
      Take a screenshot.
   4. Cancel. Reload. The count is still 0, and the row still reads Published.
   5. Activate Revert and confirm. The count is 1, and after a reload the row reads Draft.
3. **The note on the PR**: the count after each step, the row's badge before and after, the E1 result line, and the two
   screenshots. No latency figure (§IV N/A). Server behaviour is unchanged, so a kiosk tab is optional. If one is cheap, open it on
   the layout before step 5 and record that it stays after step 4 and leaves after step 5.

## Risks

- **Wording churn.** If Q1's answer changes the words, LR4 and OR4 must be rewritten before phase 4a, not after.
- **The e2e amendment lands in the red commit.** The e2e suite fails between the red commit and the fix commit. That is accepted
  (CLAUDE.md, *"Builds" is not "passes"*). Each commit still builds.
