import react from '@vitejs/plugin-react';
import { defineConfig } from 'vitest/config';
import { federation } from '@module-federation/vite';
import { sharedSingletons } from '../shared/src/build/sharedSingletons.ts';

const shared = sharedSingletons(import.meta.url);

// Aspire injects backend service URLs as environment variables (ADR-0074).
// Dev port 5176 is the next free one after 5173/5174/5175 (plan §1).

export default defineConfig({
  // ADR-0192: the gateway serves this remote under /remotes/cameras/. Dev and build both use the prefix, so remoteEntry.js and
  // every chunk it loads resolve under it; the dev server serves nothing at its own root.
  base: '/remotes/cameras/',
  plugins: [
    react(),
    // Federation is off under Vitest (plan §3): unit tests import modules
    // directly, and the plugin's dts worker shells out to
    // `tsc --showConfig` at dev-server start, which has no reason to run
    // under the test runner (T001: dts:false is load-bearing for a second,
    // independent reason beyond the one below).
    ...(process.env.VITEST
      ? []
      : [
          federation({
            name: 'cameras',
            filename: 'remoteEntry.js',
            exposes: {
              './CamerasSurface': './src/CamerasSurface.tsx',
            },
            shared,
            // The exposed contract is the shared RemoteSurfaceModule type
            // (plan §2.2), not plugin-generated types.
            dts: false,
          }),
        ]),
  ],
  optimizeDeps: {
    // index.html imports nothing and federation hides what `shared` imports; dependencies found late force a reload.
    entries: [
      'src/CamerasSurface.tsx',
      '../shared/src/**/*.{ts,tsx}',
      '!../shared/src/**/*.test.{ts,tsx}',
      '!../shared/src/test/**',
    ],
  },
  server: {
    port: 5176,
    strictPort: true,
  },
  build: {
    target: 'esnext',
  },
  test: {
    globals: true,
    environment: 'jsdom',
    setupFiles: ['./src/test/setup.ts'],
    testTimeout: 30_000,
  },
});
