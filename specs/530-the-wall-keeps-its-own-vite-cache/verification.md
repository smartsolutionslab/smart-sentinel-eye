# Verification: The wall's dev server keeps its own Vite cache (spec 530, #3483)

**Phase 5** (ADR-0037, `.claude/commands/verify.md`), task T006, plan §6. **PASS.** Two kiosk-web dev servers ran from
`apps/kiosk-web`, both started with `npm run dev` as the AppHost runs them, from cold caches. A was the ordinary kiosk on 5199 and B
the wall on 5198. Both were started at once and hit at once. On the branch they used **two** dependency caches: A served its
optimised modules from `/kiosk/node_modules/.vite/deps/` and B from `/wall/node_modules/.vite-wall/deps/`. Both directories ended up
with `deps/_metadata.json`, both processes stayed alive, and every request answered `200`. That held once on macOS and in five of
five rounds on Linux. The control on `origin/develop` showed the shared cache the fix removes: B served from
`/wall/node_modules/.vite/deps/`, and `.vite-wall` never existed.

| Step | Result | Decisive observation |
|---|---|---|
| 1. macOS, cold, concurrent | **PASS** | Four `200`s. A imports `4 /kiosk/node_modules/.vite/deps/` and B imports `4 /wall/node_modules/.vite-wall/deps/`. Both caches hold `deps/_metadata.json` (38 entries each). `ENOTEMPTY` 0 / 0. Both alive. Ports 5199 and 5198 refused and `lsof` LISTEN 0 after the stop. |
| 2. Linux (`node:22-bookworm`), five rounds | **PASS** | 20 of 20 `200`s, plus 10 of 10 `200`s for one optimised module per instance. In every round: `.vite` and `.vite-wall` both hold `deps/_metadata.json`, B imports from `.vite-wall/deps/`, `ENOTEMPTY` 0 / 0, and both processes are alive. Container removed. |
| 3. Control on `origin/develop`, five rounds | **As expected** | 20 of 20 `200`s. In every round only `.vite` exists (`node_modules/.vite-wall: absent`), and B imports `4 /wall/node_modules/.vite/deps/`: one directory for both instances. `ENOTEMPTY` 0 / 0. |
| 4. What this cannot prove | **Stated** | The CI crash (exit 1) needs Vite 8.4.3 from #3402. Branch and develop both run Vite 8.3.6, which did not lose the race here either (step 3). That is T007, after merge. |

All times are UTC, 2026-12-18. No token, password or secret is involved. The four `VITE_*` URLs are dummies that point at unused
ports. No Aspire stack was booted and the stack lock was not taken (plan §6, tasks.md "Forbidden").

**§IV: not on the SLO path.** The change is the dev server's dependency-optimiser cache directory. `vite build` is unchanged
(`command === 'serve'` guard, pinned by C6), and nothing on the event-to-overlay path is touched. No figure is claimed.

---

## Code

- **Branch**: `fix/3483-kiosk-vite-cachedir` at `fa23e496`, worktree `.claude/worktrees/3483`, clean tree. Its `vite.config.ts`
  has 1 `cacheDir` line.
- **Develop**: `origin/develop` at `773982fb`, which is the branch's merge-base. Its `vite.config.ts` has 0 `cacheDir` lines.
- **macOS**: Darwin 27.2.0 arm64, Node v26.13.1, npm 11.20.0, pnpm 10.30.3 and `vite/8.3.6 darwin-arm64`, using the worktree's
  existing install. The load average was 14.87 at the start.
- **Linux**: `node:22-bookworm` (image `62dd41a86c07`), aarch64, Node v22.24.0, npm 10.9.9, corepack 0.37.0, pnpm 10.30.3 and
  `vite/8.3.6 linux-arm64`, under Docker 29.5.2.

## Harness

