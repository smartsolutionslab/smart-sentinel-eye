# Verification: A layout draft you can edit (spec 524, #3313)

**Phase 5** (ADR-0037, `.claude/commands/verify.md`). **T008 (the develop half): PASS. The defect is observed as the spec
describes it.** **T009 (the fix half): pending revision 2.** Phase 6 found a lost-update path in the fix at `f542d86b`, and
revision 2 will seed the designer from the dialog's own chain read. T009 was descoped before anything ran against the fix, so
this note claims nothing about the fix. T009 is re-run on the revised fix.

| | Develop half (T008) | Fix half (T009) |
|---|---|---|
| Code | `03fb1a72`: tests present, fix absent | pending revision 2 |
| E1 | **red** at the `Edit draft` click (`layouts.spec.ts:193`), after every creation step passed | pending |
| `{D}` row offers | `Publish`, `More actions` → `Discard draft`. No edit action. | pending |
| `{P}` → Edit (new draft) → Cancel | `POST …/draft` 201 before the designer opens; Cancel writes nothing; the row is `v1 · Published · draft v2` with no `Edit draft` | pending |
| Steps 1-9, step 8 trace, two-context conflict | n/a (the premise half) | pending |

All times are UTC. No token, password or secret is reproduced here.

**§IV: N/A — console only.** The change is in `apps/management-web`. No kiosk, shared render path, service or message is touched.

---

## What was observed (develop half)

- **E1 is red where the plan says it must be.** It fails at the `Edit draft` locator, not earlier. Every step before it passed:
  camera registered, layout created, heading visible, `v1 · Draft`, `1 tile, 1×1`.
- **Claim 3 holds.** A freshly created `{D}` layout offers `Publish` inline and `Discard draft` under `More actions`, and
  nothing else. No button in the row matches `/edit/i`. **The premise holds**, so T008 does not stop.
- **Claim 5 holds.** On a published layout, `Edit (new draft)` sends `POST …/draft` (201) **before** the designer opens. `Cancel`
  then writes nothing, and the branched draft stays. The row becomes `{P, D}` (`v1 · Published · draft v2`). It offers
  `Publish`, `Edit (new draft)` and `More actions` → `Discard draft`, `Revert`, `Archive`. No action opens draft v2 in the
  designer.
- **Claim 4, seen in passing.** Clicking the only edit control left, `Edit (new draft)`, branched again (`POST …/draft` 201).
  After a second Cancel the row read `v1 · Published · draft v3`, so the chain was `{P, D, D}` and v2 was hidden behind v3.

## How

**Machine.** Darwin arm64, Docker 29.5.2, .NET SDK 10.0.405 (`~/.dotnet`), Aspire 13.6.5. Debug build
(`dotnet build src/AppHost/SmartSentinelEye.AppHost.csproj`, then `dotnet run --no-build`).

**Code under test.** A throwaway worktree, `git worktree add .claude/worktrees/3313-dev 03fb1a72 --detach`, then
`pnpm install --frozen-lockfile`. It was removed afterwards. `git diff --stat 6f320b46 03fb1a72 -- apps src e2e` lists four test
files only (`LayoutEditorDialogChainRetention.test.tsx`, `LayoutsPageArchive.test.tsx`, `LayoutsPageEditDraft.test.tsx`,
`e2e/layouts.spec.ts`). So the production code that ran is the branch base `6f320b46` on `origin/develop`.

**Stack.** `ASPIRE_DASHBOARD_UNSECURED_ALLOW_ANONYMOUS=true dotnet run --no-build --project src/AppHost/SmartSentinelEye.AppHost.csproj -- PersistentStack=false ScenarioSimulator=false`,
from `3313-dev`, on fresh containers.

| Stack | Ran from | Started | PIDs (`dotnet run` / AppHost) | SIGTERM to AppHost | Gone |
|---|---|---|---|---|---|
| develop | `3313-dev` at `03fb1a72` | 13:35:30Z; dashboard 13:35:40Z; keycloak, rabbitmq, identity, camera-catalog, overlay-designer, layout-composition, api-gateway and management-web `Healthy` (Aspire MCP `wait_for_resources`) | 69666 / 69786 | 13:45:26Z (`kill -TERM 69786`) | 13:45:49Z: no AppHost, no `dcp`, no `3313-dev` process, none of its 8 containers |
| fix (not exercised) | throwaway `3313-fix` at `f542d86b` | 13:46:04Z | 91045 / 91396 | 13:46:39Z (`kill -TERM 91396`), on the coordinator's descope, **before any test ran** | 13:46:53Z: no AppHost, no `dcp`, no `3313-fix` process, none of its 7 containers |

