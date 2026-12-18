# Implementation Plan 533: The New wall button is matched exactly

**Spec**: [spec.md](./spec.md) | **Tasks**: [tasks.md](./tasks.md) | **Issue**: #3482 | **Lane**: autonomous (ADR-0144)

## 1. Summary

Five e2e sites open the Walls page's create dialog with the substring locator `/new wall/i`. US7 of `in-flight-focus.spec.ts`
leaves a wall named `E2E Focus New Wall <stamp>` on the stack, and walls cannot be removed. From then on, `/new wall/i` matches
two buttons, and Playwright's strict mode fails the click. The fix is the exact name at all five sites:
`{ name: 'New wall', exact: true }`. Nothing changes in apps, services, AppHost, CI, `e2e/support/**` or the config.

## 2. Constitution and ADR check

| Rule | Status |
|---|---|
| §II, §III (value objects, bounded contexts) | Not engaged. No production code. |
| §IV latency budget | **N/A.** Test locators only. |
| §VI Aspire composition root | No resource change. The runs boot the stack exactly as specs 523 and 531 did. |
| §Testing | Behaviour-changing, so **red** (R0-R6, §5). Everything else in the four files is characterisation, shown by B0, by the `--list` identity, and by a diff that touches only the five `name:` options. |
| ADR-0108 | Real sign-in per test is untouched. No `storageState`. |
| ADR-0162 | §3's threshold for `createWall` is met, but the extraction is out of scope (spec §6). The fix edits the two copies in place. |
| ADR-0036 | Five one-token edits. No renames, no helpers. |
| ADR-0109 | Owns the four spec files below and this spec's `verification.md`. Nothing in `apps/**`, `src/AppHost/**`, `.github/**` or `e2e/support/**`. |
| New ADR needed? | **No** (spec header). |

## 3. The change, and the sites checked

### 3.1 The five lines

Each line changes only its `name:` option. The surrounding call, `.click()` and indentation stay the same.

| File | Line | In |
|---|---|---|
| `e2e/in-flight-focus.spec.ts` | 872 | US6, *Walls: Show keeps focus through the in-flight window* |
| `e2e/in-flight-focus.spec.ts` | 929 | US7, *New wall: Save survives the in-flight window …* |
| `e2e/console-live-scene-switch.spec.ts` | 30 | the file's one test |
| `e2e/rule-switches-a-wall.spec.ts` | 39 | `createWall`, called at `:73` (US2-2) |
| `e2e/wall-changes-its-scene.spec.ts` | 50 | `createWall`, called at `:86` (US1-3) and `:136` (US1-17) |

```diff
-  await page.getByRole('button', { name: /new wall/i }).click();
+  await page.getByRole('button', { name: 'New wall', exact: true }).click();
```

So **five sites guard six tests**. The new line is at most 78 characters, inside Prettier's 120.

### 3.2 Other phrase locators, checked and safe

The method had two steps:
1. Every unanchored, case-insensitive `getByRole('button', { name: /…/i })` with a create-style phrase was listed.
2. Every name the suite creates was searched for that phrase, case-insensitively: every template literal carrying `${stamp}` or
   `${Date.now()}`, and every fixed name literal.

`src/**` seeds no entity with such a name. The only hits there are OpenAPI description strings ("Create a new wall …").

