# Spec 530: The wall's dev server keeps its own Vite cache

**Feature Branch**: `fix/3483-kiosk-vite-cachedir` (cut from `origin/develop` at `773982fb`)

**Created**: 2026-12-18

**Status**: Ready for plan. No `[NEEDS CLARIFICATION]` markers remain. Assumptions are marked **[ASSUMPTION]**.

**Issue**: [#3483](https://github.com/smartsolutionslab/smart-sentinel-eye/issues/3483), *kiosk: kiosk-web and kiosk-wall share one
Vite cacheDir, and with Vite 8.4.3 the race kills one of them at start*. **Lane**: autonomous (ADR-0144).

**Governing decisions**:
- ADR-0074: kiosk-web is the wall app, one of two frontend apps.
- ADR-0181, carrying ADR-0134 forward: a wall display is a second instance of kiosk-web, differing only in configuration. ADR-0134
  §"Three defects only running it found", defect 1, is this defect's sibling: the port was per-directory, not per-instance.
- Constitution §VI: the AppHost is the composition root. It already injects `VITE_KIOSK_MODE=wall` on the wall instance, and nothing
  in the AppHost changes.
- ADR-0036: the smallest change. ADR-0109: the files this owns. ADR-0139 and ADR-0144: red first.

**New ADR needed**: **no.** This is one build-tool value inside one app's dev-server config, derived from a flag the composition
already sets. Spec 052 fixed the port, a defect of the same class in the same file, without an ADR.

**Latency budget (constitution §IV): N/A for all six legs.** A Vite dev server's dependency cache is not on the event-to-overlay
path. No production artefact changes: `vite build` keeps its behaviour (FR-003).

---

## 1. The issue's claims, checked (`develop` at `773982fb`, by reading)

| # | Claim in #3483 | Verdict | Evidence |
|---|---|---|---|
| 1 | The AppHost starts two Vite dev servers from `apps/kiosk-web` | **True** | `src/AppHost/WebApplications.cs:184` (`kiosk-web`, port 5174) and `:215` (`kiosk-wall`, port 5175). Both run the `dev` script, which is `vite` (`apps/kiosk-web/package.json:7`). |
| 2 | Only the wall instance sets `VITE_KIOSK_MODE` | **True** | `WebApplications.cs:225`. `AddKioskWeb` (`:178-197`) sets no mode. |
| 3 | Both use Vite's default `cacheDir` | **True** | `apps/kiosk-web/vite.config.ts:31-69` sets no `cacheDir`, so both resolve to `apps/kiosk-web/node_modules/.vite`. |
| 4 | `base` already reads the mode as `process.env['VITE_KIOSK_MODE'] ?? loadEnv(...)` | **True** | `vite.config.ts:33-35`. Under `VITEST` it is `/`. Otherwise it is `kioskBase(mode)` (`src/app/kioskBase.ts:1-3`), which is case-insensitive. |
| 5 | No other app runs twice from one directory | **True** | The other three `AddJavaScriptApp` calls name three different directories (`WebApplications.cs:61`, `:151`, `:167`). |
| 6 | Develop is on Vite 8.3.6, and #3402 bumps it to 8.4.3 | **True** | Every app's `package.json` pins `"vite": "8.3.6"`. #3402 is open against `develop`. |
| 7 | With 8.4.3 the rename race kills one instance, alternating | **Reported, not re-observed here** | The issue's three CI runs and one local `ENOTEMPTY` line. CI keeps no output from the dying instance (#3481), so the crash line itself is not on record. |

**Verdict.** The shared cache is certain by reading. The causal link to the 8.4.3 failures rests on the alternating victim and the
one `ENOTEMPTY` line. A green #3402 run after this merges is the proof (T007), and it is recorded as a follow-up, not as a gate here.

## 2. The decision

`apps/kiosk-web/vite.config.ts` sets `cacheDir` from the base the instance serves:

- **An instance that serves `/wall/`, as a dev server, uses `node_modules/.vite-wall`.**
- **Every other instance keeps Vite's default**, by leaving `cacheDir` undefined. That means every other mode, a Vitest run (base
  `/`), and `vite build`.

The mode is read exactly as `base` reads it today: the host environment first, then `.env` files through `loadEnv`. Whether a mode
counts as the wall is decided by `kioskBase` alone, so the wall's base and its cache can never disagree. For example, `WALL` gets both.

## 3. User stories

### US1 (P1): The ordinary kiosk and the wall can start together without one killing the other

As a **developer running the stack**, or the **CI e2e job**: the AppHost starts `kiosk-web` and `kiosk-wall` from one directory at
the same moment. Each needs its own dependency cache, so neither dev server can fail on the other's rename, whichever Vite version
is installed.

**Why P1:** it is the whole defect. It is also the only thing holding #3402.

**Independent test (phase 5, plan §6):** with no Aspire stack, start two Vite dev servers from `apps/kiosk-web` at once with cold
caches: `PORT=5199`, and `PORT=5198 VITE_KIOSK_MODE=wall`. Each answers its base with 200. Each writes its own
`deps/_metadata.json`, one under `node_modules/.vite` and one under `node_modules/.vite-wall`. Both processes are still alive after
the optimisation.

