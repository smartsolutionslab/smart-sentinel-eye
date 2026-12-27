import { beforeEach, describe, expect, it, vi } from 'vitest';
import { act, render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { Provider } from 'react-redux';
import type { LayoutHubCallbacks } from '@smart-sentinel-eye/shared/realtime/layoutHub';
import { store } from '../../app/store';

const refetchWall = vi.fn(() => Object.assign(Promise.resolve({ requestId: 'r1' }), { requestId: 'r1' }));
const hubs: { callbacks: LayoutHubCallbacks; stop: ReturnType<typeof vi.fn> }[] = [];

vi.mock('@smart-sentinel-eye/shared/api/walls.api', async (importOriginal) => ({
  ...(await importOriginal<typeof import('@smart-sentinel-eye/shared/api/walls.api')>()),
  useGetWallQuery: () => ({
    data: { wallIdentifier: 'wall-1', name: 'Line 3', showing: 'scene-a', sceneVersion: 0 },
    isLoading: false,
    error: undefined,
    refetch: refetchWall,
  }),
}));

vi.mock('react-oidc-context', () => ({
  useAuth: () => ({ isAuthenticated: true, user: { access_token: 'token' } }),
}));

vi.mock('react-router-dom', async (importOriginal) => ({
  ...(await importOriginal<typeof import('react-router-dom')>()),
  useParams: () => ({ wallIdentifier: 'wall-1' }),
}));

vi.mock('@smart-sentinel-eye/shared/realtime/layoutHub', () => ({
  createLayoutHubClient: (_config: unknown, callbacks: LayoutHubCallbacks) => {
    const hub = { callbacks, stop: vi.fn(() => Promise.resolve()) };
    hubs.push(hub);
    return { start: () => Promise.resolve(), stop: hub.stop, state: () => 'Connected' };
  },
}));

const gridReread = vi.fn();
const gridTextChanged = vi.fn();

// The grid's own use of the hub, without its tiles.
vi.mock('../cell/LayoutGrid', async () => {
  const { useLayoutLifecycle } = await import('../revocation/useLayoutLifecycle');
  return {
    LayoutGrid: ({ layoutIdentifier }: { layoutIdentifier: string }) => {
      const { degraded } = useLayoutLifecycle({
        accessTokenFactory: () => 'token',
        onReconnected: () => gridReread(layoutIdentifier),
        onResolvedOverlayTextChanged: () => gridTextChanged(layoutIdentifier),
      });
      return <p data-testid="scene">{`${layoutIdentifier}${degraded ? ' degraded' : ''}`}</p>;
    },
  };
});

const { WallPage } = await import('./WallPage');

const renderWall = async () => {
  const page = render(
    <Provider store={store}>
      <MemoryRouter>
        <WallPage />
      </MemoryRouter>
    </Provider>,
  );
  await aTick();
  return page;
};

const aTick = () => act(() => new Promise<void>((resolve) => setTimeout(resolve, 5)));

const onlyHub = () => {
  expect(hubs).toHaveLength(1);
  return hubs[0]!;
};

const switchTo = (showing: string, sceneVersion: number) =>
  act(() => {
    for (const { callbacks } of [...hubs]) callbacks.onWallSceneChanged?.({ wall: 'wall-1', showing, sceneVersion });
  });

describe('A wall page and the scene it shows share one hub connection', () => {
  beforeEach(() => {
    hubs.length = 0;
    vi.clearAllMocks();
  });

  it('Opens one connection for the page and its grid', async () => {
    await renderWall();

    expect(hubs).toHaveLength(1);
  });

  it('Keeps that connection open through a scene change, and the new scene hears it', async () => {
    await renderWall();
    act(() => hubs.forEach(({ callbacks }) => callbacks.onStateChange?.('connected')));

    switchTo('scene-b', 1);
    await aTick();

    expect(screen.getByTestId('scene')).toHaveTextContent('scene-b');
    const hub = onlyHub();
    expect(hub.stop).not.toHaveBeenCalled();
    act(() => hub.callbacks.onResolvedOverlayTextChanged?.({ overlay: 'o', fab: 'munich', texts: [], version: 1 }));
    expect(gridTextChanged.mock.calls).toEqual([['scene-b']]);
  });

  it('Reads the new scene again once, because what changed while it was not shown was not applied', async () => {
    await renderWall();
    act(() => hubs.forEach(({ callbacks }) => callbacks.onStateChange?.('connected')));
    gridReread.mockClear();

    switchTo('scene-b', 1);
    await aTick();

    expect(hubs).toHaveLength(1);
    expect(gridReread.mock.calls).toEqual([['scene-b']]);
  });

  it('Shows a scene that arrives during an outage as degraded at once', async () => {
    await renderWall();
    act(() => hubs.forEach(({ callbacks }) => callbacks.onStateChange?.('degraded')));

    switchTo('scene-b', 1);
    await aTick();

    expect(screen.getByTestId('scene')).toHaveTextContent('scene-b degraded');
    expect(gridReread).not.toHaveBeenCalled();
  });

  it('Reads the wall again once per connect, the first one included', async () => {
    await renderWall();

    act(() => hubs.forEach(({ callbacks }) => callbacks.onStateChange?.('connected')));
    expect(refetchWall).toHaveBeenCalledTimes(1);

    act(() => {
      for (const { callbacks } of hubs) {
        callbacks.onStateChange?.('degraded');
        callbacks.onStateChange?.('connected');
        callbacks.onReconnected?.();
      }
    });
    expect(refetchWall).toHaveBeenCalledTimes(2);
  });

  it('Closes the connection when the page is left', async () => {
    const page = await renderWall();
    const [...opened] = hubs;

    page.unmount();

    for (const hub of opened) expect(hub.stop).toHaveBeenCalledTimes(1);
  });
});
