# Implementation Plan: An operator in two fabs can create layouts and walls, and correct, rename and retire cameras

**Spec**: [spec.md](./spec.md) | **Tasks**: [tasks.md](./tasks.md) | **Issue**: #3310 | **Lane**: autonomous (ADR-0144)

## Summary

Frontend only. A multi-fab operator's console never names a fab on five writes, and on the read before one of them, so the server
refuses each with `400 *_FAB_REQUIRED`. The fix applies the console's existing precedent:
- **The two creates get a Fab picker**, shown only to an operator holding more than one fab. The chosen fab rides `?fabId=`.
- **The camera page passes the camera's own fab** to its three dialogs, but only for such an operator.

One shared hook is made total, so that the existing tests which mount these components with no `AuthProvider` keep passing
unmodified. No backend, contract, realm or AppHost change.

## Constitution and ADR check

| Rule | Status |
|---|---|
| §II value objects | Not engaged. No domain model changes. |
| §III bounded contexts | No backend change. The frontend reaches each context through its existing `apps/shared/src/api` client. |
| §IV latency budget | **N/A.** Console writes and one console read. No leg moves. |
| §VI Aspire | No new resource. |
| §VII observability | No new log, metric or span. |
| §Testing | Behaviour-changing, so **red** (R1-R14, T1-T2). Characterisation C1-C8 and I1-I4 are green before and after. **No existing test file is edited.** |
| ADR-0114 / ADR-0159 | Applied as the three existing pickers apply them. Inference stays server-side, and the console never picks for a multi-fab operator. |
| ADR-0179 | The address read runs under write resolution, so the correction dialog names the fab on the read as well as on the save. |
| ADR-0079 | `fabId` is not a form field and not in any Zod schema. It is state beside the form, as in the precedent. |
| ADR-0080 | The fabs come from the ID token's `groups` (`useAssignedFabs`), unchanged. |
| ADR-0113 / ADR-0142 / ADR-0143 | Unchanged. No `If-Match`, `Idempotency-Key` or retry behaviour moves. |
| ADR-0151 | The missing-fab refusal runs inside the already-guarded submit, as in `RegisterCameraDialog.tsx:66-88`. |
| ADR-0103 | I1-I4 run on the Aspire fixture. No Testcontainers. |
| ADR-0109 `[P]` | See *tasks.md*. US1 and US2 own disjoint files. US3 waits on #3465. |
| New ADR needed? | **No** (spec, *Governing decisions*). One record question goes to a human (spec, *Out of scope*, item 3). |

## Decisions this plan makes, and why each is not architecture

1. **Per call, not in the API layer** (spec, *Mechanism*). It is the precedent, and an API-layer resolution would be either a
   tie-break or a cache read.
2. **Only when the operator holds more than one fab** ([J1]). The creates' condition, applied to the camera writes. It keeps a
   single-fab request byte-for-byte as it is today, and the existing exact-argument tests stay unmodified.
3. **The page decides, and the dialogs carry the value** ([J2]). Each camera dialog gains an optional `fabId` prop. Without it, it
   behaves exactly as today.
4. **`useAssignedFabs` becomes total** ([J3]): `auth?.user?.profile`. This mirrors `LayoutEditorDialog.tsx:89-91`.
5. **Inline, mirrored picker** ([J4]). No new shared component. The layout dialog's state and markup live in `layoutEditor/`,
   which is that folder's convention.

## Where the change lives

### 0. Shared hook: `apps/shared/src/hooks/useAssignedFabs.ts` (foundational)

`:19-20` becomes `const auth = useAuth(); const claim = auth?.user?.profile?.['groups'];`. Add a one-line why: `useAuth()` is
`undefined` outside an `AuthProvider`, and tests mount without one. No other line changes. The sort, the dedup and the
`/fabs/` filter are untouched.

### 1. Shared API clients (foundational for US2 and US3)

`apps/shared/src/api/layouts.api.ts:88-99`:

```ts
/** `fabId` rides the query string; everything else is the body. */
export type CreateLayoutDraftArgs = CreateLayoutDraftInput & { fabId?: string };

createLayoutDraft: build.mutation<string, CreateLayoutDraftArgs>({
  query: ({ fabId, ...body }) => ({
    url: '',
    method: 'POST',
    ...(fabId !== undefined && fabId !== '' ? { params: { fabId } } : {}),
    body: { name: body.name, grid: body.grid, tiles: body.tiles },
  }),
  …
```

