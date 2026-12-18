# Implementation Plan 530: The wall's dev server keeps its own Vite cache

**Spec**: [spec.md](./spec.md) | **Tasks**: [tasks.md](./tasks.md) | **Issue**: #3483 | **Lane**: autonomous (ADR-0144)

## 1. Summary

`kiosk-web` and `kiosk-wall` are two Vite dev servers started from `apps/kiosk-web`. Both use the default `node_modules/.vite`, so
they race on renaming `deps_temp_*` to `deps`. The fix is one property in `apps/kiosk-web/vite.config.ts`: `cacheDir` is
`node_modules/.vite-wall` when the instance serves the wall's base as a dev server, and undefined (Vite's default) otherwise. No
AppHost, shared, CI or e2e change.

## 2. Constitution and ADR check

| Rule | Status |
|---|---|
| §II, §III (value objects, bounded contexts) | Not engaged. No backend, no contract. |
| §IV latency budget | **N/A.** Dev-server cache only. `vite build` is unchanged. |
| §VI Aspire composition root | No new resource and no AppHost change. The config derives its cache from the mode the AppHost already injects (`WebApplications.cs:225`). |
| §VII observability | No new log, metric or span. |
| §Testing | Behaviour-changing, so **red** (R1, R2). Characterisation C1-C9 is written first and observed green on `develop`, because `base` and the port have no config-level test today. C10 already exists. |
| ADR-0074, ADR-0181 (carrying ADR-0134) | kiosk-web stays one bundle that runs twice. This removes the second per-directory resource that the two instances shared. The first was the port, ADR-0134 defect 1. |
| ADR-0036 | One local and one property, in one file. |
| ADR-0109 | Owns `apps/kiosk-web/vite.config.ts` and one new test file. Nothing in `apps/shared/**` or `src/AppHost/**`. |
| New ADR needed? | **No** (spec header). |

## 3. The change: `apps/kiosk-web/vite.config.ts`

The arrow body becomes a block. The `base` expression moves into a local, byte for byte, so `loadEnv` still runs only outside Vitest,
exactly as today. `command` joins `mode` in the parameter destructuring.

```ts
export default defineConfig(({ mode, command }) => {
  // Vitest keeps `/`: tests build absolute URLs against the jsdom origin. Host env wins over .env files.
  const base = process.env['VITEST']
    ? '/'
    : kioskBase(process.env['VITE_KIOSK_MODE'] ?? loadEnv(mode, process.cwd(), 'VITE_')['VITE_KIOSK_MODE']);

  return {
    base,
    // The ordinary kiosk and the wall run from this directory at once, and one shared dependency cache races on its rename.
    cacheDir: command === 'serve' && base === kioskBase('wall') ? 'node_modules/.vite-wall' : undefined,
    plugins: [/* unchanged */],
    server: {/* unchanged */},
    test: {/* unchanged */},
  };
});
```

Why each part is shaped this way:
- **`base === kioskBase('wall')`**, not a second mode comparison. `kioskBase` stays the one rule for what counts as the wall
  (case-insensitive), and the literal `/wall/` is not repeated. Keying on the resolved `base` also makes Vitest's case fall out with no
  extra guard: under `VITEST` the base is `/`.
- **`command === 'serve'`** keeps `vite build` unchanged (FR-003). `vite preview` is also `serve` (spec, edge cases).
- **`undefined` rather than `'node_modules/.vite'`** leaves the ordinary kiosk on whatever Vite's default resolves to, which includes
  Vitest's own `<cacheDir>/vitest`. The same file already uses this idiom for `server.proxy`.
- **The comment** is the short why that CLAUDE.md allows. It names no spec, task or issue.

`kioskBase.ts` is not edited.

## 4. Rejected alternatives

| Alternative | Why not |
|---|---|
| Key on `PORT` (`node_modules/.vite-${port}`) | It moves the ordinary kiosk off its default and leaves one orphan cache per port ever used. The AppHost tells the instances apart by mode, and `base` already keys on mode. |
| Set the directory from the AppHost (a `VITE_CACHE_DIR` per resource) | It touches `src/AppHost` and splits one fix across two layers. A wall started by hand (`VITE_KIOSK_MODE=wall pnpm dev`) would still share. |
| A directory outside `node_modules` (`.vite-wall` at the app root) | Vite's watcher ignores `node_modules` and its *own* `cacheDir` only, so the ordinary kiosk would watch the wall's cache. Git, ESLint and the test-collection guard would also see it. |
| Serialise the start (`kioskWall.WaitFor(kioskWeb)`) | It is an AppHost change and slows the stack. It also misses the race: the optimiser re-runs when a request discovers a new dependency, long after start. |
| Hold #3402 on Vite 8.3.6 | It hides the race and does not remove it. |

