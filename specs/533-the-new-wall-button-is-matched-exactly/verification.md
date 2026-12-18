# Verification: spec 533, the New wall button is matched exactly

**Verdict: partial. The fixed locator is observed resolving to one button at all five sites with a colliding wall listed:
the decoy alone at `in-flight-focus.spec.ts:872` and `:929`, the decoy plus US7's own wall at `:30`, `:39` and `:50`. One of
the six tests (US1-17) could not be observed end to end:** the host disk filled up and the Docker engine crashed during the
last run. That gap is closed by CI, not by this note.

§IV: N/A. This is e2e support code; no leg is touched.

## How

- **Stack:** a fresh `PersistentStack=false ScenarioSimulator=false` AppHost, run from a throwaway worktree, with `CI` unset (no
  retries) and every run `--no-deps --workers=1`. It used `~/.dotnet` 10.0.405, because `global.json`'s 10.0.401 is not installed.
- **The decoy:** `Decoy New Wall <stamp>` is seeded by a scratch spec, `zz-seed3482-decoy.spec.ts`, which is copied into the
  throwaway worktree only and never committed (plan §5.2). Walls cannot be deleted, so the decoy goes away with the
  non-persistent stack.
- **Locks:** the lane's stack lock was held for both sessions.
  - Session 1 (red, at `e3a03dee`): 19:38:58Z–19:42:48Z.
  - Session 2 (green, at `3a0432a2`): 19:46:00Z–20:02:42Z.

## Session 1: red, before the fix

**Control B0, all green with no decoy:**

```
✓ console-live-scene-switch.spec.ts:12:5 … (15.7s)
✓ rule-switches-a-wall.spec.ts:54:5 … (US2-2) (12.9s)
✓ [wall] wall-changes-its-scene.spec.ts:68:5 … (US1-3) (8.2s)
✓ [wall] wall-changes-its-scene.spec.ts:118:5 … (US1-17) (40.0s)
✓ in-flight-focus.spec.ts:855:7 › US6 … › Walls: Show keeps focus through the in-flight window
```

**R0, with the decoy seeded. This is the required red: the old locator collides.**

```
locator.click: Error: strict mode violation: getByRole('button', { name: /new wall/i }) resolved to 2 elements:
    1) <button …>New wall</button> aka getByRole('button', { name: 'New wall', exact: true })
    2) <button type="button" class="flex w-full flex-col items-start gap-1 text-left">…</button> aka getByRole('button', { name: 'Decoy New Wall 1797622887463' })
✓  1 [chromium] › e2e/zz-seed3482-decoy.spec.ts:7:5 › R0: a listed decoy collides with /new wall/i and not with the exact name (7.2s)
```

**R1–R6, the six affected tests with the decoy present:**

| # | Test | Result |
|---|---|---|
| R1 | `in-flight-focus.spec.ts:855` US6 | **red**: strict mode violation at `:872` |
| R2 | `in-flight-focus.spec.ts:910` US7 | **red**: strict mode violation at `:929` |
| R3 | `console-live-scene-switch.spec.ts:12` | passed (10.0s). Most likely it won the race of plan §5.4, the click resolving before the decoy's entry rendered; no trace shows it. |
| R4 | `rule-switches-a-wall.spec.ts:54` | passed (9.9s), most likely the same race |
| R5 | `wall-changes-its-scene.spec.ts:68` US1-3 | **red**: strict mode violation in `createWall` at `:50` |
| R6 | `wall-changes-its-scene.spec.ts:118` US1-17 | **red**: strict mode violation in `createWall` at `:50` |

