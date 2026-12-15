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

---

## Revision 3 delta: fix half, accessibility (T032)

**PASS for (a)-(d).** One stack at D3 (`1c6ad565`), booted from a throwaway worktree. Chromium's accessibility tree was read
through CDP (`Accessibility.getFullAXTree`, plus `getPartialAXTree` on the notice, Save and the designer fieldset).

**§IV: N/A — console only.**

| | Expected (spec step 11, T032 gate, the phase-6 delta reviewer's additions) | Observed | |
|---|---|---|---|
| (a1) designer open, B publishes, A's Save is refused, then Reload | a `status` node, `live: polite`, `ignored: false`, holding the sentence; Save's description is the sentence; no `busy` | as expected, after the refusal and again after Reload | **PASS** |
| (a2) spec step 11(a): A's list held, B publishes, A clicks Edit draft | the same, with the designer never seeded | as expected; the fieldset carries `disabled` and no `aria-busy`; the AX group has no `busy` | **PASS** |
| (b) A's read answered 503, B publishes, A clicks Retry | the focused AX node is the notice, not Save | the focused node is the notice: `role: status`, **`name: ""`**. Save is not focused | **PASS** (the name finding is below) |
| (b-control) the same Retry, nothing published | focus lands on Save (the existing behaviour) | focused: `button` "Save draft" | **PASS** |
| (c) a normal Edit draft open | an empty `status` node, `ignored: false`; Save has no description; no `busy` once Save is available; no extra gap | as expected; fieldset bottom to button row = 16 px (one `gap-4`) | **PASS** |
| (c-busy) the same open, with the dialog's read held back 2.5 s | `busy` while the seed is awaited, gone after | `busy: {"type":"boolean","value":1}` while waiting; absent once seeded | **PASS** |
| (c) M30 (`'hidden'` instead of `'sr-only'`) | (c)'s `ignored: false` goes red | **not run**: the stack's containers were removed from outside, twice (see *Deviations*) | not covered |
| (d) E1 | green | green, 6.1 s | **PASS** |

### Findings

- **The focused notice has an empty accessible name.** ARIA `status` takes no name from content. Chromium computes the name
  from `aria-labelledby`, `aria-label` and `title` only, and finds none (excerpt (b) below). A screen reader that lands on it
  will probably say only "status". The sentence reaches the user through the live region's announcement and through Save's
  description, but not through the focus move itself. The reviewer flagged this in advance; it is now observed. It is the
  input for revision 4, and it is not fixed here.
- **O7 is wider than recorded.** `ChainRecoveryNotice`'s status region says "The layout was read. Save is available." while
  Save is blocked, on path (b) as recorded. It does the same on path (a1), after the refused Save's own re-read and again after
  Reload. On (a2) it stays empty, because a dialog's first read is silent (FR-010).
- **The focused notice has no visible focus indicator** (`focus:outline-none`). This is by design: plan §Code change 12 makes it
  a script-only target, as `PageHeading` is. The screenshot of (b) shows the notice without a ring.
- **Two Chromium encodings that a reader of these excerpts needs.**
  - `aria-busy="true"` is exposed as `{"name":"busy","value":{"type":"boolean","value":1}}`.
  - A `<fieldset disabled>` exposes no `disabled` property on its own `group` node; the controls inside it are disabled.

### How

**Code under test.** A throwaway worktree, then `pnpm install --frozen-lockfile` and a Debug build of the AppHost. It was removed
afterwards (`git worktree remove --force`).

```sh
git worktree add .claude/worktrees/3313-after3 1c6ad565 --detach
```

**Stack.** Booted with
`ASPIRE_DASHBOARD_UNSECURED_ALLOW_ANONYMOUS=true dotnet run --no-build --project src/AppHost/SmartSentinelEye.AppHost.csproj -- PersistentStack=false ScenarioSimulator=false`,
on fresh containers.

| Boot | Started | Healthy (Aspire MCP `wait_for_resources`: keycloak, rabbitmq, identity, camera-catalog, overlay-designer, layout-composition, api-gateway, management-web) | PIDs (`dotnet run` / AppHost) | SIGTERM to AppHost | Gone |
|---|---|---|---|---|---|
| 1 (D3: probe, E1) | 19:20:55Z | before 19:21:58Z | 72940 / 73023 | 19:35:57Z | 19:36:13Z: no `3313-after3` process, nothing listening on 5180 |
| 2 (M30 attempt) | 19:36:38Z | never: keycloak failed ("No such container") | – / 19853 | 19:47:14Z | 19:47:27Z: no `3313-after3` process, no AppHost |

None of either boot's containers was left afterwards (`docker ps -a`).

**Lane lock.**
- `3315-fix 2026-12-14T18:13:41Z` held it at my first try (18:23:03Z); `3316-verify 2026-12-14T18:34:50Z` held it after that.
  I retried every 2 minutes and never broke it.
- Taken at 19:20:27Z on the 23rd try: `mkdir _lane/stack.lock`, owner `3313-verify-r3 2026-12-14T19:20:27Z`.
- Released at 19:47:41Z, with the owner still mine.
- Another project's containers ran and churned throughout. They were not touched.

**Warm-up.** Before the probe, a throwaway spec loaded the console, signed in and opened the layout dialog (19:21:58Z-19:22:44Z,
passed). Vite's optimizer reloaded during it, as spec O11 records. management-web's console log, local time (UTC+1):

```
8:21:04 PM [vite] (client) [optimizer] scanning dependencies...
8:22:09 PM [vite] (client) [optimizer] bundling dependencies...
8:22:09 PM [vite] (client) optimized dependencies changed. reloading
8:22:09 PM [vite] (client) [Unhandled rejection] TypeError: Failed to fetch dynamically imported module: http://localhost:5180/@fs/…/apps/shared/src/ui/primitives/ConfirmDialog.tsx
```

Nothing was optimised after that.

**Probe.** `zz-verify3313-a11y.spec.ts`, written afresh and never committed. It was copied from
`/private/tmp/claude-502/s/913320375710/scratchpad/verify3313r3/scripts/` into the worktree's `e2e/`.
- A and B are separate browser contexts, both signed in as the seeded `operator`. Each case registers its own camera and draft.
- A's list is held, where a case needs it, with a `page.route` on the list URL only (T009's mechanism).
- (b)'s failure is a `page.route` on A's `GET …/layouts/{id}` that answers 503 until just before the Retry click.
- (c-busy) holds the same GET back 2.5 s and then lets it through.
- Focus moves are recorded with `focusin`/`focusout` listeners installed before the Retry click.

```sh
VERIFY_RUN=d3b pnpm exec playwright test e2e/zz-verify3313-a11y.spec.ts --project=chromium --no-deps   # 19:24:49Z-19:25:35Z, exit 0
```

