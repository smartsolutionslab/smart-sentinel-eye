import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { Provider } from 'react-redux';
import type { UseLayoutLifecycleOptions } from '../revocation/useLayoutLifecycle';
import { store } from '../../app/store';
import { layoutOf, tileAt } from './layoutGridGapFixtures';

const h = vi.hoisted(() => ({
  layoutQuery: vi.fn(),
  overlayQuery: vi.fn(),
  snapshotQuery: vi.fn(),
  navigate: vi.fn(),
  logResilienceEvent: vi.fn(),
}));

vi.mock('@smart-sentinel-eye/shared/api/layouts.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/layouts.api')>();
  return { ...actual, useGetLayoutQuery: (...args: unknown[]) => h.layoutQuery(...args) };
});
vi.mock('@smart-sentinel-eye/shared/api/overlays.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/overlays.api')>();
  return { ...actual, useGetOverlayQuery: (...args: unknown[]) => h.overlayQuery(...args) };
});
vi.mock('@smart-sentinel-eye/shared/api/systemVariables.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/systemVariables.api')>();
  return { ...actual, useGetOverlaySnapshotQuery: (...args: unknown[]) => h.snapshotQuery(...args) };
});
vi.mock('@smart-sentinel-eye/shared/observability/resilienceLog', () => ({
  logResilienceEvent: (...args: unknown[]) => h.logResilienceEvent(...args),
}));
vi.mock('react-oidc-context', () => ({
  useAuth: () => ({ isAuthenticated: true, user: { access_token: 'token-1' } }),
}));
vi.mock('react-router-dom', async (importOriginal) => {
  const actual = await importOriginal<typeof import('react-router-dom')>();
  return { ...actual, useNavigate: () => h.navigate };
});
vi.mock('../revocation/useLayoutLifecycle', () => ({
  useLayoutLifecycle: (_options: UseLayoutLifecycleOptions) => ({ degraded: false }),
}));
vi.mock('./CameraTile', () => ({ CameraTile: () => <div data-testid="camera-tile" /> }));

const { LayoutGrid } = await import('./LayoutGrid');

const refetch = vi.fn();

function page(onUnavailable?: () => void, layoutIdentifier = 'cam-1') {
  return (
    <Provider store={store}>
      <MemoryRouter>
        <LayoutGrid layoutIdentifier={layoutIdentifier} onUnavailable={onUnavailable} />
      </MemoryRouter>
    </Provider>
  );
}

function serve(result: {
  data?: unknown;
  currentData?: unknown;
  isLoading?: boolean;
  isFetching?: boolean;
  error?: unknown;
}) {
  h.layoutQuery.mockReturnValue({ data: undefined, isLoading: false, error: undefined, refetch, ...result });
}

const published = () => layoutOf([tileAt(0, 0), tileAt(0, 1)], { cols: 2 });
const failed = () => ({ status: 502 });
const fallbackText = 'Layout is no longer available.';

async function advance(ms: number) {
  await vi.advanceTimersByTimeAsync(ms);
}

