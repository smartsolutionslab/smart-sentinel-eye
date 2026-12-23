import type { ResolvedConfig } from 'vite';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { requireBuildEnv } from './requireBuildEnv';

function resolve(command: 'build' | 'serve', env: Record<string, string>) {
  const plugin = requireBuildEnv(['VITE_KEYCLOAK_URL', 'VITE_LAYOUT_HUB_URL']);
  const hook = plugin.configResolved as (config: ResolvedConfig) => void;
  hook({ command, env } as unknown as ResolvedConfig);
}

describe('requireBuildEnv', () => {
  afterEach(() => vi.unstubAllEnvs());

  it('Fails a build and names every variable that is missing or empty', () => {
    vi.stubEnv('VITEST', '');

    expect(() => resolve('build', { VITE_KEYCLOAK_URL: '' })).toThrow(/VITE_KEYCLOAK_URL, VITE_LAYOUT_HUB_URL/);
  });

  it('Counts a value of only slashes as missing, because the apps strip them', () => {
    vi.stubEnv('VITEST', '');

    expect(() => resolve('build', { VITE_KEYCLOAK_URL: '/', VITE_LAYOUT_HUB_URL: '/hubs' })).toThrow(
      /VITE_KEYCLOAK_URL/,
    );
  });

  it('Lets a build with every variable set through', () => {
    vi.stubEnv('VITEST', '');

    expect(() => resolve('build', { VITE_KEYCLOAK_URL: 'https://kc', VITE_LAYOUT_HUB_URL: '/hubs' })).not.toThrow();
  });

  it('Leaves the dev server and the builds a test runs alone', () => {
    vi.stubEnv('VITEST', '');
    expect(() => resolve('serve', {})).not.toThrow();

    vi.stubEnv('VITEST', 'true');
    expect(() => resolve('build', {})).not.toThrow();
  });
});
