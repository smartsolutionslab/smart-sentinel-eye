import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';

interface Manifest {
  version?: string;
  dependencies?: Record<string, string>;
}

const manifestAt = (url: URL): Manifest => JSON.parse(readFileSync(fileURLToPath(url), 'utf8')) as Manifest;

// Read, not written out: a literal goes stale against what the app really depends on without any check noticing.
const pinned = (version: string | undefined, dependency: string) => {
  if (version === undefined) throw new Error(`"${dependency}" has no version to pin the shared singleton to`);
  return { singleton: true, strictVersion: true, requiredVersion: version };
};

/**
 * What the shell and its remotes share at runtime, pinned to the versions in the calling app's own package.json. The
 * shell and every remote must agree; `scripts/singleton-versions.mjs` compares them, because at runtime a mismatch is
 * not reliably reported.
 */
export function sharedSingletons(viteConfigUrl: string) {
  const own = manifestAt(new URL('./package.json', viteConfigUrl)).dependencies ?? {};
  const fromOwnManifest = (dependency: string) => pinned(own[dependency], dependency);

  return {
    react: fromOwnManifest('react'),
    'react-dom': fromOwnManifest('react-dom'),
    'react-router-dom': fromOwnManifest('react-router-dom'),
    'react-redux': fromOwnManifest('react-redux'),
    '@reduxjs/toolkit': fromOwnManifest('@reduxjs/toolkit'),
    'react-oidc-context': fromOwnManifest('react-oidc-context'),
    // The trailing slash shares every subpath import as one instance; it needs the package's root "." export. The apps
    // depend on it as "workspace:*", so its version comes from its own manifest.
    '@smart-sentinel-eye/shared/': pinned(
      manifestAt(new URL('../shared/package.json', viteConfigUrl)).version,
      '@smart-sentinel-eye/shared',
    ),
  };
}
