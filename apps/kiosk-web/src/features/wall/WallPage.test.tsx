import { describe, it, expect, vi, beforeEach } from 'vitest';
import { act, render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { Provider } from 'react-redux';
import { store } from '../../app/store';

/**
 * Spec 258 US1, T014 (tasks.md). Neither `WallPage.tsx` nor
 * `apps/shared/src/api/walls.api.ts` exist yet — this file is RED on import
 * failure, which is the acceptable "red for missing types" form (T016).
 *
 * Once built (plan.md §6.3), `WallPage` does `GET /walls/{id}` and renders
 * the showing layout's grid (`<LayoutGrid layoutIdentifier={showing}
 * key={showing}>`), subscribes to `WallSceneChanged`, discards frames whose
 * `sceneVersion` is not strictly greater than the one currently rendered
 * (US1-16), and re-reads the wall on hub reconnect (US1-17) — mirroring
 * `CellPage`'s `onReconnected: () => { void refetch(); }`.
 */

const getWallMock = vi.fn();
const navigateMock = vi.fn();

// Captures the callbacks WallPage hands to the (long-lived) hub client, so a
// test can fire a synthetic WallSceneChanged frame post-render — the same
// technique CellPage.test.tsx uses for onOverlayHighlightChanged.
let capturedCallbacks: Record<string, (...args: unknown[]) => void> = {};

vi.mock('@smart-sentinel-eye/shared/api/walls.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/walls.api')>();
  return {
    ...actual,
    useGetWallQuery: (...args: unknown[]) => getWallMock(...args),
  };
});

vi.mock('react-oidc-context', () => ({
  useAuth: () => ({
    isAuthenticated: true,
    user: { access_token: 'fake-token' },
  }),
}));

vi.mock('@smart-sentinel-eye/shared/realtime/layoutHub', () => ({
  createLayoutHubClient: (_config: unknown, callbacks: Record<string, (...args: unknown[]) => void>) => {
    capturedCallbacks = callbacks;
    return {
      start: () => Promise.resolve(),
      stop: () => Promise.resolve(),
      state: () => 'Connected',
    };
  },
}));

vi.mock('react-router-dom', async (importOriginal) => {
  const actual = await importOriginal<typeof import('react-router-dom')>();
  return {
    ...actual,
    useParams: () => ({ wallIdentifier: 'wall-1' }),
    useNavigate: () => navigateMock,
  };
});

// Which scene the page shows is the prop it hands to the grid.
vi.mock('../cell/LayoutGrid', () => ({
  LayoutGrid: ({ headerTitle, layoutIdentifier }: { headerTitle: string; layoutIdentifier: string }) => (
    <>
      <h1>{headerTitle}</h1>
      <p data-testid="scene">{layoutIdentifier}</p>
    </>
  ),
}));

const { WallPage } = await import('./WallPage');

interface Wall {
  wallIdentifier: string;
  version: number;
  fab: string;
  name: string;
  scenes: string[];
  showing: string;
  sceneVersion: number;
}

function wall(overrides: Partial<Wall> = {}): Wall {
  return {
    wallIdentifier: 'wall-1',
    version: 0,
    fab: 'munich',
    name: 'Line 3 rotation',
    scenes: ['scene-a', 'scene-b'],
    showing: 'scene-a',
    sceneVersion: 0,
    ...overrides,
  };
}

function mockWall(data: Wall, refetch = vi.fn()) {
  getWallMock.mockReturnValue({ data, isLoading: false, error: undefined, refetch });
}

function renderPage() {
  return render(
    <Provider store={store}>
      <MemoryRouter>
        <WallPage />
      </MemoryRouter>
    </Provider>,
  );
}

describe('WallPage', () => {
  beforeEach(() => {
    getWallMock.mockReset();
    navigateMock.mockReset();
    capturedCallbacks = {};
  });

  it('Renders the showing scene for the current wall', () => {
    mockWall(wall());

    renderPage();

    expect(getWallMock).toHaveBeenCalledWith('wall-1', expect.anything());
    expect(screen.getByText('Line 3 rotation')).toBeInTheDocument();
    expect(screen.getByTestId('scene')).toHaveTextContent('scene-a');
  });

  it('Discards a WallSceneChanged frame whose sceneVersion is not greater than the one rendered (US1-16)', () => {
    mockWall(wall({ showing: 'scene-a', sceneVersion: 5 }));
    renderPage();

    act(() => {
      capturedCallbacks.onWallSceneChanged?.({ wall: 'wall-1', showing: 'scene-b', sceneVersion: 4 });
    });

    expect(screen.getByText('Line 3 rotation')).toBeInTheDocument();
    expect(screen.getByTestId('scene')).toHaveTextContent('scene-a');
  });

  it('Applies a WallSceneChanged frame whose sceneVersion is strictly greater (US1-3)', () => {
    mockWall(wall({ showing: 'scene-a', sceneVersion: 0 }));
    renderPage();

    act(() => {
      capturedCallbacks.onWallSceneChanged?.({ wall: 'wall-1', showing: 'scene-b', sceneVersion: 1 });
    });

    expect(screen.getByTestId('scene')).toHaveTextContent('scene-b');
  });

  it('Re-reads the wall when the hub reconnects (US1-17)', () => {
    const refetch = vi.fn(() => Object.assign(Promise.resolve({ requestId: 'r1' }), { requestId: 'r1' }));
    mockWall(wall(), refetch);
    renderPage();

    act(() => {
      capturedCallbacks.onReconnected?.();
    });

    expect(refetch).toHaveBeenCalled();
  });
});
