import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { act, render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { Provider } from 'react-redux';
import type { LayoutHubCallbacks } from '@smart-sentinel-eye/shared/realtime/layoutHub';
import { store } from '../../app/store';
import { layoutOf, overlayOf, textEl, tileAt } from '../cell/layoutGridGapFixtures';
import { withCurrentData } from '../../test/withCurrentData';

const h = vi.hoisted(() => ({
  hub: undefined as LayoutHubCallbacks | undefined,
  overlayByScene: {} as Record<string, string>,
  loadingScenes: new Set<string>(),
}));

vi.mock('@smart-sentinel-eye/shared/api/walls.api', async (importOriginal) => {
  const refetch = () => Object.assign(Promise.resolve({ requestId: 'r1' }), { requestId: 'r1' });
  const data = { wall: 'wall-1', name: 'Line 3', showing: 'scene-a', sceneVersion: 0 };
  return {
    ...(await importOriginal<typeof import('@smart-sentinel-eye/shared/api/walls.api')>()),
    useGetWallQuery: () => ({ data, isLoading: false, error: undefined, refetch }),
  };
});
vi.mock('@smart-sentinel-eye/shared/api/layouts.api', async (importOriginal) => ({
  ...(await importOriginal<typeof import('@smart-sentinel-eye/shared/api/layouts.api')>()),
  useGetLayoutQuery: (scene: string) => {
    const isLoading = h.loadingScenes.has(scene);
    const tile = tileAt(0, 0, { cameraIdentifier: `camera-${scene}`, overlayIdentifier: h.overlayByScene[scene] });
    return { data: isLoading ? undefined : layoutOf([tile]), isLoading, error: undefined, refetch: vi.fn() };
  },
}));
vi.mock('@smart-sentinel-eye/shared/api/overlays.api', async (importOriginal) => ({
  ...(await importOriginal<typeof import('@smart-sentinel-eye/shared/api/overlays.api')>()),
  useGetOverlayQuery: () => withCurrentData(overlayOf([textEl({ text: 'Line 3' })])),
}));
vi.mock('@smart-sentinel-eye/shared/api/systemVariables.api', async (importOriginal) => ({
  ...(await importOriginal<typeof import('@smart-sentinel-eye/shared/api/systemVariables.api')>()),
  useGetOverlaySnapshotQuery: () => ({ data: undefined, refetch: vi.fn() }),
}));
vi.mock('@smart-sentinel-eye/shared/realtime/layoutHub', () => ({
  createLayoutHubClient: (_config: unknown, callbacks: LayoutHubCallbacks) => {
    h.hub = callbacks;
    return { start: () => Promise.resolve(), stop: () => Promise.resolve(), state: () => 'Connected' };
  },
}));
vi.mock('react-oidc-context', () => ({
  useAuth: () => ({ isAuthenticated: true, user: { access_token: 'token' } }),
}));
vi.mock('react-router-dom', async (importOriginal) => ({
  ...(await importOriginal<typeof import('react-router-dom')>()),
  useParams: () => ({ wallIdentifier: 'wall-1' }),
}));
vi.mock('../cell/CameraTile', () => ({ CameraTile: () => <div /> }));

const { WallPage } = await import('./WallPage');

const page = (
  <Provider store={store}>
    <MemoryRouter>
      <WallPage />
    </MemoryRouter>
  </Provider>
);

const highlight = (overlay: string, durationMs: number, fab = 'munich') =>
  act(() => h.hub?.onOverlayHighlightChanged?.({ overlay, fab, durationMs }));
const switchTo = (showing: string, sceneVersion: number) =>
  act(() => h.hub?.onWallSceneChanged?.({ wall: 'wall-1', showing, sceneVersion }));
const pass = (milliseconds: number) => act(() => vi.advanceTimersByTime(milliseconds));

const expectShown = (scene: string, lit: boolean) => {
  const tile = screen.getByTestId('layout-tile');
  expect(tile).toHaveAttribute('data-camera-identifier', `camera-${scene}`);
  expect(tile).toHaveAttribute('data-highlighted', String(lit));
};

describe('A highlight on a wall that changes its scene', () => {
  beforeEach(() => {
    vi.useFakeTimers();
    h.overlayByScene = { 'scene-a': 'overlay-a', 'scene-b': 'overlay-b' };
    h.loadingScenes.clear();
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  it('Lights the scene switched to when it arrived just before the switch', () => {
    render(page);

    highlight('overlay-b', 5000);
    expectShown('scene-a', false);
    switchTo('scene-b', 1);

    expectShown('scene-b', true);
  });

  it('Stays lit when both scenes show the overlay, and ends when it would have without the switch', () => {
    h.overlayByScene['scene-b'] = 'overlay-a';
    render(page);

    highlight('overlay-a', 5000);
    pass(3000);
    switchTo('scene-b', 1);

    expectShown('scene-b', true);
    pass(1990);
    expectShown('scene-b', true);
    pass(10);
    expectShown('scene-b', false);
  });

  it('Lights the new scene when it arrived while that scene was still loading', () => {
    h.loadingScenes.add('scene-b');
    render(page);

    switchTo('scene-b', 1);
    highlight('overlay-b', 5000);
    h.loadingScenes.clear();
    switchTo('scene-b', 2);

    expectShown('scene-b', true);
  });

  it('Does not light the new scene once it is over', () => {
    render(page);

    highlight('overlay-b', 5000);
    pass(5000);
    switchTo('scene-b', 1);

    expectShown('scene-b', false);
  });

  it("Does not light the new scene for another plant's highlight", () => {
    render(page);

    highlight('overlay-b', 5000, 'dresden');
    switchTo('scene-b', 1);

    expectShown('scene-b', false);
  });
});
