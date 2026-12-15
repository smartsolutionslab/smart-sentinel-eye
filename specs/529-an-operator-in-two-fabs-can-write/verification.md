# Verification: An operator in two fabs can create layouts and walls, and correct, rename and retire cameras (spec 529, #3310)

**Phase 5** (ADR-0037, `.claude/commands/verify.md`), task T016, plan §Verification steps 1-7. **PASS.** I1-I4 are green on the
fixture. In the running console, `operator` (munich only) sees no Fab field and sends no `fabId` on any of 34 gateway requests.
`op-multi` sees a Fab field on New layout and New wall. A save before choosing shows the missing-fab message and sends nothing.
Every in-scope call carries `?fabId=dresden`, succeeds, and reads back in dresden. **The before stack discriminates.** On the
branch's merge base the same `op-multi` writes are refused with `400 LAYOUT_FAB_REQUIRED` / `400 CAMERA_FAB_REQUIRED`, and Correct
the address shows the refusal instead of a form.

| Step | What | Result |
|---|---|---|
| 1 | I1-I4 on the fixture | **PASS**: `Total tests: 10`, `Passed: 10` (both classes; I1-I4 by name below) |
| 2 | Boot; keycloak, api-gateway, camera-catalog, layout-composition, management-web, management-cameras (and identity) Healthy | **PASS**: 06:20:49Z → Healthy 06:21:43Z |
| 3 | `operator`, one fab (characterisation) | **PASS**: no Fab field on register, New layout or New wall; register, address read, address correction, rename, retire, 2 layout creates and a wall create all succeed; **0 of 34** requests carry `fabId` |
| 4.1 | `op-multi`: register in dresden (existing picker) | **PASS**: `POST /cameras?fabId=dresden` → 201 |
| 4.2 | `op-multi`: New layout | **PASS**: Fab field `Choose a fab…`, `dresden`, `munich`; save with no fab shows "Choose which fab this layout belongs to." and sends **0** `POST /layouts`; choosing dresden clears it; `POST /layouts?fabId=dresden` → 201 twice; read-back `"fab":"dresden"` twice; publish → 200 twice |
| 4.3 | `op-multi`: New wall | **PASS**: Fab field as above; save with no fab shows "Choose which fab this wall belongs to." and sends **0** `POST /walls`; `POST /walls?fabId=dresden` → 201; read-back `"fab":"dresden"`. Optional PD-1 residual: `POST /walls?fabId=munich` with the dresden scenes → `400 WALL_SCENE_OTHER_FAB`, its detail shown in the form |
| 4.4 | `op-multi`: correct, rename, retire `p529-dresden` | **PASS**: `GET …/address?fabId=dresden` → 200 and the form shows the address; `PATCH …?fabId=dresden` → 204 (address), 204 (name); `POST …/retire?fabId=dresden` → 204; read-back: new name, `rtsp://10.0.6.72:8554`, `Decommissioned`, `"fab":"dresden"` |
| 5 | No fab | **Not observable on the stack**: no seeded principal holds no fab. Pinned by C1, C5-C7 |
| 6 | Before the fix (optional) | **PASS (observed)**: no Fab field; `POST /layouts` → `400 LAYOUT_FAB_REQUIRED`; `GET …/address` → `400 CAMERA_FAB_REQUIRED` and the dialog shows the refusal, no form; rename and retire → `400 CAMERA_FAB_REQUIRED` |
| 7 | §IV, stop, release | **PASS**: §IV N/A; both stacks stopped; lock released, owner still mine |

All times are UTC. No token, password or secret is reproduced here. The two seeded principals are named by their
`SeededCredentials` constants (`Operator`, `OpMulti`).

**§IV: N/A — console only.** No leg. The change is management-console requests plus one console read; no kiosk, shared render
path, service or message is touched, and no figure is claimed.

---

## How

**Machine.** Darwin arm64, Docker 29.5.2, .NET SDK 10.0.405 (`~/.dotnet`), Aspire 13.6.5, Playwright 1.64.1. The machine was
heavily loaded by other apps: load average 69-122 during step 1, about 41 at the boot in step 2.