```
  ✓  1 [chromium] › e2e/zz-verify3313-a11y.spec.ts:243:5 › (c) a normal Edit draft open: an empty status node, no description on Save, no busy once Save is available (11.4s)
  ✓  2 [chromium] › e2e/zz-verify3313-a11y.spec.ts:293:5 › (a1) designer open, B publishes, A saves: refused, then Reload; the notice is a status node and describes Save (8.5s)
  ✓  3 [chromium] › e2e/zz-verify3313-a11y.spec.ts:346:5 › (a2) spec step 11(a): A list held, B publishes, A opens Edit draft; the notice is announced and no busy (7.3s)
  ✓  4 [chromium] › e2e/zz-verify3313-a11y.spec.ts:451:5 › (b) a Retry that recovers into a revision that left draft focuses the notice, not Save (7.9s)
  ✓  5 [chromium] › e2e/zz-verify3313-a11y.spec.ts:464:5 › (b-control) the same Retry into a read that is still a draft focuses Save (5.3s)
  5 passed (42.6s)
```

Every assertion is a soft `expect` on the AX values quoted below, so a red would have named the value.

### AX-tree excerpts

**Excerpts, not whole trees.** Each line is one AX node as CDP returned it, with `childIds`, `parentId`, `frameId` and
`name.sources` dropped for length, except where `name.sources` is the point. The DOM label in front of each is the script's own,
with `class` elided as `"…"` except on the notice. The full log is `d3b.log` in the scratchpad directory.

**(a1) After the refused Save.** The 409 and the re-read that follows it:

```
(a1) A PATCH /api/layout-composition/layouts/01a27604-1cd0-79b1-a112-fbc6ac90efa5/revisions/1 -> 409
(a1) A GET /api/layout-composition/layouts/01a27604-1cd0-79b1-a112-fbc6ac90efa5 -> 200
(a1) after the refused Save | status node <p id="layout-not-draft-notice" role="status" tabindex="-1" class="text-sm text-fg-muted focus:outline-none">: {"nodeId":"285","ignored":false,"role":{"type":"role","value":"status"},"chromeRole":{"type":"internalRole","value":159},"name":{"type":"computedString","value":""},"properties":[{"name":"live","value":{"type":"token","value":"polite"}},{"name":"atomic","value":{"type":"boolean","value":true}},{"name":"relevant","value":{"type":"tokenList","value":"additions text"}},{"name":"focusable","value":{"type":"booleanOrUndefined","value":true}}],"backendDOMNodeId":285}
(a1) after the refused Save |   child: {"nodeId":"373","ignored":false,"role":{"type":"internalRole","value":"StaticText"},"chromeRole":{"type":"internalRole","value":158},"name":{"type":"computedString","value":"This revision is no longer a draft."},"properties":[],"backendDOMNodeId":373}
(a1) after the refused Save | Save <button aria-disabled="true" class="…" aria-describedby="layout-not-draft-notice">: {"nodeId":"74","ignored":false,"role":{"type":"role","value":"button"},"chromeRole":{"type":"internalRole","value":9},"name":{"type":"computedString","value":"Save draft"},"description":{"type":"computedString","value":"This revision is no longer a draft."},"properties":[{"name":"disabled","value":{"type":"boolean","value":true}},{"name":"invalid","value":{"type":"token","value":"false"}},{"name":"focusable","value":{"type":"booleanOrUndefined","value":true}},{"name":"focused","value":{"type":"booleanOrUndefined","value":true}},{"name":"describedby","value":{"type":"idrefList","value":"layout-not-draft-notice","relatedNodes":[{"backendDOMNodeId":285,"idref":"layout-not-draft-notice"}]}}],"backendDOMNodeId":74}
(a1) after the refused Save | designer fieldset <fieldset class="…">: {"nodeId":"191","ignored":false,"role":{"type":"role","value":"group"},"chromeRole":{"type":"internalRole","value":93},"name":{"type":"computedString","value":""},"properties":[{"name":"invalid","value":{"type":"token","value":"false"}}],"backendDOMNodeId":191}
(a1) after the refused Save | layout-chain-recovery-status text: "The layout was read. Save is available."
```

**(a1) After Reload** (`GET …/layouts/{id}` → 200). The notice is node 285 again, with the same properties and the same
`StaticText`. Save keeps the description:

```
(a1) after Reload | notice in getFullAXTree: true; ignored=false; live="polite"; partial-tree ignored=false ignoredReasons=undefined
(a1) after Reload | Save <button aria-disabled="true" class="…" aria-describedby="layout-not-draft-notice">: {"nodeId":"74","ignored":false,"role":{"type":"role","value":"button"},"chromeRole":{"type":"internalRole","value":9},"name":{"type":"computedString","value":"Save draft"},"description":{"type":"computedString","value":"This revision is no longer a draft."},"properties":[{"name":"disabled","value":{"type":"boolean","value":true}},{"name":"invalid","value":{"type":"token","value":"false"}},{"name":"focusable","value":{"type":"booleanOrUndefined","value":true}},{"name":"describedby","value":{"type":"idrefList","value":"layout-not-draft-notice","relatedNodes":[{"backendDOMNodeId":285,"idref":"layout-not-draft-notice"}]}}],"backendDOMNodeId":74}
(a1) after Reload | designer fieldset <fieldset class="…">: {"nodeId":"191","ignored":false,"role":{"type":"role","value":"group"},"chromeRole":{"type":"internalRole","value":93},"name":{"type":"computedString","value":""},"properties":[{"name":"invalid","value":{"type":"token","value":"false"}}],"backendDOMNodeId":191}
(a1) after Reload | document.activeElement: button role=null text="Reload"
(a1) after Reload | layout-chain-recovery-status text: "The layout was read. Save is available."
```

**(a2) Edit draft from the held list.** B had published first:

