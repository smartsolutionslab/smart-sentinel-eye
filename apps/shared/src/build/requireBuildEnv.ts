import type { Plugin } from 'vite';

// Supplied by Node when Vite evaluates the config; the app tsconfigs have no @types/node.
declare const process: { env: Record<string, string | undefined> };

/**
 * Fails a build that lacks a required origin. The apps throw at module load instead, which the bundler sees as
 * constant: it drops everything behind the throw and still exits 0.
 */
export function requireBuildEnv(names: readonly string[]): Plugin {
  return {
    name: 'require-build-env',
    configResolved(config) {
      if (config.command !== 'build' || process.env['VITEST']) return;
      const missing = names.filter((name) => !config.env[name]?.replace(/\/+$/, ''));
      if (missing.length > 0) {
        throw new Error(`${missing.join(', ')} must be set for a build (see docs/deployment-frontend-env.md).`);
      }
    },
  };
}
