import { afterEach, describe, expect, it, vi } from 'vitest';

const configureStoreSpy = vi.hoisted(() => vi.fn());

vi.mock('@reduxjs/toolkit', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@reduxjs/toolkit')>();
  configureStoreSpy.mockImplementation(actual.configureStore as never);
  return { ...actual, configureStore: configureStoreSpy };
});

describe('kiosk store Redux DevTools', () => {
  afterEach(() => {
    vi.unstubAllEnvs();
    vi.resetModules();
    configureStoreSpy.mockClear();
  });

  async function devToolsOptionWhen(isDevelopmentBuild: boolean): Promise<unknown> {
    vi.stubEnv('DEV', isDevelopmentBuild);
    await import('./store');
    return (configureStoreSpy.mock.calls[0]?.[0] as { devTools?: unknown }).devTools;
  }

  it('Is not attached in a production build', async () => {
    expect(await devToolsOptionWhen(false)).toBe(false);
  });

  it('Is attached in a development build', async () => {
    expect(await devToolsOptionWhen(true)).toBe(true);
  });
});
