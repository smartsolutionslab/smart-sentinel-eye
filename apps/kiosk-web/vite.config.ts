import react from '@vitejs/plugin-react';
import { loadEnv } from 'vite';
import { defineConfig } from 'vitest/config';
import { kioskBase } from './src/app/kioskBase.ts';
import { fontPreload } from '../shared/src/ui/fonts/fontPreload.ts';

// The realtime SignalR hub (LayoutComposition) stays OFF the API gateway — it's
// not on the §IV REST path (see api/gateway.ts). The browser opens it at the
// app origin (`/hubs/layouts`); in dev the Vite server proxies `/hubs` to the
// Aspire-resolved layout-composition endpoint (`.WithReference(layoutComposition)`
// injects `services__layout-composition__http__0`), upgrading the WebSocket too.
// Without this the relative `/hubs/layouts` resolves to the Vite origin and
// 404s on negotiate, so no live highlight/lifecycle pushes land.
//
// `process` is supplied by Node when Vite evaluates this config; declare it
// locally so the app tsconfig (which has no @types/node) still typechecks.
declare const process: { env: Record<string, string | undefined>; cwd(): string };

// VITE_LAYOUT_HUB_ORIGIN first: Aspire's own `services__layout-composition__*`
// keys contain hyphens, and POSIX shells (bash, dash) drop environment variables
// whose names aren't valid identifiers. `npm run dev` spawns Vite through
// `sh -c`, so on Linux those keys never arrive and the proxy below is silently
// omitted — every `/hubs/layouts/negotiate` then 404s. cmd.exe keeps them, which
// is why that only ever reproduced off Windows. AppHost injects the alias; the
// raw keys stay as a fallback for anything that starts Vite directly.
const layoutComposition =
  process.env['VITE_LAYOUT_HUB_ORIGIN'] ??
  process.env['services__layout-composition__http__0'] ??
  process.env['services__layout-composition__https__0'];

export default defineConfig(({ command, mode }) => {
  // Vitest keeps `/`: tests build absolute URLs against the jsdom origin. Host env wins over .env files.
  const base = process.env['VITEST']
    ? '/'
    : kioskBase(process.env['VITE_KIOSK_MODE'] ?? loadEnv(mode, process.cwd(), 'VITE_')['VITE_KIOSK_MODE']);

  return {
    base,
    // Two dev servers run from this directory; they must not share the dependency optimiser's cache.
    cacheDir: command === 'serve' && base === kioskBase('wall') ? 'node_modules/.vite-wall' : undefined,
    plugins: [
      react(),
      // Every kiosk screen's initial <h1> and its overlay labels (fontWeight: 600)
      // are both Sans SemiBold Latin1; Sans Regular Latin1 is for body text. Both
      // are this app's first-paint faces. CellPage's heading (font-medium) renders
      // only after the layout fetch, so Medium isn't part of the above-the-fold
      // set — same reasoning as not preloading Mono.
      fontPreload(['IBMPlexSans-Regular-Latin1.woff2', 'IBMPlexSans-SemiBold-Latin1.woff2']),
    ],
    server: {
      // **Taken from the environment, because one bundle now runs twice** (spec
      // 052): an ordinary kiosk and a wall display, differing only in
      // configuration. The host has always injected `PORT`; this file ignored it
      // and hardcoded the same number, which worked only while there was one
      // instance. A second one bound the same port, and `strictPort` turned that
      // into an immediate exit — reported upstream as "running", because the
      // process had indeed started.
      port: Number(process.env['PORT'] ?? 5174),
      strictPort: true,
      proxy: layoutComposition
        ? { '/hubs': { target: layoutComposition, ws: true, changeOrigin: true, secure: false } }
        : undefined,
    },
    test: {
      globals: true,
      environment: 'jsdom',
      setupFiles: ['./src/test/setup.ts'],
      // Raising `asyncUtilTimeout` alone (src/test/setup.ts) just renames the
      // failure once contention pushes a `waitFor` past Vitest's 5 s default —
      // it dies as "Test timed out in 5000ms" instead, which names nothing
      // (spec 216 §Claim 8). Match management-web's `testTimeout`.
      testTimeout: 30_000,
    },
  };
});
