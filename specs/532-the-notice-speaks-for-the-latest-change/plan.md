# Implementation Plan: Layouts and Overlays: the fault notice speaks for the operator's latest change

**Spec**: [spec.md](./spec.md) | **Issue**: #3472 | **Branch**: `fix/3472-revert-failure-notice` (from `773982fb`; phase 4 rebases
onto `origin/develop` once #3471 / PR #3486 has merged)

## Summary

A new pure function, `latestRefusal`, sits beside `chainView.ts`. It takes the four mutation states and returns the error the
notice should show. That is the most recent refusal by RTK's `startedTimeStamp`, or nothing if a mutation has started since.
On each page, the `mutationError` line calls it instead of the `??` chain. The layouts harness gets mutable archive, branch and
revert states, as the overlays harness already has. Both harnesses' state type gains RTK's two timestamp fields.

Production change: one new file and one line on each page, plus an import. No call site changes. Nothing in `apps/shared`
changes, so ADR-0109 contention is nil.

## Technical context

- **Where**:
  - `apps/management-web/src/features/latestRefusal.ts` (new);
  - `apps/management-web/src/features/layouts/LayoutsPage.tsx:105-108`;
  - `apps/management-web/src/features/overlays/OverlaysPage.tsx:103-106`.
- **Reused, unchanged**: `FaultNotice`, `problemDetail`, `isConflict`, `isStaleConflict` and `CONFLICT_FALLBACK`; the four RTK
  mutation hooks in each API slice.
- **The facts the design rests on** (`@reduxjs/toolkit` 2.14.0, the version every app pins):
  - The `pending` reducer writes `startedTimeStamp` (`src/query/core/buildSlice.ts:500-512`). The `fulfilled` reducer adds
    `fulfilledTimeStamp` (`:513-522`). The `rejected` reducer adds neither, so a refusal keeps its start time and has no end time
    (`:523-532`).
  - `useMutation` spreads the selected substate into the state it returns (`src/query/react/buildHooks.ts:2302-2358`). So
    `publishState.startedTimeStamp` is the value the reducer wrote.
  - The types agree. `MutationSubState` has `startedTimeStamp: number` on its pending, fulfilled and rejected members, and
    `startedTimeStamp?: undefined` on the uninitialized one (`dist/query/index.d.ts:2858-2884`).
  - The four mutations on a page never overlap. Every row action is unavailable while any one is in flight
    (`OverlaysPage.tsx:174`, `LayoutsPage.tsx:187`). So "started last" is also "answered last".
- **Tests**: Vitest, Testing Library and user-event in jsdom, through `src/test/layoutsPageHarness.tsx` and
  `src/test/overlaysPageHarness.tsx`. Playwright in phase 5 only.

## Constitution and ADR check

| Gate | Status |
|---|---|
| §II, §III (DDD, bounded contexts) | N/A. No domain, application or contract code changes. |
| §IV latency budget | N/A (spec, *Latency budget*). |
| §V spec-driven | This spec. Every task cites its IDs. |
| §VIII trust boundaries | Unchanged. Choosing which stored refusal to render is not a boundary. |
| §Testing, two colours | **Red**: LN1-LN5 and ON1-ON5. **Guard** (green before and after the fix): LG1, LG2, OG1. **Characterisation**: H1 and H2, and every existing test, unmodified. |
| ADR-0036 | One new function and one changed line per page. The F1 pages are not folded in. |
| ADR-0075 | The RTK hooks and slices are unchanged. The design only reads a field they already return. |
| ADR-0109 | No `apps/shared`, e2e or kiosk change. |
| ADR-0144 | No ADR, no constitution change, no suppression. |

## Bounded context, layers and messaging

- **Bounded contexts**: LayoutComposition and OverlayDesigner. **Neither changes.** The change sits in the console's UI layer
  only.
- **Entities and value objects**: none. The server's refusals are unchanged. Each stale refusal's detail already names the
  expected and actual versions (`*RevisionErrors.cs`: *"… has changed since version {ExpectedVersion} (now {ActualVersion})"*),
  and phase 5 relies on that.
- **Messaging**: unchanged.
- **Boundary rules**: no cross-context reference and no `Shared.Contracts` change.

## Design

### `apps/management-web/src/features/latestRefusal.ts` (new)

This shape was measured clean with `eslint`, `tsc` and `prettier --check` (*Measured while planning*):