One script, `rounds.sh APP_DIR OUT_DIR ROUNDS EXPECT_WALL_CACHE`, drove both platforms. It was kept in
`/private/tmp/claude-502/s/082333641502/scratchpad/v530/scripts/` and not committed. Each round:

1. `rm -rf node_modules/.vite node_modules/.vite-wall`, then checks that nothing answers on 5199 or 5198.
2. Starts both instances in the background, back to back. Both use the same four dummy URLs:
   ```sh
   COMMON="VITE_API_GATEWAY_URL=http://localhost:59901 VITE_KEYCLOAK_URL=http://localhost:59902 VITE_LAYOUT_HUB_ORIGIN=http://localhost:59903 VITE_LAYOUT_HUB_URL=http://localhost:59903/hubs/layouts"
   env -u VITE_KIOSK_MODE $COMMON PORT=5199 npm run dev > a.log 2>&1 &                        # A
   env -u VITE_KIOSK_MODE $COMMON PORT=5198 VITE_KIOSK_MODE=wall npm run dev > b.log 2>&1 &   # B
   ```
3. Waits, with a 60 s deadline each, until both logs print Vite's `ready in` line. The deadline is a failure bound. The script
   watches the log rather than polling the port, so the burst in step 4 is each server's first request.
4. Sends all four requests concurrently, each with
   `curl -s -o <body> --max-time 90 -w '%{http_code} %{time_total}s <url>\n'`:
   - A: `/kiosk/` and `/kiosk/src/main.tsx`;
   - B: `/wall/` and `/wall/src/main.tsx`.
5. Counts the optimised-dependency import prefixes in each served `main.tsx`, and fetches the first such module from both instances
   concurrently.
6. Polls, with a 60 s deadline, until `.vite/deps/_metadata.json` exists, `.vite-wall/deps/_metadata.json` also exists when expected,
   and neither directory holds a `deps_temp_*`. That last condition means no optimiser run is mid-flight. It then lists
   `node_modules/.vite*`.
7. Checks both processes with `kill -0`, and greps both logs for `ENOTEMPTY`, `error while updating dependencies` and `error`
   (all case-insensitive except the first).
8. Walks each started PID's tree with `pgrep -P` and SIGTERMs exactly those PIDs. It confirms each PID is gone, then that 5199 and
   5198 refuse connections (curl exit 7). It also checks `lsof` on macOS, and `/proc/net/tcp*` LISTEN entries on Linux, which has no
   `lsof` or `ss`.

## Step 1: macOS, one round (PASS)

```sh
cd .claude/worktrees/3483   # fa23e496, clean
bash $S/scripts/rounds.sh $PWD/apps/kiosk-web $S/mac 1 1   # S=/private/tmp/claude-502/s/082333641502/scratchpad/v530
```

