import { act, cleanup, render, screen } from '@testing-library/react';
import { Provider } from 'react-redux';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { LayoutHubCallbacks } from '@smart-sentinel-eye/shared/realtime/layoutHub';

// gateway.ts resolves the API origin at module load, and Node's `Request` rejects a relative URL.
vi.stubEnv('VITE_API_GATEWAY_URL', 'http://gateway.test');

let hub: LayoutHubCallbacks | undefined;
vi.mock('@smart-sentinel-eye/shared/realtime/layoutHub', () => ({
  createLayoutHubClient: (_config: unknown, callbacks: LayoutHubCallbacks) => {
    hub = callbacks;
    return { start: () => Promise.resolve(), stop: () => Promise.resolve(), state: () => 'Connected' };
  },
}));
vi.mock('react-oidc-context', () => ({
  useAuth: () => ({ isAuthenticated: true, user: { access_token: 'fake-token' } }),
}));

const { store } = await import('../../app/store');
const { layoutsApi } = await import('@smart-sentinel-eye/shared/api/layouts.api');
const { wallsApi } = await import('@smart-sentinel-eye/shared/api/walls.api');
const { PickerPage } = await import('./PickerPage');

const layouts = {
  chains: [],
  published: [{ layoutIdentifier: 'layout-1', name: 'Line 1', revisionNumber: 1, gridRows: 1, gridCols: 1, tiles: [] }],
};
const wall = (name: string) => ({
  wallIdentifier: name,
  version: 0,
  fab: 'munich',
  name,
  scenes: ['layout-1'],
  showing: 'layout-1',
  sceneVersion: 0,
});

describe('PickerPage — the walls it offers', () => {
  let answerWalls: () => Response;
  let answerLayouts: () => Response;
  const advance = (milliseconds: number) => act(() => vi.advanceTimersByTimeAsync(milliseconds));

  beforeEach(() => {
    vi.useFakeTimers();
    answerLayouts = () => Response.json(layouts);
    vi.spyOn(console, 'info').mockImplementation(() => undefined);
    vi.stubGlobal(
      'fetch',
      vi.fn(async (request: Request) => (request.url.includes('/walls') ? answerWalls() : answerLayouts())),
    );
  });

  afterEach(() => {
    cleanup();
    store.dispatch(wallsApi.util.resetApiState());
    store.dispatch(layoutsApi.util.resetApiState());
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
    vi.useRealTimers();
  });

  const renderPicker = () =>
    render(
      <Provider store={store}>
        <MemoryRouter>
          <PickerPage />
        </MemoryRouter>
      </Provider>,
    );

  const openPicker = async () => {
    renderPicker();
    await advance(50);
    expect(screen.getByText('Line 1')).toBeInTheDocument();
  };

  it('Offers the walls once they can be read, when the first read fails', async () => {
    answerWalls = () => new Response(null, { status: 502 });
    await openPicker();
    expect(screen.queryByText('Hall 3')).not.toBeInTheDocument();

    answerWalls = () => Response.json([wall('Hall 3')]);
    await advance(60_000);

    expect(screen.getByText('Hall 3')).toBeInTheDocument();
  });

  it('Offers a wall that was created while live updates were down', async () => {
    answerWalls = () => Response.json([wall('Hall 3')]);
    await openPicker();
    expect(screen.getByText('Hall 3')).toBeInTheDocument();

    answerWalls = () => Response.json([wall('Hall 3'), wall('Hall 4')]);
    act(() => hub?.onReconnected?.());
    await advance(50);

    expect(screen.getByText('Hall 4')).toBeInTheDocument();
  });

  it('Offers the walls while no layout is published', async () => {
    answerWalls = () => Response.json([wall('Hall 3')]);
    answerLayouts = () => Response.json({ ...layouts, published: [] });
    renderPicker();
    await advance(50);

    expect(screen.getByText('Hall 3')).toBeInTheDocument();
  });

  it('Offers the walls it knows while the layouts cannot be read, and then the layouts without a touch', async () => {
    answerWalls = () => Response.json([wall('Hall 3')]);
    answerLayouts = () => new Response(null, { status: 503 });
    renderPicker();
    await advance(50);

    expect(screen.getByText('Could not load layouts.')).toBeInTheDocument();
    expect(screen.getByText('Hall 3')).toBeInTheDocument();

    answerLayouts = () => Response.json(layouts);
    await advance(60_000);

    expect(screen.getByText('Line 1')).toBeInTheDocument();
    expect(screen.queryByText('Could not load layouts.')).not.toBeInTheDocument();
  });
});
