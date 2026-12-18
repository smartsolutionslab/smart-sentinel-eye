# Verification: Overlays: a confirmed Revert or Archive keeps the operator's place (spec 531, #3471)

**Phase 5** (ADR-0037, `.claude/commands/verify.md`), task T006, plan §Phase 5. **PASS.** In the running console, driven by
keyboard only, a confirmed Revert or Archive leaves focus on the row's name (`<h2>`), not on `<body>`. One Tab then reaches the
row's next action. Under the `Published` filter the reverted row leaves the list, and focus lands on the `Overlays` heading. Both
forced orders hold:
- **order A**: the POST is held until the dialog has returned focus to Revert;
- **order B**: the list re-read lands while the dialog is still closing.

Each confirm sends exactly one write, answered `200`. Escape and Cancel send none. e2e O1 and O5 pass unmodified on the stack.
With the closing-dialog clause removed from the served page (M-B), order B ends on `<body>`. So the clause is what holds focus in
order B.

| Step | What | Result |
|---|---|---|
| 1 | e2e `in-flight-focus.spec.ts -g "Overlays"` (O1, O5), unmodified | **PASS**: `✓ … (spec 273 O1) › Overlays: Publish keeps focus through the in-flight window (7.3s)`; `✓ … (spec 273 O5) › Overlays: Archive returns focus to the opener through the in-flight window (6.7s)`; `5 passed (30.9s)` |
| 2 | Revert, natural timing | **PASS**: final `<h2>` `v531-revert-99223`; one Tab: `Publish`; **1** write (`…/revisions/1/revert` → `200`); Escape **0**, Cancel **0** |
| 3 | Archive, natural timing | **PASS**: final `<h2>` `v531-archive-99223`; one Tab: `Edit (new draft)`; **1** write (`…/revisions/1/archive` → `200`); Escape **0**, Cancel **0** |
| 4 | Under `Published`, Revert takes the row out of the list | **PASS**: row gone; final `<h1>` `Overlays`; **1** write (`200`) |
| 5 | Order A, POST held until the dialog has returned focus | **PASS**: held: dialog 0, Revert focused, `aria-disabled true`; after release: final `<h2>` `v531-orderA-99223`; one Tab: `Publish`; **1** write |
| 6 | Order B, exit animation stretched to 3 s | **PASS**: at the `v1 · Draft` badge, `alertdialog count 1 (data-state closed)`, focus already on the `<h2>`; after the unmount the final focus is the `<h2>` `v531-orderB-66918`; one Tab: `Publish`; **1** write (run 2; see Deviations) |
| 7 | Optional M-B: the closing-dialog clause removed, order B again | **Ran; falsified as predicted**: focus stays in the closing dialog, then `<body>`; one Tab: `<a> "Cameras"`. Restored and re-run: `<h2>` again |

All times are UTC. No token, password or secret is reproduced here. The operator signed in through the real Keycloak form with
`e2e/support/sign-in.ts`'s `signInAsOperator`.

**§IV: not on the SLO path** (N/A — console only). The change moves focus in the console's Overlays page. No kiosk, shared render
path, service or message is touched, and no figure is claimed.

---

## How

**Machine.** Darwin arm64, Docker 29.5.2, .NET SDK 10.0.405 (`~/.dotnet`; the system SDKs do not satisfy `global.json`), Aspire
13.6.5, Playwright 1.64.1, Chromium only. Load average 4.6 before the boot, 13.3 one minute into it, and 5.9 at the end.

**Code under test.** A throwaway worktree, detached at the branch head `ff8a0d6a`, as spec 523's verifier did and as plan §Phase 5
asks:
- `pnpm install --frozen-lockfile` took 7.4 s;
- `dotnet build src/AppHost/SmartSentinelEye.AppHost.csproj` (Debug) gave `0 Error(s)` and 70 advisory warnings, in 29 s.

Install and build ran before the lock was taken. The worktree was removed afterwards (`git worktree remove --force`, 14:47:46Z),
after `git diff --quiet` confirmed no tracked change was left. Its only untracked files were the copies of the scripts below.

```sh
git worktree add .claude/worktrees/3471-verify ff8a0d6a --detach
```

