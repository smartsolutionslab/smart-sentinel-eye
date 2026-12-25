import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { Provider } from 'react-redux';
import { store } from '../../app/store';

const getWallMock = vi.fn();
const navigateMock = vi.fn();

vi.mock('@smart-sentinel-eye/shared/api/walls.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/walls.api')>();
  return { ...actual, useGetWallQuery: (...args: unknown[]) => getWallMock(...args) };
});

vi.mock('@smart-sentinel-eye/shared/observability/resilienceLog', () => ({
  logResilienceEvent: vi.fn(),
}));

vi.mock('react-oidc-context', () => ({
  useAuth: () => ({ isAuthenticated: true, user: { access_token: 'fake-token' } }),
}));

vi.mock('@smart-sentinel-eye/shared/realtime/layoutHub', () => ({
  createLayoutHubClient: () => ({
    start: () => Promise.resolve(),
    stop: () => Promise.resolve(),
    state: () => 'Connected',
  }),
}));

vi.mock('react-router-dom', async (importOriginal) => {
  const actual = await importOriginal<typeof import('react-router-dom')>();
  return { ...actual, useParams: () => ({ wallIdentifier: 'wall-1' }), useNavigate: () => navigateMock };
});

const { WallPage } = await import('./WallPage');

const wall = {
  wallIdentifier: 'wall-1',
  version: 0,
  fab: 'munich',
  name: 'Line 3 rotation',
  scenes: ['scene-a', 'scene-b'],
  showing: 'scene-a',
  sceneVersion: 0,
};

function renderPage() {
  return render(
    <Provider store={store}>
      <MemoryRouter>
        <WallPage />
      </MemoryRouter>
    </Provider>,
  );
}

describe('WallPage — a wall that failed to load', () => {
  beforeEach(() => {
    getWallMock.mockReset();
    navigateMock.mockReset();
    vi.useFakeTimers();
    vi.spyOn(Math, 'random').mockReturnValue(0.5);
  });

  afterEach(() => {
    vi.useRealTimers();
    vi.restoreAllMocks();
  });

  it('Re-reads a wall that failed with nothing to show on the same ladder until it arrives', async () => {
    const refetch = vi.fn(() => Promise.resolve());
    getWallMock.mockReturnValue({ data: undefined, isLoading: false, error: { status: 502 }, refetch });
    const view = renderPage();

    await vi.advanceTimersByTimeAsync(0);
    expect(refetch).toHaveBeenCalledTimes(1);
    await vi.advanceTimersByTimeAsync(1_999);
    expect(refetch).toHaveBeenCalledTimes(1);
    await vi.advanceTimersByTimeAsync(1);
    expect(refetch).toHaveBeenCalledTimes(2);

    getWallMock.mockReturnValue({ data: wall, isLoading: false, error: undefined, refetch });
    view.rerender(
      <Provider store={store}>
        <MemoryRouter>
          <WallPage />
        </MemoryRouter>
      </Provider>,
    );
    await vi.advanceTimersByTimeAsync(120_000);

    expect(refetch).toHaveBeenCalledTimes(2);
    expect(screen.getByText('Line 3 rotation')).toBeInTheDocument();
  });

  it('Keeps the wall and reads it again on the ladder when the read after a reconnect fails', async () => {
    const refetch = vi.fn(() => Promise.resolve());
    getWallMock.mockReturnValue({ data: wall, isLoading: false, error: { status: 502 }, refetch });
    renderPage();

    await vi.advanceTimersByTimeAsync(0);
    expect(refetch).toHaveBeenCalledTimes(1);
    await vi.advanceTimersByTimeAsync(2_000);
    expect(refetch).toHaveBeenCalledTimes(2);
    expect(screen.getByText('Line 3 rotation')).toBeInTheDocument();
  });

  it('Shows the unavailable fallback with its Retry action, not the loading screen, while a ladder retry is in flight after a failed first load', async () => {
    getWallMock.mockReturnValue({
      data: undefined,
      isLoading: true,
      isFetching: true,
      error: { status: 502 },
      refetch: vi.fn(() => Promise.resolve()),
    });
    renderPage();
    await vi.advanceTimersByTimeAsync(0);

    expect(screen.queryByText('Loading wall…')).not.toBeInTheDocument();
    expect(screen.getByText('Wall is no longer available.')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Retry' })).toBeInTheDocument();
  });
});
