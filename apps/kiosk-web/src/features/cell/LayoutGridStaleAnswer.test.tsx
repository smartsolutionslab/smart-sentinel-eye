import { cleanup, render, screen, waitFor } from '@testing-library/react';
import { Provider } from 'react-redux';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { jsonResponse } from '@smart-sentinel-eye/shared/test/responses';
import { createApiStore } from '@smart-sentinel-eye/shared/store';
import { layoutOf, tileAt } from './layoutGridGapFixtures';

// gateway.ts resolves the API origin at module load.
vi.stubEnv('VITE_API_GATEWAY_URL', 'http://gateway.test');

const navigate = vi.hoisted(() => vi.fn());
vi.mock('react-router-dom', async (importOriginal) => {
  const actual = await importOriginal<typeof import('react-router-dom')>();
  return { ...actual, useNavigate: () => navigate };
});
vi.mock('react-oidc-context', () => ({
  useAuth: () => ({ isAuthenticated: true, user: { access_token: 'token-1' } }),
}));
vi.mock('../revocation/useLayoutLifecycle', () => ({ useLayoutLifecycle: () => ({ degraded: false }) }));
vi.mock('./CameraTile', () => ({ CameraTile: () => <div data-testid="camera-tile" /> }));

const { layoutsApi } = await import('@smart-sentinel-eye/shared/api/layouts.api');
const { overlaysApi } = await import('@smart-sentinel-eye/shared/api/overlays.api');
const { systemVariablesApi } = await import('@smart-sentinel-eye/shared/api/systemVariables.api');
const { LayoutGrid } = await import('./LayoutGrid');

let state: 'Published' | 'Archived' = 'Archived';

beforeEach(() => {
  state = 'Archived';
  navigate.mockClear();
  vi.stubGlobal(
    'fetch',
    vi.fn(() => Promise.resolve(jsonResponse(layoutOf([tileAt(0, 0)], { state })))),
  );
});

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
});

describe('LayoutGrid — opened again soon after it was withdrawn', () => {
  it('Shows a layout that has been published since, instead of leaving on the old answer', async () => {
    const store = createApiStore([layoutsApi, overlaysApi, systemVariablesApi]);
    const open = () =>
      render(
        <Provider store={store}>
          <MemoryRouter>
            <LayoutGrid layoutIdentifier="cam-1" />
          </MemoryRouter>
        </Provider>,
      );
    const withdrawn = open();
    await waitFor(() => expect(navigate).toHaveBeenCalledWith('/', { replace: true }));
    withdrawn.unmount();
    navigate.mockClear();

    state = 'Published';
    open();

    expect(await screen.findByTestId('layout-grid')).toBeInTheDocument();
    expect(navigate).not.toHaveBeenCalled();
  });
});