**Code under test.** Two throwaway worktrees, each followed by `pnpm install --frozen-lockfile` and
`dotnet build src/AppHost/SmartSentinelEye.AppHost.csproj` (Debug). Both were removed afterwards (`git worktree remove --force`).

```sh
git worktree add .claude/worktrees/3310-verify bcd1bc1e --detach   # after: the branch head at the brief
git worktree add .claude/worktrees/3310-before f669e72c --detach   # before: git merge-base bcd1bc1e origin/develop
```

- `git diff --stat f669e72c bcd1bc1e -- src e2e` is empty, and `-- apps` gives `19 files changed, 1024 insertions(+), 17
  deletions(-)`: this branch's console change and its tests. So the two stacks differ in the console only.
- Step 1 also ran from `3310-verify`, with `dotnet build tests/Integration.Tests -c Release` (0 errors) beforehand.

**Stacks.** Each was booted with
`ASPIRE_DASHBOARD_UNSECURED_ALLOW_ANONYMOUS=true dotnet run --no-build --project src/AppHost/SmartSentinelEye.AppHost.csproj -- PersistentStack=false ScenarioSimulator=false`
from its own worktree, on fresh containers. Health was read with the Aspire MCP `wait_for_resources` (keycloak, api-gateway,
camera-catalog, layout-composition, management-web, management-cameras, identity).

| Stack | Ran from | Started | Healthy | PIDs (`dotnet run` / AppHost) | SIGTERM to AppHost | Gone |
|---|---|---|---|---|---|---|
| fixture (step 1) | `3310-verify` at `bcd1bc1e`, `dotnet test` | 05:40:02Z | (fixture) | n/a | n/a (the fixture tears down) | 06:20:44Z: no test process, no containers |
| after | `3310-verify` at `bcd1bc1e` | 06:20:49Z | 06:21:43Z | 66216 / 66322 | 06:26:57Z (`kill -TERM 66322`) | 06:27:21Z: no AppHost, no `dcp`, no `3310-verify` process, none of its 8 containers |
| before | `3310-before` at `f669e72c` | 06:27:58Z | 06:29:06Z | 79215 / 79273 | 06:30:01Z (`kill -TERM 79273`) | 06:30:18Z: no AppHost, no `dcp`, no `3310-before` process, none of its 8 containers |

**Lane lock.**
- Taken at 05:39:57Z on the first try: `mkdir _lane/stack.lock`, owner `3310-verify 2026-12-15T05:39:57Z`.
- Released at 06:30:22Z, with the owner still mine.
- The worktrees were installed and built **before** the lock was taken, so it was not held idle.
- No two stacks overlapped. `docker ps` was empty when the lock was taken. At each later check (05:54Z, 06:21:43Z, 06:29:06Z)
  every listed container was this run's. Yumney's fixture did not interfere, and there was no re-boot.

**Scripts.** Throwaway Playwright specs, kept in `/private/tmp/claude-502/s/913320375710/scratchpad/verify3310/scripts/` and
copied into the throwaway worktree's `e2e/`. Each ran with `--project=chromium --no-deps`. None was committed.
- `zz-verify3310-support.ts`: sign-in through the real Keycloak form, and a listener that records every `/api/` request (method,
  path and query) and its status. It logs the writes and the in-scope reads. It also has a read-back `GET` through the gateway with
  the console's own access token.