**Lane lock.**
- Taken at 13:35:24Z (`mkdir _lane/stack.lock`, owner `3313-verify 2026-12-14T13:35:24Z`), after `3318-verify` had released it.
  At that point only another project's containers were running: Yumney's `mailpit-6f7eb788` and `tunnel-proxy-472b4310-…`, from
  AppHost 26727.
- Released at 13:47:44Z, with the owner still mine.
- My two stacks never overlapped. The Yumney containers were not touched.

### E1, develop half

```sh
pnpm exec playwright test e2e/layouts.spec.ts -g "edits a saved layout draft"   # 13:36:46Z-13:44:05Z, exit 1
```

```
Running 4 tests using 1 worker

  ✘  1 [chromium] › e2e/layouts.spec.ts:154:5 › operator edits a saved layout draft in place, onto the same revision (5.6m)
[cleanup] archived 0 layout(s); skipped 0
  ✓  2 [cleanup] › e2e/support/archive-e2e-layouts.teardown.ts:51:8 › archive the layouts this run published (33.4s)
[cleanup] archived 0 overlay(s); nothing to do 0; refused 0
  ✓  3 [cleanup] › e2e/support/archive-e2e-overlays.teardown.ts:42:8 › archive the overlays this run published (18.0s)
[cleanup] retired 0 camera(s); skipped 1
[cleanup]   skipped /cameras/01a274c5-5a5a-7c81-aa73-295878e81b2b
  ✓  4 [cleanup] › e2e/support/retire-e2e-cameras.teardown.ts:61:8 › retire the cameras this run registered (44.8s)

  1) [chromium] › e2e/layouts.spec.ts:154:5 › operator edits a saved layout draft in place, onto the same revision

    Test timeout of 300000ms exceeded.

    Error: locator.click: Test timeout of 300000ms exceeded.
    Call log:
      - waiting for getByRole('listitem').filter({ hasText: 'E2E Layout Edit 1797255419898' }).getByRole('button', { name: /^edit draft$/i })

      191 |
      192 |   // The row offers no way back into the designer on develop; this click is what fails there.
    > 193 |   await row.getByRole('button', { name: /^edit draft$/i }).click();
          |                                                            ^
      194 |   await expect(page.getByRole('dialog')).toBeVisible();
      195 |   await expect(page.locator('#layout-name')).toHaveCount(0);
      196 |   await expect(page.locator('#tile-0-camera').locator('option:checked')).toHaveText(cameraName);
        at /Users/Heiko/RiderProjects/smart-sentinel-eye/.claude/worktrees/3313-dev/e2e/layouts.spec.ts:193:60

  1 failed
    [chromium] › e2e/layouts.spec.ts:154:5 › operator edits a saved layout draft in place, onto the same revision
  3 passed (7.3m)
```

The page snapshot that Playwright saved at the failure (`error-context.md`) shows the row the locator was searching:

```yaml
      - listitem [ref=f4e25]:
        - generic [ref=f4e26]:
          - heading "E2E Layout Edit 1797255419898" [level=2] [ref=f4e27]
          - generic [ref=f4e28]: v1 · Draft
        - paragraph [ref=f4e29]: 01a274c5-62f4-7861-9a5e-f9200a638e54
        - paragraph [ref=f4e30]: 1 tile, 1×1
        - generic [ref=f4e31]:
          - button "Publish" [ref=f4e32]
          - button "More actions for E2E Layout Edit 1797255419898" [ref=f4e33]: More actions
```

This matches phase 4a's run of E1 (`_lane/red_3313.txt`: same line, same locator) on a different stack.

### Claims 3 and 5, by hand

A throwaway Playwright script (`e2e/zz-verify3313-dev.spec.ts`, only in the throwaway worktree, never committed) drove the
browser through the real stack and logged every non-GET `layout-composition` request it saw, along with the response status:

```sh
pnpm exec playwright test e2e/zz-verify3313-dev.spec.ts --project=chromium --no-deps   # 13:44:18Z-13:45:04Z, exit 0
```

It signs in with `signInAsOperator` and registers one camera (`rtsp://10.0.5.201/stream`, unserved). Then it creates two 1×1
drafts, `E2E Verify D …` and `E2E Verify P …`. It reads each row's buttons and opens `More actions` to read its menu items.

