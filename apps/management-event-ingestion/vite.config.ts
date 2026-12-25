import react from '@vitejs/plugin-react';
import { defineConfig } from 'vitest/config';
import { federation } from '@module-federation/vite';
import { sharedSingletons } from '../shared/src/build/sharedSingletons.ts';

const shared = sharedSingletons(import.meta.url);

// Aspire injects backend service URLs as environment variables (ADR-0074).
// Dev port 5177 is the next free one after 5173/5174/5175/5176 (issue #2780
// decision record).

export default defineConfig({
  // ADR-0192: the gateway serves this remote under /remotes/event-ingestion/. Dev and build both use the prefix, so
  // remoteEntry.js and every chunk it loads resolve under it; the dev server serves nothing at its own root.
  base: '/remotes/event-ingestion/',
  plugins: [
    react(),
    // Federation is off under Vitest, mirroring management-cameras's own
    // reasoning: unit tests import modules directly, and the plugin's dts
    // worker has no reason to run under the test runner.
    ...(process.env.VITEST
      ? []
      : [
          federation({
            name: 'eventIngestion',
            filename: 'remoteEntry.js',
            exposes: {
              './EventIngestionSurface': './src/EventIngestionSurface.tsx',
            },
            shared,
            dts: false,
          }),
        ]),
  ],
  optimizeDeps: {
    // index.html imports nothing and federation hides what `shared` imports; dependencies found late force a reload.
    entries: [
      'src/EventIngestionSurface.tsx',
      '../shared/src/**/*.{ts,tsx}',
      '!../shared/src/**/*.test.{ts,tsx}',
      '!../shared/src/test/**',
    ],
  },
  server: {
    port: 5177,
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
