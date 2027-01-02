import { act, render, screen } from '@testing-library/react';
import { Provider } from 'react-redux';
import { Link, MemoryRouter, Route, Routes } from 'react-router-dom';
import userEvent from '@testing-library/user-event';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { LayoutHubCallbacks } from '@smart-sentinel-eye/shared/realtime/layoutHub';
import { jsonResponse } from '@smart-sentinel-eye/shared/test/responses';
import { createApiStore } from '@smart-sentinel-eye/shared/store';

// gateway.ts resolves the API origin at module load.
vi.stubEnv('VITE_API_GATEWAY_URL', 'http://gateway.test');

vi.mock('react-oidc-context', () => ({
  useAuth: () => ({
    isAuthenticated: true,
    user: { access_token: 'token', scope: 'sse.layouts.write', profile: { groups: ['/fabs/munich'] } },
  }),
}));

let hub: LayoutHubCallbacks | undefined;
vi.mock('@smart-sentinel-eye/shared/realtime/layoutHub', () => ({
  createLayoutHubClient: (_config: unknown, callbacks: LayoutHubCallbacks) => {
    hub = callbacks;
    return { start: () => Promise.resolve(), stop: () => Promise.resolve() };
  },
}));

const { wallsApi } = await import('@smart-sentinel-eye/shared/api/walls.api');
const { layoutsApi } = await import('@smart-sentinel-eye/shared/api/layouts.api');
const { WallsPage } = await import('./WallsPage');
const { WallDetailPage } = await import('./WallDetailPage');

const DAY = 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa';
const FAULT = 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb';
const WALL = 'cccccccc-cccc-cccc-cccc-cccccccccccc';

describe('WallsPage - a scene switched while one wall was open', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('Shows the new scene when the operator returns to the list', async () => {
    const user = userEvent.setup();
    let showing = DAY;
    vi.stubGlobal(
      'fetch',
      vi.fn((request: Request) => {
        const wall = {
          wallIdentifier: WALL,
          version: 0,
          fab: 'munich',
          name: 'Line 3',
          scenes: [DAY, FAULT],
          showing,
          sceneVersion: 0,
        };
        const { pathname } = new URL(request.url);
        if (pathname.endsWith('/layouts')) return Promise.resolve(jsonResponse({ chains: [], published: [] }));
        return Promise.resolve(jsonResponse(pathname.endsWith('/walls') ? [wall] : wall));
      }),
    );
    render(
      <Provider store={createApiStore([wallsApi, layoutsApi])}>
        <MemoryRouter initialEntries={['/walls']}>
          <Link to="/walls">Back to the list</Link>
          <Routes>
            <Route path="/walls" element={<WallsPage />} />
            <Route path="/walls/:wallIdentifier" element={<WallDetailPage />} />
          </Routes>
        </MemoryRouter>
      </Provider>,
    );
    await user.click(await screen.findByText(`Showing: ${DAY}`));
    await vi.waitFor(() => expect(hub).toBeDefined());

    showing = FAULT;
    act(() => hub?.onWallSceneChanged?.({ wall: WALL } as Parameters<NonNullable<typeof hub.onWallSceneChanged>>[0]));
    await user.click(screen.getByRole('link', { name: 'Back to the list' }));

    expect(await screen.findByText(`Showing: ${FAULT}`)).toBeInTheDocument();
  });
});