describe('LayoutGrid — a failed refetch', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    vi.useFakeTimers();
    vi.spyOn(Math, 'random').mockReturnValue(0.5);
    refetch.mockImplementation(() => Promise.resolve());
    h.overlayQuery.mockReturnValue({ data: undefined });
    h.snapshotQuery.mockReturnValue({ data: undefined, refetch: vi.fn() });
  });

  afterEach(() => {
    vi.useRealTimers();
    vi.restoreAllMocks();
  });

  it('Keeps the rendered grid and its tiles mounted when a background refetch fails', () => {
    const onUnavailable = vi.fn();
    const data = published();
    serve({ data });
    const view = render(page(onUnavailable));
    const before = screen.getAllByTestId('camera-tile');
    expect(before).toHaveLength(2);

    serve({ data, error: failed() });
    view.rerender(page(onUnavailable));

    expect(screen.getByTestId('layout-grid')).toBeInTheDocument();
    const after = screen.getAllByTestId('camera-tile');
    expect(after).toHaveLength(2);
    after.forEach((tile, index) => expect(tile).toBe(before[index]));
    expect(screen.queryByText(fallbackText)).not.toBeInTheDocument();
    expect(onUnavailable).not.toHaveBeenCalled();
  });

  it('Re-reads a layout that failed with nothing to show on the 0, 2, 5, 10 and 30 second ladder, and keeps going every 30 seconds', async () => {
    serve({ error: failed() });
    render(page());

    await advance(0);
    expect(refetch).toHaveBeenCalledTimes(1);
    await advance(1_999);
    expect(refetch).toHaveBeenCalledTimes(1);
    await advance(1);
    expect(refetch).toHaveBeenCalledTimes(2);
    await advance(5_000);
    expect(refetch).toHaveBeenCalledTimes(3);
    await advance(10_000);
    expect(refetch).toHaveBeenCalledTimes(4);
    await advance(30_000);
    expect(refetch).toHaveBeenCalledTimes(5);
    await advance(30_000);
    expect(refetch).toHaveBeenCalledTimes(6);
    await advance(30_000);
    expect(refetch).toHaveBeenCalledTimes(7);
  });

  it('Stops re-reading and renders the layout once a re-read succeeds', async () => {
    serve({ error: failed() });
    const view = render(page());
    await advance(0);
    await advance(2_000);
    expect(refetch).toHaveBeenCalledTimes(2);

    serve({ data: published() });
    view.rerender(page());
    await advance(120_000);

    expect(refetch).toHaveBeenCalledTimes(2);
    expect(screen.getByTestId('layout-grid')).toBeInTheDocument();
  });

  it('Stops re-reading when it unmounts', async () => {
    serve({ error: failed() });
    const view = render(page());
    await advance(0);
    expect(refetch).toHaveBeenCalledTimes(1);

    view.unmount();
    await advance(120_000);

    expect(refetch).toHaveBeenCalledTimes(1);
  });

  it('Logs when it starts re-reading and when the layout recovers', async () => {
    serve({ error: failed() });
    const view = render(page());
    await advance(0);
    await advance(2_000);

    serve({ data: published() });
    view.rerender(page());
    await advance(1_000);

    const calls = h.logResilienceEvent.mock.calls;
    const retrying = calls.filter((call) => call[1] === 'failed→retrying');
    const recovered = calls.filter((call) => call[1] === 'retrying→recovered');
    expect(retrying).toHaveLength(1);
    expect(retrying[0]).toEqual([
      'query',
      'failed→retrying',
      expect.objectContaining({ query: 'layout', identifier: 'cam-1' }),
    ]);
    expect(recovered).toHaveLength(1);
    expect(recovered[0]).toEqual([
      'query',
      'retrying→recovered',
      expect.objectContaining({ query: 'layout', identifier: 'cam-1' }),
    ]);
  });

  it('Neither a new error on each failed attempt nor a render with the error briefly absent restarts the ladder', async () => {
    serve({ error: failed() });
    const view = render(page());
    await advance(0);
    expect(refetch).toHaveBeenCalledTimes(1);

    serve({ error: failed() });
    view.rerender(page());
    serve({ data: undefined, error: undefined });
    view.rerender(page());
    serve({ error: failed() });
    view.rerender(page());

    await advance(1_999);
    expect(refetch).toHaveBeenCalledTimes(1);
    await advance(1);
    expect(refetch).toHaveBeenCalledTimes(2);
  });

  it('Does not re-read on the ladder while it holds data, even with the refetch in error', async () => {
    serve({ data: published(), error: failed() });
    render(page());

    await advance(120_000);

    expect(refetch).not.toHaveBeenCalled();
  });

  it('Shows the unavailable fallback with its action, not the loading screen, while a ladder retry is in flight after a failed first load', async () => {
    // RTK's actual shape: isLoading is true again on every retry while nothing has loaded.
    serve({ error: failed(), isLoading: true, isFetching: true });
    render(page());
    await advance(0);

    expect(screen.queryByText('Loading camera…')).not.toBeInTheDocument();
    expect(screen.getByText(fallbackText)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Back to picker' })).toBeInTheDocument();
  });

  it('Does not render the previous layout under a new identifier whose load failed, and starts the ladder for it', async () => {
    const layoutA = published();
    serve({ data: layoutA, currentData: layoutA });
    const view = render(page(undefined, 'cam-a'));
    expect(screen.getByTestId('layout-grid')).toBeInTheDocument();

    // RTK keeps `data` as the latest result for any argument; only `currentData` is per-argument.
    serve({ data: layoutA, currentData: undefined, error: failed(), isFetching: true });
    view.rerender(page(undefined, 'cam-b'));
    await advance(0);

    expect(screen.queryByTestId('layout-grid')).not.toBeInTheDocument();
    expect(refetch).toHaveBeenCalledTimes(1);
  });

  it.each([
    ['at its lowest', 0, 0.8],
    ['at its highest', 0.999999, 1.2],
  ])(
    'Keeps each retry delay within 20 percent of the ladder value with the random draw %s',
    async (_label, draw, factor) => {
      vi.spyOn(Math, 'random').mockReturnValue(draw);
      serve({ error: failed() });
      render(page());
      const ladder = [0, 2_000, 5_000, 10_000, 30_000, 30_000];
      let fired = 0;
      for (const base of ladder) {
        const delay = Math.round(base * factor);
        if (delay > 0) {
          await advance(delay - 1);
          expect(refetch).toHaveBeenCalledTimes(fired);
          await advance(1);
        } else {
          await advance(0);
        }
        fired += 1;
        expect(refetch).toHaveBeenCalledTimes(fired);
      }
    },
  );

  it('Restarts the ladder at zero and logs a second failed-to-retrying when a recovery is followed by a fresh failure', async () => {
    serve({ error: failed() });
    const view = render(page());
    await advance(0);
    await advance(2_000);
    expect(refetch).toHaveBeenCalledTimes(2);

    serve({ data: published() });
    view.rerender(page());
    await advance(1_000);
    refetch.mockClear();

    serve({ error: failed() });
    view.rerender(page());
    await advance(0);

    expect(refetch).toHaveBeenCalledTimes(1);
    const retrying = h.logResilienceEvent.mock.calls.filter((call) => call[1] === 'failed→retrying');
    expect(retrying).toHaveLength(2);
  });
});