**Stack.** Booted from the throwaway worktree, on fresh containers, with:

```sh
ASPIRE_DASHBOARD_UNSECURED_ALLOW_ANONYMOUS=true dotnet run --no-build --project src/AppHost/SmartSentinelEye.AppHost.csproj -- PersistentStack=false ScenarioSimulator=false
```

The Aspire MCP `wait_for_resources` reported keycloak, api-gateway, camera-catalog, layout-composition, overlay-designer and
management-web `Healthy`.

| Ran from | Started | Healthy | PIDs (`dotnet run` / AppHost) | SIGTERM to AppHost | Gone |
|---|---|---|---|---|---|
| `3471-verify` at `ff8a0d6a` | 14:37:54Z | 14:38:51Z | 24986 / 25020 | 14:47:08Z (`kill -TERM 25020`) | 14:47:28Z: no `3471-verify` process, no containers |

The stack was not re-booted. The 7 containers listed at 14:38:51Z were all this run's. No container was running before the boot.

**Lane lock.**
- **Taken at 14:37:49Z, on the first attempt.** `mkdir _lane/stack.lock` succeeded, and only then was owner
  `3471-verify 2026-12-18T14:37:49Z` written.
- **Released at 14:47:34Z**, after checking that the owner was still mine.

**Scripts.** Throwaway Playwright specs, kept in `/private/tmp/claude-502/s/082333641502/scratchpad/v531/scripts/` and copied into
the throwaway worktree's `e2e/`. Each ran with `--project=chromium --no-deps --workers=1`. None was committed.
- `zz-verify3471-support.ts`:
  - **Write counter.** A `page.on('request')` listener records **every** write under `/api/`, meaning any method other than GET,
    HEAD or OPTIONS, with its status. The listener starts after the overlay is created and published, so it counts only what the
    step sends.
  - **Focus trace.** `page.evaluate` installs a 20 ms `setInterval` that pushes the following into `window.__focusTrace`:
    - `document.activeElement`: its tag and text, and whether it sits in the dialog (with the dialog's `data-state`) or in a row;
    - its `aria-disabled`;
    - the alert dialog's `data-state`, or `none`;
    - the watched row's badge, or `row gone`.

    Each dump prints runs of identical samples as `start-end (count)`, and the median and maximum sampling gap.
  - **Keyboard only.** `confirmByKeyboard`: `control.focus()`, Enter (the dialog opens with focus on Cancel, asserted), Tab (the
    confirm, asserted), Enter.
  - **Dismissal.** `dismissTwice`:
    1. Enter, then Escape;
    2. Enter, then Enter on the focused Cancel.

    Each is followed by a 2 s quiet window, a write count, and a check that focus is back on the control.
  - **Holding the POST.** `holdWrites` is a copy of `in-flight-focus.spec.ts:32-47`.
- `zz-verify3471-steps.spec.ts`: steps 2-6. Each step uses a fresh overlay, created with `createOverlayDraft` and then the row's
  Publish (a click, as setup). Each name has a run suffix and does not start with `E2E`, so the e2e cleanup cannot touch it.
- `zz-verify3471-mb.spec.ts`: step 7 (order B, observed and not asserted).
- `zz-verify3471-warm.spec.ts`: one sign-in on the cold console (#3460). Ran 14:38:57Z-14:39:16Z: `1 passed (17.5s)`.

## Step 1: e2e O1 and O5 on the stack

```sh
pnpm test:e2e e2e/in-flight-focus.spec.ts -g "Overlays"   # 14:39:21Z-14:39:53Z, exit 0
```

Excerpt (the npm banner is omitted):

```
Running 5 tests using 1 worker

  ✓  1 [chromium] › e2e/in-flight-focus.spec.ts:626:7 › US3 — an operator publishing an overlay keeps their place (spec 273 O1) › Overlays: Publish keeps focus through the in-flight window (7.3s)
  ✓  2 [chromium] › e2e/in-flight-focus.spec.ts:665:7 › US3 — an operator archiving an overlay keeps their place (spec 273 O5) › Overlays: Archive returns focus to the opener through the in-flight window (6.7s)
[cleanup] archived 0 layout(s); skipped 0
  ✓  3 [cleanup] › e2e/support/archive-e2e-layouts.teardown.ts:51:8 › archive the layouts this run published (5.4s)
[cleanup] archived 1 overlay(s); nothing to do 1; refused 0
  ✓  4 [cleanup] › e2e/support/archive-e2e-overlays.teardown.ts:42:8 › archive the overlays this run published (6.3s)
[cleanup] retired 0 camera(s); skipped 0
  ✓  5 [cleanup] › e2e/support/retire-e2e-cameras.teardown.ts:61:8 › retire the cameras this run registered (3.3s)

  5 passed (30.9s)
```

O5 still holds the Archive button's focus, with `aria-disabled="true"`, through the held request, so the new effect does not act
inside the in-flight window (ADR-0151).

## Steps 2-6: the trace

```sh
pnpm exec playwright test e2e/zz-verify3471-steps.spec.ts --project=chromium --no-deps --workers=1   # 14:39:58Z-14:45:57Z: 4 passed, step 6 timed out in the script (see Deviations)
pnpm exec playwright test e2e/zz-verify3471-steps.spec.ts -g "step 6" --project=chromium --no-deps --workers=1   # 14:46:06Z-14:46:15Z, exit 0
```

Each excerpt starts at the keyboard confirm. Trace lines are `start-end (samples) focus … | dialog … | badge …`.

### Step 2: Revert, natural timing

```
[2026-12-18T14:40:05.503Z] step 2 revert after Escape: dialog count 0; focus <button> "Revert" in row "v531-revert-99223"
[2026-12-18T14:40:05.503Z] step 2 revert Escape (2000 ms quiet): writes in this step 0 []; cumulative writes 0
[2026-12-18T14:40:07.844Z] step 2 revert after Cancel (Enter): dialog count 0; focus <button> "Revert" in row "v531-revert-99223"
[2026-12-18T14:40:07.844Z] step 2 revert Cancel (Enter) (2000 ms quiet): writes in this step 0 []; cumulative writes 0
[2026-12-18T14:40:07.915Z] dialog open, focus Cancel -> Tab -> <button> "Revert"; pressing Enter
[2026-12-18T14:40:07.928Z] request POST /api/overlay-designer/overlays/01a28998-817a-7365-a53b-5dadbf8dcb68/revisions/1/revert
[2026-12-18T14:40:08.048Z] response POST /api/overlay-designer/overlays/01a28998-817a-7365-a53b-5dadbf8dcb68/revisions/1/revert 200
[2026-12-18T14:40:09.146Z] step 2 revert trace: 63 samples, median gap 20 ms, max gap 49 ms
    14:40:07.879-14:40:07.886 (2) focus <button "Cancel"> in alertdialog[data-state=open] aria-disabled=false | dialog data-state=open | badge "v1 · Published"
    14:40:07.935-14:40:08.027 (6) focus <button "Revert"> in alertdialog[data-state=closed] aria-disabled=true | dialog data-state=closed | badge "v1 · Published"
    14:40:08.054-14:40:08.086 (3) focus <button "Revert"> in alertdialog[data-state=closed] aria-disabled=false | dialog data-state=closed | badge "v1 · Published"
    14:40:08.109-14:40:08.109 (1) focus <h2 "v531-revert-99223"> in row "v531-revert-99223" aria-disabled=- | dialog data-state=closed | badge "v1 · Draft"
    14:40:08.129-14:40:09.130 (51) focus <h2 "v531-revert-99223"> in row "v531-revert-99223" aria-disabled=- | dialog none | badge "v1 · Draft"
[2026-12-18T14:40:09.147Z] step 2 revert final focus: <h2 level 2> "v531-revert-99223" in row "v531-revert-99223"
[2026-12-18T14:40:09.193Z] step 2 revert after one Tab: <button> "Publish" in row "v531-revert-99223"
[2026-12-18T14:40:09.193Z] step 2 revert confirm: writes in this step 1 ["POST /api/overlay-designer/overlays/01a28998-817a-7365-a53b-5dadbf8dcb68/revisions/1/revert -> 200"]; cumulative writes 1
```

### Step 3: Archive, natural timing

```
[2026-12-18T14:40:14.588Z] step 3 archive Escape (2000 ms quiet): writes in this step 0 []; cumulative writes 0
[2026-12-18T14:40:16.809Z] step 3 archive after Cancel (Enter): dialog count 0; focus <button> "Archive" in row "v531-archive-99223"
[2026-12-18T14:40:16.809Z] step 3 archive Cancel (Enter) (2000 ms quiet): writes in this step 0 []; cumulative writes 0
[2026-12-18T14:40:16.854Z] dialog open, focus Cancel -> Tab -> <button> "Archive"; pressing Enter
[2026-12-18T14:40:16.865Z] request POST /api/overlay-designer/overlays/01a28998-a504-7e20-b278-bec78e09795b/revisions/1/archive
[2026-12-18T14:40:16.906Z] response POST /api/overlay-designer/overlays/01a28998-a504-7e20-b278-bec78e09795b/revisions/1/archive 200
[2026-12-18T14:40:18.165Z] step 3 archive trace: 66 samples, median gap 20 ms, max gap 46 ms
    14:40:16.834-14:40:16.834 (1) focus <button "Cancel"> in alertdialog[data-state=open] aria-disabled=false | dialog data-state=open | badge "v1 · Published"
    14:40:16.880-14:40:16.891 (2) focus <button "Archive"> in alertdialog[data-state=closed] aria-disabled=true | dialog data-state=closed | badge "v1 · Published"
    14:40:16.915-14:40:16.915 (1) focus <button "Archive"> in alertdialog[data-state=closed] aria-disabled=false | dialog data-state=closed | badge "v1 · Published"
    14:40:16.932-14:40:17.073 (8) focus <h2 "v531-archive-99223"> in row "v531-archive-99223" aria-disabled=- | dialog data-state=closed | badge "v1 · Archived"
    14:40:17.092-14:40:18.152 (54) focus <h2 "v531-archive-99223"> in row "v531-archive-99223" aria-disabled=- | dialog none | badge "v1 · Archived"
[2026-12-18T14:40:18.170Z] step 3 archive final focus: <h2 level 2> "v531-archive-99223" in row "v531-archive-99223"
[2026-12-18T14:40:18.223Z] step 3 archive after one Tab: <button> "Edit (new draft)" in row "v531-archive-99223"
[2026-12-18T14:40:18.223Z] step 3 archive confirm: writes in this step 1 ["POST /api/overlay-designer/overlays/01a28998-a504-7e20-b278-bec78e09795b/revisions/1/archive -> 200"]; cumulative writes 1
```

### Step 4: under the `Published` filter, the row leaves

```
[2026-12-18T14:40:21.952Z] step 4 filter Published applied; rows listed: 2
[2026-12-18T14:40:21.983Z] dialog open, focus Cancel -> Tab -> <button> "Revert"; pressing Enter
[2026-12-18T14:40:21.993Z] request POST /api/overlay-designer/overlays/01a28998-cae3-71c2-b75d-306fcd840173/revisions/1/revert
[2026-12-18T14:40:22.022Z] response POST /api/overlay-designer/overlays/01a28998-cae3-71c2-b75d-306fcd840173/revisions/1/revert 200
[2026-12-18T14:40:23.002Z] step 4 filter trace: 52 samples, median gap 20 ms, max gap 25 ms
    14:40:21.976-14:40:21.976 (1) focus <button "Cancel"> in alertdialog[data-state=open] aria-disabled=false | dialog data-state=open | badge "v1 · Published"
    14:40:21.994-14:40:22.035 (3) focus <button "Revert"> in alertdialog[data-state=closed] aria-disabled=true | dialog data-state=closed | badge "v1 · Published"
    14:40:22.055-14:40:22.175 (7) focus <h1 "Overlays"> - aria-disabled=- | dialog data-state=closed | badge "row gone"
    14:40:22.196-14:40:22.997 (41) focus <h1 "Overlays"> - aria-disabled=- | dialog none | badge "row gone"
[2026-12-18T14:40:23.003Z] step 4 filter final focus: <h1 level 1> "Overlays"
[2026-12-18T14:40:23.022Z] step 4 revert confirm: writes in this step 1 ["POST /api/overlay-designer/overlays/01a28998-cae3-71c2-b75d-306fcd840173/revisions/1/revert -> 200"]; cumulative writes 1
[2026-12-18T14:40:23.023Z] step 4 (informational) after one Tab: <button> "New overlay"
```

### Step 5: order A, the POST held until the dialog has returned focus

```
[2026-12-18T14:40:26.220Z] dialog open, focus Cancel -> Tab -> <button> "Revert"; pressing Enter
[2026-12-18T14:40:26.237Z] request POST /api/overlay-designer/overlays/01a28998-db50-71c2-a4ef-687340a58d4c/revisions/1/revert
[2026-12-18T14:40:27.043Z] step 5 held: route count 1; dialog count 0; focus <button> "Revert" in row "v531-orderA-99223"; aria-disabled true
[2026-12-18T14:40:27.043Z] step 5 releasing the held POST
[2026-12-18T14:40:27.083Z] response POST /api/overlay-designer/overlays/01a28998-db50-71c2-a4ef-687340a58d4c/revisions/1/revert 200
[2026-12-18T14:40:28.135Z] step 5 order A trace: 97 samples, median gap 20 ms, max gap 49 ms
    14:40:26.189-14:40:26.199 (2) focus <button "Cancel"> in alertdialog[data-state=open] aria-disabled=false | dialog data-state=open | badge "v1 · Published"
    14:40:26.248-14:40:26.441 (11) focus <button "Revert"> in alertdialog[data-state=closed] aria-disabled=true | dialog data-state=closed | badge "v1 · Published"
    14:40:26.460-14:40:27.061 (31) focus <button "Revert"> in row "v531-orderA-99223" aria-disabled=true | dialog none | badge "v1 · Published"
    14:40:27.082-14:40:27.101 (2) focus <button "Revert"> in row "v531-orderA-99223" aria-disabled=false | dialog none | badge "v1 · Published"
    14:40:27.121-14:40:28.124 (51) focus <h2 "v531-orderA-99223"> in row "v531-orderA-99223" aria-disabled=- | dialog none | badge "v1 · Draft"
[2026-12-18T14:40:28.136Z] step 5 order A final focus: <h2 level 2> "v531-orderA-99223" in row "v531-orderA-99223"
[2026-12-18T14:40:28.170Z] step 5 order A after one Tab: <button> "Publish" in row "v531-orderA-99223"
[2026-12-18T14:40:28.170Z] step 5 revert confirm: writes in this step 1 ["POST /api/overlay-designer/overlays/01a28998-db50-71c2-a4ef-687340a58d4c/revisions/1/revert -> 200"]; cumulative writes 1
```

During the hold, the dialog's restore put focus back on the row's Revert, `aria-disabled=true` (ADR-0151, unchanged). That held for
about 600 ms. Focus moved to the name only when the re-read took the button away.

### Step 6: order B, the re-read lands while the dialog is still closing (run 2)

```
[2026-12-18T14:46:10.314Z] step 6 order B served focusIsFree: function focusIsFree() { const active = document.activeElement; return active === null || active === document.body || active.closest("[role=\"alertdialog\"][data-state=\"closed\"]") !== null; }
[2026-12-18T14:46:10.317Z] step 6 order B exit animation stretched to 3 s
[2026-12-18T14:46:10.370Z] dialog open, focus Cancel -> Tab -> <button> "Revert"; pressing Enter
[2026-12-18T14:46:10.385Z] request POST /api/overlay-designer/overlays/01a2899e-1bb3-701c-932a-623f38f12662/revisions/1/revert
[2026-12-18T14:46:10.409Z] response POST /api/overlay-designer/overlays/01a2899e-1bb3-701c-932a-623f38f12662/revisions/1/revert 200
[2026-12-18T14:46:10.438Z] step 6 order B badge reads v1 · Draft: alertdialog count 1 (data-state closed); focus <h2 level 2> "v531-orderB-66918" in row "v531-orderB-66918"
[2026-12-18T14:46:13.733Z] step 6 order B dialog unmounted; focus <h2 level 2> "v531-orderB-66918" in row "v531-orderB-66918"
[2026-12-18T14:46:14.753Z] step 6 order B trace: 220 samples, median gap 20 ms, max gap 34 ms
    14:46:10.356-14:46:10.356 (1) focus <button "Cancel"> in alertdialog[data-state=open] aria-disabled=false | dialog data-state=open | badge "v1 · Published"
    14:46:10.371-14:46:10.371 (1) focus <button "Revert"> in alertdialog[data-state=open] aria-disabled=false | dialog data-state=open | badge "v1 · Published"
    14:46:10.405-14:46:10.407 (2) focus <button "Revert"> in alertdialog[data-state=closed] aria-disabled=true | dialog data-state=closed | badge "v1 · Published"
    14:46:10.431-14:46:13.429 (151) focus <h2 "v531-orderB-66918"> in row "v531-orderB-66918" aria-disabled=- | dialog data-state=closed | badge "v1 · Draft"
    14:46:13.451-14:46:14.728 (65) focus <h2 "v531-orderB-66918"> in row "v531-orderB-66918" aria-disabled=- | dialog none | badge "v1 · Draft"
[2026-12-18T14:46:14.755Z] step 6 order B final focus: <h2 level 2> "v531-orderB-66918" in row "v531-orderB-66918"
[2026-12-18T14:46:14.792Z] step 6 order B after one Tab: <button> "Publish" in row "v531-orderB-66918"
[2026-12-18T14:46:14.792Z] step 6 order B revert confirm: writes in this step 1 ["POST /api/overlay-designer/overlays/01a2899e-1bb3-701c-932a-623f38f12662/revisions/1/revert -> 200"]; cumulative writes 1
```

**Step 6's `alertdialog` count is 1**, with `data-state closed`, when the badge reads `v1 · Draft`. So the re-read landed inside
the 3 s closing window; it was not lengthened to 6 s. Focus left the closing dialog for the `<h2>` within one sample (10.431). It
stayed there for 151 samples while the dialog closed, and through the unmount (13.451). The dialog's late restore aimed at a
Revert that was already gone, and it moved nothing.

## Step 7: M-B on the stack (optional; ran)

In the throwaway worktree only, the third clause of `focusIsFree` was deleted at 14:46:23Z. Vite served the edit (the served-module
line below). Order B then ran on a fresh overlay:

```sh
pnpm exec playwright test e2e/zz-verify3471-mb.spec.ts --project=chromium --no-deps --workers=1   # 14:46:30Z-14:46:39Z, exit 0
```

```
[2026-12-18T14:46:34.427Z] step 7 M-B served focusIsFree: function focusIsFree() { const active = document.activeElement; return active === null || active === document.body; }
[2026-12-18T14:46:34.542Z] step 7 M-B badge reads v1 · Draft: alertdialog count 1 (data-state closed); focus <button> "Revert"
[2026-12-18T14:46:37.840Z] step 7 M-B dialog unmounted; focus <body>
[2026-12-18T14:46:38.863Z] step 7 M-B trace: 219 samples, median gap 20 ms, max gap 31 ms
    14:46:34.473-14:46:34.473 (1) focus <button "Revert"> in alertdialog[data-state=open] aria-disabled=false | dialog data-state=open | badge "v1 · Published"
    14:46:34.504-14:46:34.518 (2) focus <button "Revert"> in alertdialog[data-state=closed] aria-disabled=true | dialog data-state=closed | badge "v1 · Published"
    14:46:34.540-14:46:37.520 (150) focus <button "Revert"> in alertdialog[data-state=closed] aria-disabled=false | dialog data-state=closed | badge "v1 · Draft"
    14:46:37.539-14:46:38.843 (66) focus <body> - aria-disabled=- | dialog none | badge "v1 · Draft"
[2026-12-18T14:46:38.865Z] step 7 M-B final focus: <body>
[2026-12-18T14:46:38.913Z] step 7 M-B after one Tab: <a> "Cameras"
[2026-12-18T14:46:38.914Z] step 7 M-B outcome: dialog at badge 1; final focus <body>; after Tab <a> "Cameras"; writes 1
```

The mutant ends on `<body>`, and one Tab restarts at the top navigation. That is the defect #3471 describes. So the closing-dialog
clause, which jsdom cannot exercise (plan, *M-B has no RTL counterfactual*), is what carries order B in a browser.

**Restored** with `git checkout -- apps/management-web/src/features/overlays/OverlaysPage.tsx` (`git diff --quiet`: clean, HEAD
`ff8a0d6a`). Order B was then re-run on another fresh overlay, 14:46:46Z-14:46:58Z, exit 0:

```
[2026-12-18T14:46:54.070Z] step 6 order B served focusIsFree: function focusIsFree() { const active = document.activeElement; return active === null || active === document.body || active.closest("[role=\"alertdialog\"][data-state=\"closed\"]") !== null; }
[2026-12-18T14:46:54.176Z] step 6 order B badge reads v1 · Draft: alertdialog count 1 (data-state closed); focus <h2 level 2> "v531-orderB-10778" in row "v531-orderB-10778"
[2026-12-18T14:46:57.470Z] step 6 order B dialog unmounted; focus <h2 level 2> "v531-orderB-10778" in row "v531-orderB-10778"
[2026-12-18T14:46:58.500Z] step 6 order B final focus: <h2 level 2> "v531-orderB-10778" in row "v531-orderB-10778"
[2026-12-18T14:46:58.563Z] step 6 order B after one Tab: <button> "Publish" in row "v531-orderB-10778"
  ✓  1 [chromium] › e2e/zz-verify3471-steps.spec.ts:125:5 › step 6: order B, the list re-read lands while the dialog is still closing (7.7s)
```

## Writes

The writes column counts every non-GET/HEAD/OPTIONS request under `/api/`, from the moment the overlay was published.

| Step | Overlay | Escape | Cancel | Confirm |
|---|---|---|---|---|
| 2 Revert | `v531-revert-99223` | 0 | 0 | **1**: `POST …/01a28998-817a-…/revisions/1/revert` → `200` |
| 3 Archive | `v531-archive-99223` | 0 | 0 | **1**: `POST …/01a28998-a504-…/revisions/1/archive` → `200` |
| 4 Filter | `v531-filter-99223` | n/d | n/d | **1**: `POST …/01a28998-cae3-…/revisions/1/revert` → `200` |
| 5 Order A | `v531-orderA-99223` | n/d | n/d | **1** (route count 1): `POST …/01a28998-db50-…/revisions/1/revert` → `200` |
| 6 Order B | `v531-orderB-66918` | n/d | n/d | **1**: `POST …/01a2899e-1bb3-…/revisions/1/revert` → `200` |
| 7 M-B | `v531-mutantB-93705` | n/d | n/d | **1** → `200` |
| 7 restored | `v531-orderB-10778` | n/d | n/d | **1** → `200` |

`n/d` means not driven in that step. After each dismissal, focus was back on the row's Revert or Archive (FR-007 of spec 523,
unchanged).

## Screenshots

Each is a viewport capture taken 1 s after the step settled, before the Tab. **The focused `<h2>` shows no ring, by design ([J1],
`focus:outline-none`).** So these show the rows' end state, not where focus is. The trace is the focus evidence.
- `/private/tmp/claude-502/s/082333641502/scratchpad/v531/step2-revert-final.png`: the row reads `v1 · Draft`, with Publish,
  Discard draft and Edit draft.
- `/private/tmp/claude-502/s/082333641502/scratchpad/v531/step3-archive-final.png`
- `/private/tmp/claude-502/s/082333641502/scratchpad/v531/step4-filter-final.png`: `Published` is pressed, and the reverted row is
  gone from the list.
- `/private/tmp/claude-502/s/082333641502/scratchpad/v531/step5-orderA-final.png`
- `/private/tmp/claude-502/s/082333641502/scratchpad/v531/step-6-order-B.png`: the restored re-run. It overwrote run 2's capture,
  which had the same name.
- `/private/tmp/claude-502/s/082333641502/scratchpad/v531/step-7-M-B.png`

## Deviations

- **Step 6's first run stalled in my script, not in the console.** It ran 14:40:28Z-14:45:57Z and hit the 300 s test timeout.
  - Its log shows the confirm sending one `POST …/01a28998-ef2a-…/revisions/1/revert`, answered `200` at 14:40:31.259Z.
  - The script then waited for the badge through `getByRole('listitem')`. Role locators skip content that a mounted modal marks
    `aria-hidden`, so that wait could resolve only after the 3 s dialog had gone. The script then called `getAttribute` on that
    dialog, which was already gone, and that waited out the test.
  - I replaced the badge wait with a DOM `waitForFunction` that polls every 20 ms, and read the dialog's `data-state` from the DOM.
    Step 6 then re-ran alone, on the same stack, with a new overlay (run 2, quoted above).
  - Run 1's log is `/private/tmp/claude-502/s/082333641502/scratchpad/v531/steps-run1.log`. Steps 2-5 in the same file are the
    runs quoted above.
- **The same `aria-hidden` effect made one log line in step 4 early.** `step 4 row left the filtered list` (14:40:21.997Z) printed
  before the `200`, because the list was hidden from role queries while the dialog closed. The DOM trace shows the row actually
  leaving at 14:40:22.055. The final-focus check ran 1 s later, and it is not affected.
- **Normal timing already landed inside the closing window.** In steps 2, 3 and 4, the first sample with the new badge (or `row
  gone`) still shows `dialog data-state=closed` (for example, 14:40:08.109 in step 2). So on this machine a natural re-read beat the
  160 ms exit. The closing-dialog clause carried those steps too, and step 6 only forces that order. Order A (step 5) is the run
  where focus is on the row's own Revert when the re-read lands. The trace goes straight from that Revert (27.101) to the `<h2>`
  (27.121), with no `<body>` sample between them. Any `<body>` interval, from the button's removal to the effect, was shorter
  than one 20 ms sample.
- **Booted from a throwaway worktree, not from `.claude/worktrees/3471` itself.** It was detached at the same head (`ff8a0d6a`),
  as spec 523's verifier did and as plan §Phase 5 says. This kept the script copies and step 7's mutant out of the branch's tree.
- **Screenshots were taken**, although plan step 8 says none. The brief asked for them. They show no focus, for the reason above.
- **Step 4's post-Tab focus (`New overlay`) is informational.** The plan asks only for its final focus.
- **Escape and Cancel were driven on steps 2 and 3 only.** Cancel was driven by Enter on the focused Cancel, keyboard only. They
  were not repeated on the forced-order steps.

## Not covered

- **Screen-reader announcement timing**, in particular in order B (spec R1). No assistive technology was run.
- **Browsers other than Chromium.**
- **A refused Revert or Archive** (4xx) on the stack. That the row keeps its button and focus after a refusal is pinned by the
  unchanged `OverlaysPageRefusals.test.tsx` and plan *Overlap with #3472*, not observed here.
- **FG1 on the stack**: focus the operator moved elsewhere before the re-read was not driven in the browser. It is pinned by the RTL
  guard FG1 and counterfactual M3.
- **A second Revert of the same row** (the fresh-object identity in `settledFocus`) was not driven. Since phase 6 it is pinned by
  the RTL guard FG3 and counterfactual M7.
- **FR-003's second half**: no stack step or RTL test pins that focus inside an **open** dialog is not taken. Radix's focus trap
  would largely mask a regression there.
- **The phase-6 fix (`48fbc85d`) on the stack.** This run was made at `ff8a0d6a`, before it. That commit changes only what happens
  when a confirmed mutation **resolves with an error**: it drops that action's focus intent. Every success path driven above is
  unchanged. The refused path is pinned by FR4, and counterfactual M8 turns FR4 red. It was not observed in a browser.
- **Mouse-driven confirms.** Every Revert and Archive was keyboard-driven. Only setup (Publish, the filter chip) was clicked.
- **A kiosk tab.** The server is unchanged, so the wall's consequence was not observed.
- **Outside this change, observed and not investigated.** O1's `E2E Focus Publish Overlay …` still read `v1 · Published` at
  14:40:21Z (step 4's filtered list shows it), after the cleanup had printed `archived 1 overlay(s); nothing to do 1`.
- **Latency.** None was measured or claimed: §IV is not on the SLO path.
