// @vitest-environment node
import { mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import process from 'node:process';
import type { Plugin, ResolvedConfig } from 'vite';
import { afterAll, afterEach, describe, expect, it, vi } from 'vitest';
import viteConfig from '../../vite.config';

const emptyEnvDirectory = mkdtempSync(path.join(tmpdir(), 'sse-kiosk-env-'));
const wallEnvDirectory = mkdtempSync(path.join(tmpdir(), 'sse-kiosk-env-'));
writeFileSync(path.join(wallEnvDirectory, '.env.wall'), 'VITE_KIOSK_MODE=wall\n');

afterAll(() => {
  rmSync(emptyEnvDirectory, { recursive: true, force: true });
  rmSync(wallEnvDirectory, { recursive: true, force: true });
});

afterEach(() => {
  vi.restoreAllMocks();
  vi.unstubAllEnvs();
});

interface ResolveOptions {
  command?: 'serve' | 'build';
  mode?: string;
  vitest?: boolean;
  kioskMode?: string;
  port?: string;
  envFile?: boolean;
}

function resolve({
  command = 'serve',
  mode = 'development',
  vitest = false,
  kioskMode,
  port,
  envFile = false,
}: ResolveOptions = {}) {
  vi.stubEnv('VITEST', vitest ? 'true' : undefined);
  vi.stubEnv('VITE_KIOSK_MODE', kioskMode);
  vi.stubEnv('PORT', port);
  vi.spyOn(process, 'cwd').mockReturnValue(envFile ? wallEnvDirectory : emptyEnvDirectory);
  return viteConfig({ command, mode });
}

const wallCache = 'node_modules/.vite-wall';

describe('A kiosk build without its origins', () => {
  it('Stops and names all three', () => {
    const plugins = resolve({ command: 'build' }).plugins as Plugin[];
    const check = plugins.find((plugin) => plugin.name === 'require-build-env')?.configResolved as (
      config: ResolvedConfig,
    ) => void;

    expect(() => check({ command: 'build', env: {} } as unknown as ResolvedConfig)).toThrow(
      'VITE_API_GATEWAY_URL, VITE_KEYCLOAK_URL, VITE_LAYOUT_HUB_URL must be set',
    );
  });
});

describe('The wall keeps its own Vite dependency cache', () => {
  it.each(['wall', 'WALL', 'Wall'])('Gives a wall dev server its own dependency cache for mode %s', (kioskMode) => {
    expect(resolve({ kioskMode }).cacheDir).toBe(wallCache);
  });

  it('Gives the wall its own dependency cache when the mode comes from a .env file', () => {
    expect(resolve({ mode: 'wall', envFile: true }).cacheDir).toBe(wallCache);
  });
});

describe('The kiosk config keeps its base, its port and the default cache', () => {
  it('Serves from / under Vitest whatever the mode flag says', () => {
    expect(resolve({ vitest: true, mode: 'test', kioskMode: 'wall' }).base).toBe('/');
  });

  it.each(['wall', 'WALL', 'Wall'])('Serves the wall from /wall/ for mode %s', (kioskMode) => {
    expect(resolve({ kioskMode }).base).toBe('/wall/');
  });

  it.each([undefined, '', 'kiosk', 'operator', 'Wall-ish'])(
    'Serves the ordinary kiosk from /kiosk/ for mode %s',
    (kioskMode) => {
      expect(resolve({ kioskMode }).base).toBe('/kiosk/');
    },
  );

  it('Takes the wall base from a .env file when the environment names no mode', () => {
    expect(resolve({ mode: 'wall', envFile: true }).base).toBe('/wall/');
  });

  it('Lets the host environment win over a .env file', () => {
    const config = resolve({ mode: 'wall', kioskMode: 'kiosk', envFile: true });

    expect(config.base).toBe('/kiosk/');
    expect(config.cacheDir).toBeUndefined();
  });

  it("Leaves a wall build on Vite's default cache", () => {
    const config = resolve({ command: 'build', kioskMode: 'wall' });

    expect(config.base).toBe('/wall/');
    expect(config.cacheDir).toBeUndefined();
  });

  it("Leaves Vitest on Vite's default cache in wall mode", () => {
    expect(resolve({ vitest: true, mode: 'test', kioskMode: 'wall' }).cacheDir).toBeUndefined();
  });

  it.each([undefined, '', 'kiosk', 'operator', 'Wall-ish'])(
    "Leaves the ordinary kiosk on Vite's default cache for mode %s",
    (kioskMode) => {
      expect(resolve({ kioskMode }).cacheDir).toBeUndefined();
    },
  );

  it('Listens on the injected port, strictly, defaulting to 5174', () => {
    const defaulted = resolve();
    const injected = resolve({ port: '5199' });

    expect(defaulted.server?.port).toBe(5174);
    expect(injected.server?.port).toBe(5199);
    expect(defaulted.server?.strictPort).toBe(true);
    expect(injected.server?.strictPort).toBe(true);
  });
});
