# Feature Specification: An operator in two fabs can create layouts and walls, and correct, rename and retire cameras

**Feature Branch**: `fix/3310-multi-fab-writes` (cut from `origin/develop` at `d5c956aa`, nothing stacked)

**Created**: 2026-12-15

**Status**: Implemented and verified (`verification.md`). No `[NEEDS CLARIFICATION]` markers remain. One product decision is open, **PD-1**, and it does not
block this slice: the slice is the recommended option, and the other options only add work to it (*PD-1*). Judgement calls are
marked **[J1]**-**[J6]**. Assumptions are marked **[ASSUMPTION]**.

**Issue**: #3310. **Lane**: autonomous (ADR-0144), `agent:ready`. **Base**: `d5c956aa`. Phase 4 rebases onto `origin/develop`
first.

**Input**: "Frontend: operators assigned to more than one fab cannot create layouts or walls, or edit, rename or retire cameras"
(#3310).

**Phase 4a colour**: **red** (behaviour-changing: a multi-fab operator's write now names a fab). Everything that must not move is
characterisation and stays green **unmodified**. No existing test is edited (plan, *Declared test edits*: none).

**Governing decisions**:
- **ADR-0114** (single-fab inference) and its decision table. A caller holding exactly one fab who names none has it inferred. A
  caller holding several who names none is refused `400 *_FAB_REQUIRED`. A named fab the caller lacks is `403`. A caller holding
  none is `403`. *Alternatives Considered* rejects picking one for a multi-fab caller ("silently places a rule in a fab the operator
  did not choose") and rejects a per-session "current fab". The server's implementation is `FabResolution.ResolveForWriteAsync`
  (`src/ServiceDefaults/Authorization/FabResolution.cs:49-88`).
- **ADR-0159**: one realm per deployment, and a principal may hold several fabs. The maintainer confirmed multi-fab as real. The
  realm seeds `op-multi@smart-sentinel-eye.test` in `/fabs/munich` and `/fabs/dresden`.
- **ADR-0179**: a camera's full address is read only on the write route, under write resolution. That is why the correction dialog's
  read needs the fab too.
- **The console precedent** (specs 013, 014, 015; spec 231 for the error-clearing): `RegisterCameraDialog.tsx:21-27, 66-76,
  102-121`, `RuleDialog.tsx:55-62, 170-179, 202-224` and `SystemVariableDialog.tsx:28-34, 70-79`. An operator holding one fab is
  never asked. One holding several picks from their own fabs, with no default. Saving with none chosen is refused in the dialog.
  `fabId` rides the query string, not the body. A row write echoes the row's own fab (`RulesPage.tsx:132, 214`,
  `SystemVariablesPage.tsx:103, 234`).
- **ADR-0080** (`react-oidc-context`; `useAssignedFabs` reads `groups` from the ID token). **ADR-0074/0075** (the two consoles,
  RTK Query). **ADR-0079** (RHF + Zod; `fabId` is deliberately not a form field). **ADR-0151** (the submit guard). **ADR-0113**
  (`If-Match`, unchanged). **ADR-0143** (`POST`/`PATCH` not retried, unchanged). **ADR-0103** (integration tests on the Aspire
  fixture). **ADR-0139/0144** (red first, the lane). **ADR-0109** (`[P]`). **ADR-0036** (smallest change). **ADR-0053** (test names).

**New ADR needed**: **No.** The backend is unchanged. The console applies ADR-0114's table the way three dialogs already do. One
record question is raised for a human, and this slice does not depend on its answer (*Out of scope*, item 3).

**Latency budget (§IV): N/A.** No leg. These are management-console writes and one console read. No backend code changes, and
nothing on the event → overlay path moves.

## The issue's claims, checked (`d5c956aa`, by reading)

| # | Claim in #3310 | Verdict | Evidence |
|---|---|---|---|
| 1 | The backend answers `400 *_FAB_REQUIRED` when a multi-fab caller names no fab | **True** | `FabResolution.cs:84-87`. Pinned for layouts by `LayoutFabScopingIntegrationTests.cs:52-63` and for camera register by `CameraFabResolutionIntegrationTests.cs:40`. |
| 2 | `layouts.api.ts:88-99` and `walls.api.ts:100-107` never send `fabId` | **True** | Both build the body from named fields and set no `params`. Neither input type has a `fabId`. The endpoints resolve the fab for writes (`LayoutEndpoints.Commands.cs:29, 50`, `WallEndpoints.Commands.cs:30, 51`). |
| 3 | The camera dialogs never send `fabId` (`EditCameraAddressDialog.tsx:46, 111`, `RenameCameraDialog.tsx:82`, `RetireCameraDialog.tsx:35`) | **True** | The API client already accepts `fabId` on all four calls (`cameras.api.ts:208-273`). The dialogs never pass it, and `CameraDetailPage.tsx:175-190` passes them no fab. The endpoints resolve the fab for writes (`CameraEndpoints.cs:261, 304`). |
| 4 | Line 46 is a write | **Partly** | `:46` is the **address read** the dialog makes on open. It runs under write resolution (`CameraEndpoints.Reads.cs:70-77`, ADR-0179), so a multi-fab operator gets the 400 there and **never sees the form**. `CameraAddressReadIntegrationTests.cs:178-188` pins both the 400 and the success with `?fabId=dresden`. |
| 5 | `op-multi` "gets 'name the one this applies to with ?fabId=' on every one of these writes, with no way to comply" | **True** | That is `FabResolution.cs:86`'s detail, and no control in either console lets them name one. |
| 6 | Rules and variables already have a fab picker | **True** | See *Governing decisions*. `RegisterCameraDialog` has one too, and the issue does not mention it. |
| 7 | Suggested fix: pass `CameraDetail.fab` from the camera dialogs, and add `fabId` and the `useAssignedFabs` picker to the two creates | **Adopted** | With one refinement: the fab is named only when the operator holds more than one ([J1]). |
| 8 | "Consider resolving the fab once in the shared API layer" | **Rejected** | *Mechanism*, below. |

## Scope: every fab-scoped write the consoles make

Swept by finding every caller of `FabResolution` in `src`, and every RTK mutation in `apps`. Seven contexts call `FabResolution`,
and five of them resolve writes: Automation, SystemVariables, CameraCatalog, LayoutComposition and EventIngestion.
Write clients live only in `apps/shared/src/api/`. No app defines its own, and the only other `POST`s are WHEP and the latency
beacon.

| Write (endpoint) | Console caller | Fab today | Verdict |
|---|---|---|---|
| `POST /layouts` | `useLayoutEditorForm.ts:86` (`LayoutEditorDialog`, create) | none | **In scope (US3)** |
| `POST /walls` | `WallForm.tsx:78` | none | **In scope (US2)** |
| `GET /cameras/{id}/address` (the read before a correction) | `EditCameraAddressDialog.tsx:46` | none | **In scope (US1)** |
| `PATCH /cameras/{id}` (address) | `EditCameraAddressDialog.tsx:111` | none | **In scope (US1)** |
| `PATCH /cameras/{id}` (name) | `RenameCameraDialog.tsx:82` | none | **In scope (US1)** |
| `POST /cameras/{id}/retire` | `RetireCameraDialog.tsx:35` | none | **In scope (US1)** |
| `POST /cameras` | `RegisterCameraDialog.tsx:76` | picker | Not affected |
| `POST /rules`; `…/publish`, `…/archive`, `…/dry-run` | `RuleDialog.tsx:179`; `RulesPage.tsx:132, 214`, `DryRunPanel.tsx:36` | picker; row `fab` | Not affected |
| `POST /system-variables`; value, archive | `SystemVariableDialog.tsx:79`; `SystemVariablesPage.tsx:103, 234` | picker; row `fab` | Not affected |
| `POST /event-types` (promote) | `HeldEventTypesPage.tsx:71` → `eventTypes.api.ts:32` | row `fab` | Not affected |
| Layout publish, archive, branch, edit draft, revert; wall edit scenes, switch | `layouts.api.ts:112-167`, `walls.api.ts:118-133` | none | **Not affected.** These address an existing layout or wall and accept no `fabId`: they span the caller's fabs (`LayoutCompositionFabResolution.cs:52-67`; `LayoutEndpoints.Commands.cs:134, 180, 212, 270, 316`; `WallEndpoints.Commands.cs:134, 184`). |
| Overlay writes | `overlays.api.ts:114-185` | none | Not affected. Overlays are fab-neutral (ADR-0115), and no overlay endpoint resolves a fab. |
| EventIngestion: retire event type, event sources, webhook integrations, manual events | none | n/a | No console caller (`EventTypesEndpoints.cs:236`, `EventSourcesEndpoints.cs:154, 270, 327`, `WebhookIntegrationsEndpoints.cs:107`, `EventsEndpoints.Writes.cs:101`). |
| Identity: kiosk enrol and revoke, device register and revoke | none | n/a | No console caller. These require `fabId` from every caller, including single-fab ones (`KiosksEndpoints.cs:126, 140`, `DevicesEndpoints.cs:126, 140`). |

### Read paths with the same defect

**One, and it is in scope**: the address read in row 3, because it is the first step of the correction write. Every other console
read spans the caller's fabs when none is named (`FabResolution.ResolveForReadAsync`, `:94-120`). That includes `GET /cameras/{id}`,
`GET /layouts/{id}`, `GET /walls/{id}` and every listing. By-name reads that can answer `*_FAB_AMBIGUOUS` (`GET /rules/{name}`,
`GET /system-variables/{name}`) have no console caller outside a row that already carries its fab. **No read-path follow-up is
filed.**

## Mechanism

**Per call, following the precedent. The shared API layer does not resolve the fab.**

- **Creates take the fab from a picker.** There is nothing to resolve: a multi-fab operator must choose, and ADR-0114 rejects every
  tie-break. An API layer that picked one would be exactly that tie-break.
- **Camera writes take the camera's own fab** (`CameraDetail.fab`). The server returns a camera only when the caller holds its fab,
  so the value is always one of theirs (`cameras.api.ts:44-50`).
  - Resolving it in the API layer would mean reading the camera's fab out of the RTK cache. A cache miss would then degrade silently
    to a request without one. `gateway.ts` records the same objection to taking `If-Match` versions from the cache, and
    `cameras.api.ts:217-220` repeats it.
  - It would also put auth state inside `gatewayBaseQuery`, which no client does today.
- **[J1] The fab is named only when the operator holds more than one.** This is the creates' condition (`mustChooseFab`), applied to
  the camera writes. It is not the row writes' "always echo the fab" (`RulesPage.tsx:132`). Three reasons:
  1. Rules and variables are addressed by **name**, which is unique per fab and not globally, so their fab disambiguates the resource
     (`rules.api.ts:63-69`). A camera is addressed by a global identifier, and its fab adds nothing for a caller the server can infer
     for.
  2. For a single-fab caller, naming the fab is **not** a no-op. Take an operator moved from munich to dresden mid-session. Today
     their correction is resolved in dresden and answers `404`. Named, it is guarded on munich and answers `403`. The brief requires
     single-fab and zero-fab callers to behave exactly as today.
  3. The existing dialog tests pin the exact single-fab arguments with no `fabId`: `RetireCameraDialog.test.tsx:100`,
     `RenameCameraDialog.test.tsx:73`, `EditCameraAddressDialog.test.tsx:91, 274`. Under characterisation they must pass unmodified.
- **[J2] The page decides; the dialogs only carry the value.** `CameraDetailPage` holds both the record and the auth context, and it
  passes `fabId` to the three dialogs only for a multi-fab operator. The dialogs take an optional `fabId` and put it on their calls
  when it is present. They stay auth-unaware, and their tests stay as they are.
- **[J3] `useAssignedFabs` answers `[]` when no `AuthProvider` is mounted.** Today it throws at `auth.user` (`useAssignedFabs.ts:20`),
  because `react-oidc-context` 3.3.1's `useAuth()` returns `undefined` outside a provider. At least 19 existing test files mount the
  layout dialog or the wall form with no provider and no `useAuth` stub: 11 `LayoutEditorDialog*.test.tsx`, 7 `LayoutsPage*.test.tsx`
  and `WallForm.test.tsx`. Hardening the hook keeps them unmodified. Stubbing `useAuth` in each of them would edit every one. The
  precedent is `LayoutEditorDialog.tsx:89-91`, which already reads `auth?.user` for exactly this reason. In production a provider is
  always mounted, so nothing changes there.

## PD-1: a product decision for a human (open; does not block this slice)

**Should the choices in each create narrow to the chosen fab?** Both creates are refused server-side when a choice is in another
fab. A layout's tile cameras must be in the layout's fab (`CreateLayoutDraftCommandHandler.cs:29-39`, `LAYOUT_TILE_CAMERA_OUTSIDE_FAB`).
A wall's scenes must be in the wall's fab (`CreateWallCommandHandler.cs:56-71`, `WALL_SCENE_OTHER_FAB`). Today the camera picker and
the scene list both span every fab the operator holds. The analogous choice in the rule editor (spec 296, A4: narrow a rule's walls
to the rule's fab) was **confirmed by the user** (`specs/296-the-rule-that-turns-the-wall/plan.md:251`). So this is a product
decision, and the lane does not make it.

| Option | What it means | Cost |
|---|---|---|
| **(a) Not in this slice (recommended)** | The picker names the fab, and the choices stay as today. A cross-fab choice is refused by the server, and the dialog shows the refusal in its existing error line. | None beyond this slice. The residual (R-cross-fab, below) is that the server's detail names identifiers, not camera or layout names. Camera options are qualified by fab only when two share a name (`GridDesigner.tsx:317`, `cameraLabel`). Published layouts carry no fab at all (`LayoutDto.cs:55-62`). |
| (b) Narrow the layout's cameras only | Pass the chosen fab to `listAllCameraChoices`, which already accepts one (`cameras.api.ts:318-345`). | It touches `useCameraPicker.ts` and spec 055's retained options. Three questions need answers first: what to offer before a fab is chosen, what happens to tiles that hold a camera from a previously chosen fab, and whether a fab change clears them (as `RuleDialog` clears the wall). |
| (c) Narrow both | (b), plus the wall's scenes. | The Published listing returns no chains and no fab per entry (`ListLayoutsQueryHandler.cs:32-45`). So it needs either `?fabId=` on `listLayouts`, which changes its argument shape for every caller, or a fab on `PublishedLayoutDto`. |

**Recommendation: (a)**, with (b) and (c) as one follow-up issue. Today the write is impossible. Under (a) it is possible, and a
mistake is refused rather than filed in the wrong plant. Options (b) and (c) only add to this slice, so choosing either later
invalidates no task here.

## User Scenarios & Testing

Three stories, of equal value. **The priorities are delivery order, not value.** US1 touches no file PR #3465 touches. US2 needs the
shared hook and the walls client. US3 touches two of #3465's files, and its implementation waits until #3465 has merged (plan,
*Overlap with #3465*).

### User Story 1: An operator in two fabs corrects, renames and retires a camera (Priority: P1)

`op-multi` opens a dresden camera's page. **Correct the address** loads the full address, and Save applies it. **Rename** applies.
**Retire camera** applies. Each request names `dresden`. An operator in one fab sees exactly what they see today.

**Independent test**: `CameraDetailPageFab.test.tsx` (R2-R5, C5) drives the real page and the real dialogs, with the mutation and
query hooks spied. Integration tests I1 and I2 pin the server's half. Phase 5 signs in as `op-multi` and performs all four.

```gherkin
Scenario: happy — op-multi corrects a dresden camera's address
  Given op-multi holds munich and dresden, and camera C is in dresden at version 7
  When they open Correct the address on C's page
  Then the address is read with fabId dresden, and the form shows it
  When they change the address and save
  Then the PATCH carries fabId dresden and If-Match "7", and the dialog closes

Scenario: happy — op-multi renames and retires a dresden camera
  When they rename C, then retire C
  Then each request carries fabId dresden, and each succeeds

Scenario: unchanged — an operator in one fab
  Given operator holds munich only, and camera M is in munich
  When they correct, rename and retire M
  Then no request carries fabId, exactly as today

Scenario: unchanged — an operator in no fab
  Given a caller holding no fab group
  Then no request carries fabId, and the server answers 403 as today

Scenario: conflict — a stale version is still a stale version
  Given C moved to version 8 after op-multi opened Rename at version 7
  When they save
  Then the server answers 412 CAMERA_VERSION_STALE, and the dialog shows today's reload advice

Scenario: auth — the camera's fab is taken away mid-session
  Given op-multi loses dresden after opening C's page
  When they retire C
  Then the request still names dresden, the server answers 403 RESOURCE_FAB_NOT_AUTHORIZED, and the dialog shows the refusal
```

### User Story 2: An operator in two fabs creates a wall in the fab they choose (Priority: P2)

**Independent test**: `WallFormFab.test.tsx` (R6-R9, C6), API tests T2 and C3, and integration tests I3 and I4. Phase 5 does the same
as `op-multi`.

```gherkin
Scenario: happy
  Given op-multi holds munich and dresden
  When they open New wall
  Then a Fab field offers "Choose a fab…", dresden and munich, with nothing chosen
  When they choose dresden, name the wall, pick two dresden layouts and save
  Then POST /walls carries fabId dresden on the query string and not in the body, and the new wall is in dresden

Scenario: bad request — no fab chosen
  When op-multi saves a valid wall with no fab chosen
  Then the dialog says "Choose which fab this wall belongs to." and sends nothing
  When they choose a fab
  Then the message is gone

Scenario: bad request — a scene from the other fab (PD-1 residual)
  When op-multi chooses munich and picks a dresden layout
  Then the server answers 400 WALL_SCENE_OTHER_FAB, and the form shows it

Scenario: unchanged — one fab or none
  Given an operator holding munich only, or none
  Then New wall shows no Fab field, and POST /walls carries no fabId
```

### User Story 3: An operator in two fabs creates a layout in the fab they choose (Priority: P3)

**Independent test**: `LayoutEditorDialogFab.test.tsx` (R10-R14, C7, C8) and API tests T1 and C2. The server half is already pinned
(`LayoutFabScopingIntegrationTests.cs:52-73`). Phase 5 does the same as `op-multi`.

```gherkin
Scenario: happy
  Given op-multi holds munich and dresden
  When they open New layout
  Then a Fab field follows Name, offering "Choose a fab…", dresden and munich, with nothing chosen
  When they choose dresden, fill the grid with dresden cameras and save as draft
  Then POST /layouts carries fabId dresden on the query string and not in the body, and the layout is in dresden

Scenario: bad request — no fab chosen
  When op-multi saves a valid new layout with no fab chosen
  Then the dialog says "Choose which fab this layout belongs to." and sends nothing
  When they choose a fab
  Then the message is gone

Scenario: the choice does not outlive the dialog
  Given op-multi chose dresden and closed New layout without saving
  When they open it again
  Then nothing is chosen

Scenario: editing a draft is unchanged
  Given op-multi edits a draft of a dresden layout
  Then no Fab field is shown, and the PATCH carries no fabId (the endpoint accepts none)

Scenario: bad request — a camera from the other fab (PD-1 residual)
  When op-multi chooses munich and puts a dresden camera on a tile
  Then the server answers 400 LAYOUT_TILE_CAMERA_OUTSIDE_FAB, and the dialog shows it

Scenario: unchanged — one fab or none
  Then New layout shows no Fab field, and POST /layouts carries no fabId
```

## Requirements

- **FR-001** When the signed-in operator holds **more than one** fab, the camera page names the camera's own fab (`CameraDetail.fab`)
  as `fabId` on four calls: the address read the correction dialog makes on open, the address save, the rename and the retire.
- **FR-002** When the operator holds one fab or none, those four calls are exactly as today and carry no `fabId`.
- **FR-003** When the operator holds more than one fab, **New layout** and **New wall** each show a **Fab** field. It is a native
  `<select>` labelled "Fab", with the placeholder "Choose a fab…" and nothing chosen. It offers only the operator's fabs, sorted.
  The markup mirrors `RegisterCameraDialog.tsx:102-121`. In New layout it follows Name, in create mode only. In New wall it follows
  Name.
- **FR-004** Saving with no fab chosen is refused in the dialog, and nothing is sent. The message is "Choose which fab this layout
  belongs to." or "Choose which fab this wall belongs to.". The check runs where the precedent runs it, after the form validates
  ([J5]). Choosing a fab clears the message (spec 231).
- **FR-005** The chosen fab is sent as `?fabId=` on `POST /layouts` and `POST /walls`, and never in the body. `createLayoutDraft` and
  `createWall` take an optional `fabId` and set `params` only when it is non-empty. This mirrors `registerCamera`
  (`cameras.api.ts:185-194`).
- **FR-006** The choice does not outlive the dialog: closing forgets it, and so does a successful save. New layout stays mounted
  between opens, so it clears on close, as `RegisterCameraDialog.tsx:51-58` does. New wall's form unmounts with its dialog.
- **FR-007** When the operator holds one fab or none, neither dialog shows a Fab field, and neither create carries `fabId`. Neither
  guesses the operator's one fab (`RuleDialog.test.tsx:290-301`).
- **FR-008** Editing a layout draft, and every other layout and wall write, is unchanged. None accepts a fab
  (`LayoutCompositionFabResolution.cs:52-67`).
- **FR-009** `useAssignedFabs` returns `[]` when no `AuthProvider` is mounted, instead of throwing. With a provider it returns
  exactly what it returns today ([J3]).
- **FR-010** No backend, contract, realm or AppHost change. The server's decision table stays the authority. The console names only
  a fab from the operator's own ID token, or the camera's own fab, and the server still guards it (`FabResolution.cs:60-64`).
- **FR-011** Every new-behaviour test is observed failing first, and the failure is quoted in the PR (ADR-0139). Characterisation
  tests are green before and after, and **no existing test file is edited**.
- **FR-012** Comments are a short why. Source carries no spec, task or issue numbers (CLAUDE.md).

### Non-negotiable non-changes

- `apps/shared/src/api/cameras.api.ts`: no change. It already carries `fabId` on all four camera calls.
- `RegisterCameraDialog`, `RuleDialog`, `SystemVariableDialog`, `RulesPage` and `SystemVariablesPage`: no change.
- `LayoutsPage.tsx`, `useSaveGate.ts`, `useLayoutChain.ts`, `layoutEditTarget.ts`, `useCameraPicker.ts`, `GridDesigner.tsx` and
  `e2e/**`: no change.
- No new `Idempotency-Key`, retry or `If-Match` behaviour.

## Success criteria

- **SC-001** R1-R14 are observed red by assertion before their fix, quoted verbatim, and green after. T1 and T2 are the same, under
  Vitest, and committed with their fix (plan, *Tests*). C1-C8 are green before and after. M1-M9 each turn their named tests red.
- **SC-002** Every existing test in `apps/shared`, `apps/management-cameras` and `apps/management-web` passes **unmodified**.
  `git diff <base> -- '*.test.ts' '*.test.tsx' e2e/` shows only new files.
- **SC-003** Phase 5, on a booted stack. `op-multi` performs each in-scope call in dresden: correction read and save, rename, retire,
  new layout, new wall. Each carries `?fabId=dresden`, succeeds, and reads back in dresden. `operator` (munich only) performs the same
  with no `fabId` on any request. I1-I4 are green on the fixture and on CI shard-1 and shard-2.
- **SC-004** `typecheck`, `lint` and `test` are clean for the three apps, and so are `typecheck:e2e` and `lint:e2e`. Every commit
  passes `tsc` and `lint` on its own. `dotnet build -c Release` and `dotnet format --verify-no-changes` are clean on
  `tests/Integration.Tests`.

## Independent end-to-end test procedure

Plan, *Verification*, in short:
1. Boot the stack under the lane lock.
2. Run I1-I4 on the fixture.
3. Boot the AppHost.
4. As `operator`: correct, rename and retire a munich camera, and create a munich layout and wall. Confirm that no request carries
   `fabId`.
5. As `op-multi`: register a dresden camera (existing picker), create and publish two dresden layouts through the new picker, create
   a dresden wall, then correct, rename and retire the camera. Confirm that each request carries `?fabId=dresden` and that each
   resource reads back in dresden.
6. Optionally, the PD-1 residual: a munich wall with a dresden scene is refused `WALL_SCENE_OTHER_FAB`.

## Locked tech choices

React + TypeScript + Vite (ADR-0074), RTK Query (ADR-0075), `react-oidc-context` (ADR-0080), RHF + Zod (ADR-0079; `fabId` stays out
of the schema), Vitest + Testing Library, and xUnit + Shouldly on the Aspire fixture for I1-I4 (ADR-0052, ADR-0103). No new
dependency.

## Out of scope (recorded, not absorbed)

1. **PD-1 (b) and (c)**: narrowing the choices to the chosen fab. One follow-up issue, pending the decision.
2. **A shared fab-picker component or hook** for the five callers (three existing, two new). This would be a behaviour-preserving
   extraction, so it is characterisation work and its own issue. This slice mirrors the precedent inline ([J4]). It is not filed
   unless a human wants it.
3. **ADR-0114's recorded scope.** Its Consequences and its amendment call the inferring endpoints "exhaustive": rules and system
   variables. Yet CameraCatalog (spec 015), LayoutComposition (spec 017) and EventIngestion (spec 018) all infer through the same
   `FabResolution`, and `FabResolution.cs:20-25` itself says that adopting it elsewhere "is a new decision". The record looks behind
   the code. **A human should decide whether ADR-0114 needs an amendment.** The lane may not write one (ADR-0144). This slice does
   not depend on the answer: it relies on the endpoints' behaviour, which integration tests pin.
4. Identity's and EventIngestion's writes that have no console caller (*Scope*).
5. A per-session "current fab" (ADR-0114 *Alternatives*: rejected).
6. A browser e2e signed in as `op-multi`. The precedent is not to drive a second account through Keycloak's form for fab resolution
   (`e2e/cameras.spec.ts:36-44`, `e2e/rules.spec.ts:16`, `e2e/system-variables.spec.ts:181`). The server half is covered by
   integration tests, and the console half by RTL.
7. A zero-fab principal on the stack: none is seeded. Zero-fab is pinned by C1, C5, C6 and C7 only.

### Residuals (stated, not fixed)

- **R-token**: the console decides "holds more than one" from the ID token's `groups`, and the server decides from the access
  token's. If the two disagree after a group change, the console may omit `fabId` and get today's 400. The three existing pickers
  have the same exposure.
- **R-revoked**: a multi-fab operator who loses the camera's fab mid-session now gets `403 RESOURCE_FAB_NOT_AUTHORIZED` (the named
  fab is guarded) rather than `400`. The dialog shows the server's detail either way.
- **R-cross-fab**: under PD-1 (a), a cross-fab camera or scene is refused by the server, and its detail names identifiers rather
  than names.

## Judgement calls (marked, not buried)

- **[J1]** The camera writes name the fab only for a multi-fab operator (*Mechanism*).
- **[J2]** `CameraDetailPage` decides, and the dialogs take an optional `fabId` (*Mechanism*).
- **[J3]** `useAssignedFabs` is made total, rather than editing 19+ test files (*Mechanism*).
- **[J4]** The picker is mirrored inline, not extracted. In New layout, its state and markup go in `layoutEditor/`, beside
  `useCameraPicker.ts` and `CameraFilterField.tsx`. That is that folder's own convention, and it keeps the two files shared with
  #3465 to a few lines.
- **[J5]** The missing-fab check runs after the form validates, as in all three precedents. A wholly empty form shows its field
  errors first and the fab message on the next attempt.
- **[J6]** The integration tests I1-I4 are characterisation of the server half the console now relies on. Their routes are not
  pinned today for a multi-fab caller naming a fab: camera `PATCH` and retire, and wall create. Only `POST /layouts`, `POST /cameras`
  and the address read are.

## Assumptions

- **A1** The board gate (#3310 on Project #13) rests on the orchestrator's selection. This agent's `gh` token has no `read:project`
  scope (`repo`, `read:org`, `workflow`, `gist`), as in specs 518, 522 and 528.
- **A2 [ASSUMPTION]** The realm's `sse-groups` mapper emits `groups` into the ID token for `op-multi`, as it does for the seeded
  operators whose pickers already work (`useAssignedFabs.ts:11-13`). Phase 5 observes it.
- **A3** PR #3465 (spec 524) merges before US3's implementation starts. If #3465 stalls, US1 and US2 can ship alone, and US3 waits
  (plan, *Overlap with #3465*).
