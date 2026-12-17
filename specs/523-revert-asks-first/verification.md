# Verification: Revert asks before it takes a live layout or overlay off the walls (spec 523, #3322)

**Phase 5** (ADR-0037, `.claude/commands/verify.md`), task T010, plan §Phase 5. **PASS.** E1, the amended L3, passes on the
stack. On both pages, in the running console, choosing Revert on a published chain opens the alert dialog
`Revert revision 1 of NAME?` with plan §Copy's wording. It sends nothing while it is open, and nothing on Cancel or on Escape.
After a reload the row still reads `v1 · Published`. Confirming sends exactly one `POST …/revisions/1/revert`, answered `200`,
with no archive request and no other write. After a reload the row reads `v1 · Draft`.

| Step | What | Result |
|---|---|---|
| 1 | E1: `pnpm test:e2e e2e/in-flight-focus.spec.ts -g "Revert"` on the stack | **PASS**: `✓ 1 [chromium] › e2e/in-flight-focus.spec.ts:559:7 › US2 … › Layouts: More actions -> Revert keeps focus on the trigger through the in-flight window (6.0s)`; `4 passed (47.1s)` (L3 plus the three cleanup teardowns) |
| 2.1 | Layouts, choose Revert: dialog, nothing sent | **PASS**: title `Revert revision 1 of v523-layout-85643?`, the kiosk sentence present; **0** writes over 2 s |
| 2.2 | Layouts, Cancel, then Escape | **PASS**: dialog gone, `More actions` focused, **0** writes each; after reload **0** writes and badge `v1 · Published` |
| 2.3 | Layouts, Confirm | **PASS**: **1** write, `POST /api/layout-composition/layouts/01a28488-…/revisions/1/revert` → `200`; **0** archive; after reload badge `v1 · Draft`, still 1 write |
| 2.4 | Overlays, click Revert: dialog, nothing sent | **PASS**: title `Revert revision 1 of v523-overlay-22697?`, the kiosk sentence present; **0** writes over 2 s |
| 2.5 | Overlays, Cancel, then Escape | **PASS**: dialog gone, the Revert button focused, **0** writes each; after reload **0** writes and badge `v1 · Published` |
| 2.6 | Overlays, Confirm | **PASS**: **1** write, `POST /api/overlay-designer/overlays/01a284aa-…/revisions/1/revert` → `200`; **0** archive; after reload badge `v1 · Draft`, still 1 write (second run; see Deviations) |
| 3 | Counts after each step, badge before and after | **PASS**: table below |
| 4 | Two screenshots of the dialog | **PASS**: one per page, paths below |
| 5 | §IV | **N/A**: console only |

All times are UTC. No token, password or secret is reproduced here. The operator signed in through the real Keycloak form with
`e2e/support/sign-in.ts`'s `signInAsOperator`.

**§IV: N/A — console only.** No leg. The change gates a console request behind a dialog. No kiosk, shared render path, service or
message is touched, and no figure is claimed.

---

## How

**Machine.** Darwin arm64, Docker 29.5.2, .NET SDK 10.0.405 (`~/.dotnet`), Aspire 13.6.5, Playwright 1.64.1. The machine was
heavily loaded by other work. The load average was about 30-35 at the boot (15:03Z) and 54 at the stop (15:43Z).

**Code under test.** A throwaway worktree at the branch head, followed by `pnpm install --frozen-lockfile` (10.3 s) and
`dotnet build src/AppHost/SmartSentinelEye.AppHost.csproj` (Debug, `0 Error(s)`, 70 advisory warnings). It was removed afterwards
(`git worktree remove --force`, 15:43:24Z). Its only untracked files were the copies of the scripts below.

```sh
git worktree add .claude/worktrees/3322-verify 2fbca1d5 --detach
```

**Stack.** Booted at 15:02:39Z with
`ASPIRE_DASHBOARD_UNSECURED_ALLOW_ANONYMOUS=true dotnet run --no-build --project src/AppHost/SmartSentinelEye.AppHost.csproj -- PersistentStack=false ScenarioSimulator=false`
from the throwaway worktree, on fresh containers. The Aspire MCP `wait_for_resources` reported keycloak, api-gateway,
camera-catalog, layout-composition, overlay-designer and management-web `Healthy` at 15:03:24Z.