CI recorded R4's failure in its own spec on three of four run attempts: run 50289202985 attempt 1 (#3279; attempt 2 passed),
and run 50324394055 attempts 1 and 2 (#3486). Each shows
`strict mode violation: getByRole('button', { name: /new wall/i }) resolved to 2 elements … aka getByRole('button', { name: 'E2E Focus New Wall' })`
at `rule-switches-a-wall.spec.ts:54`. That is the only red for `:39` observed inside its own spec. `:30` is red only through R0.

## Session 2: green, at the fix

**R0 again.** The decoy is re-seeded, and the old locator still collides; the exact name resolves to one button:

```
strict mode violation: getByRole('button', { name: /new wall/i }) resolved to 2 elements:
    2) … aka getByRole('button', { name: 'Decoy New Wall 1797623302453' })
✓ … R0: a listed decoy collides with /new wall/i and not with the exact name (18.9s)
```

**US6 and US7 run first.** US7's own `E2E Focus New Wall …` is now listed too, which is the order that failed in CI:

```
✓ in-flight-focus.spec.ts:855:7 › US6 … › Walls: Show keeps focus through the in-flight window (8.6s)
✓ in-flight-focus.spec.ts:910:7 › US7 … › New wall: Save survives the in-flight window and implicit resubmission sends nothing more (8.3s)
2 passed (17.5s)
```

**Then the other two files, with both colliding walls listed:**

```
✓ console-live-scene-switch.spec.ts:12:5 … (11.3s)
✓ rule-switches-a-wall.spec.ts:54:5 … (US2-2) (18.2s)
2 passed (30.4s)
```

**`wall-changes-its-scene.spec.ts` was cut short by the machine, not by the locator:**

- **US1-3 (23.1s).** `createWall`, called at `:86`, completed; that includes the fixed click at `:50`. The test then failed at
  `:95` in `signInToKiosk` (`kiosk-session.ts:28`, heading "Pick a layout" not found; the kiosk showed "Could not load layouts").
- **US1-17 (5.2m)** hit `Test timeout of 300000ms exceeded`, waiting for Keycloak's `#username` (`sign-in.ts:15`).
- **The cause.** The data volume had 389 MiB free of 460 GiB. At 19:50:02Z Docker's backend logged
  `recovering from engine crash: write …/Data/log/vm/init.log: no space left on device` and stopped the engine. Postgres then
  terminated its connections (`57P01`), and the stack's resources became unreachable.

## Characterisation

- `playwright test --list` before and after the fix is identical: "Total: 156 tests in 56 files".
- The diff is 5 lines in 4 files, only in the `name:` option: `/new wall/i` becomes `'New wall', exact: true`.
- `lint:e2e`, `typecheck:e2e` and `format:check` are clean. `grep -rn "name: /new wall/i" e2e` finds nothing.

## What this shows

- **Every one of the five fixed lines** resolved to exactly one button with a colliding wall listed: the decoy alone at `:872`
  and `:929`, the decoy plus US7's wall at `:30`, `:39` and `:50`. `wall-changes-its-scene.spec.ts:50`, the helper both US1
  tests share, passed inside US1-3.
- **G3–G4 alone prove nothing for `:30` and `:39`:** the old locator passed those same tests in R3 and R4. What proves those two
  lines is R0's last assertion (the exact name resolves to one button with the decoy entry visible), plus the fact that all
  five lines are the same expression on the same page after the same `openSection(page, 'Walls')`.
- **The old locator collides deterministically** once the list has rendered (R0, both sessions). The specs themselves lose that
  race only sometimes (R3, R4).

## Not covered

- **US1-3 after `createWall`, and all of US1-17, on this stack.** The Docker crash cut them short. They are unchanged code past the
  fixed line. Full end-to-end proof for them is the PR's CI e2e run, where US7 creates the collider in the same shard.
- **CI's shard plan.** CI also runs `workers: 1` (`playwright.config.ts:18`). What differs is which specs share a shard, and so
  which walls are already listed.
- **A persistent developer stack.** Not used on purpose, because the decoy could not be removed from one.
- **The final probe** (both colliding walls listed at the end) was not run, because the stack was down. Both walls were listed
  during G3–G4, which passed beside them.