## 5. Tests

### 5.1 How a test observes `cacheDir` without booting Vite

`vite.config.ts`'s default export is the function given to `defineConfig`, which returns its argument. The test imports it and calls
it with `{ command, mode }`. It reads `cacheDir`, `base` and `server` off the returned object. No server is created, and nothing is
optimised or listened on.

The config reads `VITEST`, `VITE_KIOSK_MODE` and `PORT` **when called**, not when imported. So each case stubs the environment and
then calls the function. There is no `vi.resetModules()` and no re-import: those exist in `authBase.test.ts` and `wallMode.test.ts`
because `auth.ts` reads its mode at import.

**Existing tests mirrored.** No kiosk test loads `vite.config.ts` today. The nearest are:
- `src/app/kioskBase.test.ts`: the `it.each` table over modes, and its mode sets;
- `src/app/authBase.test.ts` and `wallMode.test.ts`: `vi.stubEnv` with `vi.unstubAllEnvs()` in `afterEach`;
- `src/styles/fonts.build.test.ts`: `// @vitest-environment node`, `mkdtempSync` and `tmpdir()` for scratch files.

### 5.2 Harness: `apps/kiosk-web/src/app/viteConfig.test.ts`

- **First line**: `// @vitest-environment node`. The config is Node code.
- **Import**: `import viteConfig from '../../vite.config';`, with no extension. `eslint src` forbids a relative import with an extension
  (`eslint.frontend-imports.mjs:9-13`). `tsconfig.json` already includes `vite.config.ts`.
- **A helper** `resolve({ command = 'serve', mode = 'development', env = {} })` stubs, before each call:
  - `VITEST`;
  - `VITE_KIOSK_MODE`;
  - `PORT`.

  It sets each to its value from `env`, or **unsets it**. Every non-Vitest case must unset `VITEST`, because the test itself runs
  under Vitest.
- **Unset means deleted, not `''`.** `''` is not nullish, so `?? loadEnv(...)` would never read the `.env` file, and R2, C4 and C5
  would test the wrong branch. That is unlike `wallMode.test.ts`, where `''` and absent behave the same. Use
  `vi.stubEnv(name, undefined)`. T002 confirms that Vitest 5.1.0 deletes the variable. If it does not, delete it and restore it in
  `afterEach`.
- **A hermetic env directory.** Every case runs with `vi.spyOn(process, 'cwd')` returning a temp directory, so a developer's local
  `apps/kiosk-web/.env*` cannot leak in.
  - Most cases get an empty directory.
  - R2, C4 and C5 get one holding `.env.wall` with `VITE_KIOSK_MODE=wall`.

  The directories come from `mkdtempSync(path.join(tmpdir(), 'sse-kiosk-env-'))`, and are removed in `afterAll`.
  `vi.restoreAllMocks()` and `vi.unstubAllEnvs()` run in `afterEach`.
- **Names**: sentence style (ADR-0053), as in `kioskBase.test.ts`.

### 5.3 The tests

`'.vite-wall'` below abbreviates `'node_modules/.vite-wall'`.