| Locator | Page | Sites | Suite name containing the phrase | Verdict |
|---|---|---|---|---|
| `/new wall/i` | Walls | the 5 above | `E2E Focus New Wall ${stamp}` (`in-flight-focus.spec.ts:921`) | **In scope** |
| `/new layout/i` | Layouts | 15, including `support/management-layouts.ts:40` | none. `E2E Focus NewWall Scene …` has no space, and no "layout". | Safe |
| `/new overlay/i` | Overlays | 20, including `support/management-overlays.ts:11` | none | Safe |
| `/new rule/i` | Rules | 7 | none | Safe |
| `/new variable/i` | System variables | 10, including `support/management-variables.ts:17` | none | Safe |
| `/register camera/i` | Cameras | 20 | `E2E Focus Register ${Date.now()}` (`in-flight-focus.spec.ts:57`) is followed by the stamp, never by "camera" | Safe |
| `/create …/i`, `/add …/i` | any | no unanchored one exists. `/^create draft$/i` and `/^(create draft\|creating…)$/i` are anchored, and `'Add'` is already `exact: true` | — | Safe |
| `new RegExp(wallName)` | Walls | `console-live-scene-switch.spec.ts:46` | matches only a wall carrying the same millisecond stamp | Safe |

The `E2E Focus NewWall …` cameras and layouts cannot match `/new wall/i` either: it needs the space.

## 4. Rejected alternatives

| Alternative | Why not |
|---|---|
| `/^new wall$/i` | It would fix the defect equally. `exact: true` is chosen for the reasons in spec [J1]. |
| Scope to the page header (`page.locator('header').getByRole(…)`) | The `<header>` sits inside a `<section>`, so it has no landmark role. It would need a CSS locator, which this suite avoids for controls. |
| Rename the in-flight-focus wall | It hides this collision and leaves the locator open to the next one. The names are legitimate data (brief, spec §6). |
| Extract `createWall` into `e2e/support/management-walls.ts` now | It is a refactor with its own characterisation (ADR-0162 §6). Mixing it with a fix breaks ADR-0036. It deserves its own issue. |
| Make `openSection` wait for the list | It changes a helper used by every spec, to cure a race that the exact locator already makes irrelevant here. |

## 5. Red and green (phases 4a and 5)

### 5.1 How the stack is run

This follows specs 523 and 531 (their `verification.md`, *How*). **The architect boots nothing.** Each session:

1. Uses a throwaway worktree, `git worktree add .claude/worktrees/3482-verify <sha> --detach`, then `pnpm install --frozen-lockfile`
   and `dotnet build src/AppHost/SmartSentinelEye.AppHost.csproj`. Both run **before** the lock is taken.
2. Takes the lane's stack lock: `mkdir _lane/stack.lock` must succeed, and only then is the owner written. A held lock is waited on
   by retrying, and never touched.
3. Boots a fresh stack from the throwaway worktree:
   `ASPIRE_DASHBOARD_UNSECURED_ALLOW_ANONYMOUS=true dotnet run --no-build --project src/AppHost/SmartSentinelEye.AppHost.csproj -- PersistentStack=false ScenarioSimulator=false`.
   It then waits, through the Aspire MCP `wait_for_resources`, for these to be `Healthy`:
   - keycloak and api-gateway;
   - camera-catalog, layout-composition, automation and event-ingestion;
   - management-web and kiosk-web.
4. Copies the scratch script (§5.2) from `/private/tmp/claude-502/s/082333641502/scratchpad/v533/scripts/` into the worktree's
   `e2e/`. It is never committed.
5. Runs every command from the throwaway worktree with `CI` **unset**, so `retries` is 0 (`playwright.config.ts:17`), and with
   `--no-deps --workers=1`. It records each command's UTC start and end, its exit code and its summary lines.
6. Stops only its own AppHost (`kill -TERM <AppHost pid>`), confirms that no container is left, releases the lock after checking that
   the owner is still its own, and removes the worktree with `git worktree remove --force` after `git diff --quiet`.

**The lock is never held across an agent hand-off.** Red (session 1, phase 4a) and green (session 2, phase 5) each boot their own
fresh stack.

**The decoy is removed by the stack itself.** No endpoint deletes or archives a wall (spec §1, claim 6), and no teardown sweeps one.
A `PersistentStack=false` stack's containers and data volumes do not outlive its AppHost (`src/AppHost/StackLanes.cs:22-28`).
**So these runs must never target a persistent developer stack.** There, the decoy would stay for good and break develop's five
sites on that stack. The decoy's layouts and cameras are named `E2E Layout Decoy …` and `E2E Decoy Cam …`, so the existing
layout and camera teardowns would reclaim them if a cleanup project ever ran. With `--no-deps`, none runs.