```gherkin
Feature: Each kiosk dev-server instance has its own dependency cache

  Scenario: Happy path. The wall, configured from the host environment
    Given VITE_KIOSK_MODE is "wall" in the environment
    When the Vite dev server's config is resolved
    Then cacheDir is "node_modules/.vite-wall"
    And base is "/wall/", unchanged

  Scenario: Happy path. The wall, configured from a .env file
    Given VITE_KIOSK_MODE is not set in the environment
    And the env directory holds ".env.wall" with VITE_KIOSK_MODE=wall
    When the Vite dev server's config is resolved in mode "wall"
    Then cacheDir is "node_modules/.vite-wall"

  Scenario: Conflict. Both instances start from one directory at once
    Given cold caches in apps/kiosk-web
    When an ordinary kiosk dev server and a wall dev server start together
    Then each writes its optimised dependencies to its own directory
    And both are still serving once the optimisation is done

  Scenario: Bad request analogue. A mode kioskBase does not call the wall
    Given VITE_KIOSK_MODE is "", "kiosk", "operator" or "Wall-ish", or is not set
    When the Vite dev server's config is resolved
    Then cacheDir is undefined, so Vite's default node_modules/.vite applies
    And no third cache directory appears

  Scenario: Unchanged. The host environment wins over a .env file
    Given VITE_KIOSK_MODE is "kiosk" in the environment
    And ".env.wall" says VITE_KIOSK_MODE=wall
    When the config is resolved in mode "wall"
    Then base is "/kiosk/" and cacheDir is undefined

  Scenario: Unchanged. Vitest and vite build
    Given VITE_KIOSK_MODE is "wall"
    When the config is resolved under Vitest, or for "vite build"
    Then cacheDir is undefined
```

**Auth: N/A.** This is a dev-server cache path. No endpoint, scope, client or sign-in path changes. The wall's choice of the
`kiosk-wall` client is made in `src/app/auth.ts:28`, which is untouched.

### Edge cases

- **Two instances of the same mode** would still share. The AppHost runs exactly one per mode, so this is accepted.
- **`vite preview` in wall mode** gets the wall directory too, because its command is `serve`. Preview runs no dependency optimiser,
  so nothing is written there. Accepted rather than adding a guard nobody needs (ADR-0036).
- **The first wall start after the merge** optimises once into a fresh `.vite-wall`. That is a one-off cost of a few seconds.
- **The location is deliberate.** Under `node_modules`, the directory is gitignored (`.gitignore:19`), skipped by
  `scripts/test-collection.test.mjs`, and ignored by the *other* instance's file watcher. Vite ignores `node_modules` plus only its
  own `cacheDir`, so a directory at the app root would be watched by the ordinary kiosk.

## 4. Functional requirements

- **FR-001** When the config is resolved for `serve` and the resolved base is `/wall/`, `cacheDir` MUST be `node_modules/.vite-wall`.
- **FR-002** The mode MUST be resolved as `base` resolves it: `process.env['VITE_KIOSK_MODE']` first, then
  `loadEnv(mode, process.cwd(), 'VITE_')`. The wall test MUST be `kioskBase`'s own.
- **FR-003** For every other case, `cacheDir` MUST be undefined: any other mode, `VITEST` set, or `command === 'build'`.
- **FR-004** `base`, `server.port`, `server.strictPort`, `server.proxy`, `plugins` and `test` MUST resolve exactly as today.
  The characterisation tests in plan §5 pin `base`, `server.port` and `server.strictPort`, observed green before the change.
  `server.proxy`, `plugins` and `test` are not pinned by a test; they are unchanged by construction, which
  `git diff -w origin/develop -- apps/kiosk-web/vite.config.ts` shows.
- **FR-005** Only `apps/kiosk-web/vite.config.ts` and one new test file change. No `apps/shared/**`, no `src/AppHost/**`, no CI
  workflow and no e2e spec.
- **FR-006** The red tests MUST be observed failing on unchanged code, on their assertions, and their output quoted in the PR
  (ADR-0139).

## 5. Success criteria

- **SC-001** In `apps/kiosk-web/src/app/viteConfig.test.ts`, R1 and R2 are red before the fix and green after. Every C test is green
  both times. `kioskBase.test.ts` and the rest of the kiosk-web suite pass unmodified.
- **SC-002** Phase 5 observes two cache directories, two 200s and two live processes (US1's independent test).
- **SC-003** *(Post-merge, not a gate.)* #3402 re-run on a `develop` that contains this fix. Its e2e `verdict` is green, and the
  result is recorded on #3402 and #3483.

## 6. Out of scope

- Keeping output from a dying stack resource in CI: #3481.
- The Vite 8.4.3 bump itself: #3402.
- The other three frontend apps, which each run once from their own directory.

## 7. Locked choices

TypeScript, Vite 8.3.6 and Vitest 5.1.0 as pinned. The test mirrors `src/app/kioskBase.test.ts` (an `it.each` table over modes) and
`src/app/authBase.test.ts` (`vi.stubEnv`, with `vi.unstubAllEnvs()` in `afterEach`). It runs under `// @vitest-environment node`, as
`src/styles/fonts.build.test.ts` does. It boots no Vite server and no Aspire stack.

## 8. Assumptions

- **[ASSUMPTION]** #3483 is on Project #13, because the lane took it from there. This session's `gh` token lacks `read:project`
  (`gh project item-list 13` refuses), so the phase-3 board gate was **not re-verified** here. The orchestrator holds it.
- **[ASSUMPTION]** Vitest resolves this config with `VITEST` set, which makes `base` `/` (`vite.config.ts:33`). FR-003's Vitest case
  rests on that, as `base` already does.