| # | Test | Case | Asserts | On `develop` |
|---|---|---|---|---|
| **R1** | Gives a wall dev server its own dependency cache for mode %s | `serve`, env mode `wall` / `WALL` / `Wall` (`it.each`) | `cacheDir` is `'.vite-wall'` | **Red**: `expected undefined to be 'node_modules/.vite-wall'` |
| **R2** | Gives the wall its own dependency cache when the mode comes from a .env file | `serve`, mode `wall`, env mode unset, `.env.wall` | `cacheDir` is `'.vite-wall'` | **Red**: the same |
| C1 | Serves from / under Vitest whatever the mode flag says | `VITEST=true`, mode `test`, env mode `wall` | `base` is `'/'` | Green |
| C2 | Serves the wall from /wall/ for mode %s | `serve`, env mode `wall` / `WALL` / `Wall` | `base` is `'/wall/'` | Green |
| C3 | Serves the ordinary kiosk from /kiosk/ for mode %s | `serve`, env mode unset / `''` / `kiosk` / `operator` / `Wall-ish` | `base` is `'/kiosk/'` | Green |
| C4 | Takes the wall's base from a .env file when the environment names no mode | as R2 | `base` is `'/wall/'` | Green |
| C5 | Lets the host environment win over a .env file | `serve`, mode `wall`, env mode `kiosk`, `.env.wall` | `base` is `'/kiosk/'`; `cacheDir` is undefined | Green |
| C6 | Leaves a wall build on Vite's default cache | `build`, env mode `wall` | `base` is `'/wall/'`; `cacheDir` is undefined | Green |
| C7 | Leaves Vitest on Vite's default cache in wall mode | as C1 | `cacheDir` is undefined | Green |
| C8 | Leaves the ordinary kiosk on Vite's default cache for mode %s | as C3 | `cacheDir` is undefined | Green |
| C9 | Listens on the injected port, strictly, defaulting to 5174 | `serve`, `PORT` unset, then `PORT=5199` | `server.port` is 5174, then 5199; `server.strictPort` is `true` | Green |
| C10 | *(existing)* `src/app/kioskBase.test.ts`, 7 cases | — | unchanged | Green, **not modified** |

**C5-C8 pin the edge of the new behaviour.** They are green on `develop` because `develop` sets no `cacheDir` at all, so they cannot be
red first. They are declared characterisation: the fix must not move them. In particular, "no other mode moves off the default" (C8)
is not a red test, and a test-writer who sees it green has not failed phase 4a.

### 5.4 Counterfactuals (after green, for the PR)

Each is applied alone, run, quoted, and reverted:
- **K1**: key on `process.env['VITE_KIOSK_MODE'] === 'wall'` instead of `base`. The `WALL` and `Wall` cases of R1 go red, and so do
  R2 and C7.
- **K2**: drop `command === 'serve' &&`. C6 goes red.
- **K3**: pass `'development'` to `loadEnv` instead of `mode`. R2 and C4 go red. This is why the fixture is `.env.wall` read in mode
  `wall`, and not a plain `.env`.

**C5 has no counterfactual, and that is expected.** `loadEnv` itself lets a `VITE_*` variable in `process.env` override the files.
So the host-wins rule holds even if the `??` order were swapped, and C5 pins an outcome that two mechanisms guarantee.

## 6. Verification (phase 5)

**No Aspire stack is needed, and none may be booted.** From `apps/kiosk-web`, on the fix branch, with dependencies installed:

1. `rm -rf node_modules/.vite node_modules/.vite-wall`. The caches start cold, so both instances optimise at the same moment.
2. Start both at once with the script the AppHost runs, writing logs to the session scratchpad:
   - `PORT=5199 pnpm run dev`;
   - `PORT=5198 VITE_KIOSK_MODE=wall pnpm run dev`.
3. Poll each port until it answers, with a 60 s deadline. The deadline is a failure bound, not a wait (constitution §Testing).
4. Request each instance's base and entry module. Expect `200` four times:
   - `curl -s -o /dev/null -w '%{http_code}' http://localhost:5199/kiosk/`;
   - `curl -s -o /dev/null -w '%{http_code}' http://localhost:5199/kiosk/src/main.tsx`;
   - the same two on `:5198`, under `/wall/`.

   The entry request forces dependency optimisation if the start did not.
5. Poll until both `node_modules/.vite/deps/_metadata.json` and `node_modules/.vite-wall/deps/_metadata.json` exist, with a 60 s
   deadline. List both directories.
6. Both processes are still alive, and neither log contains `ENOTEMPTY`.
7. Stop only the two processes started in step 2, and confirm nothing is left listening on 5198 or 5199.

Record each command and its output in `verification.md`. **What this proves**: the two instances no longer share a directory. **What it
does not prove**: develop's Vite 8.3.6 never lost this race, so it cannot show 8.4.3 surviving. That is T007, after merge.

## 7. Risks

- **8.4.3 might fail for another reason as well.** If #3402 stays red with this merged, the fix is still correct: two concurrent dev
  servers must not share a cache. The next step is #3481's output capture, recorded on #3402.
- **The semantics of `vi.stubEnv(name, undefined)`** are a harness detail with a stated fallback (§5.2). T002 confirms them.