### 5.2 The seed-and-probe script (R0): `zz-seed3482-decoy.spec.ts`

The file name contains neither `wall-` nor `kiosk-`, so the `chromium` project picks it up (`playwright.config.ts:58`). It mirrors
`createWall` (`rule-switches-a-wall.spec.ts:37-47`) and uses only existing helpers. A wall needs two scenes
(`apps/shared/src/api/walls.schema.ts:11`, `MIN_SCENES = 2`). The script seeds with the exact locator, so the seed does not depend on
the defect it reproduces.

```ts
import { test, expect } from '@playwright/test';
import { signInAsOperator } from './support/sign-in';
import { openSection } from './support/management-navigation';
import { createPublishedLayout } from './support/management-layouts';
import { FIRST_WRITE_TEST_TIMEOUT_MS, FIRST_WRITE_TIMEOUT_MS } from './support/cold-stack';

test('R0: a listed decoy collides with /new wall/i and not with the exact name', async ({ page }) => {
  test.setTimeout(FIRST_WRITE_TEST_TIMEOUT_MS);
  const stamp = Date.now();
  const layoutAName = `E2E Layout Decoy A ${stamp}`;
  const layoutBName = `E2E Layout Decoy B ${stamp}`;
  const decoyName = `Decoy New Wall ${stamp}`;

  await signInAsOperator(page);
  await openSection(page, 'Cameras');
  await createPublishedLayout(page, layoutAName, `E2E Decoy Cam A ${stamp}`);
  await openSection(page, 'Cameras');
  await createPublishedLayout(page, layoutBName, `E2E Decoy Cam B ${stamp}`);

  await openSection(page, 'Walls');
  await page.getByRole('button', { name: 'New wall', exact: true }).click();
  await page.locator('#wall-name').fill(decoyName);
  await page.getByRole('checkbox', { name: layoutAName }).check();
  await page.getByRole('checkbox', { name: layoutBName }).check();
  await page.getByRole('button', { name: /^save$/i }).click();
  await expect(page.getByRole('heading', { name: decoyName })).toBeVisible({ timeout: FIRST_WRITE_TIMEOUT_MS });

  await openSection(page, 'Walls');
  await expect(page.getByRole('button', { name: new RegExp(decoyName) })).toBeVisible();

  const substring = page.getByRole('button', { name: /new wall/i });
  await expect(substring).toHaveCount(2);
  const refusal = await substring.click({ timeout: 2_000 }).then(() => 'clicked', (error: Error) => error.message);
  console.log(refusal);
  expect(refusal).toContain("strict mode violation: getByRole('button', { name: /new wall/i }) resolved to 2 elements");
  await expect(page.getByRole('button', { name: 'New wall', exact: true })).toHaveCount(1);
});
```

**R0 passes on both sides of the fix.** It writes both locators inline, so it proves the page's behaviour, not the specs'. It is the
deterministic half of the red: it waits for the decoy's entry before probing, which the specs do not do (§5.4).

### 5.3 The runs

Each "chromium" or "wall" row below is
`pnpm exec playwright test <files> [-g …] --project=<project> --no-deps --workers=1`.

**Session 1: red (phase 4a).** The worktree is detached at the branch head *before* the fix commit. That head is docs-only above
`afc5707e`, so its `e2e/` is develop's.