Verbatim (the two logs' npm banners are omitted; each log is the banner, `VITE v8.3.6 ready in 232 ms`, `Local:` and `Network:`):

```
[14:34:43Z] round 1: caches removed; node_modules/.vite* now: node_modules/.vite-temp
[14:34:43Z] round 1: started A pid 22607 (PORT=5199, VITE_KIOSK_MODE unset) and B pid 22608 (PORT=5198, VITE_KIOSK_MODE=wall)
[14:34:44Z] round 1: A VITE v8.3.6  ready in 232 ms | ➜  Local:   http://localhost:5199/kiosk/
[14:34:44Z] round 1: B VITE v8.3.6  ready in 232 ms | ➜  Local:   http://localhost:5198/wall/
[14:34:44Z] round 1: concurrent requests (http_code time url):
200 0.015836s http://localhost:5199/kiosk/
200 0.023091s http://localhost:5199/kiosk/src/main.tsx
200 0.016132s http://localhost:5198/wall/
200 0.022829s http://localhost:5198/wall/src/main.tsx
[14:34:44Z] round 1: optimised-dependency imports in each served main.tsx (count path-prefix):
  A:  4 /kiosk/node_modules/.vite/deps/;
  B:  4 /wall/node_modules/.vite-wall/deps/;
[14:34:44Z] round 1: one optimised module from each, concurrently:
200 0.146354s http://localhost:5199/kiosk/node_modules/.vite/deps/react.js?v=eca5d72d
200 0.161430s http://localhost:5198/wall/node_modules/.vite-wall/deps/react.js?v=eca5d72d
[14:34:44Z] round 1: caches settled (_metadata.json present, no deps_temp_*)
[14:34:44Z] round 1: ls -d node_modules/.vite*: node_modules/.vite node_modules/.vite-temp node_modules/.vite-wall
  node_modules/.vite: deps | deps/_metadata.json present | deps entries 38
  node_modules/.vite-wall: deps | deps/_metadata.json present | deps entries 38
[14:34:44Z] round 1: A alive, B alive
[14:34:44Z] round 1: grep -c ENOTEMPTY: A 0 B 0; grep -ci 'error while updating dependencies': A 0 B 0; grep -ci error: A 0 B 0
[14:34:45Z] round 1: A's tree: 22607 npm run dev;22653 node;
[14:34:45Z] round 1: B's tree: 22608 npm run dev;22654 node;
[14:34:45Z] round 1: stopping A's processes [22607 22653 ] and B's [22608 22654 ] with SIGTERM
[14:34:45Z] round 1: A exit 143, B exit 143; still running of the PIDs started: ''
port 5199: curl exit 7 (7 = refused); lsof LISTEN lines: 0
port 5198: curl exit 7 (7 = refused); lsof LISTEN lines: 0
```

`ls -la` of both caches at that moment (excerpt):

```
node_modules/.vite:
drwxr-xr-x@ 40 Heiko  staff  1280 Dec 18 15:34 deps

node_modules/.vite-wall:
drwxr-xr-x@ 40 Heiko  staff  1280 Dec 18 15:34 deps
node_modules/.vite-wall/deps:
-rw-r--r--@  1 Heiko  staff     4757 Dec 18 15:34 _metadata.json
```

(`15:34` is the host's local time, CET.) Exit 143 is the SIGTERM the script sent.

## Step 2: Linux, five rounds on the branch (PASS)

```sh
git archive --format=tar -o $S/tar/branch.tar HEAD          # fa23e496
docker run --rm --name v530-kiosk \
  -v $S/tar/branch.tar:/src.tar:ro -v $S/scripts:/scripts:ro -v $S/linux-branch:/out \
  node:22-bookworm bash /scripts/in-container.sh 1          # 14:35:15Z-14:35:31Z, docker exit 0
```

`in-container.sh` extracts `/src.tar` into `/w`, then runs:
- `COREPACK_ENABLE_DOWNLOAD_PROMPT=0 corepack enable && corepack prepare pnpm@10.30.3 --activate`;
- `pnpm install --frozen-lockfile --ignore-scripts`;
- `rounds.sh /w/apps/kiosk-web /out 5 1`.

```
[14:35:15Z] container 6045b1d49a24; Linux aarch64; node v22.24.0
[14:35:17Z] pnpm 10.30.3
[14:35:24Z] pnpm install --frozen-lockfile --ignore-scripts: exit 0 in 7 s; last lines:
Done in 6.5s using pnpm v10.30.3
[14:35:24Z] vite.config.ts cacheDir lines: 1
[14:35:24Z] app /w/apps/kiosk-web; v22.24.0; vite vite/8.3.6 linux-arm64 node-v22.24.0; rounds 5; expect .vite-wall 1
```

(`Scope: all 6 workspace projects`, `Lockfile is up to date, resolution step is skipped`, `Packages: +468`.)

| Round | Ready (A / B) | `/kiosk/` · `/kiosk/src/main.tsx` · `/wall/` · `/wall/src/main.tsx` | One optimised module (A / B) | B imports from | Cache dirs after | `ENOTEMPTY` (A / B) | Alive | Ports after |
|---|---|---|---|---|---|---|---|---|
| 1 | 136 / 136 ms | 200 · 200 · 200 · 200 | 200 / 200 | `/wall/node_modules/.vite-wall/deps/` (4) | `.vite` (deps, `_metadata.json`, 38) + `.vite-wall` (deps, `_metadata.json`, 38) | 0 / 0 | both | refused, 0 LISTEN |
| 2 | 134 / 142 ms | 200 · 200 · 200 · 200 | 200 / 200 | `/wall/node_modules/.vite-wall/deps/` (4) | the same | 0 / 0 | both | refused, 0 LISTEN |
| 3 | 117 / 119 ms | 200 · 200 · 200 · 200 | 200 / 200 | `/wall/node_modules/.vite-wall/deps/` (4) | the same | 0 / 0 | both | refused, 0 LISTEN |
| 4 | 133 / 134 ms | 200 · 200 · 200 · 200 | 200 / 200 | `/wall/node_modules/.vite-wall/deps/` (4) | the same | 0 / 0 | both | refused, 0 LISTEN |
| 5 | 119 / 118 ms | 200 · 200 · 200 · 200 | 200 / 200 | `/wall/node_modules/.vite-wall/deps/` (4) | the same | 0 / 0 | both | refused, 0 LISTEN |

In every round A imported `4 /kiosk/node_modules/.vite/deps/`, `error while updating dependencies` and `error` counted 0 / 0, and
both instances exited 143 on the script's SIGTERM with `still running of the PIDs started: ''`.

Round 1, verbatim:

```
[14:35:24Z] round 1: caches removed; node_modules/.vite* now:
[14:35:24Z] round 1: started A pid 118 (PORT=5199, VITE_KIOSK_MODE unset) and B pid 119 (PORT=5198, VITE_KIOSK_MODE=wall)
[14:35:24Z] round 1: concurrent requests (http_code time url):
200 0.031912s http://localhost:5199/kiosk/
200 0.151927s http://localhost:5199/kiosk/src/main.tsx
200 0.068708s http://localhost:5198/wall/
200 0.138565s http://localhost:5198/wall/src/main.tsx
[14:35:25Z] round 1: optimised-dependency imports in each served main.tsx (count path-prefix):
  A:  4 /kiosk/node_modules/.vite/deps/;
  B:  4 /wall/node_modules/.vite-wall/deps/;
[14:35:25Z] round 1: one optimised module from each, concurrently:
200 0.531284s http://localhost:5199/kiosk/node_modules/.vite/deps/react.js?v=373da649
200 0.534159s http://localhost:5198/wall/node_modules/.vite-wall/deps/react.js?v=373da649
[14:35:25Z] round 1: caches settled (_metadata.json present, no deps_temp_*)
[14:35:25Z] round 1: ls -d node_modules/.vite*: node_modules/.vite node_modules/.vite-temp node_modules/.vite-wall
  node_modules/.vite: deps | deps/_metadata.json present | deps entries 38
  node_modules/.vite-wall: deps | deps/_metadata.json present | deps entries 38
[14:35:25Z] round 1: A alive, B alive
[14:35:25Z] round 1: grep -c ENOTEMPTY: A 0 B 0; grep -ci 'error while updating dependencies': A 0 B 0; grep -ci error: A 0 B 0
[14:35:25Z] round 1: A's tree:  118 npm run dev; 150 sh; 151 node;
[14:35:25Z] round 1: B's tree:  119 npm run dev; 149 sh; 152 node;
[14:35:25Z] round 1: stopping A's processes [118 150 151 ] and B's [119 149 152 ] with SIGTERM
[14:35:25Z] round 1: A exit 143, B exit 143; still running of the PIDs started: ''
port 5199: curl exit 7 (7 = refused); /proc/net/tcp* LISTEN entries: 0
port 5198: curl exit 7 (7 = refused); /proc/net/tcp* LISTEN entries: 0
```

The import line itself, from round 1's served bodies:

```
A: import __vite__cjsImport0_react from "/kiosk/node_modules/.vite/deps/react.js?v=373da649"
B: import __vite__cjsImport0_react from "/wall/node_modules/.vite-wall/deps/react.js?v=373da649"
```

Round 5's `ls -la` (excerpt):

```
node_modules/.vite:
drwxr-xr-x  2 root root 4096 Dec 18 14:35 deps

node_modules/.vite-wall:
drwxr-xr-x  2 root root 4096 Dec 18 14:35 deps
```

After the run: `docker exit 0`, and `docker ps -a --filter name=v530` listed **0** containers.

## Step 3: control on `origin/develop`, five rounds (shared cache, as expected)

```sh
git archive --format=tar -o $S/tar/develop.tar origin/develop   # 773982fb
docker run --rm --name v530-kiosk \
  -v $S/tar/develop.tar:/src.tar:ro -v $S/scripts:/scripts:ro -v $S/linux-develop:/out \
  node:22-bookworm bash /scripts/in-container.sh 0               # 14:35:51Z-14:36:06Z, docker exit 0
```

The arguments are the same except `EXPECT_WALL_CACHE=0`: step 6 waits only for `.vite/deps/_metadata.json`, because develop has no
second directory to wait for.

```
[14:35:59Z] pnpm install --frozen-lockfile --ignore-scripts: exit 0 in 6 s; last lines:
Done in 6.4s using pnpm v10.30.3
[14:35:59Z] vite.config.ts cacheDir lines: 0
```

| Round | `/kiosk/` · `/kiosk/src/main.tsx` · `/wall/` · `/wall/src/main.tsx` | One optimised module (A / B) | A imports from | **B imports from** | Cache dirs after | `ENOTEMPTY` (A / B) | Alive |
|---|---|---|---|---|---|---|---|
| 1 | 200 · 200 · 200 · 200 | 200 / 200 | `/kiosk/node_modules/.vite/deps/` (4) | **`/wall/node_modules/.vite/deps/`** (4) | `.vite` only (deps, `_metadata.json`, 38); `.vite-wall` absent | 0 / 0 | both |
| 2 | 200 · 200 · 200 · 200 | 200 / 200 | the same | **the same** | the same | 0 / 0 | both |
| 3 | 200 · 200 · 200 · 200 | 200 / 200 | the same | **the same** | the same | 0 / 0 | both |
| 4 | 200 · 200 · 200 · 200 | 200 / 200 | the same | **the same** | the same | 0 / 0 | both |
| 5 | 200 · 200 · 200 · 200 | 200 / 200 | the same | **the same** | the same | 0 / 0 | both |

Round 1, the decisive lines verbatim:

```
[14:36:00Z] round 1: optimised-dependency imports in each served main.tsx (count path-prefix):
  A:  4 /kiosk/node_modules/.vite/deps/;
  B:  4 /wall/node_modules/.vite/deps/;
[14:36:01Z] round 1: one optimised module from each, concurrently:
200 0.325401s http://localhost:5199/kiosk/node_modules/.vite/deps/react.js?v=be3eea60
200 0.329967s http://localhost:5198/wall/node_modules/.vite/deps/react.js?v=bb5c3ac5
[14:36:01Z] round 1: ls -d node_modules/.vite*: node_modules/.vite node_modules/.vite-temp
  node_modules/.vite: deps | deps/_metadata.json present | deps entries 38
  node_modules/.vite-wall: absent
[14:36:01Z] round 1: grep -c ENOTEMPTY: A 0 B 0; grep -ci 'error while updating dependencies': A 0 B 0; grep -ci error: A 0 B 0
```

```
B: import __vite__cjsImport0_react from "/wall/node_modules/.vite/deps/react.js?v=bb5c3ac5"
```

Round 5's `ls`: `ls: cannot access 'node_modules/.vite-wall': No such file or directory`.

Every round's stop ended with `still running of the PIDs started: ''`, and every port check was `curl exit 7` with 0 LISTEN entries.
After the run there were **0** containers named `v530`.

## Why one directory is the race (Vite 8.3.6, read from the installed source)

`node_modules/.pnpm/vite@8.3.6_…/node_modules/vite/dist/node/chunks/node.js`:
- `:28817-28820`: each optimiser run writes into `<cacheDir>/deps_temp_<hash(pid:now:random)>`. The temporary directory is unique
  per process, but its target `<cacheDir>/deps` is derived from `config.cacheDir` alone.
- `:28587-28602`: the commit is `existsSync(deps)`, then `renameSync(deps → deps_temp_…)` if present, then
  `renameSync(processing → deps)`. This is check-then-act across two calls, not one atomic step. A second process that creates
  `deps` between the check and the final rename leaves the first renaming onto a non-empty directory, which POSIX rejects with
  `ENOTEMPTY`.

With one `cacheDir`, the two instances share that `deps` target, as step 3 shows. With the fix they cannot, as steps 1 and 2 show.
Removing the shared target removes the race whatever the size of the window in a given Vite version.

## What this proves, and what it cannot

**Proves**:
- From cold caches, started together and hit together, the ordinary kiosk and the wall each write and serve their own dependency
  cache: `.vite` and `.vite-wall`, each with `deps/_metadata.json`.
- Every entry and module request answers `200`, and both processes stay alive.
- No `ENOTEMPTY` appeared, on macOS or in any Linux round.
- The ordinary kiosk is unmoved. It still uses `node_modules/.vite`, Vite's default (FR-003).

**Cannot prove**:
- **The CI crash itself (exit 1).** It needs Vite 8.4.3 from Dependabot #3402. That is T007, after this merges.
- **That develop loses the race.** Branch and develop both run Vite 8.3.6, and develop's 8.3.6 did not lose it in five rounds
  either (step 3: `ENOTEMPTY` 0 / 0). So the zero `ENOTEMPTY` on the branch is not by itself evidence for the fix. The evidence is
  the separate directories, and the shared target in the control.
- **The AppHost path.** The scripts and the variable names are the AppHost's, but no stack ran, and the ports were 5199 and 5198,
  not 5174 and 5175.
- **`vite build` and `vite preview`.** Neither was run. C6 pins `build` at the config level.

## Deviations

- **`npm run dev`, not the plan's `pnpm run dev`.** This follows the brief and the AppHost: `WithNpm(install: false)` on both
  resources (`src/AppHost/WebApplications.cs:185`, `:216`). Both run the same `vite` script.
- **Readiness came from the log's `ready in` line, not from polling the port** (plan §6 step 3). Polling with a request would have
  made the first request a probe and not part of the concurrent burst. The 60 s deadline was kept.
- **More observed than the plan asks.** The script also counted the import prefixes in each served `main.tsx`, fetched one
  optimised module per instance, and grepped for `error`. It also polled until no `deps_temp_*` remained, not only until
  `_metadata.json` existed.
- **`node_modules/.vite-temp` is present beside both caches.** It is Vite's config-bundling directory, fixed at the nearest
  `node_modules` (`node.js:38134`) and not derived from `cacheDir`. It is outside this change, and it was not removed between rounds.
- **The `?v=` values differ between instances in some rounds** (branch round 2; develop rounds 1 and 3). The browser hash mixes in
  a timestamp (`node.js:28533`, `:29081`), so a difference says nothing about sharing. No conclusion is drawn from it.
- **macOS ran one round and Linux five**, as the brief asks.

The raw logs are kept under `/private/tmp/claude-502/s/082333641502/scratchpad/v530/` in `mac/`, `linux-branch/` and
`linux-develop/`. Each holds `run.txt` and one `roundN/` per round with both logs, the bodies and the `ls`. The scratch tarballs were
deleted afterwards.