`apps/shared/src/api/walls.api.ts:100-107`: the same shape, with `CreateWallArgs = CreateWallInput & { fabId?: string }` and
the body `{ name, scenes }`. The body stays built from named fields, so nothing else can leak into it. The naming mirrors
`rules.api.ts:88-89` (`CreateRuleArgs`), and the `params` line mirrors `cameras.api.ts:192`.

`cameras.api.ts` does **not** change: all four camera calls already carry `fabId` (`:197-273`).

### 2. US1: `apps/management-cameras/src/features/cameras/`

- `CameraDetailPage.tsx`:
  - At the top level beside the other hooks, `const fabs = useAssignedFabs();` (import from `@smart-sentinel-eye/shared/hooks`).
    It must stay above every early return: rules of hooks.
  - Where `record` is known (`:175-190`), compute `const fabId = fabs.length > 1 ? record.fab : undefined;`, with a one-line why:
    the server infers a single fab and refuses to guess between two.
  - Pass `fabId={fabId}` to `EditCameraAddressDialog`, `RenameCameraDialog` and `RetireCameraDialog`.
  - `useGetCameraQuery` and `useRevocationFallback` are untouched. That read spans every fab the caller holds.
- `EditCameraAddressDialog.tsx`:
  - The props gain `fabId?: string`, with a doc line saying it is named only when the server cannot infer it.
  - The read at `:46` becomes `useGetCameraAddressQuery(fabId === undefined ? { cameraIdentifier } : { cameraIdentifier, fabId }, …)`.
  - `AddressForm` receives `fabId`, and the save at `:111` spreads it the same way.
  - Nothing else changes: the refusal banner, the `key`, the reset-on-open.
- `RenameCameraDialog.tsx:82` and `RetireCameraDialog.tsx:35`: an optional `fabId` prop, spread into the mutation argument only
  when defined. Each dialog's doc comment is untouched, apart from one line on the prop.

"Spread only when defined" keeps the argument object equal to today's for every caller that passes nothing. It also mirrors
`mustChooseFab ? { ...input, fabId } : input` (`RegisterCameraDialog.tsx:76`).

### 3. US2: `apps/management-web/src/features/walls/WallForm.tsx`

Mirror `RegisterCameraDialog.tsx` inline:
- `const fabs = useAssignedFabs(); const mustChooseFab = fabs.length > 1;`, plus `fabId` and `fabError` state;
- in `onSubmit` (`:77-83`), after the form validates: if `mustChooseFab && fabId === ''`, set "Choose which fab this wall belongs
  to." and return. Otherwise call `createWall(mustChooseFab ? { ...value, fabId } : value)`;
- the Fab `<select id="wall-fab-id">` goes after the Name field (`:92-94`), rendered only when `mustChooseFab`. Its `onChange`
  sets the value and clears the error.

No clear-on-close is needed. `WallForm` mounts inside `WallsPage`'s `Dialog` (`WallsPage.tsx:64-75`), and the shared `Dialog`
does not force-mount its content, so a close unmounts the form and its state.

### 4. US3: `apps/management-web/src/features/layouts/` (after #3465 has merged)

**New** `layoutEditor/useNewLayoutFab.ts`:

```ts
export function useNewLayoutFab(open: boolean): {
  fabs: readonly string[];
  mustChoose: boolean;
  fabId: string;
  choose: (fab: string) => void;   // sets the value and clears the error
  fabError: string | null;
  /** Refuses (sets the error) and answers false when a choice is required and missing. */
  confirm: () => boolean;
  /** `{ fabId }` when one must be named, otherwise `{}`. */
  fabArgument: () => { fabId?: string };
  clear: () => void;                // after a successful save
}
```

- It clears on close with the `wasOpen` render-time comparison in `RegisterCameraDialog.tsx:51-58`. That comment records why
  `react-hooks/set-state-in-effect` rules out an effect here.
- The exact member names are the engineer's to choose. The behaviour is what is fixed.