```ts
interface MutationOutcome {
  error?: unknown;
  startedTimeStamp?: number;
}

// The notice speaks for the change started last, so a change started after a refusal retires it.
export function latestRefusal(...outcomes: MutationOutcome[]): unknown {
  const startedAt = (outcome: MutationOutcome) => outcome.startedTimeStamp ?? 0;
  const refused = outcomes.filter((outcome) => outcome.error !== undefined);
  const latest = refused.reduce<MutationOutcome | undefined>(
    (found, outcome) => (found === undefined || startedAt(outcome) > startedAt(found) ? outcome : found),
    undefined,
  );
  if (latest === undefined) return undefined;
  const startedSince = outcomes.some((outcome) => startedAt(outcome) > startedAt(latest));
  return startedSince ? undefined : latest.error;
}
```

- The comparisons are strict (`>`) on purpose. With `>=`, a state that has never started would count as "started since" a
  refusal that has no timestamp, and the notice would never show (M5).
- On a tie, the refusal listed first keeps its place, so the call order below preserves today's order (spec, *Edge cases*).
- One short *why* comment, with no spec or issue number. The rest is said by the names.
- `unknown` is what `problemDetail`, `isConflict` and `isStaleConflict` already take. The page code below them does not change.

### `LayoutsPage.tsx` and `OverlaysPage.tsx`

On each page:
1. Add `import { latestRefusal } from '../latestRefusal';` directly after `import { chainView } from '../chainView';`
   (`LayoutsPage.tsx:31`, `OverlaysPage.tsx:32`).
2. Replace the `mutationError` line (`LayoutsPage.tsx:108`, `OverlaysPage.tsx:106`) with:

   ```tsx
   const mutationError = latestRefusal(publishState, archiveState, branchState, revertState);
   ```

   Keep the argument order: it is today's order, and it decides ties.
3. Delete the three-line comment directly above it (`LayoutsPage.tsx:105-107`, `OverlaysPage.tsx:103-105`). It retells history
   (CLAUDE.md comment rule, in lines this change already touches), and the *why* now sits in `latestRefusal.ts`.

Nothing else on either page changes. That includes the `FaultNotice` block, the Reload link, every trigger, every `onConfirm`
and the `disabled` rule.

### Rejected alternatives