```
[2026-12-14T13:44:35.443Z] response POST /api/layout-composition/layouts 201
[2026-12-14T13:44:35.633Z] claim3 row text: E2E Verify D 1797255872304 | v1 · Draft |  | 01a274cc-4a27-77b9-8370-d5ed9e53b90a |  | 1 tile, 1×1 |  | Publish | More actions
[2026-12-14T13:44:36.311Z] claim3 actions: {"buttons":["Publish","More actions"],"menu":["Discard draft"]}
[2026-12-14T13:44:36.315Z] claim3 any /edit/i button in row: 0
[2026-12-14T13:44:37.371Z] response POST /api/layout-composition/layouts 201
[2026-12-14T13:44:40.542Z] response POST /api/layout-composition/layouts/01a274cc-5257-74bc-b2a4-30f6450ef7ad/revisions/1/publish 200
[2026-12-14T13:44:40.771Z] claim5 {P} row text: E2E Verify P 1797255872304 | v1 · Published |  | 01a274cc-5257-74bc-b2a4-30f6450ef7ad |  | 1 tile, 1×1 |  | Edit (new draft) | More actions
[2026-12-14T13:44:40.855Z] claim5 {P} actions: {"buttons":["Edit (new draft)","More actions"],"menu":["Revert","Archive"]}
[2026-12-14T13:44:41.306Z] response POST /api/layout-composition/layouts/01a274cc-5257-74bc-b2a4-30f6450ef7ad/draft 201
[2026-12-14T13:44:41.482Z] claim5 writes before the designer opened: ["POST /api/layout-composition/layouts/01a274cc-5257-74bc-b2a4-30f6450ef7ad/draft"]
[2026-12-14T13:44:41.884Z] claim5 writes after Cancel (total since Edit (new draft)): ["POST /api/layout-composition/layouts/01a274cc-5257-74bc-b2a4-30f6450ef7ad/draft"]
[2026-12-14T13:44:41.891Z] claim5 {P,D} row text: E2E Verify P 1797255872304 | v1 · Published · draft v2 |  | 01a274cc-5257-74bc-b2a4-30f6450ef7ad |  | 1 tile, 1×1 |  | Publish | Edit (new draft) | More actions
[2026-12-14T13:44:41.967Z] claim5 {P,D} actions: {"buttons":["Publish","Edit (new draft)","More actions"],"menu":["Discard draft","Revert","Archive"]}
[2026-12-14T13:44:41.974Z] claim5 {P,D} /^edit draft$/i buttons: 0
[2026-12-14T13:44:42.230Z] response POST /api/layout-composition/layouts/01a274cc-5257-74bc-b2a4-30f6450ef7ad/draft 201
[2026-12-14T13:44:42.338Z] claim5 second Edit (new draft) writes: ["POST /api/layout-composition/layouts/01a274cc-5257-74bc-b2a4-30f6450ef7ad/draft"]
[2026-12-14T13:44:43.167Z] claim5 after second Cancel row text: E2E Verify P 1797255872304 | v1 · Published · draft v3 |  | 01a274cc-5257-74bc-b2a4-30f6450ef7ad |  | 1 tile, 1×1 |  | Publish | Edit (new draft) | More actions
  ✓  1 [chromium] › e2e/zz-verify3313-dev.spec.ts:32:5 › verify 3313 develop half: claims 3 and 5 observed by hand (36.5s)

  1 passed (40.8s)
```

Screenshots of the two rows, with the same content as the log:
- `/private/tmp/claude-502/s/913320375710/scratchpad/verify3313/dev-claim3-D-row.png`: `v1 · Draft`, `Publish`, `More actions`.
- `/private/tmp/claude-502/s/913320375710/scratchpad/verify3313/dev-claim5-PD-row.png`: `v1 · Published · draft v2`, `Publish`,
  `Edit (new draft)`, `More actions`.

The fix-half screenshots (the row with `Edit draft`, and the designer opened on the draft) are **pending revision 2**. They come
from T009.

## Deviations

- **The hand-observation run used `--no-deps`**, so Playwright's `cleanup` teardown did not run for it. The stack was ephemeral
  (`PersistentStack=false`), and its containers were destroyed at shutdown, so nothing was left behind.
- **Browser request paths carry the gateway's `/api/` prefix** (`/api/layout-composition/layouts/…`), because the browser talks to
  the one origin (`http://localhost:5180`). The spec writes the path without the prefix.
- **A fix stack was booted (13:46:04Z) and stopped (13:46:39Z) without running anything.** The coordinator's descope arrived
  while it was starting.

## Not covered

- **The whole fix half (T009): pending revision 2.** That covers E1 green, the whole of `e2e/layouts.spec.ts`, spec steps 1-9 by
  hand, step 8's dashboard trace (one `PATCH …/revisions/1` with `If-Match`, 200, no `POST …/draft`), plan §Verification step 4
  (the two-context `LAYOUT_REVISION_STALE` conflict) and the fix screenshots. None of it was run against `f542d86b`, and none is
  claimed.
- **Residual R1** (spec). The designer's seed comes from the list read and its version from the dialog's read. That is the subject
  of O2, and revision 2 is expected to change it. T009 should then say whether R1 is closed.
- **Latency.** None was measured or claimed: §IV N/A, console only.
