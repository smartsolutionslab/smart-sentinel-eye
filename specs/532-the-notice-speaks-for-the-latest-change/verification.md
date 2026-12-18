# Verification: Layouts and Overlays: the fault notice speaks for the operator's latest change (spec 532, #3472)

**Phase 5** (ADR-0037, `.claude/commands/verify.md`), task T008, plan §Phase 5. **PASS.** In the running console, on both pages,
the server's own stale refusals reach the notice in the order they happened (SC-003):
- a refused Publish, then a refused Revert: the notice ends on the Revert's refusal (`since version 9002`), and the Publish's
  (`9001`) is gone;
- a refused Archive, then a refused Revert: it ends on `9004`, and `9003` is gone;
- a refused Publish, then an allowed Revert: the notice is gone, and the row reads `v2 · Draft`.

Every refusal is the real server's `409`, with its own detail naming the stale version. The route only rewrote the request's
`If-Match` and passed it on; it fulfilled nothing. Each confirmed action sent exactly one write. With the page's old `??` chain served
instead (M1, plan step 6), the same steps end on `9001` throughout, and the allowed Revert leaves `9005` on screen. That is the
defect #3472 describes.

| Step | What | Layouts | Overlays |
|---|---|---|---|
| A | Publish refused (9001), then Revert refused (9002) | **PASS**: ends `… since version 9002 (now 2) …`, no `9001`; writes `publish → 409`, `revert → 409` | **PASS**: same |
| B | Archive refused (9003), then Revert refused (9004) | **PASS**: `9003`, then ends `9004`, no `9003`; writes `archive → 409`, `revert → 409` | **PASS**: same |
| C | Publish refused (9005), then Revert allowed | **PASS**: `9005`, then `(no notice)`, notice count 0, badge `v2 · Draft`; writes `publish → 409`, `revert → 200` | **PASS**: same |
| 5 | Focus after a refused Revert (Overlays, record only) | n/a | **Recorded**: the row's `Revert`, `aria-disabled=false`, after one `<body>` sample. This is **develop's** behaviour (see Step 5) |
| 6 | Optional: M1, the old `??` chain served on the stack (Layouts) | **Ran; the defect reproduced**: A ends `9001`, B stays `9001`, C leaves `9005` on screen after the `200` | not run |
| Restored | M1 restored, Layouts re-run | **PASS**: identical to run 1 | n/a |

All times are UTC. No token, password or secret is reproduced here. The operator signed in through the real Keycloak form with
`e2e/support/sign-in.ts`'s `signInAsOperator`.

**§IV: not on the SLO path** (N/A, console only). The change chooses which stored refusal the console's notice renders. No kiosk,
shared render path, service or message is touched, and no figure is claimed.

---

## How

**Machine.** Darwin arm64, Docker 29.5.2, .NET SDK 10.0.405 (`~/.dotnet`; the system SDKs do not satisfy `global.json`), Aspire
13.6.5, Playwright 1.64.1, Chromium only. Load average 3.6 at 19:05Z, before the install; 28.3 at 19:34:33Z, one minute into the boot; and 5.8 at 19:38Z, after the stop.

**Code under test.** A throwaway worktree, detached at the branch head `0d10552b` (on develop `afc5707e`), as plan §Phase 5 asks:
- `pnpm install --frozen-lockfile` took 7.5 s;
- `dotnet build src/AppHost/SmartSentinelEye.AppHost.csproj` (Debug) gave `0 Error(s)` and 70 advisory warnings, in 28 s.

Install and build ran before the lock was taken. The worktree was removed afterwards (`git worktree remove --force`, 19:38:23Z),
after `git diff --quiet` confirmed no tracked change was left at `0d10552b`. Its only untracked files were the copies of the scripts
below.

```sh
git worktree add --detach /private/tmp/claude-502/s/082333641502/scratchpad/v532-wt 0d10552b
```

**Stack.** Booted from the throwaway worktree, on fresh containers, with:

```sh
ASPIRE_DASHBOARD_UNSECURED_ALLOW_ANONYMOUS=true dotnet run --no-build --project src/AppHost/SmartSentinelEye.AppHost.csproj -- PersistentStack=false ScenarioSimulator=false
```

The Aspire MCP listed this one AppHost and no other. Its `wait_for_resources` reported keycloak, api-gateway, camera-catalog,
layout-composition, overlay-designer and management-web `Healthy`.

| Ran from | Started | Healthy | PIDs (`dotnet run` / AppHost) | SIGTERM to AppHost | Gone |
|---|---|---|---|---|---|
| `v532-wt` at `0d10552b` | 19:33:44Z | 19:34:33Z | 94393 / 94421 | 19:37:24Z (`kill -TERM 94421`) | 19:37:56Z: no `v532-wt` process, no containers |

At 19:37:35Z the AppHost had exited and no container was left, and ten of its service processes were still exiting. None was left
at 19:37:56Z. The stack was not re-booted. The 8 containers listed at 19:34:33Z were all this run's. No container was running
before the boot.

**Lane lock.**
- **Taken at 19:33:37Z, on the first attempt.** `mkdir _lane/stack.lock` succeeded (no lock existed), and only then was owner
  `3472-verify 2026-12-18T19:33:37Z` written.
- **Released at 19:38:02Z**, after checking that the owner was still mine.

