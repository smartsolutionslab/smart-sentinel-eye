// @vitest-environment node
import type { Plugin, ResolvedConfig } from 'vite';
import { afterEach, describe, expect, it, vi } from 'vitest';
import viteConfig from '../../vite.config';

describe('A console build without its origins', () => {
  afterEach(() => vi.unstubAllEnvs());

  it('Stops and names all five', () => {
    vi.stubEnv('VITEST', undefined);
    const plugins = viteConfig.plugins as Plugin[];
    const check = plugins.find((plugin) => plugin.name === 'require-build-env')?.configResolved as (
      config: ResolvedConfig,
    ) => void;

    expect(() => check({ command: 'build', env: {} } as unknown as ResolvedConfig)).toThrow(
      'VITE_API_GATEWAY_URL, VITE_KEYCLOAK_URL, VITE_LAYOUT_HUB_URL, VITE_CAMERAS_REMOTE_URL, VITE_EVENT_INGESTION_REMOTE_URL must be set',
    );
  });
});