| # | Files, grep, project | Expected |
|---|---|---|
| B0a | `e2e/console-live-scene-switch.spec.ts e2e/rule-switches-a-wall.spec.ts`, chromium | 2 passed |
| B0b | `e2e/wall-changes-its-scene.spec.ts`, wall | 2 passed (US1-3, US1-17) |
| B0c | `e2e/in-flight-focus.spec.ts -g "Walls: Show keeps focus"`, chromium | 1 passed (US6) |
| R0 | `e2e/zz-seed3482-decoy.spec.ts`, chromium | 1 passed. The log line carries the strict-mode message. |
| R1-R2 | `e2e/in-flight-focus.spec.ts -g "Walls: Show keeps focus\|New wall: Save survives"`, chromium | 2 failed, at `:872` and `:929` |
| R3-R4 | as B0a | 2 failed, at `console-live-scene-switch.spec.ts:30` and `rule-switches-a-wall.spec.ts:39` |
| R5-R6 | as B0b | 2 failed, at `wall-changes-its-scene.spec.ts:50` |

The expected failure for R1-R6 is
`Error: locator.click: Error: strict mode violation: getByRole('button', { name: /new wall/i }) resolved to 2 elements`, with the
decoy's entry as element 2.

**B0 is the control.** It shows that the stack runs these specs green on develop before the decoy exists, so R's reds are due to the
decoy. **US7 is left out of B0**: a passing US7 leaves `E2E Focus New Wall <stamp>`, which is the defect's own trigger. It would also
change R's count from 2 to 3 elements.

**Session 2: green (phase 5).** The worktree is detached at the fix commit, on a fresh stack.

| # | Files, grep, project | Expected |
|---|---|---|
| R0 | as session 1 | 1 passed. This re-seeds the decoy. |
| G1-G2 | as R1-R2, **run first** | 2 passed. US7 leaves `E2E Focus New Wall <stamp>` on the stack. |
| G3-G4 | as B0a | 2 passed, against the header, the decoy and US7's wall: CI's failing order |
| G5-G6 | as B0b | 2 passed |

**Offline characterisation, needing no stack.** `pnpm exec playwright test --list` runs at the pre-fix head and at the fix commit,
and the outputs are `diff`ed: there must be no difference (FR-005). `git diff <pre-fix>..<fix> --stat` shows 4 files and 5
insertions and 5 deletions. Each `-`/`+` pair differs only in the `name:` option.

### 5.4 [J2] The red races the list

`openSection` waits for the heading, and the list loads after it (spec §1). So, on develop, a spec's click can resolve before the
decoy's entry renders, and that spec then passes. CI lost the race on every recorded attempt, but a local machine may not. Hence:
- **R0 is mandatory.** If it does not show 2 elements, the strict-mode message and 1 exact element, **stop and report.** The premise
  would be wrong.
- **R1-R6 are expected red, and recorded verbatim.** A test among them that passes is recorded as passed, with its duration and this
  reason, and is **not re-run to obtain a red**. The red evidence is R0 plus the tests that did fail. All six share one locator and
  one cause.
- **If none of R1-R6 is red, stop and report.** Do not proceed on R0 alone. The proposed resolution, which the orchestrator decides
  and the lane does not adopt silently, is:
  - R0;
  - plus CI's own record of the specs failing: #3279 run 50289202985 and #3486 run 50324394055, with the log lines quoted from
    `gh run view --log-failed`.

**Green has no race.** The exact locator resolves to one element whether or not the list has rendered.

## 6. Verification (phase 5)

Session 2 is the verification. It writes `specs/533-the-new-wall-button-is-matched-exactly/verification.md` in the shape of spec
531's: machine, code under test, stack table, lane lock, scripts, then each command with its output.

- **What it proves**: with colliding walls listed, a decoy and US7's own, all six tests open the dialog and pass, in CI's failing order.
- **What it does not prove**: that a later CI shard plan will run them green, since order is CI's choice. The PR's own e2e shards are
  necessary, not sufficient.

## 7. Risks

- **[J2]'s race.** It is handled in §5.4, and named so that a green red-run is reported rather than explained away.
- **Copy drift.** If the header button's copy changes, all five sites fail at the click. That is intended (spec, last bad-request
  scenario). No unit test pins the copy today.