| Ran from | Started | Healthy | PIDs (`dotnet run` / AppHost) | SIGTERM to AppHost | Gone |
|---|---|---|---|---|---|
| `3322-verify` at `2fbca1d5` | 15:02:39Z | 15:03:24Z | 67081 / 67111 | 15:42:42Z (`kill -TERM 67111`) | 15:43:01Z: no `3322-verify` process, no containers |

The stack was not re-booted. All 8 containers listed at 15:03Z were this run's, and they were all still up at 15:41:34Z.

**Lane lock.**
- **Taken at 15:02:21Z, on the second attempt.** At 15:00:21Z it was held by `3314-verify 2026-12-17T14:51:27Z`. I never touched
  that lock: a loop retried `mkdir _lane/stack.lock` every 2 minutes and wrote owner `3322-verify 2026-12-17T15:02:21Z` only after
  its own `mkdir` succeeded.
- **Released at 15:43:08Z**, with the owner still mine.
- The worktree was installed and built **before** the lock was taken. But the lock and the stack were held idle from 15:10:23Z to
  15:41:34Z while this session was paused (see Deviations).

**Scripts.** Throwaway Playwright specs, kept in `/private/tmp/claude-502/s/082333641502/scratchpad/v523/scripts/` and copied into
the throwaway worktree's `e2e/`. Each ran with `--project=chromium --no-deps`. None was committed.
- `zz-verify3322-support.ts` has a `page.on('request')` listener. It records **every** write the console sends through the gateway:
  any method other than GET, HEAD or OPTIONS under `/api/`, not only reverts. It also logs each write's status and its `If-Match`
  header.
  - The listener starts **after** the chain is created and published, so it counts only what Revert sends.
  - "Nothing is sent" means no write of any kind, over a 2 s quiet window after each action.
- `zz-verify3322-flow.ts` is the one step sequence both pages run:
  1. ask: activate Revert, and read the title and text;
  2. Cancel;
  3. Escape;
  4. reload, and read the badge;
  5. Confirm;
  6. reload, and read the badge.

  The badge is the row header's `revisionSummary` text.
- `zz-verify3322-layouts.spec.ts` creates the chain with `createPublishedLayout`. Revert is "More actions" and then the `Revert`
  menu item.
- `zz-verify3322-overlays.spec.ts` creates the chain with `createOverlayDraft` and then the row's Publish. Revert is the row's
  inline button.