**Scripts.** Throwaway Playwright specs, kept in `/private/tmp/claude-502/s/082333641502/scratchpad/v532/scripts/` and copied into
the throwaway worktree's `e2e/`. Each ran with `--project=chromium --no-deps --workers=1`. None was committed.
- `zz-verify3472-support.ts`:
  - **Write log.** A `page.on('request')` / `page.on('response')` pair records **every** write under `/api/` (any method other
    than GET, HEAD or OPTIONS), the `If-Match` the page sent, and the status. It starts after the chain is set up, so it counts only
    what the steps send.
  - **`refuseOnce`**, the plan's shape: a `page.route` that takes the next matching `POST` once and calls
    `route.continue({ headers: { ...request.headers(), 'if-match': '"<stale>"' } })`. It logs the rewrite. Nothing is fulfilled.
  - **The answer.** Each write's `Response` is awaited, and for a `4xx` its problem `title` and `detail` are logged verbatim.
  - **Reading the notice.** DOM reads of `[role="alert"]`, not role locators: a mounted modal marks the list `aria-hidden` (spec
    531's stall). Each read follows the alert dialog's unmount and a 1 s quiet window.
  - **Trace.** A 20 ms `setInterval` samples the notice text, the alert dialog's `data-state`, `document.activeElement` and the
    row's badge. Each dump prints runs of identical samples as `start-end (count)`.
- `zz-verify3472-flow.ts`: steps A, B and C, shared by both pages. Each refusal uses its own stale version (9001-9005), and
  the checks are `expect.soft`, so one miss does not hide the later steps. `V532_OBSERVE_ONLY=1` turns the checks off (step 6).
- `zz-verify3472-layouts.spec.ts`: `createPublishedLayout`, then the row's `Edit (new draft)`, which branches revision 2 and opens
  the editor, then the editor's Cancel. Revert and Archive are "More actions" and then the menu item. It also logs the
  `mutationError` line Vite serves.
- `zz-verify3472-overlays.spec.ts`: `createOverlayDraft`, the row's Publish, then `Edit (new draft)`, which branches revision 2
  and navigates to `/overlays/…/revisions/2/edit`, then the sidebar back to Overlays. Revert and Archive are the row's buttons.
- `zz-verify3472-warm.spec.ts`: one sign-in on the cold console (#3460). Ran 19:34:39Z-19:34:49Z: `1 passed (8.8s)`.

Each chain starts as `v1 · Published · draft v2`, and each name has a run suffix and does not start with `E2E`.

```sh
pnpm exec playwright test e2e/zz-verify3472-layouts.spec.ts --project=chromium --no-deps --workers=1    # run 1: 19:34:54Z-19:35:09Z, exit 0, 1 passed (15.2s)
pnpm exec playwright test e2e/zz-verify3472-overlays.spec.ts --project=chromium --no-deps --workers=1   # 19:35:15Z-19:35:28Z, exit 0, 1 passed (12.7s)
V532_OBSERVE_ONLY=1 pnpm exec playwright test e2e/zz-verify3472-layouts.spec.ts --project=chromium --no-deps --workers=1   # M1: 19:36:00Z-19:36:35Z, exit 1 (see Step 6)
pnpm exec playwright test e2e/zz-verify3472-layouts.spec.ts --project=chromium --no-deps --workers=1    # run 3, restored: 19:36:59Z-19:37:16Z, exit 0, 1 passed (14.3s)
```

## Layouts (run 1): `v532-layout-97460` = `01a28aa6-882a-7a57-8a49-84a65ed794b2`

```
[2026-12-18T19:35:00.909Z] layouts chain v532-layout-97460 = 01a28aa6-882a-7a57-8a49-84a65ed794b2; badge "v1 · Published · draft v2"; notice "(no notice)"
```

### Step A: Publish refused, then Revert refused

```
[2026-12-18T19:35:00.948Z] request POST /api/layout-composition/layouts/01a28aa6-882a-7a57-8a49-84a65ed794b2/revisions/2/publish if-match(sent by the page)="2"
[2026-12-18T19:35:00.948Z] route: /api/layout-composition/layouts/01a28aa6-882a-7a57-8a49-84a65ed794b2/revisions/2/publish if-match "2" -> "9001"
[2026-12-18T19:35:00.968Z] response POST /api/layout-composition/layouts/01a28aa6-882a-7a57-8a49-84a65ed794b2/revisions/2/publish 409
[2026-12-18T19:35:00.970Z] layouts A1 publish refused: publish answered 409 title="LAYOUT_REVISION_STALE" detail="Layout 01a28aa6-882a-7a57-8a49-84a65ed794b2 has changed since version 9001 (now 2). Re-read it and reapply the change."
[2026-12-18T19:35:02.003Z] layouts A1 publish refused: notice after 1 s quiet: "Layout 01a28aa6-882a-7a57-8a49-84a65ed794b2 has changed since version 9001 (now 2). Re-read it and reapply the change. Reload"
[2026-12-18T19:35:02.147Z] dialog: Revert revision 1 of v532-layout-97460?
[2026-12-18T19:35:02.418Z] request POST /api/layout-composition/layouts/01a28aa6-882a-7a57-8a49-84a65ed794b2/revisions/1/revert if-match(sent by the page)="2"
[2026-12-18T19:35:02.418Z] route: /api/layout-composition/layouts/01a28aa6-882a-7a57-8a49-84a65ed794b2/revisions/1/revert if-match "2" -> "9002"
[2026-12-18T19:35:02.432Z] response POST /api/layout-composition/layouts/01a28aa6-882a-7a57-8a49-84a65ed794b2/revisions/1/revert 409
[2026-12-18T19:35:02.434Z] layouts A2 revert refused: revert answered 409 title="LAYOUT_REVISION_STALE" detail="Layout 01a28aa6-882a-7a57-8a49-84a65ed794b2 has changed since version 9002 (now 2). Re-read it and reapply the change."
[2026-12-18T19:35:03.630Z] layouts A2 revert refused trace: 78 samples (notice | dialog | focus | badge)
    19:35:02.066-19:35:02.066 (1) notice "Layout 01a28aa6-882a-7a57-8a49-84a65ed794b2 has changed since version 9001 (now 2). Re-read it and reapply the change. Reload" | dialog none | focus <button "Publish"> | badge "v1 · Published · draft v2"
    19:35:02.091-19:35:02.107 (2) notice "Layout 01a28aa6-882a-7a57-8a49-84a65ed794b2 has changed since version 9001 (now 2). Re-read it and reapply the change. Reload" | dialog none | focus <div "Discard draftRevertArchive"> | badge "v1 · Published · draft v2"
    19:35:02.143-19:35:02.406 (15) notice "Layout 01a28aa6-882a-7a57-8a49-84a65ed794b2 has changed since version 9001 (now 2). Re-read it and reapply the change. Reload" | dialog open | focus <button "Cancel"> in dialog | badge "v1 · Published · draft v2"
    19:35:02.428-19:35:02.428 (1) notice "(none)" | dialog closed | focus <button "Revert"> in dialog | badge "v1 · Published · draft v2"
    19:35:02.450-19:35:02.586 (8) notice "Layout 01a28aa6-882a-7a57-8a49-84a65ed794b2 has changed since version 9002 (now 2). Re-read it and reapply the change. Reload" | dialog closed | focus <button "Revert"> in dialog | badge "v1 · Published · draft v2"
    19:35:02.607-19:35:03.612 (51) notice "Layout 01a28aa6-882a-7a57-8a49-84a65ed794b2 has changed since version 9002 (now 2). Re-read it and reapply the change. Reload" | dialog none | focus <button "More actions for v532-layout-97460"> | badge "v1 · Published · draft v2"
[2026-12-18T19:35:03.632Z] layouts A2 revert refused: notice after 1 s quiet: "Layout 01a28aa6-882a-7a57-8a49-84a65ed794b2 has changed since version 9002 (now 2). Re-read it and reapply the change. Reload"
[2026-12-18T19:35:03.668Z] layouts step A: writes in this step 2 ["POST /api/layout-composition/layouts/01a28aa6-882a-7a57-8a49-84a65ed794b2/revisions/2/publish -> 409","POST /api/layout-composition/layouts/01a28aa6-882a-7a57-8a49-84a65ed794b2/revisions/1/revert -> 409"]; cumulative writes 2
```

The publish's notice stays up while the confirmation is open, because nothing has started yet. It goes the moment the revert is in
flight (19:35:02.428, one sample: FR-002's in-flight half). The revert's own refusal replaces it 22 ms later.

### Step B: Archive refused, then Revert refused

```
[2026-12-18T19:35:03.671Z] layouts B1 archive refused: notice before: "Layout 01a28aa6-882a-7a57-8a49-84a65ed794b2 has changed since version 9002 (now 2). Re-read it and reapply the change. Reload"
[2026-12-18T19:35:03.767Z] dialog: Archive revision 1 of v532-layout-97460?
[2026-12-18T19:35:04.068Z] route: /api/layout-composition/layouts/01a28aa6-882a-7a57-8a49-84a65ed794b2/revisions/1/archive if-match "2" -> "9003"
[2026-12-18T19:35:04.080Z] layouts B1 archive refused: archive answered 409 title="LAYOUT_REVISION_STALE" detail="Layout 01a28aa6-882a-7a57-8a49-84a65ed794b2 has changed since version 9003 (now 2). Re-read it and reapply the change."
[2026-12-18T19:35:05.278Z] layouts B1 archive refused: notice after 1 s quiet: "Layout 01a28aa6-882a-7a57-8a49-84a65ed794b2 has changed since version 9003 (now 2). Re-read it and reapply the change. Reload"
[2026-12-18T19:35:05.403Z] dialog: Revert revision 1 of v532-layout-97460?
[2026-12-18T19:35:05.681Z] route: /api/layout-composition/layouts/01a28aa6-882a-7a57-8a49-84a65ed794b2/revisions/1/revert if-match "2" -> "9004"
[2026-12-18T19:35:05.691Z] layouts B2 revert refused: revert answered 409 title="LAYOUT_REVISION_STALE" detail="Layout 01a28aa6-882a-7a57-8a49-84a65ed794b2 has changed since version 9004 (now 2). Re-read it and reapply the change."
[2026-12-18T19:35:06.888Z] layouts B2 revert refused: notice after 1 s quiet: "Layout 01a28aa6-882a-7a57-8a49-84a65ed794b2 has changed since version 9004 (now 2). Re-read it and reapply the change. Reload"
[2026-12-18T19:35:06.905Z] layouts step B: writes in this step 2 ["POST /api/layout-composition/layouts/01a28aa6-882a-7a57-8a49-84a65ed794b2/revisions/1/archive -> 409","POST /api/layout-composition/layouts/01a28aa6-882a-7a57-8a49-84a65ed794b2/revisions/1/revert -> 409"]; cumulative writes 4
```

### Step C: Publish refused, then Revert allowed

```
[2026-12-18T19:35:06.962Z] layouts C1 publish refused: publish answered 409 title="LAYOUT_REVISION_STALE" detail="Layout 01a28aa6-882a-7a57-8a49-84a65ed794b2 has changed since version 9005 (now 2). Re-read it and reapply the change."
[2026-12-18T19:35:07.997Z] layouts C1 publish refused: notice after 1 s quiet: "Layout 01a28aa6-882a-7a57-8a49-84a65ed794b2 has changed since version 9005 (now 2). Re-read it and reapply the change. Reload"
[2026-12-18T19:35:08.115Z] dialog: Revert revision 1 of v532-layout-97460?
[2026-12-18T19:35:08.383Z] request POST /api/layout-composition/layouts/01a28aa6-882a-7a57-8a49-84a65ed794b2/revisions/1/revert if-match(sent by the page)="2"
[2026-12-18T19:35:08.413Z] response POST /api/layout-composition/layouts/01a28aa6-882a-7a57-8a49-84a65ed794b2/revisions/1/revert 200
[2026-12-18T19:35:09.586Z] layouts C2 revert allowed trace: 78 samples (notice | dialog | focus | badge)
    19:35:08.042-19:35:08.042 (1) notice "Layout 01a28aa6-882a-7a57-8a49-84a65ed794b2 has changed since version 9005 (now 2). Re-read it and reapply the change. Reload" | dialog none | focus <button "Publish"> | badge "v1 · Published · draft v2"
    19:35:08.059-19:35:08.083 (2) notice "Layout 01a28aa6-882a-7a57-8a49-84a65ed794b2 has changed since version 9005 (now 2). Re-read it and reapply the change. Reload" | dialog none | focus <div "Discard draftRevertArchive"> | badge "v1 · Published · draft v2"
    19:35:08.112-19:35:08.362 (14) notice "Layout 01a28aa6-882a-7a57-8a49-84a65ed794b2 has changed since version 9005 (now 2). Re-read it and reapply the change. Reload" | dialog open | focus <button "Cancel"> in dialog | badge "v1 · Published · draft v2"
    19:35:08.389-19:35:08.420 (3) notice "(none)" | dialog closed | focus <button "Revert"> in dialog | badge "v1 · Published · draft v2"
    19:35:08.438-19:35:08.561 (7) notice "(none)" | dialog closed | focus <button "Revert"> in dialog | badge "v2 · Draft"
    19:35:08.578-19:35:09.581 (51) notice "(none)" | dialog none | focus <button "More actions for v532-layout-97460"> | badge "v2 · Draft"
[2026-12-18T19:35:09.588Z] layouts C2 revert allowed: notice after 1 s quiet: "(no notice)"
[2026-12-18T19:35:09.588Z] layouts C2 revert allowed: focus <button> "More actions for v532-layout-97460" in row "v532-layout-97460" aria-disabled=false; badge "v2 · Draft"
[2026-12-18T19:35:09.603Z] layouts C2 revert allowed: notice count 0
[2026-12-18T19:35:09.604Z] layouts step C: writes in this step 2 ["POST /api/layout-composition/layouts/01a28aa6-882a-7a57-8a49-84a65ed794b2/revisions/2/publish -> 409","POST /api/layout-composition/layouts/01a28aa6-882a-7a57-8a49-84a65ed794b2/revisions/1/revert -> 200"]; cumulative writes 6
```

`v2 · Draft` is the `{D, D}` chain a revert under an open draft leaves (`chainView`'s newest draft, `revisionSummary`).

## Overlays: `v532-overlay-18678` = `01a28aa6-d5b0-70ee-90db-b95421044ccd`

```
[2026-12-18T19:35:19.931Z] overlays chain v532-overlay-18678 = 01a28aa6-d5b0-70ee-90db-b95421044ccd; badge "v1 · Published · draft v2"; notice "(no notice)"
```

### Step A: Publish refused, then Revert refused

```
[2026-12-18T19:35:20.177Z] route: /api/overlay-designer/overlays/01a28aa6-d5b0-70ee-90db-b95421044ccd/revisions/2/publish if-match "2" -> "9001"
[2026-12-18T19:35:20.204Z] overlays A1 publish refused: publish answered 409 title="OVERLAY_REVISION_STALE" detail="Overlay 01a28aa6-d5b0-70ee-90db-b95421044ccd has changed since version 9001 (now 2). Re-read it and reapply the change."
[2026-12-18T19:35:21.241Z] overlays A1 publish refused: notice after 1 s quiet: "Overlay 01a28aa6-d5b0-70ee-90db-b95421044ccd has changed since version 9001 (now 2). Re-read it and reapply the change. Reload"
[2026-12-18T19:35:21.302Z] dialog: Revert revision 1 of v532-overlay-18678?
[2026-12-18T19:35:21.562Z] route: /api/overlay-designer/overlays/01a28aa6-d5b0-70ee-90db-b95421044ccd/revisions/1/revert if-match "2" -> "9002"
[2026-12-18T19:35:21.573Z] overlays A2 revert refused: revert answered 409 title="OVERLAY_REVISION_STALE" detail="Overlay 01a28aa6-d5b0-70ee-90db-b95421044ccd has changed since version 9002 (now 2). Re-read it and reapply the change."
[2026-12-18T19:35:22.765Z] overlays A2 revert refused trace: 74 samples (notice | dialog | focus | badge)
    19:35:21.307-19:35:21.537 (13) notice "Overlay 01a28aa6-d5b0-70ee-90db-b95421044ccd has changed since version 9001 (now 2). Re-read it and reapply the change. Reload" | dialog open | focus <button "Cancel"> in dialog | badge "v1 · Published · draft v2"
    19:35:21.567-19:35:21.576 (2) notice "(none)" | dialog closed | focus <button "Revert"> in dialog | badge "v1 · Published · draft v2"
    19:35:21.595-19:35:21.716 (7) notice "Overlay 01a28aa6-d5b0-70ee-90db-b95421044ccd has changed since version 9002 (now 2). Re-read it and reapply the change. Reload" | dialog closed | focus <button "Revert"> in dialog | badge "v1 · Published · draft v2"
    19:35:21.737-19:35:21.737 (1) notice "Overlay 01a28aa6-d5b0-70ee-90db-b95421044ccd has changed since version 9002 (now 2). Re-read it and reapply the change. Reload" | dialog none | focus <body> | badge "v1 · Published · draft v2"
    19:35:21.755-19:35:22.757 (51) notice "Overlay 01a28aa6-d5b0-70ee-90db-b95421044ccd has changed since version 9002 (now 2). Re-read it and reapply the change. Reload" | dialog none | focus <button "Revert"> | badge "v1 · Published · draft v2"
[2026-12-18T19:35:22.767Z] overlays A2 revert refused: notice after 1 s quiet: "Overlay 01a28aa6-d5b0-70ee-90db-b95421044ccd has changed since version 9002 (now 2). Re-read it and reapply the change. Reload"
[2026-12-18T19:35:22.767Z] overlays A2 revert refused: focus <button> "Revert" in row "v532-overlay-18678" aria-disabled=false; badge "v1 · Published · draft v2"
[2026-12-18T19:35:22.786Z] overlays step A: writes in this step 2 ["POST /api/overlay-designer/overlays/01a28aa6-d5b0-70ee-90db-b95421044ccd/revisions/2/publish -> 409","POST /api/overlay-designer/overlays/01a28aa6-d5b0-70ee-90db-b95421044ccd/revisions/1/revert -> 409"]; cumulative writes 2
```

### Step B: Archive refused, then Revert refused

```
[2026-12-18T19:35:23.099Z] route: /api/overlay-designer/overlays/01a28aa6-d5b0-70ee-90db-b95421044ccd/revisions/1/archive if-match "2" -> "9003"
[2026-12-18T19:35:23.110Z] overlays B1 archive refused: archive answered 409 title="OVERLAY_REVISION_STALE" detail="Overlay 01a28aa6-d5b0-70ee-90db-b95421044ccd has changed since version 9003 (now 2). Re-read it and reapply the change."
[2026-12-18T19:35:24.311Z] overlays B1 archive refused: notice after 1 s quiet: "Overlay 01a28aa6-d5b0-70ee-90db-b95421044ccd has changed since version 9003 (now 2). Re-read it and reapply the change. Reload"
[2026-12-18T19:35:24.311Z] overlays B1 archive refused: focus <button> "Archive" in row "v532-overlay-18678" aria-disabled=false; badge "v1 · Published · draft v2"
[2026-12-18T19:35:24.667Z] route: /api/overlay-designer/overlays/01a28aa6-d5b0-70ee-90db-b95421044ccd/revisions/1/revert if-match "2" -> "9004"
[2026-12-18T19:35:24.676Z] overlays B2 revert refused: revert answered 409 title="OVERLAY_REVISION_STALE" detail="Overlay 01a28aa6-d5b0-70ee-90db-b95421044ccd has changed since version 9004 (now 2). Re-read it and reapply the change."
[2026-12-18T19:35:25.869Z] overlays B2 revert refused trace: 76 samples (notice | dialog | focus | badge)
    19:35:24.368-19:35:24.646 (15) notice "Overlay 01a28aa6-d5b0-70ee-90db-b95421044ccd has changed since version 9003 (now 2). Re-read it and reapply the change. Reload" | dialog open | focus <button "Cancel"> in dialog | badge "v1 · Published · draft v2"
    19:35:24.669-19:35:24.682 (2) notice "(none)" | dialog closed | focus <button "Revert"> in dialog | badge "v1 · Published · draft v2"
    19:35:24.703-19:35:24.825 (7) notice "Overlay 01a28aa6-d5b0-70ee-90db-b95421044ccd has changed since version 9004 (now 2). Re-read it and reapply the change. Reload" | dialog closed | focus <button "Revert"> in dialog | badge "v1 · Published · draft v2"
    19:35:24.843-19:35:24.843 (1) notice "Overlay 01a28aa6-d5b0-70ee-90db-b95421044ccd has changed since version 9004 (now 2). Re-read it and reapply the change. Reload" | dialog none | focus <body> | badge "v1 · Published · draft v2"
    19:35:24.862-19:35:25.866 (51) notice "Overlay 01a28aa6-d5b0-70ee-90db-b95421044ccd has changed since version 9004 (now 2). Re-read it and reapply the change. Reload" | dialog none | focus <button "Revert"> | badge "v1 · Published · draft v2"
[2026-12-18T19:35:25.871Z] overlays B2 revert refused: notice after 1 s quiet: "Overlay 01a28aa6-d5b0-70ee-90db-b95421044ccd has changed since version 9004 (now 2). Re-read it and reapply the change. Reload"
[2026-12-18T19:35:25.871Z] overlays B2 revert refused: focus <button> "Revert" in row "v532-overlay-18678" aria-disabled=false; badge "v1 · Published · draft v2"
[2026-12-18T19:35:25.887Z] overlays step B: writes in this step 2 ["POST /api/overlay-designer/overlays/01a28aa6-d5b0-70ee-90db-b95421044ccd/revisions/1/archive -> 409","POST /api/overlay-designer/overlays/01a28aa6-d5b0-70ee-90db-b95421044ccd/revisions/1/revert -> 409"]; cumulative writes 4
```

### Step C: Publish refused, then Revert allowed

```
[2026-12-18T19:35:25.938Z] overlays C1 publish refused: publish answered 409 title="OVERLAY_REVISION_STALE" detail="Overlay 01a28aa6-d5b0-70ee-90db-b95421044ccd has changed since version 9005 (now 2). Re-read it and reapply the change."
[2026-12-18T19:35:26.970Z] overlays C1 publish refused: notice after 1 s quiet: "Overlay 01a28aa6-d5b0-70ee-90db-b95421044ccd has changed since version 9005 (now 2). Re-read it and reapply the change. Reload"
[2026-12-18T19:35:27.309Z] request POST /api/overlay-designer/overlays/01a28aa6-d5b0-70ee-90db-b95421044ccd/revisions/1/revert if-match(sent by the page)="2"
[2026-12-18T19:35:27.334Z] response POST /api/overlay-designer/overlays/01a28aa6-d5b0-70ee-90db-b95421044ccd/revisions/1/revert 200
[2026-12-18T19:35:28.532Z] overlays C2 revert allowed trace: 76 samples (notice | dialog | focus | badge)
    19:35:27.018-19:35:27.018 (1) notice "Overlay 01a28aa6-d5b0-70ee-90db-b95421044ccd has changed since version 9005 (now 2). Re-read it and reapply the change. Reload" | dialog none | focus <button "Publish"> | badge "v1 · Published · draft v2"
    19:35:27.036-19:35:27.296 (14) notice "Overlay 01a28aa6-d5b0-70ee-90db-b95421044ccd has changed since version 9005 (now 2). Re-read it and reapply the change. Reload" | dialog open | focus <button "Cancel"> in dialog | badge "v1 · Published · draft v2"
    19:35:27.317-19:35:27.353 (3) notice "(none)" | dialog closed | focus <button "Revert"> in dialog | badge "v1 · Published · draft v2"
    19:35:27.374-19:35:27.500 (7) notice "(none)" | dialog closed | focus <button "Revert"> in dialog | badge "v2 · Draft"
    19:35:27.514-19:35:28.518 (51) notice "(none)" | dialog none | focus <body> | badge "v2 · Draft"
[2026-12-18T19:35:28.534Z] overlays C2 revert allowed: notice after 1 s quiet: "(no notice)"
[2026-12-18T19:35:28.549Z] overlays C2 revert allowed: notice count 0
[2026-12-18T19:35:28.550Z] overlays step C: writes in this step 2 ["POST /api/overlay-designer/overlays/01a28aa6-d5b0-70ee-90db-b95421044ccd/revisions/2/publish -> 409","POST /api/overlay-designer/overlays/01a28aa6-d5b0-70ee-90db-b95421044ccd/revisions/1/revert -> 200"]; cumulative writes 6
```

## Step 5: focus after a refused Revert (Overlays, record only)

**This records develop's focus behaviour, not spec 531's.** #3471 (PR #3486) is not merged into this branch, so `OverlaysPage.tsx`
here has none of spec 531's focus code. What is recorded is Radix's own focus restore.

| After | Focus once settled | Trace |
|---|---|---|
| A2, Revert refused | `<button> "Revert" in row "v532-overlay-18678" aria-disabled=false` | Revert in the closing dialog → one `<body>` sample (19:35:21.737) when the dialog unmounts → the row's Revert from 19:35:21.755 |
| B1, Archive refused | `<button> "Archive" in row "v532-overlay-18678" aria-disabled=false` | Archive in the closing dialog → the row's Archive (19:35:23.271), no `<body>` sample |
| B2, Revert refused | `<button> "Revert" in row "v532-overlay-18678" aria-disabled=false` | the same shape as A2: one `<body>` sample (19:35:24.843), then the row's Revert |
| C2, Revert allowed | `<body>` | the row's Revert is gone (`v2 · Draft` offers none), and focus falls to `<body>`. That is #3471's defect, unfixed here, as expected |

After a refusal, the end state is the row's Revert button, which is what spec 531's FR4 asks for. Here it comes from Radix's restore:
the refused chain keeps its Revert button, so the restore finds it. Spec 531's refused path on its own code is still unobserved.

Layouts, informational: after every confirm, refused or allowed, focus settled on `More actions for v532-layout-97460`, the
dialog's opener.

## Step 6: M1 on the stack (optional; ran)

Plan step 6 asks for step A against `origin/develop`. Instead of a second boot, the one production line this slice changes on
Layouts was put back to develop's chain, in the throwaway worktree only, at 19:35:53Z:

```diff
-  const mutationError = latestRefusal(publishState, archiveState, branchState, revertState);
+  const mutationError = publishState.error ?? archiveState.error ?? branchState.error ?? revertState.error;
```

Vite served it. Steps A-C then ran observe-only (`V532_OBSERVE_ONLY=1`) on a fresh chain, `v532-layout-64085` =
`01a28aa7-8a2c-70a2-989a-f40e6c03097b`:

```
[2026-12-18T19:36:04.084Z] served mutationError line: const mutationError = publishState.error ?? archiveState.error ?? branchState.error ?? revertState.error;
[2026-12-18T19:36:08.440Z] layouts A1 publish refused: notice after 1 s quiet: "Layout 01a28aa7-8a2c-70a2-989a-f40e6c03097b has changed since version 9001 (now 2). Re-read it and reapply the change. Reload"
[2026-12-18T19:36:08.874Z] layouts A2 revert refused: revert answered 409 title="LAYOUT_REVISION_STALE" detail="Layout 01a28aa7-8a2c-70a2-989a-f40e6c03097b has changed since version 9002 (now 2). Re-read it and reapply the change."
[2026-12-18T19:36:11.074Z] layouts A2 revert refused: notice after 1 s quiet: "Layout 01a28aa7-8a2c-70a2-989a-f40e6c03097b has changed since version 9001 (now 2). Re-read it and reapply the change. Reload"
[2026-12-18T19:36:13.730Z] layouts B1 archive refused: notice after 1 s quiet: "Layout 01a28aa7-8a2c-70a2-989a-f40e6c03097b has changed since version 9001 (now 2). Re-read it and reapply the change. Reload"
[2026-12-18T19:36:16.372Z] layouts B2 revert refused: notice after 1 s quiet: "Layout 01a28aa7-8a2c-70a2-989a-f40e6c03097b has changed since version 9001 (now 2). Re-read it and reapply the change. Reload"
[2026-12-18T19:36:18.486Z] layouts C1 publish refused: notice after 1 s quiet: "Layout 01a28aa7-8a2c-70a2-989a-f40e6c03097b has changed since version 9005 (now 2). Re-read it and reapply the change. Reload"
[2026-12-18T19:36:18.927Z] layouts C2 revert allowed: revert answered 200
    TimeoutError: page.waitForFunction: Timeout 15000ms exceeded.
  1 failed
```

- **A**: the server refused the revert with `9002`, and the notice still read `9001`. This is #3472 as filed.
- **B**: two more refusals (`9003`, `9004`), and the notice still read `9001`.
- **C**: the publish's `9005` replaced `9001` only because it is publish's own newer error. After the `200`, the script's 15 s wait
  for the notice to go timed out. That timeout is the observation (LN3's defect), not a script fault.

Playwright's failure snapshot, taken at the timeout, shows the stale notice beside a row that has already reverted:

```
    - alert [ref=f2e24]:
      - text: Layout 01a28aa7-8a2c-70a2-989a-f40e6c03097b has changed since version 9005 (now 2). Re-read it and reapply the change.
…
          - generic [ref=f2e30]: v2 · Draft
```

**Restored** with `git checkout -- apps/management-web/src/features/layouts/LayoutsPage.tsx` at 19:36:59Z (`git diff --quiet`:
clean, HEAD `0d10552b`). Layouts was then re-run on another fresh chain, `v532-layout-25503`, exit 0:

```
[2026-12-18T19:37:05.503Z] served mutationError line: const mutationError = latestRefusal(publishState, archiveState, branchState, revertState);
[2026-12-18T19:37:10.454Z] layouts A2 revert refused: notice after 1 s quiet: "Layout 01a28aa8-7a0f-7be1-a48c-cfea1d828ae4 has changed since version 9002 (now 2). Re-read it and reapply the change. Reload"
[2026-12-18T19:37:13.706Z] layouts B2 revert refused: notice after 1 s quiet: "Layout 01a28aa8-7a0f-7be1-a48c-cfea1d828ae4 has changed since version 9004 (now 2). Re-read it and reapply the change. Reload"
[2026-12-18T19:37:16.416Z] layouts C2 revert allowed: notice after 1 s quiet: "(no notice)"
[2026-12-18T19:37:16.416Z] layouts C2 revert allowed: focus <button> "More actions for v532-layout-25503" in row "v532-layout-25503" aria-disabled=false; badge "v2 · Draft"
[2026-12-18T19:37:16.434Z] layouts step C: writes in this step 2 ["POST /api/layout-composition/layouts/01a28aa8-7a0f-7be1-a48c-cfea1d828ae4/revisions/2/publish -> 409","POST /api/layout-composition/layouts/01a28aa8-7a0f-7be1-a48c-cfea1d828ae4/revisions/1/revert -> 200"]; cumulative writes 6
  ✓  1 [chromium] › e2e/zz-verify3472-layouts.spec.ts:11:5 › verify 3472 layouts: the fault notice speaks for the latest change (13.7s)
```

## Writes

Counted from the moment each chain was `v1 · Published · draft v2`. Every write is a `POST`; the page sent `If-Match: "2"` each
time. `refuseOnce` rewrote it where a stale version is shown, and the server's detail echoes the rewritten value with `(now 2)`.

| Action | Layouts (run 1, `01a28aa6-882a-…`) | Overlays (`01a28aa6-d5b0-…`) |
|---|---|---|
| A1 Publish (`9001`) | `…/revisions/2/publish` → `409` | `…/revisions/2/publish` → `409` |
| A2 Revert (`9002`) | `…/revisions/1/revert` → `409` | `…/revisions/1/revert` → `409` |
| B1 Archive (`9003`) | `…/revisions/1/archive` → `409` | `…/revisions/1/archive` → `409` |
| B2 Revert (`9004`) | `…/revisions/1/revert` → `409` | `…/revisions/1/revert` → `409` |
| C1 Publish (`9005`) | `…/revisions/2/publish` → `409` | `…/revisions/2/publish` → `409` |
| C2 Revert (as sent) | `…/revisions/1/revert` → `200` | `…/revisions/1/revert` → `200` |
| **Total** | **6** writes for 6 actions | **6** writes for 6 actions |

The M1 run and run 3 each counted 6 writes for 6 actions as well (publish, revert, archive, revert, publish: `409`; revert: `200`).

## Screenshots

Each is a viewport capture taken 1 s after the action settled. The notice is the red band under the filter chips.
- Overlays (its only run):
  - `/private/tmp/claude-502/s/082333641502/scratchpad/v532/overlays-A1-publish-refused.png`
  - `/private/tmp/claude-502/s/082333641502/scratchpad/v532/overlays-A2-revert-refused.png`: `… since version 9002 (now 2) … Reload`
  - `/private/tmp/claude-502/s/082333641502/scratchpad/v532/overlays-B1-archive-refused.png`
  - `/private/tmp/claude-502/s/082333641502/scratchpad/v532/overlays-B2-revert-refused.png`
  - `/private/tmp/claude-502/s/082333641502/scratchpad/v532/overlays-C1-publish-refused.png`
  - `/private/tmp/claude-502/s/082333641502/scratchpad/v532/overlays-C2-revert-allowed.png`: no notice, row `v2 · Draft`
- Layouts (from **run 3**, restored; see Deviations):
  - `/private/tmp/claude-502/s/082333641502/scratchpad/v532/layouts-A1-publish-refused.png`
  - `/private/tmp/claude-502/s/082333641502/scratchpad/v532/layouts-A2-revert-refused.png`: `Layout 01a28aa8-7a0f-… has changed since
    version 9002 (now 2). … Reload` above the `v1 · Published · draft v2` row
  - `/private/tmp/claude-502/s/082333641502/scratchpad/v532/layouts-B1-archive-refused.png`
  - `/private/tmp/claude-502/s/082333641502/scratchpad/v532/layouts-B2-revert-refused.png`
  - `/private/tmp/claude-502/s/082333641502/scratchpad/v532/layouts-C1-publish-refused.png`
  - `/private/tmp/claude-502/s/082333641502/scratchpad/v532/layouts-C2-revert-allowed.png`
- M1 (Layouts, old chain served):
  - `/private/tmp/claude-502/s/082333641502/scratchpad/v532/layouts-M1-A2-revert-refused.png`: still `… since version 9001 (now 2)
    …` after the revert's `9002` refusal
  - `layouts-M1-A1-publish-refused.png`, `layouts-M1-B1-archive-refused.png`, `layouts-M1-B2-revert-refused.png` and
    `layouts-M1-C1-publish-refused.png`, in the same folder;
  - `/private/tmp/claude-502/s/082333641502/scratchpad/v532/layouts-M1-error-context.md`: the failure snapshot quoted above.

The full logs are beside them: `layouts-run1.log`, `overlays-run1.log`, `layouts-M1.log` and `layouts-run3-restored.log`.

## Deviations

- **Step 6 ran as M1 on the stack, not as a boot of `origin/develop`.** The only production difference on Layouts is the one line
  shown, plus `latestRefusal.ts`, which the old line does not call. Vite served the edit, and the served line is logged. A develop
  boot would have needed a second stack under the lock. Overlays was not run under M1; its red is the RTL ON1-ON5.
- **The Layouts screenshots come from run 3, not run 1.** The M1 run wrote the same file names over run 1's. Its own captures were
  renamed `layouts-M1-*` straight after, and run 3 (restored, the same code as run 1) wrote the Layouts set again. Run 3's notice
  lines match run 1's, version for version.
- **The M1 run exits 1 by design of the script.** Observe-only turns the checks off, but C2 still waits for the notice to clear
  before it reads the badge. Under M1 the notice never clears, so that wait timed out after 15 s. That is the outcome reported.
- **Screenshots of every notice state**, six per page, where the plan names the two from step A. The brief asked for the notice
  states.
- **One chain per page ran A, B and C in sequence**, as the plan's steps do. Refusals do not move a chain's version (each detail
  reads `(now 2)` throughout), so each step starts from the same `{P, D}` chain and the previous step's notice.
- **Request paths carry the gateway's `/api/` prefix.** The plan writes them without it.
- **The chains were not archived afterwards.** `--no-deps` skips the cleanup teardowns, and `PersistentStack=false` discarded the
  containers and their data at the stop.

## Not covered

- **A refused branch** (`Edit (new draft)`) **and a refused Discard draft.** FR-001 names both. Neither was driven on the stack.
  Discard draft is the archive mutation that B1 drove through Archive; branch is `latestRefusal`'s third argument. Both are pinned
  only by the shared function and its RTL tests. On Overlays that is `OverlaysPageRefusals`' any-of-four test. On Layouts it is
  LN6 (branch) and LG3 (archive), added in phase 6, because until then no Layouts test pinned either argument.
- **A non-conflict refusal on the stack** (LN5/ON5: a `403` after a stale `409`, and no Reload). Every refusal here was a `409`, so
  Reload was always offered, rightly. The other branch of FR-003 is pinned by the RTL tests only.
- **The Reload link was not clicked.**
- **A long in-flight window** (LN4/ON4). The notice was seen cleared while each change was in flight, but only for the one to three
  20 ms samples the real request took. No request was held.
- **RTK's `startedTimeStamp` was not read from the store** (spec R1). It is observed through behaviour only: with the real library,
  a later start retired an earlier refusal every time, and the old chain did not.
- **Spec 531's refused path on its own code.** #3471 is not merged here. Step 5 records develop's focus behaviour only.
- **`origin/develop` itself** was not booted. M1 stands in for it on Layouts.
- **Screen-reader announcement** of the changed alert text. No assistive technology was run.
- **Browsers other than Chromium.**
- **A kiosk tab.** The server and the kiosk are unchanged.
- **"Settled" means a 1 s quiet window** in a throwaway script. It is a probe, not a test.
- **Latency.** None was measured or claimed: §IV is not on the SLO path.