| Alternative | Why not |
|---|---|
| Reset the other three mutations when one starts (the issue's second suggestion) | It needs a line at five call sites per page: Publish, Edit (new draft), and the Archive, Discard draft and Revert `onConfirm` callbacks. Two of those are the callbacks spec 531 changes. The harness states have no `reset`, so every existing test that clicks would throw `reset is not a function`, unless the harness is rebuilt beneath tests that must stay unmodified. |
| A page-local "last action" state, set at each trigger | The same five call sites per page. It also duplicates a record RTK already keeps. |
| Order by `fulfilledTimeStamp` | RTK never sets it on a refusal (*Technical context*). M4 shows the tests catch it. |
| A copy of the rule on each page | Two copies can drift, so the pages would disagree (spec [J3]). |

### Overlap with #3471 (spec 531, PR #3486)

The PR is open, and red on the unrelated e2e flake #3482. Its head is `81611c4f`, rebased onto `afc5707e`. Nothing under
`apps/management-web` changed between `773982fb` and `afc5707e`, so these line numbers hold on both bases.

| `OverlaysPage.tsx` | #3471 | This slice |
|---|---|---|
| `react` import (`:25`) | replaced in place | untouched |
| imports after `chainView` (`:32`) | untouched | one line added |
| comment and `mutationError` (`:103-106`) | untouched | three lines removed, one line changed |
| after `visible` (`:109`) | focus state, `dropIntentWhenRefused`, the effect | untouched |
| row `<h2>`, Archive and Revert `onConfirm`, `.then(dropIntentWhenRefused(intent))`, `focusIsFree` | changed | untouched |

- **Textual overlap: none.** On the probe, #3486's `apps/` diff at `81611c4f` applied cleanly on top of this design
  (`git apply --check`). All 70 layouts and overlays test files, 482 tests, then passed, including
  `OverlaysPageFocusAfterAction.test.tsx`. `eslint` and `tsc` were clean.
- **Semantic overlap: none.** Spec 531 reads each trigger's own result (`'error' in result`) to drop its focus intent. This
  slice reads the hook states to choose the notice. Neither reads the other's output. Spec 531's FR4 test sets
  `mutationState[key] = { isLoading: false, error }` with no timestamp. That refusal is still shown, by spec [J4].
- **`LayoutsPage.tsx`, `layoutsPageHarness.tsx`, `overlaysPageHarness.tsx`**: #3471 touches none of them.
- **If #3486 has still not merged when phase 4 starts**: proceed on `origin/develop` as it is, because no line is shared. The rebase
  is then the other slice's, and it is clean in either order.

## Tests

**Colour key**:
- **red**: observed failing with H1 and H2 applied and the pages unfixed, and green after the fix;
- **guard**: green before and after the fix, unmodified;
- **char**: an existing test, unmodified, that keeps its colour across H1, H2 and the fix.

### Declared test edits (test-writer, before the red run)

- **H1**, `src/test/layoutsPageHarness.tsx`:
  - `mutationState` becomes `Record<'publish' | 'archive' | 'branch' | 'revert', { isLoading: boolean; error?: unknown;
    startedTimeStamp?: number; fulfilledTimeStamp?: number }>`, with all four keys starting as `{ isLoading: false }`;
  - `useArchiveRevisionMutation`, `useBranchDraftRevisionMutation` and `useRevertRevisionMutation` return
    `[archiveMock, mutationState.archive]`, `[branchMock, mutationState.branch]` and `[revertMock, mutationState.revert]`, as the
    overlays harness does (`overlaysPageHarness.tsx:48-51`);
  - the spec 231 comment above it stays as it is.
- **H2**, `src/test/overlaysPageHarness.tsx:30`: the state type gains `startedTimeStamp?: number; fulfilledTimeStamp?: number`.
  **Measured**: without H2, `tsc` refuses the new overlays file with `TS2353: Object literal may only specify known properties,
  and 'startedTimeStamp' does not exist in type '{ isLoading: boolean; error?: unknown; }'`. With H2, it is clean.
- **H1 and H2 are characterisation.** No existing test sets the new keys or fields. Run every `features/layouts` and
  `features/overlays` test before and after them: each keeps its colour. No existing test file is edited.

### Harness rules for the two new files

- **Imports**: import the page's harness **first**, as every page test does.
- **`beforeEach`**: set `mutationState.publish`, `.archive`, `.branch` and `.revert` each to `{ isLoading: false }`. Then
  `listLayoutsMock.mockReset()` (or `listOverlaysMock.mockReset()`), then `.mockReturnValue({ data: response([chain()]),
  isLoading: false, isFetching: false, error: undefined, refetch: vi.fn() })`. Module state persists within a file, and these
  tests set the other keys.
- **The states are set the way RTK leaves them** (*Technical context*):
  - a refusal is `{ isLoading: false, error, startedTimeStamp }`, with **no** `fulfilledTimeStamp`;
  - a success is `{ isLoading: false, startedTimeStamp, fulfilledTimeStamp }`;
  - a change in flight is `{ isLoading: true, startedTimeStamp }`.

  "Earlier" is `startedTimeStamp: 1000` and "later" is `2000`. A success is answered at `2100`.
- **Errors** use the harness's `refusal(status, title, detail)`: `LAYOUT_REVISION_STALE` or `OVERLAY_REVISION_STALE` with the
  details `publish refused`, `archive refused` and `revert refused`, and `refusal(403, 'FORBIDDEN', 'not allowed')` for the auth
  case.
- **Assertions** are on the rendered `alert` (`getByRole` or `queryByRole`), never on the mutation state, as
  `OverlaysPageRefusals.test.tsx` does. Each test renders once (`renderPage()`), and nothing is clicked or waited on.
- **Names** are sentence-style (ADR-0053), exactly as below.

### New: `apps/management-web/src/features/layouts/LayoutsPageLatestRefusal.test.tsx`

| ID | `it(...)` | Colour | States set (`ts` = `startedTimeStamp`) | Assertions | Expected red (probed) |
|---|---|---|---|---|---|
| **LN1** | `A revert refused after a refused publish is the refusal the notice shows` | red | publish refused at 1000; revert refused at 2000 | alert has `revert refused`, and not `publish refused` | `Expected element to have text content: revert refused` · `Received: publish refused Reload` |
| **LN2** | `A revert refused after a refused archive is the refusal the notice shows` | red | archive refused at 1000; revert refused at 2000 | alert has `revert refused`, and not `archive refused` | Received: `archive refused Reload` |
| **LN3** | `A revert that succeeds after a refused publish clears the notice` | red | publish refused at 1000; revert started 2000, answered 2100 | `queryByRole('alert')` is not in the document | `expected document not to contain element, found <div … role="alert">publish refused … Reload</div>` |
| **LN4** | `While a revert started after a refused publish is in flight, the notice is cleared` | red | publish refused at 1000; revert `isLoading: true` at 2000 | as LN3 | as LN3 |
| **LN5** | `A forbidden revert after a stale publish shows the forbidden reason and offers no reload` | red | publish refused (stale, `publish refused`) at 1000; revert `refusal(403, 'FORBIDDEN', 'not allowed')` at 2000 | alert has `not allowed`, and not `publish refused`; `queryByRole('button', { name: /reload/i })` is null | Received: `publish refused Reload`. Not probed; it follows from LN1. |
| **LG1** | `A publish refused after a refused revert is the refusal the notice shows` | guard | revert refused at 1000; publish refused at 2000 | alert has `publish refused`, and not `revert refused` | Green today: publish is first in the chain. |
| **LG2** | `A refused revert on its own is reported, with Reload` | guard | revert `refusal(409, 'LAYOUT_REVISION_STALE')`, with no detail and **no timestamp** (today's shape) | alert has `CONFLICT_FALLBACK`; the Reload button is present | Green after H1, before and after the fix. It cannot be written before H1. It is spec FR-006's evidence. |

### New: `apps/management-web/src/features/overlays/OverlaysPageLatestRefusal.test.tsx`

**ON1-ON5 and OG1** are LN1-LN5 and LG1 with `OVERLAY_REVISION_STALE`, the same names and the same expected reds (probed for
ON1-ON4). There is no OG2: `OverlaysPageRefusals.test.tsx` *"Tells a stale operator to reload rather than to try again"* already
renders a lone revert refusal.

**What counts as the red.** For LN1, LN2, ON1 and ON2 the red is `toHaveTextContent` receiving the **older** refusal's text.
For LN3-LN5 and ON3-ON5 it is the older refusal still on screen. These are not the red asked for: an import or mock error, a
`tsc` error (H2 missing), a missing alert in LN1/LN2/ON1/ON2, or a red in a guard. Fix the test or the harness, and re-run.

### Characterisation and guards: existing tests, unmodified, green across H1, H2 and the fix

- `LayoutsPageRefusals.test.tsx` and `OverlaysPageRefusals.test.tsx`. Every one of their tests sets one refusal with **no**
  timestamp. The nine that set a refusal are what pins spec FR-004 and [J4] (M5 turns all nine red).
- Spec 523: `LayoutsPageRevert.test.tsx` and `OverlaysPageRevert.test.tsx`.
- `LayoutsPageArchive.test.tsx`, `OverlaysPageArchive.test.tsx`, `LayoutsPageUnavailable.test.tsx`,
  `OverlaysPageUnavailable.test.tsx`, `LayoutsPage.test.tsx`, `LayoutsPageOneChain.test.tsx`, `LayoutsPageEditDraft.test.tsx`,
  `OverlaysPage.test.tsx`, `OverlaysPageChainActions.test.tsx`, `OverlaysPageNavigation.test.tsx`.
- `LayoutsPageFocusRefetch.test.tsx`, `OverlaysPageFocusRefetch.test.tsx`, `LayoutsPageRetryRecovery.test.tsx` and
  `OverlaysPageRetryRecovery.test.tsx`. These use the real store, where all four mutations stay unstarted, so
  `latestRefusal` returns nothing, as today.
- Spec 531: `OverlaysPageFocusAfterAction.test.tsx`, once #3486 has merged.
- e2e: no file is touched. No e2e test produces a refusal on these pages, so none can observe the change.

### Considered and dropped: a real store with a stubbed `fetch`

This is the spec 317 pattern (`LayoutsPageFocusRefetch.test.tsx`). It would drive real RTK through publish 409, then revert 409,
and so would also check R1. It was dropped for three reasons:
- **The notice is a pure function of the four states**, and the harness sets them exactly as RTK does.
- **It would need a clock condition.** Its two `startedTimeStamp`s come from `Date.now()`, and in jsdom two awaited clicks can
  land in the same millisecond. That would be flaky, or need a wait on the clock.
- **The real library is observed in phase 5**, on the real stack, with real refusals.

R1 records what is left uncovered.

### Counterfactuals (phase 4, after green: scratch edits, never committed)

Each was observed on the planning probe. Save a copy of `latestRefusal.ts` before each mutant and restore from it. **Do not use
`git stash`**: the stash is shared across worktrees.

| M | Edit | Must turn red | Probed |
|---|---|---|---|
| **M1** (the old chain) | Restore `publishState.error ?? archiveState.error ?? branchState.error ?? revertState.error` on one page | that page's N1-N5 | yes, on both pages (the red run) |
| **M2** (latest refusal only, [J1]) | `return latest.error;`, dropping `startedSince` | LN3, LN4, ON3, ON4 | yes |
| **M3** (priority, not order) | `return [...outcomes].reverse().find((outcome) => outcome.error !== undefined)?.error;` | LG1, OG1, and LN3, LN4, ON3, ON4 | yes |
| **M4** (the wrong clock) | Order by `fulfilledTimeStamp` instead of `startedTimeStamp` | LN1, LN2, LN4, ON1, ON2, ON4 | yes |
| **M5** (the no-timestamp case, [J4]) | `>=` in `startedSince` | the nine existing `*Refusals.test.tsx` tests that set a refusal, LG2, and LN1, LN2, LG1, ON1, ON2, OG1 | yes: 16 red of 25 |

If a mutant leaves its named tests green, that is a finding. Report it with the output, and do not adjust the test.

### Measured while planning (a probe, not phase 4a's evidence)

The probe was a throwaway copy of H1, H2, the two test files (without LN5/ON5) and the design, in this worktree. It was reverted
with `git checkout`, and its files were deleted.

| Run | Result |
|---|---|
| H1 + H2, pages unfixed | LN1-LN4 and ON1-ON4 red, with the messages in the tables. LG1, LG2 and OG1 green. |
| H1 + H2 + design | `features/layouts` and `features/overlays`: 69 files, 474 tests, all green. `eslint`, `tsc` and `prettier --check` clean. |
| … + #3486's `apps/` diff at `81611c4f` | 70 files, 482 tests, all green. `eslint` and `tsc` clean. |
| M2-M5 | exactly the reds in the table above |

**This does not replace phase 4a.** The test-writer writes the committed files, observes their red on unfixed code, and quotes
it (ADR-0139).

### Runs

```sh
pnpm install --frozen-lockfile
pnpm --filter @smart-sentinel-eye/management-web exec vitest run --maxWorkers=4 src/features/layouts/LayoutsPageLatestRefusal.test.tsx src/features/overlays/OverlaysPageLatestRefusal.test.tsx
pnpm --filter @smart-sentinel-eye/management-web test
pnpm --filter @smart-sentinel-eye/management-web lint
pnpm --filter @smart-sentinel-eye/management-web typecheck
pnpm format:check
```

Before any vitest run, check `ps -axo command | grep "node.*vitest"`, because another lane agent may be running the same suite.
There is no e2e or `lint:e2e` change, and no shard-list change.

## Commit plan (ADR-0030; each commit builds, lints and typechecks on its own)

1. `test(management-web): the layouts harness drives every mutation state`: H1 and H2 only. All green ("characterisation").
2. `test(management-web): the fault notice speaks for the latest change (red)`: the two new files only. It builds, and leaves
   LN1-LN5 and ON1-ON5 red until commit 3 ("Builds" is not "passes", CLAUDE.md).
3. `fix(management-web): the fault notice speaks for the latest change`: `latestRefusal.ts` and the two pages.
4. `docs(spec): 532 …`: the ticks and `verification.md`.

## Phase 5: the lowest-cost real observation

**Who and how.**
- The **verifier**, not the architect, takes the lane's stack lock (`.claude/worktrees/_lane/stack.lock`, the `mkdir` lock; the
  owner line is written only after its own `mkdir` succeeds). It releases the lock at the end.
- Never stop a stack you did not start. If no stack can be run, the note says so in those words.
- Boot from a throwaway worktree at the branch head, as specs 523 and 531 did:
  `dotnet run --no-build --project src/AppHost/SmartSentinelEye.AppHost.csproj -- PersistentStack=false
  ScenarioSimulator=false`, after `pnpm install` and `dotnet build`.
- Sign in through `e2e/support/sign-in.ts`'s `signInAsOperator`. Warm the cold console once first (#3460).

**How a refusal is produced without seeding.** Neither spec 523 nor spec 531 forced a refusal on the stack. 531's
`verification.md` lists a refused Revert as *not observed*. What they did force was timing, with a `page.route` that holds a write
and then `route.continue()`s it (`holdWrites`, `e2e/in-flight-focus.spec.ts:32-47`). This slice mirrors that shape. Instead of
holding the write, the route sends it on with a stale `If-Match`:

```ts
async function refuseOnce(page: Page, matches: (url: URL) => boolean, staleVersion: number) {
  let used = false;
  await page.route(matches, async (route) => {
    const request = route.request();
    if (request.method() !== 'POST' || used) return route.fallback();
    used = true;
    await route.continue({ headers: { ...request.headers(), 'if-match': `"${staleVersion}"` } });
  });
}
```

- The request still reaches the real server. The handler compares versions (`layout.Version != expectedVersion`,
  `RevertRevisionCommandHandler.cs:32`), and answers with its own 409 and its own detail, which names the stale version:
  *"… has changed since version 9001 (now 1) …"*. So each refusal's text is distinct and traceable.
- Nothing is fulfilled by the route, and no database row is seeded.
- **Fallback**, if the gateway were ever to refuse a rewritten header: two browser contexts, where the second writes between the
  first's read and its write (`e2e/overlays.spec.ts:440-560`). This needs two writes in between, because a refusal re-reads the
  list.

**Scripts.**
- Throwaway Playwright specs in the scratchpad, copied into the throwaway worktree's `e2e/` (`zz-verify3472-*.spec.ts`), run with
  `--project=chromium --no-deps --workers=1`. None is committed.
- Use run-suffixed names that do not start with `E2E`, as spec 531 did.
- A `page.on('request')` / `page.on('response')` pair logs every write (any non-GET/HEAD/OPTIONS under `/api/`) with its
  status.
- Before reading the notice, wait for the alert dialog to be gone. A role locator skips content that a mounted modal hides, which
  is the stall spec 531's verifier hit.

**Steps, once on Layouts and once on Overlays.**
1. **A row that offers Publish and Revert** (revision 1 Published, revision 2 Draft):
   - **Layouts**: `createPublishedLayout(page, name, cameraName)`. Then the row's "Edit (new draft)", which branches revision 2
     and opens the editor. Cancel the editor.
   - **Overlays**: `createOverlayDraft(page, name)`, then the row's Publish. Then "Edit (new draft)", which branches and
     navigates, and back to the list.
2. **A, the issue**:
   1. `refuseOnce(publish, 9001)`, then Publish. The notice contains `since version 9001`.
   2. `refuseOnce(revert, 9002)`. Revert, then confirm (on Layouts through "More actions").
   3. The notice contains `since version 9002` and not `9001`. Take a screenshot.
   4. Writes: 2, both `409`.
3. **B, archive then revert**: as A, with Archive (9003), then Revert (9004). The notice ends on `9004`. Writes: 2 more, both `409`.
4. **C, a later success clears it**:
   1. `refuseOnce(publish, 9005)`, then Publish. The notice contains `9005`.
   2. Revert, then confirm, with no route.
   3. The notice is gone (`getByRole('alert')` has count 0), and the row reads Draft.
   4. Writes: 2 more, a `409` and a `200`.
5. **Spec 531's refused path (Overlays only, record only)**: after A and B's refused reverts, record `document.activeElement`.
   Spec 531's FR4 expects the row's Revert button. Its verification could not observe a refusal; this costs nothing extra.
6. **Optional, the defect itself**: run step 2 once against a throwaway worktree at `origin/develop`, and record that the notice
   still reads `9001`. Do this only if a second boot is cheap, and say so either way. The RTL reds already show it.
7. **The note**: write `specs/532-the-notice-speaks-for-the-latest-change/verification.md`, with:
   - each step's notice text;
   - the write log with statuses;
   - the two step-A screenshots;
   - step 5's focus record;
   - the stack's PIDs and the lock times.

   **§IV: N/A, console only.** No kiosk tab: the server and the kiosk are unchanged. Then stop the stack you started and release
   the lock.

**Not observable here, said in advance**: screen-reader announcement of the changed alert text; browsers other than Chromium.

## Risks

- **H1 widens what layouts tests can set.** A future test that sets archive, branch or revert and does not reset it in its own
  `beforeEach` would leak within its file. Every existing layouts file sets only publish, and the two new files reset all four.
- **R1, RTK's timestamp** (spec, *Residuals*): typed, and observed in phase 5.
- **The order of `#3486` and this slice.** No line is shared, so the order does not matter (*Overlap with #3471*).
