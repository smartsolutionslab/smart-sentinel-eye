import react from '@vitejs/plugin-react';
import { defineConfig } from 'vitest/config';
import { federation } from '@module-federation/vite';
import { sharedSingletons } from '../shared/src/build/sharedSingletons.ts';
import { requireBuildEnv } from '../shared/src/build/requireBuildEnv.ts';
import { fontPreload } from '../shared/src/ui/fonts/fontPreload.ts';
import { devProxy } from './src/app/devProxy.ts';

const shared = sharedSingletons(import.meta.url);

// Aspire injects backend service URLs as environment variables (ADR-0074).
// Local dev port chosen to match the Aspire JS resource wiring.

// `process` is supplied by Node when Vite evaluates this config; declare it locally so the app tsconfig (which has no
// @types/node) still typechecks. The shell otherwise reads no environment here.
declare const process: { env: Record<string, string | undefined> };

// ADR-0192: opened directly at :5173 the dev server proxies `/api` and `/remotes/<name>` as the gateway does (table in
// src/app/devProxy.ts). The gateway origin arrives under a shell-safe alias because Aspire's `services__api-gateway__*` keys contain
// hyphens, which POSIX shells drop. Unset, there is no proxy. The remote ports are the ones each remote pins with `strictPort`.
const gatewayOrigin = process.env['VITE_GATEWAY_PROXY_TARGET'];
const CAMERAS_REMOTE_ORIGIN = 'http://localhost:5176';
const EVENT_INGESTION_REMOTE_ORIGIN = 'http://localhost:5177';

export default defineConfig({
  plugins: [
    requireBuildEnv([
      'VITE_API_GATEWAY_URL',
      'VITE_KEYCLOAK_URL',
      'VITE_LAYOUT_HUB_URL',
      'VITE_CAMERAS_REMOTE_URL',
      'VITE_EVENT_INGESTION_REMOTE_URL',
    ]),
    react(),
    // The sign-in screen's <h1> and body text are this app's first-paint
    // faces: Sans SemiBold for the heading, Sans Regular for the body.
    fontPreload(['IBMPlexSans-Regular-Latin1.woff2', 'IBMPlexSans-SemiBold-Latin1.woff2']),
    // Federation is off under Vitest (plan §3): unit tests import modules
    // directly, and the plugin's dts worker shells out to
    // `tsc --showConfig` at dev-server start, which has no reason to run
    // under the test runner.
    ...(process.env.VITEST
      ? []
      : [
          federation({
            name: 'shell',
            // Empty: the shell never declares the cameras remote statically
            // here. `RemoteSurface` (navigation/RemoteSurface.tsx) calls
            // `registerRemotes`/`loadRemote` itself, at runtime, only once an
            // entitled session renders a route that owns it (FR-013) — the
            // remote's location comes from `navigation/remotes.ts`, which
            // reads the Aspire-injected VITE_CAMERAS_REMOTE_URL.
            remotes: {},
            shared,
            // B3 fix (spec 316 phase-6 review): a factory module specifier,
            // not an inline object — @module-federation/vite's own generated
            // runtime-init code does `import $runtimePlugin_0 from "<path>"`
            // then calls the default export as a factory
            // (lib/index.js:4956/4972, read directly). A project-root-relative
            // path with forward slashes, not `fileURLToPath`'s absolute
            // Windows path: the plugin embeds this string RAW into the
            // generated source (no JSON.stringify/escaping), so a backslash
            // is read back as a JS escape sequence — `\n` becomes an actual
            // newline, `\s`/`\a`/`\m` are silently dropped — which mangled the
            // path into garbage and broke the dev server on Windows (seen
            // live against the real Vite dev server, not predicted).
            runtimePlugins: ['./src/app/navigation/mismatchRuntimePlugin.ts'],
            // The exposed contract is the shared RemoteSurfaceModule type
            // (plan §2.2), not plugin-generated types.
            dts: false,
          }),
        ]),
  ],
  server: {
    port: 5173,
    strictPort: true,
    proxy: devProxy(gatewayOrigin, { cameras: CAMERAS_REMOTE_ORIGIN, eventIngestion: EVENT_INGESTION_REMOTE_ORIGIN }),
  },
  optimizeDeps: {
    // Federation hides what `shared` imports from the scan of index.html; found late, it forces a reload mid-sign-in.
    entries: [
      'index.html',
      '../shared/src/**/*.{ts,tsx}',
      '!../shared/src/**/*.test.{ts,tsx}',
      '!../shared/src/test/**',
    ],
  },
  build: {
    target: 'esnext',
  },
  test: {
    globals: true,
    environment: 'jsdom',
    setupFiles: ['./src/test/setup.ts'],
    // A wait allowed 10 s (src/test/setup.ts) that is killed at Vitest's 5 s
    // default has not been fixed — its error message has been changed from
    // "Unable to find an element" to "Test timed out in 5000ms", which names
    // nothing. Measured, not predicted: with the deadline raised and this
    // default left alone, a contended run failed exactly that way (spec 216
    // §Claim 8), and the failing test consumed 4630 ms under contention even
    // while still capped at the old 1000 ms deadline.
    testTimeout: 30_000,
  },
});