```
(a2) A row (held list): E2E A11y Stale 1797276314870 v1 · Draft 01a27604-3bab-702e-ad05-49653e24b826 1 tile, 1×1 Publish Edit draft More actions
(a2) designer fieldset carries disabled; the 1×1 radio inside is disabled
(a2) Edit draft from the held list | status node <p id="layout-not-draft-notice" role="status" tabindex="-1" class="text-sm text-fg-muted focus:outline-none">: {"nodeId":"298","ignored":false,"role":{"type":"role","value":"status"},"chromeRole":{"type":"internalRole","value":159},"name":{"type":"computedString","value":""},"properties":[{"name":"live","value":{"type":"token","value":"polite"}},{"name":"atomic","value":{"type":"boolean","value":true}},{"name":"relevant","value":{"type":"tokenList","value":"additions text"}},{"name":"focusable","value":{"type":"booleanOrUndefined","value":true}}],"backendDOMNodeId":298}
(a2) Edit draft from the held list |   child: {"nodeId":"395","ignored":false,"role":{"type":"internalRole","value":"StaticText"},"chromeRole":{"type":"internalRole","value":158},"name":{"type":"computedString","value":"This revision is no longer a draft."},"properties":[],"backendDOMNodeId":395}
(a2) Edit draft from the held list | Save <button aria-disabled="true" class="…" aria-describedby="layout-not-draft-notice">: {"nodeId":"303","ignored":false,"role":{"type":"role","value":"button"},"chromeRole":{"type":"internalRole","value":9},"name":{"type":"computedString","value":"Save draft"},"description":{"type":"computedString","value":"This revision is no longer a draft."},"properties":[{"name":"disabled","value":{"type":"boolean","value":true}},{"name":"invalid","value":{"type":"token","value":"false"}},{"name":"focusable","value":{"type":"booleanOrUndefined","value":true}},{"name":"describedby","value":{"type":"idrefList","value":"layout-not-draft-notice","relatedNodes":[{"backendDOMNodeId":298,"idref":"layout-not-draft-notice"}]}}],"backendDOMNodeId":303}
(a2) Edit draft from the held list | designer fieldset <fieldset disabled="" class="…">: {"nodeId":"200","ignored":false,"role":{"type":"role","value":"group"},"chromeRole":{"type":"internalRole","value":93},"name":{"type":"computedString","value":""},"properties":[{"name":"invalid","value":{"type":"token","value":"false"}}],"backendDOMNodeId":200}
(a2) Edit draft from the held list | layout-chain-recovery-status text: ""
```

**(b) A Retry that recovers into a revision that left draft.** The focus events are relative to the listener's installation:

```
(b) A dialog GET answered 503 by the route
(b) A read refused; alert: "The layout could not be read. Retry"
(b) A dialog GET passed through
(b) A clicked Retry
(b) focus event +214.8ms focusout input#layout-camera-filter ""
(b) focus event +214.9ms focusin button "Retry"
(b) focus event +292.0ms focusout button "Retry"
(b) focus event +292.8ms focusin p#layout-not-draft-notice[role=status] "This revision is no longer a draft."
(b) after Retry | focused AX node <p id="layout-not-draft-notice" role="status" tabindex="-1" class="text-sm text-fg-muted focus:outline-none">: {"nodeId":"82","ignored":false,"role":{"type":"role","value":"status"},"chromeRole":{"type":"internalRole","value":159},"name":{"type":"computedString","value":""},"properties":[{"name":"live","value":{"type":"token","value":"polite"}},{"name":"atomic","value":{"type":"boolean","value":true}},{"name":"relevant","value":{"type":"tokenList","value":"additions text"}},{"name":"focusable","value":{"type":"booleanOrUndefined","value":true}},{"name":"focused","value":{"type":"booleanOrUndefined","value":true}}],"backendDOMNodeId":82}
(b) after Retry | focused AX node role={"type":"role","value":"status"} name (with sources)={"type":"computedString","value":"","sources":[{"type":"relatedElement","attribute":"aria-labelledby"},{"type":"attribute","attribute":"aria-label"},{"type":"attribute","attribute":"title"}]}
(b) after Retry |   child: {"nodeId":"418","ignored":false,"role":{"type":"internalRole","value":"StaticText"},"chromeRole":{"type":"internalRole","value":158},"name":{"type":"computedString","value":"This revision is no longer a draft."},"properties":[],"backendDOMNodeId":418}
(b) after Retry | Save <button aria-disabled="true" class="…" aria-describedby="layout-not-draft-notice">: {"nodeId":"320","ignored":false,"role":{"type":"role","value":"button"},"chromeRole":{"type":"internalRole","value":9},"name":{"type":"computedString","value":"Save draft"},"description":{"type":"computedString","value":"This revision is no longer a draft."},"properties":[{"name":"disabled","value":{"type":"boolean","value":true}},{"name":"invalid","value":{"type":"token","value":"false"}},{"name":"focusable","value":{"type":"booleanOrUndefined","value":true}},{"name":"describedby","value":{"type":"idrefList","value":"layout-not-draft-notice","relatedNodes":[{"backendDOMNodeId":82,"idref":"layout-not-draft-notice"}]}}],"backendDOMNodeId":320}
(b) after Retry | designer fieldset <fieldset disabled="" class="…">: {"nodeId":"215","ignored":false,"role":{"type":"role","value":"group"},"chromeRole":{"type":"internalRole","value":93},"name":{"type":"computedString","value":""},"properties":[{"name":"invalid","value":{"type":"token","value":"false"}}],"backendDOMNodeId":215}
(b) after Retry | document.activeElement: p#layout-not-draft-notice role=status text="This revision is no longer a draft."
(b) after Retry | layout-chain-recovery-status text: "The layout was read. Save is available."
(b) focused notice: role="status" name=""
```

- Focus went from Retry straight to the notice, 0.8 ms apart. Nothing in between, such as the dialog container, gained
  focus. The plan expected a transient container focus from Radix's FocusScope; none was recorded. Per the reviewer, this is not
  asserted, only logged.
- The other focused node in the tree is `RootWebArea` ("Smart Sentinel Eye — Management"), which CDP marks `focused` whenever the
  document has focus. It appears in every snapshot and is left out above.
- Compare the name sources of the focused Save in (b-control), which include `contents`:
  `{"type":"contents","value":{"type":"computedString","value":"Save draft"}}`. The notice's do not.

**(b-control) The same Retry, nothing published:**

```
(b-control) focus event +225.8ms focusin button "Retry"
(b-control) focus event +277.1ms focusout button "Retry"
(b-control) focus event +278.5ms focusin button "Save draft"
(b-control) after Retry | focused AX node <button aria-disabled="false" class="…">: {"nodeId":"87","ignored":false,"role":{"type":"role","value":"button"},"chromeRole":{"type":"internalRole","value":9},"name":{"type":"computedString","value":"Save draft"},"properties":[{"name":"invalid","value":{"type":"token","value":"false"}},{"name":"focusable","value":{"type":"booleanOrUndefined","value":true}},{"name":"focused","value":{"type":"booleanOrUndefined","value":true}}],"backendDOMNodeId":87}
(b-control) after Retry | notice StaticText children joined: ""
```

**(c) A normal Edit draft open, once Save is available:**