- `zz-verify3322-warm.spec.ts` signs in once on the cold console (#3460) before any observed run. It passed on the first try,
  15:03:31Z-15:03:43Z (`1 passed (11.3s)`).

## Step 1: E1 on the stack

```sh
pnpm test:e2e e2e/in-flight-focus.spec.ts -g "Revert"   # 15:03:49Z-15:04:36Z, exit 0
```

Excerpt (the npm banner is omitted):

```
Running 4 tests using 1 worker

  ✓  1 [chromium] › e2e/in-flight-focus.spec.ts:559:7 › US2 — an operator reverting a layout through More actions keeps their place (spec 273 L3) › Layouts: More actions -> Revert keeps focus on the trigger through the in-flight window (6.0s)
[cleanup] archived 0 layout(s); skipped 0
  ✓  2 [cleanup] › e2e/support/archive-e2e-layouts.teardown.ts:51:8 › archive the layouts this run published (2.6s)
[cleanup] archived 0 overlay(s); nothing to do 0; refused 0
  ✓  3 [cleanup] › e2e/support/archive-e2e-overlays.teardown.ts:42:8 › archive the overlays this run published (2.7s)
[cleanup] retired 0 camera(s); skipped 1
[cleanup]   skipped /cameras/01a28487-f7da-7b2f-9e6f-13cc8f0bad64
  ✓  4 [cleanup] › e2e/support/retire-e2e-cameras.teardown.ts:61:8 › retire the cameras this run registered (34.7s)

  4 passed (47.1s)
```

L3 passes as amended:
1. it chooses Revert from More actions;
2. the alert dialog is visible;
3. it confirms;
4. exactly one held `POST …/revert` is counted;
5. the trigger keeps focus and reads `aria-disabled="true"`;
6. re-opening while unavailable sends nothing more, and the final count is still 1.

The three cleanup lines come from the teardown project, which `pnpm test:e2e` schedules with chromium. Their `skipped` camera is
outside this change and was not investigated.

## Step 2: the ad-hoc script on both pages

### Layouts

```sh
pnpm exec playwright test e2e/zz-verify3322-layouts.spec.ts --project=chromium --no-deps   # 15:04:42Z-15:04:57Z, exit 0
```

Excerpt (the whole log after the chain was created; the run summary is omitted):

```
[2026-12-17T15:04:47.329Z] created and published v523-layout-85643
[2026-12-17T15:04:47.335Z] layouts chain v523-layout-85643 = 01a28488-caa6-744e-b001-497c5aaa0c06; row badge before: "v1 · Published"
[2026-12-17T15:04:47.419Z] layouts dialog title: "Revert revision 1 of v523-layout-85643?"
[2026-12-17T15:04:47.421Z] layouts dialog text: Revert revision 1 of v523-layout-85643? This takes the layout out of service until a draft is published. Revision 1 becomes a draft, and the tiles are kept. Kiosks showing this layout will be sent away from it immediately. Cancel Revert
[2026-12-17T15:04:49.504Z] layouts screenshot /private/tmp/claude-502/s/082333641502/scratchpad/v523/layouts-revert-dialog.png
[2026-12-17T15:04:49.504Z] layouts step 1 ask (dialog open, 2000 ms quiet): writes in this step 0 []; cumulative revert POSTs 0, archive POSTs 0, writes 0
[2026-12-17T15:04:49.855Z] layouts after Cancel: dialog count 0; opener focused: true
[2026-12-17T15:04:51.859Z] layouts step 2a cancel: writes in this step 0 []; cumulative revert POSTs 0, archive POSTs 0, writes 0
[2026-12-17T15:04:52.274Z] layouts after Escape: dialog count 0; opener focused: true
[2026-12-17T15:04:54.276Z] layouts step 2b escape: writes in this step 0 []; cumulative revert POSTs 0, archive POSTs 0, writes 0
[2026-12-17T15:04:54.616Z] layouts row badge after Cancel, Escape and reload: "v1 · Published"
[2026-12-17T15:04:54.616Z] layouts step 2c reload: writes in this step 0 []; cumulative revert POSTs 0, archive POSTs 0, writes 0
[2026-12-17T15:04:54.981Z] request POST /api/layout-composition/layouts/01a28488-caa6-744e-b001-497c5aaa0c06/revisions/1/revert if-match="1"
[2026-12-17T15:04:54.987Z] response POST /api/layout-composition/layouts/01a28488-caa6-744e-b001-497c5aaa0c06/revisions/1/revert 200
[2026-12-17T15:04:54.988Z] layouts revert answered 200 /api/layout-composition/layouts/01a28488-caa6-744e-b001-497c5aaa0c06/revisions/1/revert
[2026-12-17T15:04:55.179Z] layouts after Confirm: opener focused: true
[2026-12-17T15:04:57.183Z] layouts step 3 confirm: writes in this step 1 ["POST /api/layout-composition/layouts/01a28488-caa6-744e-b001-497c5aaa0c06/revisions/1/revert"]; cumulative revert POSTs 1, archive POSTs 0, writes 1
[2026-12-17T15:04:57.519Z] layouts row badge after Confirm and reload: "v1 · Draft"
[2026-12-17T15:04:57.519Z] layouts step 3b reload: writes in this step 0 []; cumulative revert POSTs 1, archive POSTs 0, writes 1
  ✓  1 [chromium] › e2e/zz-verify3322-layouts.spec.ts:7:5 › verify 3322 layouts: Revert asks first, Cancel and Escape send nothing, Confirm sends one revert (14.1s)
```

### Overlays

```sh
pnpm exec playwright test e2e/zz-verify3322-overlays.spec.ts --project=chromium --no-deps   # 15:41:53Z-15:42:19Z, exit 0 (second run; see Deviations)
```

Excerpt (the whole log after the chain was created; the run summary is omitted):

```
[2026-12-17T15:42:04.303Z] created and published v523-overlay-22697
[2026-12-17T15:42:04.316Z] overlays chain v523-overlay-22697 = 01a284aa-eac3-72fd-b271-791b16af6186; row badge before: "v1 · Published"
[2026-12-17T15:42:04.375Z] overlays dialog title: "Revert revision 1 of v523-overlay-22697?"
[2026-12-17T15:42:04.379Z] overlays dialog text: Revert revision 1 of v523-overlay-22697? This takes the overlay out of service until a draft is published. Revision 1 becomes a draft, and the label is kept. Kiosks using this overlay will stop showing it. Cancel Revert
[2026-12-17T15:42:06.533Z] overlays screenshot /private/tmp/claude-502/s/082333641502/scratchpad/v523/overlays-revert-dialog.png
[2026-12-17T15:42:06.533Z] overlays step 1 ask (dialog open, 2000 ms quiet): writes in this step 0 []; cumulative revert POSTs 0, archive POSTs 0, writes 0
[2026-12-17T15:42:06.815Z] overlays after Cancel: dialog count 0; opener focused: true
[2026-12-17T15:42:08.823Z] overlays step 2a cancel: writes in this step 0 []; cumulative revert POSTs 0, archive POSTs 0, writes 0
[2026-12-17T15:42:09.274Z] overlays after Escape: dialog count 0; opener focused: true
[2026-12-17T15:42:11.279Z] overlays step 2b escape: writes in this step 0 []; cumulative revert POSTs 0, archive POSTs 0, writes 0
[2026-12-17T15:42:12.419Z] overlays row badge after Cancel, Escape and reload: "v1 · Published"
[2026-12-17T15:42:12.419Z] overlays step 2c reload: writes in this step 0 []; cumulative revert POSTs 0, archive POSTs 0, writes 0
[2026-12-17T15:42:12.806Z] request POST /api/overlay-designer/overlays/01a284aa-eac3-72fd-b271-791b16af6186/revisions/1/revert if-match="1"
[2026-12-17T15:42:12.995Z] response POST /api/overlay-designer/overlays/01a284aa-eac3-72fd-b271-791b16af6186/revisions/1/revert 200
[2026-12-17T15:42:12.996Z] overlays revert answered 200 /api/overlay-designer/overlays/01a284aa-eac3-72fd-b271-791b16af6186/revisions/1/revert
[2026-12-17T15:42:13.045Z] overlays after Confirm: opener count 1; opener focused: false
[2026-12-17T15:42:15.053Z] overlays step 3 confirm: writes in this step 1 ["POST /api/overlay-designer/overlays/01a284aa-eac3-72fd-b271-791b16af6186/revisions/1/revert"]; cumulative revert POSTs 1, archive POSTs 0, writes 1
[2026-12-17T15:42:16.260Z] overlays row badge after Confirm and reload: "v1 · Draft"
[2026-12-17T15:42:16.260Z] overlays step 3b reload: writes in this step 0 []; cumulative revert POSTs 1, archive POSTs 0, writes 1
  ✓  1 [chromium] › e2e/zz-verify3322-overlays.spec.ts:9:5 › verify 3322 overlays: Revert asks first, Cancel and Escape send nothing, Confirm sends one revert (23.1s)
```

## Step 3: counts after each step, and the badge

Each count is cumulative from the moment the chain was published: revert `POST`s / archive `POST`s / every write.

| After | Layouts (`v523-layout-85643`) | Overlays (`v523-overlay-22697`) |
|---|---|---|
| Badge before | `v1 · Published` | `v1 · Published` |
| 1. Revert chosen, dialog open (2 s) | 0 / 0 / 0 | 0 / 0 / 0 |
| 2a. Cancel (2 s) | 0 / 0 / 0, opener focused | 0 / 0 / 0, opener focused |
| 2b. Revert again, Escape (2 s) | 0 / 0 / 0, opener focused | 0 / 0 / 0, opener focused |
| 2c. Reload | 0 / 0 / 0, badge `v1 · Published` | 0 / 0 / 0, badge `v1 · Published` |
| 3. Revert again, Confirm (2 s) | **1** / 0 / **1**: `…/layouts/01a28488-…/revisions/1/revert`, `If-Match: "1"` → `200` | **1** / 0 / **1**: `…/overlays/01a284aa-…/revisions/1/revert`, `If-Match: "1"` → `200` |
| 3b. Reload | 1 / 0 / 1, badge `v1 · Draft` | 1 / 0 / 1, badge `v1 · Draft` |

So, on each page:
- the dialog appears and nothing is sent;
- Cancel and Escape send nothing, and focus returns to the control that opened the dialog (FR-007);
- the confirmed revert names the live revision (1), is sent once, and archives nothing (SC-004).

## Step 4: screenshots

Each is a viewport capture taken while the dialog was open, before any dismiss:
- layouts: `/private/tmp/claude-502/s/082333641502/scratchpad/v523/layouts-revert-dialog.png`;
- overlays: `/private/tmp/claude-502/s/082333641502/scratchpad/v523/overlays-revert-dialog.png`.

Each shows the title, both paragraphs of the body (with the bold `the tiles are kept` or `the label is kept`), and `Cancel` beside a
red `Revert`, over the dimmed list.

## Step 5: §IV

**N/A — console only.** No figure is claimed.

## Deviations

- **The first overlays run stalled in my script, not in the console.** Run 1 ran 15:05:02Z-15:10:23Z, at the default timeout.
  - Its log shows steps 1 to 2c exactly as above: 0 writes at each step, and the badge `v1 · Published` after the reload.
  - Its confirm sent one `POST /api/overlay-designer/overlays/01a28489-133b-73ea-8818-75578765ebc7/revisions/1/revert`, answered
    `200`.
  - Then the script waited for the row's Revert button so that it could read its focus. A `{D}` chain has no Revert button, so
    the locator never resolved, and the run hit the 300 s test timeout before it logged the counts or the final badge.
  - I made that focus probe non-blocking: it checks whether the button still exists first. Then I re-ran the whole overlays script
    from sign-in, on the same stack, with a new chain. The second run is quoted above.
  - Run 1's log is `/private/tmp/claude-502/s/082333641502/scratchpad/v523/overlays-run1-stalled.txt`, and its screenshot is
    `/private/tmp/claude-502/s/082333641502/scratchpad/v523/overlays-revert-dialog-run1.png`.
  - The layouts probe never had this problem: its opener is "More actions", which stays.
- **The lock and the stack were held idle for about 31 minutes**, from 15:10:23Z to 15:41:34Z. This session was paused by a usage
  limit after run 1. When it resumed, the AppHost (67111) and all 8 containers were still up and the lock owner was still mine, so
  there was no re-boot.
- **Escape was driven as its own step (2b)**, beside Cancel. The plan's step 4 names Cancel. The brief asks for Cancel or Escape,
  so both were driven.
- **"Nothing is sent" counts every write**, not only `…/revert` as the plan's step 2 does. Both counts are zero at every dismiss.
- **The chains are `{P}`, revision 1**, as the plan's step 1 asks ("create and publish a fresh chain"). They are not the RTL
  tests' `{P, D}`.
- **Browser request paths carry the gateway's `/api/` prefix.** The plan writes them without it.
- **Names carry a run suffix** (`v523-layout-85643`, `v523-overlay-22697`), so a re-run on the same stack could not collide. They
  do not start with `E2E`, so E1's cleanup teardowns could not touch them.
- **The branch head moved after the run.** Another agent landed `525a9521` (`docs(management-web): the overlays revert comment
  says what an overlay's revert does to the wall`) at 15:43:47Z, after this stack had stopped. `git diff --stat 2fbca1d5 525a9521`
  is one line of `OverlaysPage.tsx`, and that line is the JSX comment above the Revert dialog. So the console behaviour observed
  at `2fbca1d5` is the behaviour at `525a9521`.

## Not covered

- **A kiosk tab.** The plan marks it optional. No kiosk was opened, so the wall's consequence of a Revert was not observed. The
  server's behaviour is unchanged by this slice.
- **The live revision under an open draft (`{P, D}`).** On the stack the live revision was the only revision, so "names the live
  revision, not the draft" is pinned only by LR3/OR3 and the M2 counterfactual.
- **The in-flight guard (FR-006, LG1/OG1).** It was not driven on the stack, apart from L3's re-open while unavailable on layouts.
- **"Clicks outside it"** (the spec's dismiss scenario) was not driven. Only Cancel and Escape were.
- **The chain's version** was not read independently. `If-Match: "1"` was the value the console sent, and the server accepted it
  (`200`).
- **Focus after Confirm is not a claim of this spec**, and it was not asserted. It was logged once per page:
  - layouts: `opener focused: true` (More actions);
  - overlays: `opener count 1; opener focused: false`, 50 ms after the `200` and before the refetch removed the button. Where
    focus was instead was not recorded. In run 1 the button was already gone when the probe ran.

  These are one sample each. L3 covers in-flight focus on the layouts path. The plan relies on O5 (overlay Archive) for the overlay
  inline button. Overlay Revert's in-flight focus was not observed.
- **"Nothing sent" was observed over a fixed 2 s window** in a throwaway script. It is a probe, not a test.
- **Chromium only.**
- **Latency.** None was measured or claimed: §IV N/A, console only.
