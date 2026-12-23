import { afterEach, describe, expect, it, vi } from 'vitest';

vi.mock('../features/cell/CellPage', () => ({ CellPage: () => null }));
vi.mock('../features/picker/PickerPage', () => ({ PickerPage: () => null }));
vi.mock('../features/wall/WallPage', () => ({ WallPage: () => null }));

describe('The sign-in callback hands the restored location to the router', () => {
  afterEach(() => {
    window.history.replaceState({}, '', '/');
  });

  it('Routes to the layout the sign-in was started from, not the picker', async () => {
    window.history.replaceState({}, '', '/oidc/callback?code=abc&state=xyz');
    vi.resetModules();
    const { router } = await import('./router');
    const { oidcConfig } = await import('./auth');

    oidcConfig.onSigninCallback?.({ state: { returnTo: '/layouts/abc' } } as never);

    await vi.waitFor(() => expect(router.state.location.pathname).toBe('/layouts/abc'));
    expect(router.state.matches.at(-1)?.route.path).toBe('/layouts/:layoutIdentifier');
  });
});