```
(c) normal open | status node <p id="layout-not-draft-notice" role="status" tabindex="-1" class="sr-only">: {"nodeId":"265","ignored":false,"role":{"type":"role","value":"status"},"chromeRole":{"type":"internalRole","value":159},"name":{"type":"computedString","value":""},"properties":[{"name":"live","value":{"type":"token","value":"polite"}},{"name":"atomic","value":{"type":"boolean","value":true}},{"name":"relevant","value":{"type":"tokenList","value":"additions text"}},{"name":"focusable","value":{"type":"booleanOrUndefined","value":true}}],"backendDOMNodeId":265}
(c) normal open | notice in getFullAXTree: true; ignored=false; live="polite"; partial-tree ignored=false ignoredReasons=undefined
(c) normal open | notice StaticText children joined: ""
(c) normal open | Save <button aria-disabled="false" class="…">: {"nodeId":"270","ignored":false,"role":{"type":"role","value":"button"},"chromeRole":{"type":"internalRole","value":9},"name":{"type":"computedString","value":"Save draft"},"properties":[{"name":"invalid","value":{"type":"token","value":"false"}},{"name":"focusable","value":{"type":"booleanOrUndefined","value":true}}],"backendDOMNodeId":270}
(c) normal open | designer fieldset <fieldset class="…">: {"nodeId":"173","ignored":false,"role":{"type":"role","value":"group"},"chromeRole":{"type":"internalRole","value":93},"name":{"type":"computedString","value":""},"properties":[{"name":"invalid","value":{"type":"token","value":"false"}}],"backendDOMNodeId":173}
(c) normal open | geometry: {"formRowGap":"16px","fieldsetBottom":744.5,"buttonsTop":760.5,"gap":16,"notice":{"position":"absolute","width":"1px","height":"1px","clip":"auto","overflow":"hidden"},"children":["div position=static top=269.5 height=62.0","p#layout-camera-filter-status position=static top=347.5 height=20.0","fieldset position=static top=383.5 height=361.0","p#layout-not-draft-notice position=absolute top=268.5 height=1.0","p[data-testid=layout-chain-recovery-status] position=absolute top=268.5 height=1.0","div position=static top=760.5 height=38.0"]}
```

- The empty notice is in the full tree with **`ignored: false`**. It has no description on Save and no `StaticText` children.
- **No extra gap.** The form's children are in flex order. Both empty status regions are `position: absolute`, 1×1 px
  (`sr-only`), so they take no flex row. The fieldset's bottom is 16 px above the button row: one `gap-4`.
- No screenshot from `0bc8624c` was taken, because it needs a second stack. There the empty notice was not rendered at all, so
  its layout is the same as this by construction: fieldset, one gap, button row.

**(c-busy) The same open, with the dialog's read held back 2.5 s:**

```
(c-busy) awaiting the seed | designer fieldset <fieldset disabled="" aria-busy="true" class="…">: {"nodeId":"581","ignored":false,"role":{"type":"role","value":"group"},"chromeRole":{"type":"internalRole","value":93},"name":{"type":"computedString","value":""},"properties":[{"name":"invalid","value":{"type":"token","value":"false"}},{"name":"busy","value":{"type":"boolean","value":1}}],"backendDOMNodeId":581}
(c-busy) seeded | designer fieldset <fieldset class="…">: {"nodeId":"581","ignored":false,"role":{"type":"role","value":"group"},"chromeRole":{"type":"internalRole","value":93},"name":{"type":"computedString","value":""},"properties":[{"name":"invalid","value":{"type":"token","value":"false"}}],"backendDOMNodeId":581}
```

### E1

```sh
pnpm exec playwright test e2e/layouts.spec.ts -g "edits a saved layout draft"   # 19:25:39Z, ended by 19:31:44Z, exit 0
```

```
Running 4 tests using 1 worker

  ✓  1 [chromium] › e2e/layouts.spec.ts:152:5 › operator edits a saved layout draft in place, onto the same revision (6.1s)
[cleanup] archived 0 layout(s); skipped 0
  ✓  2 [cleanup] › e2e/support/archive-e2e-layouts.teardown.ts:51:8 › archive the layouts this run published (3.6s)
[cleanup] archived 0 overlay(s); nothing to do 0; refused 0
  ✓  3 [cleanup] › e2e/support/archive-e2e-overlays.teardown.ts:42:8 › archive the overlays this run published (3.0s)
[cleanup] retired 0 camera(s); skipped 11
  … (eleven `[cleanup]   skipped /cameras/…` lines elided)
  ✓  4 [cleanup] › e2e/support/retire-e2e-cameras.teardown.ts:61:8 › retire the cameras this run registered (5.7m)

  4 passed (6.0m)
```

The camera teardown skipped all eleven because the stack's containers were removed during it (see *Deviations*). E1 itself had
finished before that.

### Screenshots

All are in `/private/tmp/claude-502/s/913320375710/scratchpad/verify3313r3/`, from the run of record. **The scratchpad does not
survive a reboot**: T009's scripts were lost that way.

| File | Shows |
|---|---|
| `d3b-c-normal-open-dialog.png` | (c): the designer, then the Cancel/Save draft row one gap below it. No empty row |
| `c-normal-open-page.png` | (c), the whole page |
| `a1-after-reload-dialog.png` | (a1): "This revision is no longer a draft." under the seeded designer, the `LAYOUT_REVISION_STALE` alert with Reload, Save dimmed |
| `a2-stale-list-dialog.png` | (a2): the notice above the buttons, the designer disabled (Open tile view dimmed), Save dimmed |
| `b-retry-left-draft-dialog.png` | (b): the same layout after Retry. The focused notice shows no focus ring |
| `b-control-retry-draft-dialog.png` | (b-control): Save available, no notice text |

### Deviations

- **The first probe run (19:23:00Z-19:24:02Z, `d3.log`) had two red tests, both from faults in the probe, not the app.** The probe
  was corrected and the whole file was rerun; that run (`d3b`) is the one quoted.
  - (c): the gap was asserted with `toBe(16)` and measured `15.9967041015625`, which is sub-pixel layout. Now `Math.round`.
  - (c-busy): `busy` was asserted `toBe(true)`; Chromium encodes it as `value: 1`. Now `Boolean(…)`.
  - (a2): Playwright's `toBeDisabled()` never treats a `<fieldset>` itself as disabled and reported "enabled". Now the probe
    checks the fieldset's `disabled` attribute and a radio inside it.
  - The first run already showed (b) and (b-control) as quoted, and the same values everywhere else.
- **(a) ran in two variants.**
  - (a1) is the phase-5 brief: designer open, B publishes, a refused Save, then Reload.
  - (a2) is spec step 11(a): A's list held, B publishes, then Edit draft. Only (a2) checks "no `busy`" where a seed never comes.
- **Additions to T032.**
  - The phase-6 delta reviewer's three checks: `ignored: false` on the empty notice, `live: polite` in (a), and the focused node's
    name in (b), quoted with its sources.
  - (b-control) and (c-busy).
- **M30 was not observed.**
  - Attempt 1 (19:31:55Z, after E1) stalled at sign-in. The stack's seven containers, keycloak included, had been killed from
    outside at 19:30:06Z (`docker events`: `kill`, exit 137).
  - Attempt 2 was a fresh boot with M30 applied (19:36:38Z). Its keycloak container was removed before it became healthy, and
    no run was made.
  - The lane ledger names the cause, recorded by the #3316 verifier at 19:19Z: a Yumney `AspireFixture.CleanupStaleContainersAsync`
    `docker rm -f`s every `usvc-dev` container when one of its runs starts.
  - M30 was reverted with `git checkout -- …LayoutEditorDialog.tsx` before the worktree was removed.
  - I did not keep retrying while holding the lock.