**New** `layoutEditor/NewLayoutFabField.tsx` renders the `FormField` and `<select id="layout-fab-id">` of
`RegisterCameraDialog.tsx:102-121`, and nothing when `!mustChoose`. It follows `CameraFilterField.tsx`'s shape.

`LayoutEditorDialog.tsx` (shared with #3465) gets three edits:
1. the import, and `const newLayoutFab = useNewLayoutFab(open);` beside the other hook calls;
2. `newLayoutFab` passed to `useLayoutEditorForm`;
3. `<NewLayoutFabField … />` immediately after the Name field, inside the existing `{!isEdit && (…)}` branch, or as a sibling
   guarded the same way.

#3465 does not change the Name block. The edit-mode instance never renders the field.

`layoutEditor/useLayoutEditorForm.ts` (shared with #3465) gets one new input and three lines in the **create** branch only:
- `if (!newLayoutFab.confirm()) return;`
- `createLayoutDraft({ name: value.name, grid: value.grid, tiles, ...newLayoutFab.fabArgument() })`;
- `newLayoutFab.clear()` beside `reset(EMPTY_CREATE)`.

The edit branch is untouched.

### Not touched

- `cameras.api.ts`, `RegisterCameraDialog.tsx`, `CamerasPage.tsx`.
- `RuleDialog.tsx`, `SystemVariableDialog.tsx`, and their pages.
- `LayoutsPage.tsx`, `useSaveGate.ts`, `useLayoutChain.ts`, `layoutEditTarget.ts`, `useDraftSeed.ts`, `useCameraPicker.ts`,
  `GridDesigner.tsx`.
- `WallsPage.tsx`, `WallDetailPage.tsx`.
- Everything under `src/`, `e2e/**`, `docs/adr/**`, `.specify/**`.
- Every existing test file.

## Overlap with #3465 (spec 524, parked, waiting on CI)

| File | #3465 changes it | This slice changes it | How |
|---|---|---|---|
| `apps/management-web/src/features/layouts/LayoutEditorDialog.tsx` | yes (hooks, notice, fieldset, Save) | **yes** | three edits, none inside #3465's hunks (the Name block is untouched by #3465) |
| `apps/management-web/src/features/layouts/layoutEditor/useLayoutEditorForm.ts` | yes (`seed` input, `defaultValues`) | **yes** | one input and the create branch only |
| `LayoutEditorDialog*.test.tsx` (`.test`, `ChainAnnouncement`, `ChainRecovery`, `ChainRetention`, `Gaps`, `SaveGate`, `SubmitGuard`; new `NotDraft`) | yes | **no**: run as characterisation, unmodified | |
| `LayoutsPage.tsx`, `LayoutsPageArchive.test.tsx`, new `LayoutsPageEditDraft.test.tsx` | yes | **no**: the test files run unmodified | |
| `layoutEditTarget.ts`, `useLayoutChain.ts`, `useSaveGate.ts`, new `useDraftSeed.ts` | yes | **no** | |
| `e2e/layouts.spec.ts` | yes | **no**: runs in CI unmodified | |

**New files in the same folder**, with no conflict: `layoutEditor/useNewLayoutFab.ts`, `layoutEditor/NewLayoutFabField.tsx` and
`LayoutEditorDialogFab.test.tsx`. **The last is modelled on the post-#3465 `LayoutEditorDialog.test.tsx` harness**. #3465 changes
that harness (its edit mode now waits for its seed), so the file is written only after #3465 has merged.

**Ordering**: US1, US2 and the shared changes are written and committed first. Then the branch rebases onto `origin/develop` with
#3465 in it, and US3 follows.

## Tests

Colour: **red** (behaviour-changing). Ambiguity resolves to red (CLAUDE.md).

### Red by assertion (typecheck against unchanged code; committed in the red commit)

| ID | File (new unless noted) | Name | Red today because |
|---|---|---|---|
| **R1** | `apps/shared/src/hooks/useAssignedFabs.test.tsx` | `Answers no fabs when no AuthProvider is mounted` | `TypeError: Cannot read properties of undefined (reading 'user')` |
| **R2** | `apps/management-cameras/src/features/cameras/CameraDetailPageFab.test.tsx` | `Retires a camera in its own fab for an operator holding two` | `retireCamera` called with `{ cameraIdentifier }`, no `fabId` |
| **R3** | same | `Renames a camera in its own fab for an operator holding two` | no `fabId` |
| **R4** | same | `Reads the full address in the camera's own fab for an operator holding two` | the open-dialog call's argument is `{ cameraIdentifier }` |
| **R5** | same | `Saves a corrected address in the camera's own fab for an operator holding two` | no `fabId` |
| **R6** | `apps/management-web/src/features/walls/WallFormFab.test.tsx` | `Asks an operator holding two fabs which fab the wall belongs to, offering only theirs` | no element labelled `/^fab$/i` |
| **R7** | same | `Refuses to save a wall with no fab chosen for an operator holding two` | `createWall` is called |
| **R8** | same | `Sends the chosen fab with the new wall` | no Fab field to choose from |
| **R9** | same | `Clears the missing-fab message as soon as a fab is chosen` | no message |
| **R10** | `apps/management-web/src/features/layouts/LayoutEditorDialogFab.test.tsx` (after #3465) | `Asks an operator holding two fabs which fab a new layout belongs to, offering only theirs` | no element labelled `/^fab$/i` |
| **R11** | same | `Refuses to save a new layout with no fab chosen for an operator holding two` | `createLayoutDraft` is called |
| **R12** | same | `Sends the chosen fab with the new layout` | no Fab field |
| **R13** | same | `Clears the missing-fab message as soon as a fab is chosen` | no message |
| **R14** | same | `Forgets the chosen fab when the dialog is closed and opened again` | no Fab field |

### Harness rules for the new RTL files

- **Auth**: `vi.mock('react-oidc-context', …)` with a hoisted, mutable `groups` value. Default it to
  `['/fabs/munich', '/fabs/dresden']` and reset it in `beforeEach`. This is the shape of `RuleDialog.test.tsx:122-124, 190`. R1 and
  C1 use the same mock, with a mutable value that is `undefined` for R1. That simulates `useAuth()` outside a provider exactly.
- **US1**: mock `cameras.api`. `useGetCameraQuery` returns one `Registered` record with `fab: 'dresden'` and `version: 7`.
  `useGetCameraAddressQuery` is a spy returning `{ currentData: { rtspUrl: …, version: 7 }, isError: false }`. The three mutation
  hooks are spies returning `[fn, { isLoading: false, error: undefined, reset: vi.fn() }]`, with `fn` resolving
  `{ data: undefined }`. The `useAuth` mock's `user` carries `access_token` as well as `profile.groups`, because the page reads
  the token (`CameraDetailPage.tsx:23-28`). Mock `CameraViewer` as `CameraDetailPage.test.tsx:82` does. Drive the page's own controls: **Rename**,
  **Correct the address**, **Retire camera**, then each dialog's Save or confirm. The page button and the confirmation are both
  labelled "Retire camera" (`CameraDetailPage.tsx:142-144`, `RetireCameraDialog.tsx:57`), so scope the confirming click
  `within(screen.getByRole('alertdialog'))`. R4 asserts the argument of the call made with `skip: false`. The dialog is always
  mounted, so earlier calls carry `skip: true`.
- **US2**: model it on `WallForm.test.tsx:17-60`: the `createWall` spy, the `useListLayoutsQuery` stub with two Published layouts,
  and the app `store`.
- **US3**: model it on the **post-#3465** `LayoutEditorDialog.test.tsx`: its `layouts.api`, `cameras.api` and `overlays.api`
  mocks, a known camera so Save can fire, and its edit-mode seed setup for C8.
- Every wait is a condition (`findBy…` / `waitFor`), never a tick count (ADR-0150).

### Type-red ("T"): red by assertion under Vitest, committed with their fix

Vitest strips types, so these run and fail **by assertion** on unchanged code. That makes them valid red evidence. `tsc` rejects
the `fabId` they pass until the input types gain it, so they cannot sit in the red commit (each commit must pass `tsc`). They are
written in the working tree, run red, quoted (the Vitest failure and the `tsc` error), and committed with the API change.

| ID | File | Name | Red today because |
|---|---|---|---|
| **T1** | `apps/shared/src/api/layouts.fab.test.ts` | `createLayoutDraft names a chosen fab on the query string and keeps it out of the body` | the request URL has no `fabId` |
| **T2** | `apps/shared/src/api/walls.fab.test.ts` | `createWall names a chosen fab on the query string and keeps it out of the body` | the same |

Harness: `configureStore` with the one API, plus `vi.stubGlobal('fetch', …)` returning `201` with a JSON identifier. Read
`new URL(request.url).searchParams.get('fabId')` and `await request.json()`. This is the `cameras.api.test.ts:1-60` pattern,
including `vi.stubEnv('VITE_API_GATEWAY_URL', …)` before the dynamic import.

### Characterisation (green before and after; nothing in them changes)

| ID | Where | What it pins |
|---|---|---|
| **C1** | `useAssignedFabs.test.tsx` | `Reads the fab groups from the ID token, deduplicated and sorted, ignoring other groups`. Input: `['/fabs/munich', '/departments/x', '/fabs/dresden', '/fabs/munich']`. Output: `['dresden', 'munich']`. It also takes the space-separated string form. |
| **C2** | `layouts.fab.test.ts` | `createLayoutDraft with no fab sends no query string and the same body as before`: `url.search === ''`, and the body is exactly `{ name, grid, tiles }`. |
| **C3** | `walls.fab.test.ts` | The same for `createWall`: the body is `{ name, scenes }`. |
| **C4** | `apps/shared/src/api/cameras.fab.test.ts` | `it.each` over `changeCameraAddress`, `renameCamera`, `retireCamera` and `getCameraAddress`. A given fab rides `?fabId=`, and with none there is no query string. This pins the existing mapping (`cameras.api.ts:208-261`) that US1 relies on. |
| **C5** | `CameraDetailPageFab.test.tsx` | `it.each` over one fab (`['/fabs/dresden']`) and none (`[]`). The four calls' arguments are exactly `{ cameraIdentifier }`, `{ cameraIdentifier, rtspUrl, version: 7 }`, `{ cameraIdentifier, name, version: 7 }` and `{ cameraIdentifier }`. |
| **C6** | `WallFormFab.test.tsx` | `it.each` over one fab and none: there is no Fab field, and `createWall` is called with exactly `{ name, scenes }`. |
| **C7** | `LayoutEditorDialogFab.test.tsx` | `it.each` over one fab and none: there is no Fab field, and `createLayoutDraft` is called with exactly `{ name, grid, tiles }`. |
| **C8** | same | `Neither asks for nor sends a fab when an operator holding two edits a draft`: there is no Fab field, and the edit mutation's argument is exactly today's. |
| **Existing** | unmodified | `RetireCameraDialog.test.tsx` (incl. `:100`), `RenameCameraDialog.test.tsx` (incl. `:73`), `RenameCameraDialogReset.test.tsx`, `EditCameraAddressDialog.test.tsx` (incl. `:91`, `:274`), `EditCameraAddressDialog.cache.test.tsx`, every `CameraDetail*.test.tsx`, `RegisterCameraDialog.test.tsx`, `CamerasPage*.test.tsx`; `WallForm.test.tsx`, `WallsPage*.test.tsx`; every `LayoutEditorDialog*.test.tsx` and `LayoutsPage*.test.tsx` (post-#3465); `RuleDialog.test.tsx`, `SystemVariableDialog.test.tsx`; `e2e/cameras.spec.ts`, `e2e/camera-detail.spec.ts`, `e2e/layouts.spec.ts` and the wall specs in CI. |

### Integration characterisation (Aspire fixture; green on arrival; no shard-filter edit)

| ID | Class (shard) | Name | Pins |
|---|---|---|---|
| **I1** | `tests/Integration.Tests/CameraCatalog/CameraFabResolutionIntegrationTests.cs` (shard-2) | `A_multi_fab_operator_naming_the_cameras_fab_renames_corrects_and_retires_it` | Register in dresden with `?fabId=dresden`. Then three `204`s: `PATCH` name, `PATCH` address (each with `If-Match` from `GET`) and `POST …/retire`, each with `?fabId=dresden`. Read back: the name, the address origin and `Decommissioned`. |
| **I2** | same | `A_multi_fab_operator_naming_no_fab_cannot_rename_correct_or_retire_a_camera` | Each of the three without `fabId` answers `400 CAMERA_FAB_REQUIRED`. This is #3310's premise on these routes. |
| **I3** | `tests/Integration.Tests/LayoutComposition/WallEndpointsTests.cs` (shard-1) | `A_multi_fab_operator_naming_one_of_their_fabs_creates_a_wall_in_it` | Two layouts published in dresden by `op-multi` (`PublishedLayoutAsync(…, "dresden")`, as `:269-271`), then `POST /walls?fabId=dresden` → `201`, and the wall's `fab` is `dresden`. |
| **I4** | same | `A_multi_fab_operator_naming_no_fab_cannot_create_a_wall` | The same request without `fabId` answers `400 LAYOUT_FAB_REQUIRED`. |

Reuse each class's existing clients and helpers. Poll on conditions against a wall-clock deadline (§Testing), never on fixed
sleeps. These four join classes already listed in `ci-shards/shard-1.filter` and `shard-2.filter`.

### Declared test edits

**None.** Every new test lives in a new file, or is a new method in an existing integration class (I1-I4). No existing assertion,
helper, mock or fixture changes.

### Counterfactuals (after green, each reverted, output quoted)

| ID | Mutation | Expected red |
|---|---|---|
| **M1** | `CameraDetailPage` passes `record.fab` whatever the operator holds | C5's one-fab row |
| **M2** | `CameraDetailPage` never passes a fab | R2-R5 |
| **M3** | `EditCameraAddressDialog` drops `fabId` from the read only | R4 only; R5 stays green |
| **M4** | `useAssignedFabs` back to `auth.user` | R1, **and** the existing `WallForm.test.tsx` and `LayoutEditorDialog.test.tsx` crash with `TypeError`. This shows why [J3] is needed. |
| **M5** | `createWall` puts `fabId` in the body instead of `params` | T2 |
| **M6** | `createLayoutDraft` likewise | T1 |
| **M7** | `WallForm` sends `fabs[0]` for an operator with one fab | C6's one-fab row. This pins "never guess". |
| **M8** | `useNewLayoutFab` does not clear on close | R14 |
| **M9** | The layout create skips `confirm()` | R11 |

## Commit plan (ADR-0030; each commit passes `tsc` and `lint` on its own)

1. `test(shared,management-cameras,management-web): an operator in two fabs names the fab on each write (red)`. Contains R1-R9 with
   C1-C6. It builds, and it leaves R1-R9 red until commits 2, 4 and 5 ("Builds is not passes", CLAUDE.md).
2. `fix(shared): useAssignedFabs answers no fabs outside an AuthProvider`. R1 turns green.
3. `feat(shared): layout and wall creates name a chosen fab on the query string`, with T1 and T2.
4. `fix(management-cameras): camera corrections and retirement name the camera's fab for an operator in two fabs`. R2-R5 turn
   green.
5. `fix(management-web): an operator in two fabs chooses the fab of a new wall`. R6-R9 turn green. Depends on 2 and 3.
6. `test(integration): an operator in two fabs names the fab on camera corrections and wall creation`. I1-I4, green on arrival.

   **Gate**: #3465 has merged. `git fetch && git rebase origin/develop`. The full suites are green, and C1-C6 are unmodified.
7. `test(management-web): an operator in two fabs names the fab of a new layout (red)`. Contains R10-R14 with C7 and C8.
8. `fix(management-web): an operator in two fabs chooses the fab of a new layout`. R10-R14 turn green. Depends on 2, 3 and 7.
9. `docs(spec): 529 …`: the ticks and the verification note.

## §IV

**N/A.** No leg. Everything that changes is a management-console request, plus one console read. No backend code changes, and the
writes these requests reach already exist for single-fab operators. No figure is claimed, and §IV's table does not change.

## Verification (phase 5)

Run under the lane stack lock. **Stack time on this machine is unreliable**: another project's test fixture (Yumney) sometimes
force-removes every Aspire container.
- If containers vanish mid-run (`docker ps` empty while the AppHost thinks it is up), record the time. Then stop, re-boot once, and
  restart from the current step.
- If it happens again, record the remaining steps as **not observed** and leave the task unticked. Do not fabricate a result.

Write the observations into `specs/529-an-operator-in-two-fabs-can-write/verification.md`. Do not reproduce any token or password:
name a seeded credential by its `SeededCredentials` constant.

1. **I1-I4 on the fixture.** Stop any running AppHost. Then run
   `dotnet test tests/Integration.Tests -c Release --filter "FullyQualifiedName~CameraFabResolutionIntegrationTests|FullyQualifiedName~WallEndpointsTests.A_multi_fab_operator"`.
   Quote the summary line, and the four results by name.
2. **Boot** the AppHost (`export PATH=$HOME/.dotnet:$PATH DOTNET_ROOT=$HOME/.dotnet`). Wait until keycloak, gateway,
   camera-catalog, layout-composition, management-web and management-cameras are Running and healthy.
3. **One fab (characterisation).** Sign in to the console as `operator` (munich only; `SeededCredentials.Operator`). Watch the
   browser's network panel, or the gateway's server spans in the Aspire dashboard (path and query).
   - Cameras: register `p529-munich` (no Fab field). Open it. **Correct the address**: the form loads. Save. Then **Rename** and
     **Retire camera**. Each succeeds, and **no** request carries `fabId`.
   - Layouts: **New layout** shows no Fab field. Save a draft using a munich camera: `POST /layouts`, no `fabId`, `201`.
   - Walls: if two munich layouts are Published, **New wall** shows no Fab field. Save: `POST /walls`, no `fabId`, `201`.
     Otherwise record "not exercised" for walls.
4. **Two fabs.** Sign out, then sign in as `op-multi@smart-sentinel-eye.test` (`SeededCredentials.OpMulti`). Steps run in this
   order, because the camera is retired last.
   1. Cameras: **Register** `p529-dresden`, choosing Fab **dresden** (the existing picker). Record its identifier.
   2. Layouts: **New layout** shows a Fab field with "Choose a fab…", `dresden` and `munich`. **Save as draft** with a name and the
      dresden camera but no fab: "Choose which fab this layout belongs to." appears, and no request is sent. Choose **dresden**,
      and the message clears. Save: `POST /layouts?fabId=dresden` → `201`. `GET /layouts/{id}` shows `fab: dresden`. Create a
      second one the same way, and **Publish** both (unchanged; publish accepts no fab).
   3. Walls: **New wall** shows a Fab field. Choose **dresden**, pick the two layouts and save: `POST /walls?fabId=dresden` →
      `201`, and the wall detail shows `dresden`.
      - *(Optional, the PD-1 residual)*: New wall with **munich** and a dresden scene answers `400 WALL_SCENE_OTHER_FAB`, shown in
        the form.
   4. Cameras: open `p529-dresden`.
      - **Correct the address**: `GET /cameras/{id}/address?fabId=dresden` → `200`, and the form shows the address. Save:
        `PATCH /cameras/{id}?fabId=dresden` → `204`.
      - **Rename**: `PATCH …?fabId=dresden` → `204`.
      - **Retire camera**: `POST /cameras/{id}/retire?fabId=dresden` → `204`.
      - `GET /cameras/{id}` shows the new name, the new address origin, `Decommissioned` and `fab: dresden`.
5. **No fab**: there is no seeded principal. Record "pinned by C1, C5-C7; not observable on the stack".
6. **Before the fix** (optional): on `d5c956aa`, step 4.2 has no Fab field. Save answers
   `400 LAYOUT_FAB_REQUIRED` "…name the one this applies to with ?fabId=.". Step 4.4's **Correct the address** shows the same
   refusal instead of a form. The reds already show this, so it is optional.
7. Write the §IV line ("N/A, no leg"). Then stop the stack and release the lock.

## Risks

- **#3465 changes the layout dialog harness again before it merges.** US3's test file is written after the merge, from the merged
  harness, so it is not affected.
- **R-token, R-revoked, R-cross-fab** (spec, *Residuals*): stated and accepted. None needs a decision for this slice beyond PD-1.
- **The 19+ provider-less test files** depend on [J3] landing before commits 5 and 8. The commit order enforces it, and M4 shows
  the dependency.
- **I1-I4 need the stack.** CI runs them on shard-1 and shard-2 regardless. Locally they run once, in phase 5's session.
