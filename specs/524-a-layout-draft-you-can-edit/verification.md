# Verification: A layout draft you can edit (spec 524, #3313)

**Phase 5** (ADR-0037, `.claude/commands/verify.md`). **T008 (the develop half): PASS. The defect is observed as the spec
describes it.** **T009 (the fix half, revision 2): PASS.** Edit draft opens the designer on the existing draft and writes
nothing. It saves through one `PATCH …/revisions/1` with `If-Match`. The designer seeds from the dialog's own read, not from the
list row. **The lost-update probe discriminates.** On commit B (revision 1's code) B's edit is lost with no 409. On the branch
head it survives. A revision that has left draft shows "This revision is no longer a draft." and Save is blocked. T009's record
is the section *Fix half (T009, revision 2)* at the end. The T008 sections between here and there are unchanged.

| | Develop half (T008) | Fix half (T009, revision 2) |
|---|---|---|
| Code | `03fb1a72`: tests present, fix absent | **after** `8b2ac3eb` (commit C `a60355c7` + comment-only `47d1a291`); **before** `30d0bc9a` (commit B: revision 1's app code) |
| E1 | **red** at the `Edit draft` click (`layouts.spec.ts:193`), after every creation step passed | **green** on both stacks (second run on each; each first run failed at sign-in on a cold console, see *Deviations*). Whole `layouts.spec.ts` on after: 7 passed |
| `{D}` row offers | `Publish`, `More actions` → `Discard draft`. No edit action. | `Publish`, `Edit draft`, `More actions` → `Discard draft` |
| `{P}` → Edit (new draft) → Cancel | `POST …/draft` 201 before the designer opens; Cancel writes nothing; the row is `v1 · Published · draft v2` with no `Edit draft` | the row is `v1 · Published · draft v2` and offers `Publish`, `Edit draft`, `Edit (new draft)`, `More actions`; Edit draft opens revision 2 on the published 1×2 grid and writes nothing |
| Steps 1-9, step 8 trace, two-context conflict | n/a (the premise half) | steps 1-9 as written; step 8: one `PATCH …/revisions/1` (200), no `POST …/draft`; conflict: `409 LAYOUT_REVISION_STALE` with Reload, grid kept, reapply 200 |
| Lost-update probe (spec step 10) | n/a | before: A sees 1×1, A's save 200, **B's edit lost, no 409**; after: A sees B's 1×2, A's save 200, **B's edit kept** |
| Revision left draft | n/a | notice shown, Save `aria-disabled="true"`, a further click sends nothing (both cases) |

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

---

## Fix half (T009, revision 2)

**PASS.** There were two stacks, run one at a time. **Before** is commit B, `30d0bc9a`: revision 2's tests on revision 1's app
code. **After** is the branch head, `8b2ac3eb`: commit C plus a comment-only commit and the ticks. The two T008 items left open
above are discharged here. The fix half is covered below, and R1 is answered under *Residual R1*.

**§IV: N/A — console only.**

| | Before: `30d0bc9a` (commit B, revision 1's app code) | After: `8b2ac3eb` (commit C) |
|---|---|---|
| E1 | **green**, 9.5 s (second run) | **green**, 36.1 s (second run) |
| Whole `e2e/layouts.spec.ts` | not run | **7 passed** (4 tests + 3 cleanup) |
| Steps 1-9, step 8's trace | not run | as written; one `PATCH …/revisions/1` → 200, no `POST …/draft` |
| Two contexts, then Reload, then Save | not run | `409 LAYOUT_REVISION_STALE`, Reload offered, no "Try again", grid kept; after Reload the reapply → 200 |
| **Probe: B saves, then A changes a tile** | A's designer: `1×1`, `[Cam 1]`. A's `PATCH` (`If-Match "1"`) → **200**. API: `1x1`, `(0,0)=Cam 2`. **B's edit is lost, with no 409.** | A's designer: `1×2`, `[Cam 1, Cam 2]` (**B's**). A's `PATCH` (`If-Match "1"`) → 200. API: `1x2`, `(0,0)=Cam 2`, `(0,1)=Cam 2`. **B's edit survives and A's is applied.** |
| **Probe: B saves, then A saves unchanged (spec step 10)** | A's designer: `1×1`. A's `PATCH` → 200. B after reload: `1 tile, 1×1`. **B's edit is lost, with no 409.** | A's designer: `1×2`. A's `PATCH` → 200. B after reload: `2 tiles, 1×2`. **B's edit survives.** |
| Revision left draft: designer open / stale list | not run | notice shown, Save `aria-disabled="true"`, a further click sends nothing; from the stale list the designer stays disabled |

### Residual R1

**Closed for the stale-list seed.** In both probe variants on the after stack, A's list still read `1 tile, 1×1` when A clicked
Edit draft. A's designer nevertheless showed B's `1×2` grid and B's tiles, and A's save carried them. On the before stack the
same steps lost B's edit. What remains is the reapply after a `LAYOUT_REVISION_STALE` and Reload: the second save replaces the
other writer's change. The conflict run shows it (A's `1×2` became B's `2×1`). That is the designed outcome (spec *Residual R1*,
spec 305 FR-003), not a lost update: the operator was told.

### How

**Machine.** Darwin arm64, Docker 29.5.2, .NET SDK 10.0.405 (`~/.dotnet`), Aspire 13.6.5, Playwright 1.64.1. Debug build
(`dotnet build src/AppHost/SmartSentinelEye.AppHost.csproj` in each worktree, then `dotnet run --no-build`).

**Code under test.** Two throwaway worktrees, each followed by `pnpm install --frozen-lockfile`. Both were removed afterwards
(`git worktree remove --force`).

```sh
git worktree add .claude/worktrees/3313-before 30d0bc9a --detach
git worktree add .claude/worktrees/3313-after  8b2ac3eb --detach
```

- `git diff --stat f542d86b 30d0bc9a -- apps src` gives `8 files changed, 470 insertions(+), 20 deletions(-)`. All eight are
  `*.test.tsx` (`git diff --name-only … | grep -vc '\.test\.tsx$'` → `0`). So the before stack ran revision 1's production code.
- `git diff --stat 30d0bc9a 8b2ac3eb -- apps src e2e` gives `7 files changed, 113 insertions(+), 36 deletions(-)`. Those are
  T021's seven production files: no test and no e2e file.

**Stacks.** Each stack was booted with
`ASPIRE_DASHBOARD_UNSECURED_ALLOW_ANONYMOUS=true dotnet run --no-build --project src/AppHost/SmartSentinelEye.AppHost.csproj -- PersistentStack=false ScenarioSimulator=false`
from its own worktree, on fresh containers.

| Stack | Ran from | Started | Healthy (Aspire MCP `wait_for_resources`: keycloak, rabbitmq, identity, camera-catalog, overlay-designer, layout-composition, api-gateway, management-web) | PIDs (`dotnet run` / AppHost) | SIGTERM to AppHost | Gone |
|---|---|---|---|---|---|---|
| before | `3313-before` at `30d0bc9a` | 15:55:06Z | 15:58:53Z | 78758 / 78794 | 16:02:55Z (`kill -TERM 78794`) | 16:03:14Z: no AppHost, no `3313-before` process, none of its 8 containers. Its `dcp` processes were gone by 16:03:44Z |
| after | `3313-after` at `8b2ac3eb` | 16:03:50Z | 16:07:28Z | 1924 / 2122 | 16:25:34Z (`kill -TERM 2122`) | 16:25:56Z: no AppHost, no `dcp`, no `3313-after` process, none of its 8 containers |

**Lane lock.**
- `3316-red 2026-12-14T15:17:30Z` held it from my first attempt at 15:30:48Z. I retried every 2 minutes and never broke it.
- Taken at 15:54:49Z on the 13th try: `mkdir _lane/stack.lock`, owner `3313-verify-r2 2026-12-14T15:54:49Z`.
- Released at 16:26:01Z, with the owner still mine.
- The two stacks never overlapped.
- Another project's four containers ran throughout: `tunnel-proxy-5c2ed6fa-…`, `postgres-txvqfksf`, `redis-avxkyrer` and
  `messaging-fsmkbvnw`. They were present before my first boot and after my last stop, with the same IDs, and were not touched.

**Scripts.** Each throwaway Playwright spec was copied from
`/private/tmp/claude-502/s/913320375710/scratchpad/verify3313/scripts/` into the worktree's `e2e/` and run with
`--project=chromium --no-deps`. None was committed.
- `zz-verify3313-fix-walk.spec.ts`: steps 1-9.
- `zz-verify3313-fix-conflict.spec.ts`: two contexts, then Reload, then Save.
- `zz-verify3313-lost-update.spec.ts`: the probe, in two variants.
- `zz-verify3313-left-draft.spec.ts`: two cases.

Revision 1's walk and conflict scripts were revised as T009 asks:
- the radio and the pickers are read only after Save becomes available;
- the conflict script gained Reload, then Save.

### E1

**Before** (`3313-before`, 16:00:35Z-16:01:40Z, exit 0; second run, see *Deviations*):

```sh
pnpm exec playwright test e2e/layouts.spec.ts -g "edits a saved layout draft"
```

```
Running 4 tests using 1 worker

  ✓  1 [chromium] › e2e/layouts.spec.ts:152:5 › operator edits a saved layout draft in place, onto the same revision (9.5s)
[cleanup] archived 0 layout(s); skipped 0
  ✓  2 [cleanup] › e2e/support/archive-e2e-layouts.teardown.ts:51:8 › archive the layouts this run published (6.7s)
[cleanup] archived 0 overlay(s); nothing to do 0; refused 0
  ✓  3 [cleanup] › e2e/support/archive-e2e-overlays.teardown.ts:42:8 › archive the overlays this run published (7.1s)
[cleanup] retired 0 camera(s); skipped 1
[cleanup]   skipped /cameras/01a27548-e821-755f-a0b4-b1f28afffb87
  ✓  4 [cleanup] › e2e/support/retire-e2e-cameras.teardown.ts:61:8 › retire the cameras this run registered (37.8s)

  4 passed (1.1m)
```

**After** (`3313-after`, 16:15:53Z-16:17:55Z, exit 0; second run, see *Deviations*), the same command:

```
Running 4 tests using 1 worker

  ✓  1 [chromium] › e2e/layouts.spec.ts:152:5 › operator edits a saved layout draft in place, onto the same revision (36.1s)
[cleanup] archived 0 layout(s); skipped 0
  ✓  2 [cleanup] › e2e/support/archive-e2e-layouts.teardown.ts:51:8 › archive the layouts this run published (9.1s)
[cleanup] archived 0 overlay(s); nothing to do 0; refused 0
  ✓  3 [cleanup] › e2e/support/archive-e2e-overlays.teardown.ts:42:8 › archive the overlays this run published (12.8s)
[cleanup] retired 0 camera(s); skipped 1
[cleanup]   skipped /cameras/01a27557-349c-7fda-91f6-26ed391992cf
  ✓  4 [cleanup] › e2e/support/retire-e2e-cameras.teardown.ts:61:8 › retire the cameras this run registered (54.5s)

  4 passed (2.0m)
```

**The whole file, after** (16:17:59Z-16:21:18Z, exit 0):

```sh
pnpm exec playwright test e2e/layouts.spec.ts
```

```
Running 7 tests using 1 worker

  ✓  1 [chromium] › e2e/layouts.spec.ts:13:5 › operator opens layouts and the list loads through the gateway (3.7s)
  ✓  2 [chromium] › e2e/layouts.spec.ts:31:5 › operator authors a 2×2 wall referencing a camera and overlay and it appears in the list (12.4s)
  ✓  3 [chromium] › e2e/layouts.spec.ts:95:5 › a second operator publishing the same revision is refused, not silently applied (15.6s)
  ✓  4 [chromium] › e2e/layouts.spec.ts:152:5 › operator edits a saved layout draft in place, onto the same revision (15.4s)
[cleanup] archived 1 layout(s); skipped 0
  ✓  5 [cleanup] › e2e/support/archive-e2e-layouts.teardown.ts:51:8 › archive the layouts this run published (7.2s)
[cleanup] archived 1 overlay(s); nothing to do 0; refused 0
  ✓  6 [cleanup] › e2e/support/archive-e2e-overlays.teardown.ts:42:8 › archive the overlays this run published (5.1s)
[cleanup] retired 0 camera(s); skipped 4
  … (four `[cleanup]   skipped /cameras/…` lines elided)
  ✓  7 [cleanup] › e2e/support/retire-e2e-cameras.teardown.ts:61:8 › retire the cameras this run registered (2.2m)

  7 passed (3.3m)
```

### Steps 1-9 (after)

The walk script logs every non-GET `layout-composition` request with its `If-Match` header, read from the request object it
captured, and every response status:

```sh
pnpm exec playwright test e2e/zz-verify3313-fix-walk.spec.ts --project=chromium --no-deps   # 16:21:38Z-16:22:18Z, exit 0
```

```
[2026-12-14T16:21:57.051Z] step1 camera registered E2E Verify Cam 1797265315869
[2026-12-14T16:22:02.541Z] response POST /api/layout-composition/layouts 201
[2026-12-14T16:22:02.943Z] step2 row: E2E Layout Edit 1797265315869 | v1 · Draft |  | 01a2755c-7014-77e4-8b59-77aed9a1f8c3 |  | 1 tile, 1×1 |  | Publish | Edit draft | More actions
[2026-12-14T16:22:03.147Z] step3 actions: {"buttons":["Publish","Edit draft","More actions"],"menu":["Discard draft"]}
[2026-12-14T16:22:04.799Z] step4 Save draft available
[2026-12-14T16:22:04.808Z] step4 #layout-name count: 0
[2026-12-14T16:22:04.816Z] step4 checked grid: 1×1
[2026-12-14T16:22:04.820Z] step4 tile cameras: ["E2E Verify Cam 1797265315869"]
[2026-12-14T16:22:04.821Z] step4 writes since the click (open sends nothing): []
[2026-12-14T16:22:05.206Z] step5 clicking Save draft
[2026-12-14T16:22:06.034Z] response PATCH /api/layout-composition/layouts/01a2755c-7014-77e4-8b59-77aed9a1f8c3/revisions/1 200
[2026-12-14T16:22:06.660Z] step5 dialog closed
[2026-12-14T16:22:06.721Z] step6 row: E2E Layout Edit 1797265315869 | v1 · Draft |  | 01a2755c-7014-77e4-8b59-77aed9a1f8c3 |  | 2 tiles, 1×2 |  | Publish | Edit draft | More actions
[2026-12-14T16:22:06.726Z] step6 writes for the whole edit: ["PATCH /api/layout-composition/layouts/01a2755c-7014-77e4-8b59-77aed9a1f8c3/revisions/1 if-match=\"0\""]
[2026-12-14T16:22:06.729Z] step6 alerts on page: 0
[2026-12-14T16:22:11.127Z] step7 after reload row: E2E Layout Edit 1797265315869 | v1 · Draft |  | 01a2755c-7014-77e4-8b59-77aed9a1f8c3 |  | 2 tiles, 1×2 |  | Publish | Edit draft | More actions
[2026-12-14T16:22:11.402Z] response POST /api/layout-composition/layouts/01a2755c-7014-77e4-8b59-77aed9a1f8c3/revisions/1/publish 200
[2026-12-14T16:22:12.108Z] step9 {P} row: E2E Layout Edit 1797265315869 | v1 · Published |  | 01a2755c-7014-77e4-8b59-77aed9a1f8c3 |  | 2 tiles, 1×2 |  | Edit (new draft) | More actions
[2026-12-14T16:22:12.203Z] step9 {P} actions: {"buttons":["Edit (new draft)","More actions"],"menu":["Revert","Archive"]}
[2026-12-14T16:22:13.132Z] response POST /api/layout-composition/layouts/01a2755c-7014-77e4-8b59-77aed9a1f8c3/draft 201
[2026-12-14T16:22:13.932Z] step9 {P,D} row: E2E Layout Edit 1797265315869 | v1 · Published · draft v2 |  | 01a2755c-7014-77e4-8b59-77aed9a1f8c3 |  | 2 tiles, 1×2 |  | Publish | Edit draft | Edit (new draft) | More actions
[2026-12-14T16:22:14.043Z] step9 {P,D} actions: {"buttons":["Publish","Edit draft","Edit (new draft)","More actions"],"menu":["Discard draft","Revert","Archive"]}
[2026-12-14T16:22:14.045Z] step9 writes (publish, branch, cancel): ["POST /api/layout-composition/layouts/01a2755c-7014-77e4-8b59-77aed9a1f8c3/revisions/1/publish if-match=\"1\"","POST /api/layout-composition/layouts/01a2755c-7014-77e4-8b59-77aed9a1f8c3/draft if-match=\"2\""]
[2026-12-14T16:22:16.115Z] step9 reopen: Save draft available
[2026-12-14T16:22:16.126Z] step9 reopen checked grid: 1×2
[2026-12-14T16:22:16.138Z] step9 reopen tile cameras: ["E2E Verify Cam 1797265315869","E2E Verify Cam 1797265315869"]
[2026-12-14T16:22:16.149Z] step9 reopen notice "no longer a draft": 0
[2026-12-14T16:22:16.149Z] step9 reopen writes since the click: []
[2026-12-14T16:22:16.585Z] response PATCH /api/layout-composition/layouts/01a2755c-7014-77e4-8b59-77aed9a1f8c3/revisions/2 200
[2026-12-14T16:22:17.198Z] step9 save writes: ["PATCH /api/layout-composition/layouts/01a2755c-7014-77e4-8b59-77aed9a1f8c3/revisions/2 if-match=\"3\""]
[2026-12-14T16:22:17.201Z] step9 final row: E2E Layout Edit 1797265315869 | v1 · Published · draft v2 |  | 01a2755c-7014-77e4-8b59-77aed9a1f8c3 |  | 2 tiles, 1×2 |  | Publish | Edit draft | Edit (new draft) | More actions
  ✓  1 [chromium] › e2e/zz-verify3313-fix-walk.spec.ts:39:5 › verify 3313 fix half: spec steps 1-9 by hand (29.2s)
```

What each step showed:
- **Steps 2-3.** The new `{D}` row offers `Publish`, `Edit draft` and `More actions` → `Discard draft`.
- **Step 4.** The dialog is `Edit layout`, with no Name field. Once Save is available, it shows the draft as saved (`1×1`, tile 0 =
  the camera). Opening it wrote nothing.
- **Steps 5-7.** The one write is `PATCH …/revisions/1` with `If-Match "0"`, answered 200. The row stays `v1 · Draft` and reads
  `2 tiles, 1×2`, also after a reload. There are no alerts.
- **Step 9.**
  - `{P}` offers `Edit (new draft)` and no `Edit draft`.
  - After `Edit (new draft)` → `Cancel`, the row is `v1 · Published · draft v2`. It offers `Publish`, `Edit draft`,
    `Edit (new draft)`, `More actions`, in that DOM order.
  - Edit draft opens revision 2 on the published `1×2` grid with both tiles, writes nothing, and shows no not-a-draft notice.
  - Saving it unchanged goes to `PATCH …/revisions/2`. Edit draft is bound to the newest draft, not revision 1.

### Step 8: the trace in the Aspire dashboard

The trace was read through the dashboard's own data, in two ways:
- the Aspire MCP `list_traces` with `search` = the layout path;
- the dashboard API, `GET https://localhost:17069/api/telemetry/spans?resource=api-gateway&search=01a2755c-7014-77e4-8b59-77aed9a1f8c3`
  (anonymous, because of the flag above).

The gateway's server spans for this layout, in time order:

```
16:22:03.501 GET   /api/layout-composition/layouts/01a2755c-7014-77e4-8b59-77aed9a1f8c3                     200  eaa8150583bc
16:22:05.442 PATCH /api/layout-composition/layouts/01a2755c-7014-77e4-8b59-77aed9a1f8c3/revisions/1         200  ec7284aa6e63
16:22:06.038 GET   /api/layout-composition/layouts/01a2755c-7014-77e4-8b59-77aed9a1f8c3                     200  c3e7f0c87f34
16:22:11.242 POST  /api/layout-composition/layouts/01a2755c-7014-77e4-8b59-77aed9a1f8c3/revisions/1/publish 200  f5425e2de0b1
16:22:12.290 POST  /api/layout-composition/layouts/01a2755c-7014-77e4-8b59-77aed9a1f8c3/draft               201  d295e4fc1f0e
16:22:13.279 GET   /api/layout-composition/layouts/01a2755c-7014-77e4-8b59-77aed9a1f8c3                     200  d86fdb9bac60
16:22:15.124 GET   /api/layout-composition/layouts/01a2755c-7014-77e4-8b59-77aed9a1f8c3                     200  0ba0a8c498d6
16:22:16.415 PATCH /api/layout-composition/layouts/01a2755c-7014-77e4-8b59-77aed9a1f8c3/revisions/2         200  066329561115
16:22:16.586 GET   /api/layout-composition/layouts/01a2755c-7014-77e4-8b59-77aed9a1f8c3                     200  4eb4a495ebbc
```

- **Exactly one `PATCH …/revisions/1`**: trace `ec7284aa6e63973f2f0ed2233df19249`, 588 ms, `hasError: false`. The chain:
  - gateway `PATCH /api/layout-composition/{**catch-all}`, `url.path` `…/revisions/1`, `http.response.status_code` `200 OK`;
  - the gateway's client `PATCH` to layout-composition;
  - layout-composition's server span `PATCH /layouts/{layoutIdentifier:guid}/revisions/{revisionNumber:int}`, `200 OK`;
  - its `postgresql` span, which ends in
    `UPDATE layouts SET version = @p9 WHERE layout_id = @p10 AND version = @p11;`. That is the in-transaction token (ADR-0113).
- **No `POST …/draft` in steps 4-7.** The only `POST …/draft` for this layout is at 16:22:12.290Z, trace `d295e4fc…`, 201. That is
  step 9's deliberate `Edit (new draft)`, after the publish at 16:22:11.242Z.
- **The edit's own read.** The `GET …/layouts/{id}` at 16:22:03.501Z is the dialog's read at the Edit draft click (16:22:03.1Z).
  The one at 16:22:06.038Z is the re-read after the save.
- **`If-Match` is not a span attribute.** The trace records no request headers. The header comes from the browser side of the same
  request: the walk's `if-match="0"`, and E1's own assertion `toMatch(/^"\d+"$/)`, which is green.

### Two contexts, then Reload, then Save (after)

```sh
pnpm exec playwright test e2e/zz-verify3313-fix-conflict.spec.ts --project=chromium --no-deps   # 16:24:20Z-16:24:33Z, exit 0
```

```
[2026-12-14T16:24:31.509Z] both designers open and seeded, Save available in both
[2026-12-14T16:24:31.702Z] A response PATCH /api/layout-composition/layouts/01a2755e-aa1b-7c50-9fcb-48228d86ada7/revisions/1 200 
[2026-12-14T16:24:31.703Z] A request PATCH /api/layout-composition/layouts/01a2755e-aa1b-7c50-9fcb-48228d86ada7/revisions/1 if-match="0"
[2026-12-14T16:24:31.961Z] A saved; A row: E2E Layout Conflict 1797265466275 | v1 · Draft |  | 01a2755e-aa1b-7c50-9fcb-48228d86ada7 |  | 2 tiles, 1×2 |  | Publish | Edit draft | More actions
[2026-12-14T16:24:32.137Z] B request PATCH /api/layout-composition/layouts/01a2755e-aa1b-7c50-9fcb-48228d86ada7/revisions/1 if-match="0"
[2026-12-14T16:24:32.161Z] B response PATCH /api/layout-composition/layouts/01a2755e-aa1b-7c50-9fcb-48228d86ada7/revisions/1 409 {"type":"https://tools.ietf.org/html/rfc9110#section-15.5.10","title":"LAYOUT_REVISION_STALE","status":409,"detail":"Layout 01a2755e-aa1b-7c50-9fcb-48228d86ada7 has changed since version 0 (now 1). Re-read it and reapply the change.","traceId":"00-e6055bc760ccef376c45b9928e92d96e-91c7d1931b600e31-01"}
[2026-12-14T16:24:32.197Z] B alert text: "Layout 01a2755e-aa1b-7c50-9fcb-48228d86ada7 has changed since version 0 (now 1). Re-read it and reapply the change. Reload"
[2026-12-14T16:24:32.199Z] B alert Reload controls: 1
[2026-12-14T16:24:32.202Z] B "Try again" anywhere in dialog: 0
[2026-12-14T16:24:32.204Z] B dialog still open: 1
[2026-12-14T16:24:32.208Z] B 2×1 still checked: true
[2026-12-14T16:24:32.214Z] B tile cameras: ["E2E Verify Cam 1797265466275","E2E Verify Cam 1797265466275"]
[2026-12-14T16:24:32.373Z] B after Reload: Save available; 2×1 still checked: true
[2026-12-14T16:24:32.378Z] B after Reload: notice "no longer a draft": 0
[2026-12-14T16:24:32.461Z] B response PATCH /api/layout-composition/layouts/01a2755e-aa1b-7c50-9fcb-48228d86ada7/revisions/1 200 
[2026-12-14T16:24:32.461Z] B request PATCH /api/layout-composition/layouts/01a2755e-aa1b-7c50-9fcb-48228d86ada7/revisions/1 if-match="1"
[2026-12-14T16:24:32.723Z] B reapplied; B row: E2E Layout Conflict 1797265466275 | v1 · Draft |  | 01a2755e-aa1b-7c50-9fcb-48228d86ada7 |  | 2 tiles, 2×1 |  | Publish | Edit draft | More actions
[2026-12-14T16:24:33.631Z] A after reload row: E2E Layout Conflict 1797265466275 | v1 · Draft |  | 01a2755e-aa1b-7c50-9fcb-48228d86ada7 |  | 2 tiles, 2×1 |  | Publish | Edit draft | More actions
  ✓  1 [chromium] › e2e/zz-verify3313-fix-conflict.spec.ts:29:5 › verify 3313 fix half: two contexts edit one draft, the second is refused stale, then Reload and Save (11.0s)
```

Excerpt, in printed order. The script logs a request's line once its headers resolve, so a response can print first. The full
logs of every run are in `/private/tmp/claude-502/s/913320375710/scratchpad/verify3313/r2_*.txt`.

- B's stale save is refused with `LAYOUT_REVISION_STALE`. The server's detail is shown, with one `Reload` and no "Try again". B's
  `2×1` grid and tiles are kept.
- After Reload, Save is available again under `If-Match "1"`, and the reapply is accepted. This is the designed outcome recorded
  under *Residual R1*.

### The lost-update probe, both stacks

**How A's list is held.** Before A signs in, a `page.route` is installed on A's page for the **list URL only**
(`…/layout-composition/layouts`, GET). It passes requests through and remembers the last answer. Once A's row reads
`1 tile, 1×1`, the route freezes that answer and replays it for every later list GET. The script asserts the frozen body contains
the layout. The dialog's `GET …/layouts/{id}` is not routed.

The outcome is read in two ways:
- **through the API**: `GET /api/layout-composition/layouts/{id}` from B's browser context, with B's bearer taken from B's own
  requests (never logged or written down);
- from B's row after a reload.

Both contexts are separate browser contexts signed in as the seeded `operator`.

Two variants ran on each stack:
- **Changed** (the phase-5 brief): A starts 1×1 with Cam 1. B makes it 1×2 = [Cam 1, Cam 2]. A, from its stale list, sets tile 0 to
  Cam 2 and saves.
- **Unchanged** (T009 and spec step 10 as written): A starts 1×1. B makes it 1×2. A saves without changing anything.

```sh
VERIFY_STACK=before pnpm exec playwright test e2e/zz-verify3313-lost-update.spec.ts --project=chromium --no-deps   # 16:01:44Z-16:02:38Z, exit 0
VERIFY_STACK=after  pnpm exec playwright test e2e/zz-verify3313-lost-update.spec.ts --project=chromium --no-deps   # 16:24:38Z-16:24:59Z, exit 0
```

The script asserts the setup and records the outcome. It does not assert the outcome, so it passes on both stacks; the outcome is
read from its log.

**Before (commit B, revision 1's code), variant "changed"**: camera 1 = `01a2754a-038d-…`, camera 2 = `01a2754a-1251-…`.

```
[2026-12-14T16:02:00.629Z] [before] A created and holds its list at: E2E Layout Probe Changed 1797264113469 | v1 · Draft |  | 01a2754a-199a-712d-adcf-0dbbe78db299 |  | 1 tile, 1×1 |  | Publish | Edit draft | More actions layout 01a2754a-199a-712d-adcf-0dbbe78db299
[2026-12-14T16:02:06.626Z] [before] initial API read: [{"revisionNumber":1,"state":"Draft","grid":"1x1","tiles":["(0,0)=01a2754a-038d-7765-9b65-a050b987437b"]}]
[2026-12-14T16:02:07.758Z] [before] B PATCH /api/layout-composition/layouts/01a2754a-199a-712d-adcf-0dbbe78db299/revisions/1 if-match="0" -> 200 
[2026-12-14T16:02:08.138Z] [before] B saved; B row: E2E Layout Probe Changed 1797264113469 | v1 · Draft |  | 01a2754a-199a-712d-adcf-0dbbe78db299 |  | 2 tiles, 1×2 |  | Publish | Edit draft | More actions
[2026-12-14T16:02:08.217Z] [before] after B, API read: {"version":1,"revisions":[{"revisionNumber":1,"state":"Draft","grid":"1x2","tiles":["(0,0)=01a2754a-038d-7765-9b65-a050b987437b","(0,1)=01a2754a-1251-7ca9-8321-f1303b038804"]}]}
[2026-12-14T16:02:08.231Z] [before] A row before Edit draft (stale list): E2E Layout Probe Changed 1797264113469 | v1 · Draft |  | 01a2754a-199a-712d-adcf-0dbbe78db299 |  | 1 tile, 1×1 |  | Publish | Edit draft | More actions
[2026-12-14T16:02:08.602Z] [before] A designer, Save available. checked grid: 1×1
[2026-12-14T16:02:08.619Z] [before] A designer pickers: ["E2E Probe Cam 1 1797264113469"]
[2026-12-14T16:02:09.377Z] [before] A PATCH /api/layout-composition/layouts/01a2754a-199a-712d-adcf-0dbbe78db299/revisions/1 if-match="1" -> 200 
[2026-12-14T16:02:09.382Z] [before] A list GET replayed from the frozen answer, count 1
[2026-12-14T16:02:09.832Z] [before] A alerts after save: 0
[2026-12-14T16:02:10.149Z] [before] outcome API read: status 200 version 2 revision 1: {"revisionNumber":1,"state":"Draft","grid":"1x1","tiles":["(0,0)=01a2754a-1251-7ca9-8321-f1303b038804"]}
[2026-12-14T16:02:11.751Z] [before] outcome B row after reload: E2E Layout Probe Changed 1797264113469 | v1 · Draft |  | 01a2754a-199a-712d-adcf-0dbbe78db299 |  | 1 tile, 1×1 |  | Publish | Edit draft | More actions
[2026-12-14T16:02:12.160Z] [before] camera ids: camera 1 = 01a2754a-038d-7765-9b65-a050b987437b , camera 2 = 01a2754a-1251-7ca9-8321-f1303b038804
[2026-12-14T16:02:12.171Z] [before] B designer after reload: grid 1×1 pickers ["E2E Probe Cam 2 1797264113469"]
```

**After (commit C), variant "changed"**: camera 1 = `01a2755e-e2e4-…`, camera 2 = `01a2755e-e551-…`.

```
[2026-12-14T16:24:44.372Z] [after] A created and holds its list at: E2E Layout Probe Changed 1797265482125 | v1 · Draft |  | 01a2755e-e918-7132-a653-c001e28f41d8 |  | 1 tile, 1×1 |  | Publish | Edit draft | More actions layout 01a2755e-e918-7132-a653-c001e28f41d8
[2026-12-14T16:24:47.443Z] [after] initial API read: [{"revisionNumber":1,"state":"Draft","grid":"1x1","tiles":["(0,0)=01a2755e-e2e4-77e0-baa3-de8f8b0e535c"]}]
[2026-12-14T16:24:48.115Z] [after] B PATCH /api/layout-composition/layouts/01a2755e-e918-7132-a653-c001e28f41d8/revisions/1 if-match="0" -> 200 
[2026-12-14T16:24:48.380Z] [after] B saved; B row: E2E Layout Probe Changed 1797265482125 | v1 · Draft |  | 01a2755e-e918-7132-a653-c001e28f41d8 |  | 2 tiles, 1×2 |  | Publish | Edit draft | More actions
[2026-12-14T16:24:48.388Z] [after] after B, API read: {"version":1,"revisions":[{"revisionNumber":1,"state":"Draft","grid":"1x2","tiles":["(0,0)=01a2755e-e2e4-77e0-baa3-de8f8b0e535c","(0,1)=01a2755e-e551-7d26-9b6b-86481ecd4481"]}]}
[2026-12-14T16:24:48.397Z] [after] A row before Edit draft (stale list): E2E Layout Probe Changed 1797265482125 | v1 · Draft |  | 01a2755e-e918-7132-a653-c001e28f41d8 |  | 1 tile, 1×1 |  | Publish | Edit draft | More actions
[2026-12-14T16:24:48.484Z] [after] A designer, Save available. checked grid: 1×2
[2026-12-14T16:24:48.491Z] [after] A designer pickers: ["E2E Probe Cam 1 1797265482125","E2E Probe Cam 2 1797265482125"]
[2026-12-14T16:24:48.809Z] [after] A PATCH /api/layout-composition/layouts/01a2755e-e918-7132-a653-c001e28f41d8/revisions/1 if-match="1" -> 200 
[2026-12-14T16:24:48.810Z] [after] A list GET replayed from the frozen answer, count 1
[2026-12-14T16:24:49.067Z] [after] A alerts after save: 0
[2026-12-14T16:24:49.081Z] [after] outcome API read: status 200 version 2 revision 1: {"revisionNumber":1,"state":"Draft","grid":"1x2","tiles":["(0,0)=01a2755e-e551-7d26-9b6b-86481ecd4481","(0,1)=01a2755e-e551-7d26-9b6b-86481ecd4481"]}
[2026-12-14T16:24:49.986Z] [after] outcome B row after reload: E2E Layout Probe Changed 1797265482125 | v1 · Draft |  | 01a2755e-e918-7132-a653-c001e28f41d8 |  | 2 tiles, 1×2 |  | Publish | Edit draft | More actions
[2026-12-14T16:24:50.181Z] [after] camera ids: camera 1 = 01a2755e-e2e4-77e0-baa3-de8f8b0e535c , camera 2 = 01a2755e-e551-7d26-9b6b-86481ecd4481
[2026-12-14T16:24:50.187Z] [after] B designer after reload: grid 1×2 pickers ["E2E Probe Cam 2 1797265482125","E2E Probe Cam 2 1797265482125"]
```

**Variant "unchanged"** (spec step 10), the lines that decide it. The two blocks above are excerpts too. The creation,
`A writes:` and `A list replays served:` lines are left out; the full logs are `r2_before_probe.txt` and `r2_after_probe.txt` in
the scratchpad folder.

```
[2026-12-14T16:02:30.914Z] [before] A row before Edit draft (stale list): E2E Layout Probe Unchanged 1797264138821 | v1 · Draft |  | 01a2754a-6aef-7082-852e-2dff48855787 |  | 1 tile, 1×1 |  | Publish | Edit draft | More actions
[2026-12-14T16:02:31.267Z] [before] A designer, Save available. checked grid: 1×1
[2026-12-14T16:02:31.752Z] [before] A PATCH /api/layout-composition/layouts/01a2754a-6aef-7082-852e-2dff48855787/revisions/1 if-match="1" -> 200 
[2026-12-14T16:02:32.583Z] [before] outcome API read: status 200 version 2 revisions: [{"revisionNumber":1,"state":"Draft","grid":"1x1","tiles":["(0,0)=01a2754a-63ea-728d-8432-0b2ea6199123"]}]
[2026-12-14T16:02:37.175Z] [before] outcome B row after reload: E2E Layout Probe Unchanged 1797264138821 | v1 · Draft |  | 01a2754a-6aef-7082-852e-2dff48855787 |  | 1 tile, 1×1 |  | Publish | Edit draft | More actions

[2026-12-14T16:24:57.562Z] [after] A row before Edit draft (stale list): E2E Layout Probe Unchanged 1797265492936 | v1 · Draft |  | 01a2755f-10c4-71f2-b5fb-7fe35e99c869 |  | 1 tile, 1×1 |  | Publish | Edit draft | More actions
[2026-12-14T16:24:57.653Z] [after] A designer, Save available. checked grid: 1×2
[2026-12-14T16:24:57.658Z] [after] A designer pickers: ["E2E Probe Cam 1 1797265492936","E2E Probe Cam 1 1797265492936"]
[2026-12-14T16:24:58.039Z] [after] A PATCH /api/layout-composition/layouts/01a2755f-10c4-71f2-b5fb-7fe35e99c869/revisions/1 if-match="1" -> 200 
[2026-12-14T16:24:58.313Z] [after] outcome API read: status 200 version 2 revisions: [{"revisionNumber":1,"state":"Draft","grid":"1x2","tiles":["(0,0)=01a2755f-0d0d-7bdc-8dd9-5074358d1c0a","(0,1)=01a2755f-0d0d-7bdc-8dd9-5074358d1c0a"]}]
[2026-12-14T16:24:59.223Z] [after] outcome B row after reload: E2E Layout Probe Unchanged 1797265492936 | v1 · Draft |  | 01a2755f-10c4-71f2-b5fb-7fe35e99c869 |  | 2 tiles, 1×2 |  | Publish | Edit draft | More actions
```

**What discriminates.** Everything up to A's click is the same on both stacks:
- B's save is accepted at version 0 → 1;
- A's row still reads `1 tile, 1×1`;
- A's `PATCH` carries `If-Match "1"` (current, from the dialog's fresh read) and is answered **200**.

The difference is what A's designer showed, and so what A's PATCH carried:
- **Before**: the row's `1×1` tiles. The server cannot tell, because the version is current, and B's grid and tile are gone.
- **After**: the dialog's own read, which is B's `1×2`. Both B's grid and tile 1 and A's tile 0 survive.

The list replay was served **once per run, after A's own save** (the mutation's list refetch). It was never served before A's
click. A's list was stale on its own, as it would be for an operator who keeps the tab focused, and the route did not shape what A
clicked on.

### A revision that left draft (after)

```sh
pnpm exec playwright test e2e/zz-verify3313-left-draft.spec.ts --project=chromium --no-deps   # 16:25:04Z-16:25:25Z, exit 0
```

Excerpt. The creation lines and the `A writes from the first click:` and `A list replays` lines are left out; the full log is
`r2_after_left_draft.txt`.

```
[2026-12-14T16:25:13.679Z] A designer seeded, Save available; notice count: 0
[2026-12-14T16:25:13.879Z] B POST /api/layout-composition/layouts/01a2755f-5214-7009-bc56-1f25034814e6/revisions/1/publish if-match="0" -> 200 
[2026-12-14T16:25:14.035Z] B published; B row: E2E Layout Left Open 1797265509511 | v1 · Published |  | 01a2755f-5214-7009-bc56-1f25034814e6 |  | 1 tile, 1×1 |  | Edit (new draft) | More actions
[2026-12-14T16:25:14.134Z] A clicks Save draft (its read still says Draft)
[2026-12-14T16:25:14.230Z] A PATCH /api/layout-composition/layouts/01a2755f-5214-7009-bc56-1f25034814e6/revisions/1 if-match="0" -> 409 {"type":"https://tools.ietf.org/html/rfc9110#section-15.5.10","title":"LAYOUT_REVISION_STALE","status":409,"detail":"Layout 01a2755f-5214-7009-bc56-1f25034814e6 has changed since version 0 (now 1). Re-read it and reapply the change.","traceId":"00-db72000ffec00cc9f1283d01f07c10be-bd55a09292fc0a99-01"}
[2026-12-14T16:25:14.291Z] A alert count: 1 text: "Layout 01a2755f-5214-7009-bc56-1f25034814e6 has changed since version 0 (now 1). Re-read it and reapply the change. Reload"
[2026-12-14T16:25:14.292Z] A notice visible: true
[2026-12-14T16:25:14.294Z] A Save aria-disabled: true
[2026-12-14T16:25:14.295Z] A designer kept the change: 1×2 checked = true
[2026-12-14T16:25:14.296Z] A "Try again" in dialog: 0
[2026-12-14T16:25:15.893Z] A writes after a second Save click while blocked: []
  ✓  1 [chromium] › e2e/zz-verify3313-left-draft.spec.ts:88:5 › left draft while the designer was open: the notice shows and Save is blocked (9.9s)
[2026-12-14T16:25:23.669Z] B POST /api/layout-composition/layouts/01a2755f-762e-76d1-af8b-bc825990c6e8/revisions/1/publish if-match="0" -> 200 
[2026-12-14T16:25:23.752Z] A row (stale list): E2E Layout Left Stale 1797265518852 | v1 · Draft |  | 01a2755f-762e-76d1-af8b-bc825990c6e8 |  | 1 tile, 1×1 |  | Publish | Edit draft | More actions
[2026-12-14T16:25:23.918Z] A notice visible: true
[2026-12-14T16:25:23.920Z] A Save aria-disabled: true
[2026-12-14T16:25:23.922Z] A grid radios disabled: true
[2026-12-14T16:25:23.924Z] A tile-0 picker disabled: true
[2026-12-14T16:25:25.655Z] A writes after Edit draft and a Save click: []
  ✓  2 [chromium] › e2e/zz-verify3313-left-draft.spec.ts:129:5 › left draft before the designer opened, from a stale list: the notice shows and Save is blocked (9.9s)
```

- **The draft left draft while the designer was open.** A's designer had seeded. B published. A changed the grid to `1×2` and
  clicked Save.
  - The server answered `LAYOUT_REVISION_STALE`, because the publish moved the version and `If-Match` is checked first.
  - The refusal's own re-read then showed that revision 1 is `Published`. The notice "This revision is no longer a draft."
    appeared, and Save went to `aria-disabled="true"`. A's `1×2` stayed in the designer.
  - A second Save click sent nothing.
- **The draft left draft before the designer opened.** A's list was frozen and still showed `v1 · Draft` with `Edit draft`. A
  clicked it.
  - The dialog's read showed `Published`. The notice appeared, and Save was blocked.
  - The designer never seeded, so the grid radios and the tile pickers stayed disabled.
  - Nothing was written: no write between the Edit draft click and the end, including a Save click.

### Screenshots

All are in `/private/tmp/claude-502/s/913320375710/scratchpad/verify3313/`:

| File | Shows |
|---|---|
| `fix-step3-row-with-edit-draft.png` | the `{D}` row: `Publish`, `Edit draft`, `More actions` |
| `fix-step4-designer-on-draft.png` | `Edit layout` on the draft, `1×1`, tile 0 = the camera, Save available |
| `fix-step7-row-after-reload.png` | `v1 · Draft`, `2 tiles, 1×2` after a reload |
| `fix-step9-PD-row.png` | `v1 · Published · draft v2`: `Publish`, `Edit draft`, `Edit (new draft)`, `More actions` |
| `fix-step9-designer-on-v2.png` | Edit draft on revision 2: `1×2`, both tiles |
| `fix-conflict-second-context-stale.png` | B's dialog: the `LAYOUT_REVISION_STALE` detail with `Reload`, B's `2×1` kept |
| `probe-before-changed-A-designer.png` / `probe-after-changed-A-designer.png` | **side by side**: A's designer from a stale list, `1×1` [Cam 1] before, `1×2` [Cam 1, Cam 2] after |
| `probe-before-unchanged-A-designer.png` / `probe-after-unchanged-A-designer.png` | the same, variant "unchanged": `1×1` before, `1×2` after |
| `probe-before-*-B-row-after.png` / `probe-after-*-B-row-after.png` | B's reloaded row: `1 tile, 1×1` before, `2 tiles, 1×2` after |
| `left-draft-open-designer-notice.png` | the notice under A's kept `1×2`, the stale-refusal alert, Save dimmed |
| `left-draft-stale-list-notice.png` | the notice, the disabled designer, Save dimmed |

### Deviations (fix half)

- **E1's first run on each cold stack failed at sign-in, before any layout step.** The second run on each was green, and those are
  the runs quoted above. Per `verify.md` a cold-stack failure is a real finding. This one is outside this slice, so it is reported
  rather than absorbed.
  - **Before** (15:59:03Z-16:00:23Z): `signInAsOperator` timed out waiting 15 s for the `Cameras` heading. The page snapshot shows
    the shell with `status: Loading…`.
  - **After** (16:07:28Z-16:15:15Z): the sign-in click hit the 300 s test timeout, `waiting for "http://localhost:5180/"
    navigation to finish`. The cleanup teardown's sign-in failed the same way.
  - In the after run, management-web's console log shows Vite's dependency optimizer in the freshly installed worktree:
    `[optimizer] scanning dependencies...` at 16:04:21Z, `bundling dependencies...` at 16:07:49Z, `optimized dependencies changed.
    reloading` at 16:07:55Z, then `[Unhandled rejection] TypeError: Failed to fetch dynamically imported module:
    http://localhost:5180/@id/__x00__virtual:mf:__mfe_internal__shell__…` at 16:08:24Z.
  - So it is the console dev server's first start with no dependency cache, not this change. T008's develop-half run did not hit
    it. **Candidate follow-up** for the e2e harness or the Vite config: the orchestrator decides.
- **The probe ran in two variants.**
  - T009 as written: A saves unchanged.
  - The phase-5 brief: A changes another tile, and the outcome is re-read through the API.

  Both discriminate.
- **In the "left draft while open" case, the server answered `LAYOUT_REVISION_STALE`, not `LAYOUT_REVISION_NOT_DRAFT`.** Publishing
  moves the chain version, and the handler checks `If-Match` before the state. The notice came from the refusal's re-read.
- **Both contexts are the same seeded user** (`operator`), signed in separately. Server-side concurrency does not depend on
  identity.
- **"Nothing sent" after a blocked Save click** was observed over a fixed 1.5 s window in a throwaway script. It is a probe, not a
  test, and not a pattern for the suite (ADR-0150).
- **The summary at the top of this note was updated**: its opening paragraph and the table's T009 column. The T008 sections were
  not edited. That includes T008's *Not covered*, whose fix-half item is discharged here.

### Not covered (fix half)

- **The `LAYOUT_REVISION_NOT_DRAFT` refusal's wording and Reload (FR-018) were not seen end to end.** Through the UI a publish
  always moves the version, so the server answers `_STALE` first. Revision 2 no longer sends a current `If-Match` for a revision
  its read shows is not a draft. R13 (component level) is the only evidence.
- **R9 and R10's timing windows were not driven end to end.** R9 is a reopen while one's own post-save re-read is in flight. R10 is
  a cancel and reopen within the 60 s cache after another operator's save. The probe covers the stale list; R9 and R10 are covered
  by the real-RTK component tests and M10/M11.
- **The designer's transient disabled state** on a normal open (FR-017, before the seed lands) was too short to capture. It was
  observed only where the seed never lands (the stale-list case above).
- **The reapply after Reload** replaces the other writer's change. It was observed (A's `1×2` became B's `2×1`), and it is the
  designed outcome (spec *Residual R1*), not a lost update.
- **Not checked**:
  - focus on closing the designer (O6, FR8);
  - `ChainRecoveryNotice`'s "Save is available" announcement after a not-a-draft read (O7);
  - the overlay twin's seed (O8);
  - Edit (new draft)'s designer under revision 2 beyond open and Cancel.
- **Chromium only.**
- **Latency.** None was measured or claimed: §IV N/A, console only.