- **Names.** The throwaway worktree is `3313-after3` (the phase-5 brief), not `3313-a11y` (T032's text).

### Not covered (revision 3)

- **No real screen reader was run.** These observations are Chromium's accessibility tree, not VoiceOver or NVDA output. The tree
  says what a screen reader is given, not what it says.
- **What a screen reader says on focusing a nameless `status` node.** The empty name is observed (b); "status" alone is the
  reviewer's expectation, not heard.
- **O7.** "The layout was read. Save is available." is announced on paths (a1) and (b) while Save is blocked. This is recorded
  above and not fixed here.
- **M30 in Chromium.** The empty notice's `ignored: false` is observed under `sr-only`. That a `hidden` notice would turn it
  `ignored: true` is not observed.
- **Chromium only.**
- **Latency.** None was measured or claimed: §IV N/A, console only.

---

## Revision 4 delta: the notice's name (T041)

**PASS.** One stack at D4 (`d7e33ed0`), booted from a throwaway worktree. T032's probe was rerun once with the two soft
expects plan §Verification "Revision 4" adds, and all five cases are green. The notice Retry focuses is now named by its own
sentence, through `aria-labelledby`. While it is empty its name is `""` and it stays in the tree. Save's description is the
sentence once.

**§IV: N/A — console only.**

| | Gate (T041) | Observed | |
|---|---|---|---|
| Probe | all five cases green | `5 passed (33.0s)`, exit 0 | **PASS** |
| (b) A Retry that recovers into a revision that left draft | the focused node is the notice; its name is "This revision is no longer a draft."; its `name.sources` show `aria-labelledby` | focused: `role: status`, **`name: "This revision is no longer a draft."`**. The first source is `relatedElement`, `attribute: aria-labelledby`, `attributeValue` `layout-not-draft-notice`; `aria-label` and `title` are `superseded`. T032 recorded `name: ""` here | **PASS** |
| (c) a normal Edit draft open | the empty notice's name is `""`; still `ignored: false` | `name: ""`, `ignored: false`, in `getFullAXTree`, `live: polite`; no `StaticText` children; Save has no description | **PASS** |
| (a1) a refused Save, then Reload | Save's description is the sentence, once | `description: "This revision is no longer a draft."` after the refusal and again after Reload. The notice is named by the sentence too | **PASS** |
| (a2) Edit draft from a held list | the same | the same | **PASS** |
| (b), Save | the same | the same | **PASS** |
| (b-control) the same Retry, nothing published | (T032's control, unchanged) focus lands on Save | focused: `button` "Save draft"; the notice's name is `""` | **PASS** |
| (c-busy) (T032's, unchanged) | `busy` while the seed is awaited, gone after | `busy: {"type":"boolean","value":1}` while waiting; absent once seeded | **PASS** |

### Findings

- **The latched notice also exposes a `labelledby` relation, to itself.** Its property list gains
  `{"name":"labelledby","value":{"type":"nodeList","relatedNodes":[{"backendDOMNodeId":…,"idref":"layout-not-draft-notice","text":"This revision is no longer a draft."}]}}`
  in (a1), (a2) and (b). The empty notice in (c), (c-busy) and (b-control) lists no `labelledby` property. `live`, `atomic`
  and `relevant` are as T032 recorded them in every case.
- **O7 still sounds.** "The layout was read. Save is available." is the recovery region's text on (a1), after the refused Save
  and after Reload, and on (b), while Save is blocked. On (a2) it is empty. This is unchanged from T032 and not in revision 4's
  scope.
- **Focus order on (b) is unchanged.** Retry, then the notice, 0.6 ms apart, with nothing in between (excerpt below).
- **Both Retry captures are scrolled sideways; the cause is not established.** In `b-retry-left-draft-dialog.png` and
  `b-control-retry-draft-dialog.png`, the dialog's content is scrolled about 100 px to the left. The left edge of the heading,
  the inputs and the `1×1` grid button is cut off, and `3×3` is in view. T032's two captures of the same cases are not
  scrolled, and neither are this run's (a1), (a2) and (c).
  - (b-control) never latches the notice: it is empty and `sr-only` there, and focus goes to Save. So the scroll goes with
    the Retry path, not with the notice's new attribute.
  - No probe case asserts horizontal scroll, and no stack was left to investigate it. It is recorded, not attributed.

### How

**Code under test.** A throwaway worktree at D4, with packages installed and a Debug build of the AppHost. It was removed at
01:45:58Z (`git worktree remove --force`).

```sh
git worktree add .claude/worktrees/3313-after4 d7e33ed0 --detach
pnpm install --frozen-lockfile
dotnet build src/AppHost/SmartSentinelEye.AppHost.csproj -c Debug   # with ~/.dotnet first on PATH (see Deviations)
```

D4 carries C4's attribute (`LayoutEditorDialog.tsx:161`, `aria-labelledby={NOT_DRAFT_NOTICE_ID}`).
`git diff --stat 1c6ad565 d7e33ed0 -- src/ deploy/` is empty, so the services are the ones T032 booted.

**Stack.** Each boot used T032's command, on fresh containers:
`ASPIRE_DASHBOARD_UNSECURED_ALLOW_ANONYMOUS=true dotnet run --no-build --project src/AppHost/SmartSentinelEye.AppHost.csproj -- PersistentStack=false ScenarioSimulator=false`.

| Boot | Started | Healthy (Aspire MCP `wait_for_resources`: keycloak, rabbitmq, identity, camera-catalog, overlay-designer, layout-composition, api-gateway, management-web) | PIDs (`dotnet run` / AppHost) | SIGTERM to AppHost | Gone |
|---|---|---|---|---|---|
| 1 | 01:09:22Z | never: `migrations` exited 1, and every service waiting on it went `FailedToStart`, identity, camera-catalog, overlay-designer and layout-composition among them (see *Deviations*) | 10264 / 10299 | 01:42:00Z | 01:42:13Z: no `3313-after4` process, none of its containers |
| 2 (warm-up, probe) | 01:42:22Z | before 01:42:57Z | 16050 / 16086 | 01:44:21Z | 01:44:36Z: no `3313-after4` process, no `usvc-dev` container, nothing listening on 5180 |

Only boot 2 produced a probe run. Neither boot's containers were left afterwards (`docker ps -a`). The one remaining exited
container, `tunnel-proxy-4d4eeb46-…` ("Exited (255) 9 hours ago"), predates both boots and was not touched.

**Lane lock.**
- Taken on the first try at 01:09:13Z: `mkdir _lane/stack.lock`, owner `3313-verify-r4 2026-12-15T01:09:13Z`. Nobody held it.
- Released at 01:44:40Z, with the owner still mine.
- That makes the window 01:09:13Z-01:44:40Z, of which boot 1 and the host's sleep took 01:09:22Z-01:42:13Z.

**Warm-up.** T032's throwaway warm-up spec loaded the console, signed in and opened the layout dialog
(01:42:57Z-01:43:32Z, passed). Vite's optimizer reloaded during it, as spec O11 records. management-web's console log, local
time (UTC+1):

```
2:43:03 AM [vite] (client) dependencies optimized: @microsoft/signalr, @radix-ui/react-alert-dialog, @radix-ui/react-dialog, @radix-ui/react-dropdown-menu, @radix-ui/react-select, @radix-ui/react-slot, clsx, react-rnd, zod
2:43:03 AM [vite] (client) optimized dependencies changed. reloading
```

Nothing was optimised after that.

**Probe.** T032's `zz-verify3313-a11y.spec.ts`, from
`/private/tmp/claude-502/s/913320375710/scratchpad/verify3313r3/scripts/`. It survived, so it was reused rather than rewritten,
and copied to `…/verify3313r4/scripts/` and from there into the worktree's `e2e/`. It was never committed. The diff against
T032's copy:

```diff
9c9
< const OUT = '/private/tmp/claude-502/s/913320375710/scratchpad/verify3313r3';
---
> const OUT = '/private/tmp/claude-502/s/913320375710/scratchpad/verify3313r4';
264a265
>   expect.soft(s.notice?.name?.value).toBe('');
458a460
>   expect.soft(focusedNotice?.name?.value).toBe(NOTICE);
```

- Line 265 is in (c), and line 460 is in (b).
- `name.sources` for every focused node was already logged by T032's snapshot. It needed no new line.
- The existing `toBe(NOTICE)` on Save's description in (a1), (a2) and (b) is what would catch a doubled description.

```sh
VERIFY_RUN=d4 pnpm exec playwright test e2e/zz-verify3313-a11y.spec.ts --project=chromium --no-deps   # 01:43:41Z-01:44:15Z, exit 0
```

```
Running 5 tests using 1 worker
  ✓  1 [chromium] › e2e/zz-verify3313-a11y.spec.ts:243:5 › (c) a normal Edit draft open: an empty status node, no description on Save, no busy once Save is available (8.4s)
  ✓  2 [chromium] › e2e/zz-verify3313-a11y.spec.ts:294:5 › (a1) designer open, B publishes, A saves: refused, then Reload; the notice is a status node and describes Save (6.4s)
  ✓  3 [chromium] › e2e/zz-verify3313-a11y.spec.ts:347:5 › (a2) spec step 11(a): A list held, B publishes, A opens Edit draft; the notice is announced and no busy (6.7s)
  ✓  4 [chromium] › e2e/zz-verify3313-a11y.spec.ts:452:5 › (b) a Retry that recovers into a revision that left draft focuses the notice, not Save (6.6s)
  ✓  5 [chromium] › e2e/zz-verify3313-a11y.spec.ts:466:5 › (b-control) the same Retry into a read that is still a draft focuses Save (4.2s)
  5 passed (33.0s)
```

Two of the probe's own log lines, interleaved with the reporter's output, are left out above. Every assertion is a soft
`expect`, so a red would have named the value.

### AX-tree excerpts (revision 4)

**Excerpts, not whole trees.** Each line is one AX node as CDP returned it, with `childIds`, `parentId`, `frameId` and
`name.sources` dropped for length, except on the `name (with sources)` lines. The DOM label in front of each is the probe's own,
with `class` elided as `"…"` on buttons and fieldsets. The run's timestamp prefix is dropped. The full log is
`/private/tmp/claude-502/s/913320375710/scratchpad/verify3313r4/d4.log`.

**(b) A Retry that recovers into a revision that left draft.** The focus events are relative to the listener's installation:

```
(b) A dialog GET answered 503 by the route
(b) A read refused; alert: "The layout could not be read. Retry"
(b) A dialog GET passed through
(b) A clicked Retry
(b) activeElement matches #layout-not-draft-notice: true
(b) focus event +266.9ms focusout input#layout-camera-filter ""
(b) focus event +267.0ms focusin button "Retry"
(b) focus event +316.8ms focusout button "Retry"
(b) focus event +317.4ms focusin p#layout-not-draft-notice[role=status] "This revision is no longer a draft."
(b) after Retry | focused AX node <p id="layout-not-draft-notice" role="status" tabindex="-1" class="text-sm text-fg-muted focus:outline-none">: {"nodeId":"60","ignored":false,"role":{"type":"role","value":"status"},"chromeRole":{"type":"internalRole","value":159},"name":{"type":"computedString","value":"This revision is no longer a draft."},"properties":[{"name":"live","value":{"type":"token","value":"polite"}},{"name":"atomic","value":{"type":"boolean","value":true}},{"name":"relevant","value":{"type":"tokenList","value":"additions text"}},{"name":"focusable","value":{"type":"booleanOrUndefined","value":true}},{"name":"focused","value":{"type":"booleanOrUndefined","value":true}},{"name":"labelledby","value":{"type":"nodeList","relatedNodes":[{"backendDOMNodeId":60,"idref":"layout-not-draft-notice","text":"This revision is no longer a draft."}]}}],"backendDOMNodeId":60}
(b) after Retry | focused AX node role={"type":"role","value":"status"} name (with sources)={"type":"computedString","value":"This revision is no longer a draft.","sources":[{"type":"relatedElement","value":{"type":"computedString","value":"This revision is no longer a draft."},"attribute":"aria-labelledby","attributeValue":{"type":"idrefList","value":"layout-not-draft-notice","relatedNodes":[{"backendDOMNodeId":60,"idref":"layout-not-draft-notice","text":"This revision is no longer a draft."}]}},{"type":"attribute","attribute":"aria-label","superseded":true},{"type":"attribute","attribute":"title","superseded":true}]}
(b) after Retry |   child: {"nodeId":"305","ignored":false,"role":{"type":"internalRole","value":"StaticText"},"chromeRole":{"type":"internalRole","value":158},"name":{"type":"computedString","value":"This revision is no longer a draft."},"properties":[],"backendDOMNodeId":305}
(b) after Retry | notice in getFullAXTree: true; ignored=false; live="polite"; partial-tree ignored=false ignoredReasons=undefined
(b) after Retry | Save <button aria-disabled="true" class="…" aria-describedby="layout-not-draft-notice">: {"nodeId":"239","ignored":false,"role":{"type":"role","value":"button"},"chromeRole":{"type":"internalRole","value":9},"name":{"type":"computedString","value":"Save draft"},"description":{"type":"computedString","value":"This revision is no longer a draft."},"properties":[{"name":"disabled","value":{"type":"boolean","value":true}},{"name":"invalid","value":{"type":"token","value":"false"}},{"name":"focusable","value":{"type":"booleanOrUndefined","value":true}},{"name":"describedby","value":{"type":"idrefList","value":"layout-not-draft-notice","relatedNodes":[{"backendDOMNodeId":60,"idref":"layout-not-draft-notice"}]}}],"backendDOMNodeId":239}
(b) after Retry | document.activeElement: p#layout-not-draft-notice role=status text="This revision is no longer a draft."
(b) after Retry | layout-chain-recovery-status text: "The layout was read. Save is available."
(b) focused notice: role="status" name="This revision is no longer a draft."
```

- T032's line for the same node read `"name":{"type":"computedString","value":""}`. Its sources then carried no value:
  `[{"type":"relatedElement","attribute":"aria-labelledby"},{"type":"attribute","attribute":"aria-label"},{"type":"attribute","attribute":"title"}]`.
- The other focused node in the tree is `RootWebArea` ("Smart Sentinel Eye — Management"), as at T032. It is left out above.

**(c) A normal Edit draft open, once Save is available:**

```
(c) normal open | status node <p id="layout-not-draft-notice" role="status" tabindex="-1" class="sr-only">: {"nodeId":"181","ignored":false,"role":{"type":"role","value":"status"},"chromeRole":{"type":"internalRole","value":159},"name":{"type":"computedString","value":""},"properties":[{"name":"live","value":{"type":"token","value":"polite"}},{"name":"atomic","value":{"type":"boolean","value":true}},{"name":"relevant","value":{"type":"tokenList","value":"additions text"}},{"name":"focusable","value":{"type":"booleanOrUndefined","value":true}}],"backendDOMNodeId":181}
(c) normal open | notice in getFullAXTree: true; ignored=false; live="polite"; partial-tree ignored=false ignoredReasons=undefined
(c) normal open | notice StaticText children joined: ""
(c) normal open | Save <button aria-disabled="false" class="…">: {"nodeId":"186","ignored":false,"role":{"type":"role","value":"button"},"chromeRole":{"type":"internalRole","value":9},"name":{"type":"computedString","value":"Save draft"},"properties":[{"name":"invalid","value":{"type":"token","value":"false"}},{"name":"focusable","value":{"type":"booleanOrUndefined","value":true}}],"backendDOMNodeId":186}
(c) normal open | geometry: {"formRowGap":"16px","fieldsetBottom":744.6444702148438,"buttonsTop":760.629638671875,"gap":15.98516845703125,"notice":{"position":"absolute","width":"1px","height":"1px","clip":"auto","overflow":"hidden"},"children":["div position=static top=270.1 height=61.9","p#layout-camera-filter-status position=static top=348.0 height=20.0","fieldset position=static top=384.0 height=360.7","p#layout-not-draft-notice position=absolute top=269.1 height=1.0","p[data-testid=layout-chain-recovery-status] position=absolute top=269.1 height=1.0","div position=static top=760.6 height=38.0"]}
```

**(a1) After the refused Save** (`PATCH …/layouts/01a2775e-d910-756e-9c0b-fd708b9ccf78/revisions/1 -> 409`, then the re-read
`-> 200`):

```
(a1) after the refused Save | notice #layout-not-draft-notice <p id="layout-not-draft-notice" role="status" tabindex="-1" class="text-sm text-fg-muted focus:outline-none">: {"nodeId":"201","ignored":false,"role":{"type":"role","value":"status"},"chromeRole":{"type":"internalRole","value":159},"name":{"type":"computedString","value":"This revision is no longer a draft."},"properties":[{"name":"live","value":{"type":"token","value":"polite"}},{"name":"atomic","value":{"type":"boolean","value":true}},{"name":"relevant","value":{"type":"tokenList","value":"additions text"}},{"name":"focusable","value":{"type":"booleanOrUndefined","value":true}},{"name":"labelledby","value":{"type":"nodeList","relatedNodes":[{"backendDOMNodeId":201,"idref":"layout-not-draft-notice","text":"This revision is no longer a draft."}]}}],"backendDOMNodeId":201}
(a1) after the refused Save | notice StaticText children joined: "This revision is no longer a draft."
(a1) after the refused Save | Save <button aria-disabled="true" class="…" aria-describedby="layout-not-draft-notice">: {"nodeId":"48","ignored":false,"role":{"type":"role","value":"button"},"chromeRole":{"type":"internalRole","value":9},"name":{"type":"computedString","value":"Save draft"},"description":{"type":"computedString","value":"This revision is no longer a draft."},"properties":[{"name":"disabled","value":{"type":"boolean","value":true}},{"name":"invalid","value":{"type":"token","value":"false"}},{"name":"focusable","value":{"type":"booleanOrUndefined","value":true}},{"name":"focused","value":{"type":"booleanOrUndefined","value":true}},{"name":"describedby","value":{"type":"idrefList","value":"layout-not-draft-notice","relatedNodes":[{"backendDOMNodeId":201,"idref":"layout-not-draft-notice"}]}}],"backendDOMNodeId":48}
(a1) after the refused Save | layout-chain-recovery-status text: "The layout was read. Save is available."
```

**(a1) After Reload** (`GET …/layouts/{id}` → 200). The notice is node 201 again, with the same name and properties:

```
(a1) after Reload | Save <button aria-disabled="true" class="…" aria-describedby="layout-not-draft-notice">: {"nodeId":"48","ignored":false,"role":{"type":"role","value":"button"},"chromeRole":{"type":"internalRole","value":9},"name":{"type":"computedString","value":"Save draft"},"description":{"type":"computedString","value":"This revision is no longer a draft."},"properties":[{"name":"disabled","value":{"type":"boolean","value":true}},{"name":"invalid","value":{"type":"token","value":"false"}},{"name":"focusable","value":{"type":"booleanOrUndefined","value":true}},{"name":"describedby","value":{"type":"idrefList","value":"layout-not-draft-notice","relatedNodes":[{"backendDOMNodeId":201,"idref":"layout-not-draft-notice"}]}}],"backendDOMNodeId":48}
(a1) after Reload | layout-chain-recovery-status text: "The layout was read. Save is available."
```

**(a2) Edit draft from the held list.** B had published first:

```
(a2) Edit draft from the held list | notice #layout-not-draft-notice <p id="layout-not-draft-notice" role="status" tabindex="-1" class="text-sm text-fg-muted focus:outline-none">: {"nodeId":"216","ignored":false,"role":{"type":"role","value":"status"},"chromeRole":{"type":"internalRole","value":159},"name":{"type":"computedString","value":"This revision is no longer a draft."},"properties":[{"name":"live","value":{"type":"token","value":"polite"}},{"name":"atomic","value":{"type":"boolean","value":true}},{"name":"relevant","value":{"type":"tokenList","value":"additions text"}},{"name":"focusable","value":{"type":"booleanOrUndefined","value":true}},{"name":"labelledby","value":{"type":"nodeList","relatedNodes":[{"backendDOMNodeId":216,"idref":"layout-not-draft-notice","text":"This revision is no longer a draft."}]}}],"backendDOMNodeId":216}
(a2) Edit draft from the held list | Save <button aria-disabled="true" class="…" aria-describedby="layout-not-draft-notice">: {"nodeId":"221","ignored":false,"role":{"type":"role","value":"button"},"chromeRole":{"type":"internalRole","value":9},"name":{"type":"computedString","value":"Save draft"},"description":{"type":"computedString","value":"This revision is no longer a draft."},"properties":[{"name":"disabled","value":{"type":"boolean","value":true}},{"name":"invalid","value":{"type":"token","value":"false"}},{"name":"focusable","value":{"type":"booleanOrUndefined","value":true}},{"name":"describedby","value":{"type":"idrefList","value":"layout-not-draft-notice","relatedNodes":[{"backendDOMNodeId":216,"idref":"layout-not-draft-notice"}]}}],"backendDOMNodeId":221}
(a2) Edit draft from the held list | layout-chain-recovery-status text: ""
```

**(b-control) The same Retry, nothing published:**

```
(b-control) focus event +299.4ms focusin button "Retry"
(b-control) focus event +350.7ms focusout button "Retry"
(b-control) focus event +351.5ms focusin button "Save draft"
(b-control) after Retry | focused AX node <button aria-disabled="false" class="…">: {"nodeId":"64","ignored":false,"role":{"type":"role","value":"button"},"chromeRole":{"type":"internalRole","value":9},"name":{"type":"computedString","value":"Save draft"},"properties":[{"name":"invalid","value":{"type":"token","value":"false"}},{"name":"focusable","value":{"type":"booleanOrUndefined","value":true}},{"name":"focused","value":{"type":"booleanOrUndefined","value":true}}],"backendDOMNodeId":64}
(b-control) after Retry | notice #layout-not-draft-notice <p id="layout-not-draft-notice" role="status" tabindex="-1" class="sr-only">: {"nodeId":"251","ignored":false,"role":{"type":"role","value":"status"},"chromeRole":{"type":"internalRole","value":159},"name":{"type":"computedString","value":""},"properties":[{"name":"live","value":{"type":"token","value":"polite"}},{"name":"atomic","value":{"type":"boolean","value":true}},{"name":"relevant","value":{"type":"tokenList","value":"additions text"}},{"name":"focusable","value":{"type":"booleanOrUndefined","value":true}}],"backendDOMNodeId":251}
```

### Screenshots (revision 4)

All are in `/private/tmp/claude-502/s/913320375710/scratchpad/verify3313r4/`, from the run of record. **The scratchpad does not
survive a reboot.**

| File | Shows |
|---|---|
| `d4-c-normal-open-dialog.png` | (c): the designer, then the Cancel/Save draft row one gap below it |
| `c-normal-open-page.png` | (c), the whole page |
| `a1-after-reload-dialog.png` | (a1) after Reload: "This revision is no longer a draft." under the designer, the stale-revision alert with Reload, Save dimmed |
| `a2-stale-list-dialog.png` | (a2): "This revision is no longer a draft." above the buttons, the designer disabled, Save dimmed |
| `b-retry-left-draft-dialog.png` | (b): "…is no longer a draft." above Cancel and a dimmed Save draft, with no focus ring. The content is scrolled sideways (see *Findings*) |
| `b-control-retry-draft-dialog.png` | (b-control): Save available, no notice text. Scrolled sideways like (b) |

### Deviations (revision 4)

- **Boot 1 produced no stack.** Its migration runner was refused by Keycloak, and the host was asleep for most of the boot.
  - `migrations` logged `Migrations failed at Identity realm default privileges. MigrationRunner is exiting non-zero` after
    `KeycloakAdminTokenRefusedException: Keycloak's token endpoint refused the admin client's credential (400)`.
  - Keycloak logged
    `type="CLIENT_LOGIN_ERROR", … clientId="migration-runner", … error="invalid_client_credentials", … grant_type="client_credentials"`
    four times, 01:25:20Z-01:25:30Z.
  - `pmset -g log` shows the host in Maintenance Sleep from 01:09:44Z, 22 s after the boot started, for 906 s. It dark-woke
    at 01:24:50Z, slept again at 01:25:10Z, and dark-woke at 01:40:12Z. The refusals fall in that first dark wake.
  - **The containers were not removed from outside.** All eight were up at 01:40:36Z. Host and container clocks agreed at
    01:41:23Z.
  - No user secret overrides `MigrationRunnerClientPrivateKey`. Keycloak had no volume mounted, and `src/` is unchanged from
    D3, which T032 booted without this error.
  - The refusal is attributed to the sleep. The mechanism, whether clock or timing across the sleep, is not established.
- **Boot 2 ran under `caffeinate -i -s -t 2700`.** It was started at 01:42:21Z and stopped through its own background task
  just before the lock was released at 01:44:40Z. It held off idle sleep for this run only, changed no setting, and had a
  45-minute cap in case it was never stopped. A separate `caffeinate -i -t 300` that I did not start was running afterwards
  and was left alone.
- **SDK.** `global.json` asks for `10.0.401` with `latestPatch`, and the system `dotnet` in `/usr/local/share/dotnet` has only
  `10.0.300` in that band. The build and both boots used `~/.dotnet` (`10.0.405`) via `DOTNET_ROOT` and `PATH`.
- **The probe's `OUT` moved to `verify3313r4/`**, so T032's run-of-record logs and screenshots in `verify3313r3/` were not
  overwritten. No expectation other than the two soft expects changed.
- **No E1 and no before stack**, as T041 directs. T032 recorded the before state, `name: ""`.

### Not covered (revision 4)

- **No real screen reader was run.** Chromium's tree now gives the focused notice its sentence as a name, but whether a screen
  reader also speaks that name when the region announces is unknown. ARIA 1.2's `aria-atomic` clause may make one read the
  label and then the content, the sentence twice (plan §Risks, revision 4). Nothing was heard.
- **Chromium only (E3-5).** No other engine's tree was read.
- **O7 still sounds on (a1) and (b).** "The layout was read. Save is available." is announced there while Save is blocked. It is
  recorded, not fixed here.
- **M30 in the app.** That a `hidden` empty notice would drop out of the tree is shown only by plan §Code change 17's markup
  check, which is hand-written markup and not the app. It was not rerun here.
- **The sideways scroll of the two Retry captures.** Its cause is not investigated.
- **Latency.** None was measured or claimed: §IV N/A, console only.