- `zz-verify3310-warm.spec.ts`: one sign-in on the cold console (#3460) before any observed run, on each stack. Both passed on the
  first try (after: 06:21:48Z-06:22:02Z; before: by 06:29:36Z).
- `zz-verify3310-operator.spec.ts` (step 3), `zz-verify3310-opmulti.spec.ts` (step 4), `zz-verify3310-crossfab.spec.ts` (step
  4.3's response body), `zz-verify3310-before.spec.ts` (step 6).

## Step 1: I1-I4 on the fixture

```sh
dotnet test tests/Integration.Tests -c Release --no-build \
  --filter "FullyQualifiedName~CameraFabResolutionIntegrationTests|FullyQualifiedName~WallEndpointsTests.A_multi_fab_operator"
# 05:40:02Z-06:20:31Z, exit 0
```

Excerpt (the result lines only; the fixture's resource logs are omitted):

```
  Passed SmartSentinelEye.Integration.Tests.CameraCatalog.CameraFabResolutionIntegrationTests.Naming_a_fab_the_caller_does_not_hold_is_refused [1 s]
  Passed SmartSentinelEye.Integration.Tests.CameraCatalog.CameraFabResolutionIntegrationTests.The_listing_spans_every_fab_the_caller_holds [1 s]
  Passed SmartSentinelEye.Integration.Tests.CameraCatalog.CameraFabResolutionIntegrationTests.The_listing_omits_a_fab_the_caller_does_not_hold [90 ms]
  Passed SmartSentinelEye.Integration.Tests.CameraCatalog.CameraFabResolutionIntegrationTests.A_single_fab_operator_has_dresden_inferred_not_the_default [107 ms]
  Passed SmartSentinelEye.Integration.Tests.CameraCatalog.CameraFabResolutionIntegrationTests.A_multi_fab_operator_naming_one_of_their_fabs_is_accepted [70 ms]
  Passed SmartSentinelEye.Integration.Tests.CameraCatalog.CameraFabResolutionIntegrationTests.A_multi_fab_operator_naming_the_cameras_fab_renames_corrects_and_retires_it [612 ms]
  Passed SmartSentinelEye.Integration.Tests.CameraCatalog.CameraFabResolutionIntegrationTests.A_multi_fab_operator_registering_without_naming_a_fab_is_refused [24 ms]
  Passed SmartSentinelEye.Integration.Tests.CameraCatalog.CameraFabResolutionIntegrationTests.A_multi_fab_operator_naming_no_fab_cannot_rename_correct_or_retire_a_camera [94 ms]
  Passed SmartSentinelEye.Integration.Tests.LayoutComposition.WallEndpointsTests.A_multi_fab_operator_naming_no_fab_cannot_create_a_wall [3 s]
  Passed SmartSentinelEye.Integration.Tests.LayoutComposition.WallEndpointsTests.A_multi_fab_operator_naming_one_of_their_fabs_creates_a_wall_in_it [744 ms]
Total tests: 10
     Passed: 10
 Total time: 1.6503 Minutes
```

- **I1** `A_multi_fab_operator_naming_the_cameras_fab_renames_corrects_and_retires_it`: Passed.
- **I2** `A_multi_fab_operator_naming_no_fab_cannot_rename_correct_or_retire_a_camera`: Passed.
- **I3** `A_multi_fab_operator_naming_one_of_their_fabs_creates_a_wall_in_it`: Passed.
- **I4** `A_multi_fab_operator_naming_no_fab_cannot_create_a_wall`: Passed.

The 40-minute wall clock against 1.65 minutes of test time is the fixture's boot under load (migrations were still applying at
05:54Z). The empty `docker ps` at 06:20:29Z is the fixture's own teardown at the end of the run, not an outside removal.

## Step 3: one fab (`operator`, after)

```sh
pnpm exec playwright test e2e/zz-verify3310-operator.spec.ts --project=chromium --no-deps   # 06:22:05Z-06:22:16Z, exit 0
```

Excerpt. Omitted: the camera page's own `GET /cameras/{id}` refetches after each write, the console's `GET /walls/{id}` reads
after the save, the read-back lines (their bodies are quoted below the block) and the list of writes.

```
[2026-12-15T06:22:09.112Z] operator groups: ["/fabs/munich"]
[2026-12-15T06:22:09.151Z] register dialog #camera-fab-id count: 0
[2026-12-15T06:22:09.667Z] response POST /api/camera-catalog/cameras 201
[2026-12-15T06:22:10.251Z] row: p529-munich-26976 munich rtsp://10.0.5.71 Unknown 12/15/2026, 7:22:09 AM
[2026-12-15T06:22:10.253Z] camera p529-munich-26976 = 01a2785d-985c-7225-868e-136379b91fae
[2026-12-15T06:22:10.610Z] response POST /api/camera-catalog/cameras 201
[2026-12-15T06:22:10.932Z] response GET /api/camera-catalog/cameras/01a2785d-985c-7225-868e-136379b91fae 200
[2026-12-15T06:22:11.051Z] response GET /api/camera-catalog/cameras/01a2785d-985c-7225-868e-136379b91fae/address 200
[2026-12-15T06:22:11.095Z] address form loaded with: rtsp://10.0.5.71/stream
[2026-12-15T06:22:11.301Z] response PATCH /api/camera-catalog/cameras/01a2785d-985c-7225-868e-136379b91fae 204
[2026-12-15T06:22:11.530Z] address dialog closed after save
[2026-12-15T06:22:11.886Z] response PATCH /api/camera-catalog/cameras/01a2785d-985c-7225-868e-136379b91fae 204
[2026-12-15T06:22:12.139Z] heading now: p529-munich-renamed-26976
[2026-12-15T06:22:12.474Z] response POST /api/camera-catalog/cameras/01a2785d-985c-7225-868e-136379b91fae/retire 204
[2026-12-15T06:22:12.538Z] status: This camera is retired. Its record is kept, but it can no longer be changed, and its live stream has stopped — there is no picture to show.
[2026-12-15T06:22:13.125Z] new layout dialog #layout-fab-id count: 0
[2026-12-15T06:22:13.690Z] response POST /api/layout-composition/layouts 201
[2026-12-15T06:22:14.276Z] new layout dialog #layout-fab-id count: 0
[2026-12-15T06:22:14.627Z] response POST /api/layout-composition/layouts 201
[2026-12-15T06:22:14.963Z] response POST /api/layout-composition/layouts/01a2785d-a81a-7f91-9bde-1e4bf802b689/revisions/1/publish 200
[2026-12-15T06:22:15.115Z] response POST /api/layout-composition/layouts/01a2785d-ac5c-7f62-99e0-cb98ac82a2be/revisions/1/publish 200
[2026-12-15T06:22:15.507Z] new wall dialog #wall-fab-id count: 0
[2026-12-15T06:22:15.935Z] response POST /api/layout-composition/walls 201
[2026-12-15T06:22:16.045Z] operator requests carrying fabId (0 of 34): []
  ✓  1 [chromium] › e2e/zz-verify3310-operator.spec.ts:5:5 › verify 3310 step 3: operator in one fab sends no fabId (9.2s)
```

Read-backs (`GET` through the gateway with the console's token):
- camera: `{"cameraIdentifier":"01a2785d-985c-7225-868e-136379b91fae","version":3,"fab":"munich","name":"p529-munich-renamed-26976","rtspUrl":"rtsp://10.0.6.71:8554","registeredAt":"2026-12-15T06:22:09.500469+00:00","status":"Decommissioned"}`
- wall: `{"wall":"01a2785d-b154-7be5-9a68-c5038d1bb225","version":0,"fab":"munich","name":"p529-munich-wall-26976","scenes":["01a2785d-a81a-7f91-9bde-1e4bf802b689","01a2785d-ac5c-7f62-99e0-cb98ac82a2be"],…}`
  (excerpt: `showing`, `sceneVersion` and `showingSince` omitted)

So: the token's groups are `["/fabs/munich"]`. No Fab field appears in the register dialog, New layout or New wall. The address
read loads the form. All ten writes succeed. **No request of the 34 carries `fabId`**, including the in-scope six (two creates,
the address read and the three camera writes).

## Step 4: two fabs (`op-multi`, after)

```sh
pnpm exec playwright test e2e/zz-verify3310-opmulti.spec.ts --project=chromium --no-deps   # 06:25:50Z-06:26:04Z, exit 0 (second run; see Deviations)
```

Excerpt. Omitted: the camera page's own `GET /cameras/{id}` refetches, the console's `GET /walls/{id}` reads, the listener's
duplicate line for each read-back, the second create's `answered` line and the list of writes. The read-backs are cut (`…`); the
script itself cut the layout ones at 400 characters.

```
[2026-12-15T06:25:54.423Z] op-multi groups: ["/fabs/dresden","/fabs/munich"]
[2026-12-15T06:25:54.493Z] register #camera-fab-id options: ["Choose a fab…","dresden","munich"]
[2026-12-15T06:25:54.847Z] response POST /api/camera-catalog/cameras?fabId=dresden 201
[2026-12-15T06:25:55.117Z] row: p529-dresden-51925 dresden rtsp://10.0.5.72 Provisioning 12/15/2026, 7:25:54 AM
[2026-12-15T06:25:55.118Z] camera p529-dresden-51925 = 01a27861-087a-7854-a8a0-43d6614e0a02
[2026-12-15T06:25:55.645Z] new layout #layout-fab-id options: ["Choose a fab…","dresden","munich"]
[2026-12-15T06:25:55.647Z] new layout #layout-fab-id label: layout-fab-id
[2026-12-15T06:25:57.359Z] no-fab save: message shown; POST /layouts sent during the attempt: 0
[2026-12-15T06:25:57.400Z] after choosing dresden, message count: 0
[2026-12-15T06:25:57.551Z] response POST /api/layout-composition/layouts?fabId=dresden 201
[2026-12-15T06:25:57.575Z] create layout answered 201 /api/layout-composition/layouts?fabId=dresden body "01a27861-1321-7c76-ab49-e64eb0ef9fc1"
[2026-12-15T06:25:57.805Z] read-back GET /api/layout-composition/layouts/01a27861-1321-7c76-ab49-e64eb0ef9fc1 200 {"layoutIdentifier":"01a27861-1321-7c76-ab49-e64eb0ef9fc1","version":0,"fab":"dresden","name":"p529-dresden-layout-A-51925",…
[2026-12-15T06:25:58.183Z] response POST /api/layout-composition/layouts?fabId=dresden 201
[2026-12-15T06:25:58.410Z] read-back GET /api/layout-composition/layouts/01a27861-159f-7d09-bb4b-1fd83c8ec615 200 {"layoutIdentifier":"01a27861-159f-7d09-bb4b-1fd83c8ec615","version":0,"fab":"dresden","name":"p529-dresden-layout-B-51925",…
[2026-12-15T06:25:58.465Z] response POST /api/layout-composition/layouts/01a27861-1321-7c76-ab49-e64eb0ef9fc1/revisions/1/publish 200
[2026-12-15T06:25:58.544Z] response POST /api/layout-composition/layouts/01a27861-159f-7d09-bb4b-1fd83c8ec615/revisions/1/publish 200
[2026-12-15T06:25:58.963Z] new wall #wall-fab-id options: ["Choose a fab…","dresden","munich"]
[2026-12-15T06:26:00.782Z] no-fab wall save: message shown; POST /walls sent during the attempt: 0
[2026-12-15T06:26:00.794Z] after choosing dresden, message count: 0
[2026-12-15T06:26:01.159Z] response POST /api/layout-composition/walls?fabId=dresden 201
[2026-12-15T06:26:01.257Z] read-back GET /api/layout-composition/walls/01a27861-20cf-7b5c-8826-1c8809dd8ef4 200 {"wall":"01a27861-20cf-7b5c-8826-1c8809dd8ef4","version":0,"fab":"dresden","name":"p529-dresden-wall-51925","scenes":["01a27861-1321-7c76-ab49-e64eb0ef9fc1","01a27861-159f-7d09-bb4b-1fd83c8ec615"],…
[2026-12-15T06:26:02.007Z] response POST /api/layout-composition/walls?fabId=munich 400
[2026-12-15T06:26:02.034Z] munich wall with dresden scenes, form shows: Layout 01a27861-1321-7c76-ab49-e64eb0ef9fc1 does not belong to this wall's fab.
[2026-12-15T06:26:02.862Z] response GET /api/camera-catalog/cameras/01a27861-087a-7854-a8a0-43d6614e0a02/address?fabId=dresden 200
[2026-12-15T06:26:02.899Z] address form loaded with: rtsp://10.0.5.72/stream
[2026-12-15T06:26:03.080Z] response PATCH /api/camera-catalog/cameras/01a27861-087a-7854-a8a0-43d6614e0a02?fabId=dresden 204
[2026-12-15T06:26:03.326Z] address dialog closed after save
[2026-12-15T06:26:03.652Z] response PATCH /api/camera-catalog/cameras/01a27861-087a-7854-a8a0-43d6614e0a02?fabId=dresden 204
[2026-12-15T06:26:03.927Z] heading now: p529-dresden-renamed-51925
[2026-12-15T06:26:04.341Z] response POST /api/camera-catalog/cameras/01a27861-087a-7854-a8a0-43d6614e0a02/retire?fabId=dresden 204
[2026-12-15T06:26:04.462Z] status: This camera is retired. Its record is kept, but it can no longer be changed, and its live stream has stopped — there is no picture to show.
[2026-12-15T06:26:04.481Z] read-back GET /api/camera-catalog/cameras/01a27861-087a-7854-a8a0-43d6614e0a02 200 {"cameraIdentifier":"01a27861-087a-7854-a8a0-43d6614e0a02","version":3,"fab":"dresden","name":"p529-dresden-renamed-51925","rtspUrl":"rtsp://10.0.6.72:8554","registeredAt":"2026-12-15T06:25:54.81073+00:00","status":"Decommissioned"}
[2026-12-15T06:26:04.482Z] op-multi requests carrying fabId (9 of 36): ["POST /api/camera-catalog/cameras?fabId=dresden","POST /api/layout-composition/layouts?fabId=dresden","POST /api/layout-composition/layouts?fabId=dresden","POST /api/layout-composition/walls?fabId=dresden","POST /api/layout-composition/walls?fabId=munich","GET /api/camera-catalog/cameras/01a27861-087a-7854-a8a0-43d6614e0a02/address?fabId=dresden","PATCH /api/camera-catalog/cameras/01a27861-087a-7854-a8a0-43d6614e0a02?fabId=dresden","PATCH /api/camera-catalog/cameras/01a27861-087a-7854-a8a0-43d6614e0a02?fabId=dresden","POST /api/camera-catalog/cameras/01a27861-087a-7854-a8a0-43d6614e0a02/retire?fabId=dresden"]
  ✓  1 [chromium] › e2e/zz-verify3310-opmulti.spec.ts:16:5 › verify 3310 step 4: op-multi names dresden on each in-scope call (13.1s)
```

The optional 4.3 refusal's body was read in a short follow-up run on the same stack, with the same two dresden layouts
(`zz-verify3310-crossfab.spec.ts`, 06:26:38Z-06:26:46Z, exit 0):

```
[2026-12-15T06:26:45.352Z] response POST /api/layout-composition/walls?fabId=munich 400 body {"type":"https://tools.ietf.org/html/rfc9110#section-15.5.1","title":"WALL_SCENE_OTHER_FAB","status":400,"detail":"Layout 01a27861-1321-7c76-ab49-e64eb0ef9fc1 does not belong to this wall's fab.","traceId":"00-4ef90f86e909b166d66425f54c37a048-173007e3dd2cb5c4-01"}
[2026-12-15T06:26:45.364Z] form shows: Layout 01a27861-1321-7c76-ab49-e64eb0ef9fc1 does not belong to this wall's fab.
```

What each sub-step showed:
- **4.1.** The token's groups are `["/fabs/dresden","/fabs/munich"]`. The existing register picker offers `Choose a fab…`,
  `dresden`, `munich`. `p529-dresden-51925` is `01a27861-087a-7854-a8a0-43d6614e0a02`, and its row reads `dresden`.
- **4.2.** New layout has a field labelled `Fab` (`#layout-fab-id`) with `Choose a fab…`, `dresden`, `munich`. Save as draft
  with a name and the dresden camera but no fab shows "Choose which fab this layout belongs to.", and **no `POST /layouts`** was
  sent in the 1.5 s after the click. Choosing dresden clears the message. Both creates go to `POST /layouts?fabId=dresden` → 201,
  and each reads back `"fab":"dresden"`. Both publish → 200, with no `fabId` (publish accepts none).
- **4.3.** New wall has the same field (`#wall-fab-id`). The same refusal before a choice, with "Choose which fab this wall
  belongs to." and **no `POST /walls`**. Then `POST /walls?fabId=dresden` → 201, and the wall reads back `"fab":"dresden"` with
  the two dresden scenes. With munich chosen and the dresden scenes picked, the server answers `400 WALL_SCENE_OTHER_FAB`, and its
  detail is shown in the form (the PD-1 residual, as the plan predicts).
- **4.4.** Correct the address reads `GET …/address?fabId=dresden` → 200, and the form shows `rtsp://10.0.5.72/stream`. Save is
  `PATCH …?fabId=dresden` → 204. Rename is `PATCH …?fabId=dresden` → 204, and the heading changes. Retire camera is
  `POST …/retire?fabId=dresden` → 204, and the page says it is retired. The read-back has the new name, the new origin
  `rtsp://10.0.6.72:8554`, `Decommissioned` and `"fab":"dresden"`.
- The nine requests carrying `fabId` are exactly the in-scope calls plus the existing register and the deliberate munich probe.
  No read other than the address read carries it.

## Step 5: no fab

**Not observable on the stack.** No seeded principal holds no fab. Pinned by C1, C5-C7.

## Step 6: before the fix (`op-multi`, `f669e72c`)

```sh
pnpm exec playwright test e2e/zz-verify3310-before.spec.ts --project=chromium --no-deps   # 06:29:40Z-06:29:53Z, exit 0
```

Excerpt. Omitted: the camera page's own `GET /cameras/{id}` lines, the listener's `response` line that duplicates each `answer`
line, and the list of writes. Two bodies and the retire dialog's consequence sentences are cut (`…`).

```
[2026-12-15T06:29:45.823Z] response POST /api/camera-catalog/cameras?fabId=dresden 201
[2026-12-15T06:29:46.860Z] new layout #layout-fab-id count: 0; labelled /^fab$/i: 0
[2026-12-15T06:29:47.298Z] answer POST /api/layout-composition/layouts 400 body {"type":"https://tools.ietf.org/html/rfc9110#section-15.5.1","title":"LAYOUT_FAB_REQUIRED","status":400,"detail":"You are assigned to more than one fab; name the one this applies to with ?fabId=.","traceId":"00-5a21154fd15eca13588ed1f2a3b67ced-0bb4bc32ab554007-01"}
[2026-12-15T06:29:47.309Z] layout dialog shows: You are assigned to more than one fab; name the one this applies to with ?fabId=.
[2026-12-15T06:29:48.104Z] answer GET /api/camera-catalog/cameras/01a27864-8e00-7abf-b119-90ecc6543c21/address 400 body {"type":"https://tools.ietf.org/html/rfc9110#section-15.5.1","title":"CAMERA_FAB_REQUIRED","status":400,"detail":"You are assigned to more than one fab; name the one this applies to with ?fabId=.","traceId":"00-7f06e4d40935725234de47e14f8a1919-df5142109962e5b3-01"}
[2026-12-15T06:29:49.618Z] address dialog: #edit-camera-url count 0; text: Correct the address The camera keeps its name, its identifier and its history. You are assigned to more than one fab; name the one this applies to with ?fabId=. Cancel
[2026-12-15T06:29:50.192Z] answer PATCH /api/camera-catalog/cameras/01a27864-8e00-7abf-b119-90ecc6543c21 400 body {"type":"https://tools.ietf.org/html/rfc9110#section-15.5.1","title":"CAMERA_FAB_REQUIRED","status":400,…}
[2026-12-15T06:29:51.199Z] rename dialog: Rename camera The camera keeps its address, its identifier and its history. Name You are assigned to more than one fab; name the one this applies to with ?fabId=. Cancel Save
[2026-12-15T06:29:51.901Z] answer POST /api/camera-catalog/cameras/01a27864-8e00-7abf-b119-90ecc6543c21/retire 400 body {"type":"https://tools.ietf.org/html/rfc9110#section-15.5.1","title":"CAMERA_FAB_REQUIRED","status":400,…}
[2026-12-15T06:29:52.916Z] retire dialog: Retire p529-before-dresden-81808? … You are assigned to more than one fab; name the one this applies to with ?fabId=. Cancel Retire camera
[2026-12-15T06:29:52.916Z] before op-multi requests carrying fabId (1 of 14): ["POST /api/camera-catalog/cameras?fabId=dresden"]
```

Before the fix, New layout has no Fab field, and the save is refused `400 LAYOUT_FAB_REQUIRED` with "…name the one this applies
to with ?fabId=." shown in the dialog. Correct the address shows the same refusal (`CAMERA_FAB_REQUIRED`) **instead of a form**.
Rename and retire are refused the same way. Set against step 4, the change discriminates on every in-scope call it can reach
through the console.

## Deviations

- **The before stack ran the branch's merge base `f669e72c`, not `d5c956aa`.** The branch was rebased after #3465 merged, so
  `f669e72c` is the code this diff applies to. `git diff --stat d5c956aa f669e72c` over the camera dialogs, `WallForm.tsx`,
  `layouts.api.ts`, `walls.api.ts` and `useAssignedFabs.ts` is empty. Only the layout dialog moved, with #3465, and step 6's
  layout outcome is the one the plan predicts.
- **Step 4's first run stalled in my script, not in the console.** After the munich probe (06:22:30Z) it clicked a `Cancel` button
  the wall form does not have. I stopped it (by 06:25:41Z), changed the script to close the dialog with Escape, and re-ran the
  whole of step 4 from sign-in. The second run is quoted above. The first run's log
  (`/private/tmp/claude-502/s/913320375710/scratchpad/verify3310/step4-run1-partial.txt`) shows the same results up to the stall:
  `POST /cameras?fabId=dresden` 201, two `POST /layouts?fabId=dresden` 201 with read-backs in dresden, the two refusals with 0
  requests, `POST /walls?fabId=dresden` 201, `POST /walls?fabId=munich` 400. Its camera `p529-dresden-40945` was left registered
  on the ephemeral stack and destroyed with it.
- **The response body of the munich probe came from a separate short run** (`zz-verify3310-crossfab.spec.ts`), because the step-4
  script logged only its status and the form text.
- **"Sign out, then sign in" was a fresh browser context.** Each Playwright test gets its own context, so `op-multi` signed in
  with no `operator` session to sign out of.
- **Names carry a run suffix** (`p529-munich-26976`, `p529-dresden-51925`), so a re-run on the same stack could not collide.
- **Step 3 registered a second munich camera** (`p529-munich-tiles-26976`) for the layouts, because the plan's order retires
  `p529-munich` before the layouts step.
- **Step 3 created and published two munich layouts**, so its walls branch was exercised rather than recorded as "not
  exercised" (a fresh stack has no published layouts).
- **"The wall detail shows dresden"** was read from the wall's `GET /walls/{id}` (`"fab":"dresden"`), not the page. The console's
  wall detail page does not render the fab.
- **Browser request paths carry the gateway's `/api/` prefix** (`/api/layout-composition/…`, `/api/camera-catalog/…`). The plan
  writes them without it.
- **The branch head moved during the run.** `753cb72f` (`test(integration): one argument per line in the camera fab-resolution
  correction calls`, 06:29:45Z) landed on `bcd1bc1e` from another agent. It reflows one call in I2, and
  `git diff --stat bcd1bc1e 753cb72f -- apps src e2e` is empty. So the console code observed is the code at `753cb72f`, and I1-I4
  ran on `bcd1bc1e`'s spelling of the same tests.

## Not covered

- **Step 5, an operator with no fab.** There is no such seeded principal. Pinned by C1, C5-C7 only.
- **Walls before the fix.** Step 6 does not list them, and `op-multi` cannot publish layouts through the console on the before
  code. R6-R9 and I4 are the evidence.
- **The adversarial seams** (tasks.md): a stale ID token against the access token (R-token), a camera whose fab is revoked
  mid-session (R-revoked), the layout dialog reopened after a failed save, and a choice cleared back to "Choose a fab…" and saved.
  None was driven.
- **PD-1.** The munich-with-dresden-scenes refusal was observed, but the camera picker in New layout was not inspected for
  cross-fab cameras. Narrowing is out of scope (PD-1 open).
- **"Nothing sent" after a blocked save** was observed over a fixed 1.5 s window in a throwaway script. It is a probe, not a test.
- **Chromium only.**
- **Latency.** None was measured or claimed: §IV N/A, console only.
