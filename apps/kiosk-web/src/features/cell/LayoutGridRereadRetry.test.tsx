import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act, render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { Provider } from 'react-redux';
import type { Layout } from '@smart-sentinel-eye/shared/api/layouts.api';
import type { UseLayoutLifecycleOptions } from '../revocation/useLayoutLifecycle';
import { store } from '../../app/store';
import { layoutOf, tileAt } from './layoutGridGapFixtures';
import { archivedFrame, refetchResult } from './layoutFrameFixtures';
import { withCurrentData } from '../../test/withCurrentData';

const h = vi.hoisted(() => ({
  layoutQuery: vi.fn(),
  overlayQuery: vi.fn(),
  snapshotQuery: vi.fn(),
  navigate: vi.fn(),
  logResilienceEvent: vi.fn(),
  lifecycle: undefined as UseLayoutLifecycleOptions | undefined,
}));

vi.mock('@smart-sentinel-eye/shared/api/layouts.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/layouts.api')>();
  return { ...actual, useGetLayoutQuery: (...args: unknown[]) => h.layoutQuery(...args) };
});
vi.mock('@smart-sentinel-eye/shared/api/overlays.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/overlays.api')>();
  return { ...actual, useGetOverlayQuery: (...args: unknown[]) => withCurrentData(h.overlayQuery(...args)) };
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
  useLayoutLifecycle: (options: UseLayoutLifecycleOptions) => {
    h.lifecycle = options;
    return { degraded: false };
  },
}));
vi.mock('./CameraTile', () => ({ CameraTile: () => <div data-testid="camera-tile" /> }));

const { LayoutGrid } = await import('./LayoutGrid');

const refetch = vi.fn();

function page() {
  return (
    <Provider store={store}>
      <MemoryRouter>
        <LayoutGrid layoutIdentifier="cam-1" />
      </MemoryRouter>
    </Provider>
  );
}

function serve(result: { data?: unknown; error?: unknown; fulfilledTimeStamp?: number }) {
  h.layoutQuery.mockReturnValue({ data: undefined, isLoading: false, error: undefined, refetch, ...result });
}

const published = () => layoutOf([tileAt(0, 0)]);
const archived = () => layoutOf([tileAt(0, 0)], { state: 'Archived' });
function republished(): Layout {
  const first = layoutOf([tileAt(0, 0)], { state: 'Archived' });
  const second = layoutOf([tileAt(0, 0), tileAt(0, 1)], { cols: 2 });
  return {
    ...second,
    revisions: [first.revisions[0]!, { ...second.revisions[0]!, revisionIdentifier: 'r2', revisionNumber: 2 }],
  };
}

const failed = () => ({ status: 502 });
const tilesShown = () =>
  screen.getAllByTestId('layout-tile').map((tile) => tile.getAttribute('data-camera-identifier'));

async function advance(ms: number) {
  await vi.advanceTimersByTimeAsync(ms);
}

function fireArchive() {
  act(() => {
    h.lifecycle?.onArchived?.(archivedFrame('cam-1', 1));
  });
}

async function startFailedReread() {
  serve({ data: published(), fulfilledTimeStamp: 1 });
  const view = render(page());
  fireArchive();
  expect(refetch).toHaveBeenCalledTimes(1);
  expect(h.navigate).not.toHaveBeenCalled();

  serve({ data: published(), error: failed(), fulfilledTimeStamp: 1 });
  view.rerender(page());
  return view;
}

async function reachThirdCall() {
  await advance(0);
  expect(refetch).toHaveBeenCalledTimes(2);
  await advance(1_999);
  expect(refetch).toHaveBeenCalledTimes(2);
  await advance(1);
  expect(refetch).toHaveBeenCalledTimes(3);
}

describe('LayoutGrid — a re-read that a frame asked for and that failed', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    vi.useFakeTimers();
    vi.spyOn(Math, 'random').mockReturnValue(0.5);
    h.lifecycle = undefined;
    let requests = 0;
    refetch.mockImplementation(() => refetchResult(`q${++requests}`));
    h.overlayQuery.mockReturnValue({ data: undefined });
    h.snapshotQuery.mockReturnValue({ data: undefined, refetch: vi.fn() });
  });

  afterEach(() => {
    vi.useRealTimers();
    vi.restoreAllMocks();
  });

  it('Keeps the grid and re-reads on the ladder when the re-read an archive frame asked for fails', async () => {
    await startFailedReread();

    await advance(0);
    expect(refetch).toHaveBeenCalledTimes(2);
    await advance(1_999);
    expect(refetch).toHaveBeenCalledTimes(2);
    await advance(1);
    expect(refetch).toHaveBeenCalledTimes(3);
    await advance(5_000);
    expect(refetch).toHaveBeenCalledTimes(4);

    expect(screen.getAllByTestId('layout-tile')).toHaveLength(1);
    expect(screen.queryByText('Layout is no longer available.')).not.toBeInTheDocument();
    expect(h.navigate).not.toHaveBeenCalled();
  });

  it('Leaves for the picker once a retried re-read finds no Published revision, and re-reads no more', async () => {
    const view = await startFailedReread();
    await reachThirdCall();

    serve({ data: archived(), fulfilledTimeStamp: 2 });
    view.rerender(page());

    expect(h.navigate).toHaveBeenCalledTimes(1);
    expect(h.navigate).toHaveBeenCalledWith('/', { replace: true });
    await advance(120_000);
    expect(refetch).toHaveBeenCalledTimes(3);
  });

  it('Stops re-reading and shows the new revision once a retried re-read answers with the layout still published, and logs the episode', async () => {
    const view = await startFailedReread();
    await reachThirdCall();

    serve({ data: republished(), fulfilledTimeStamp: 2 });
    view.rerender(page());
    await advance(120_000);

    expect(refetch).toHaveBeenCalledTimes(3);
    expect(tilesShown()).toEqual(['cam-0-0', 'cam-0-1']);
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

  it('Does not re-read on the ladder for a later failure once the frame’s re-read has been answered', async () => {
    serve({ data: published(), fulfilledTimeStamp: 1 });
    const view = render(page());
    fireArchive();
    expect(h.navigate).not.toHaveBeenCalled();

    serve({ data: published(), fulfilledTimeStamp: 2 });
    view.rerender(page());
    serve({ data: published(), error: failed(), fulfilledTimeStamp: 2 });
    view.rerender(page());
    await advance(120_000);

    expect(refetch).toHaveBeenCalledTimes(1);
  });

  it('Keeps owing the re-read after a folded one is re-issued, so its failure is retried on the ladder', async () => {
    serve({ data: published(), fulfilledTimeStamp: 1 });
    const view = render(page());
    refetch.mockReturnValueOnce(refetchResult('q1', { requestId: 'q0', fulfilledTimeStamp: 2 }));

    await act(async () => {
      h.lifecycle?.onArchived?.(archivedFrame('cam-1', 1));
    });
    expect(refetch).toHaveBeenCalledTimes(2);

    serve({ data: published(), error: failed(), fulfilledTimeStamp: 2 });
    view.rerender(page());
    await advance(0);

    expect(refetch).toHaveBeenCalledTimes(3);
  });

  it('Re-reads on the ladder when the re-read a hub reconnect asked for fails', async () => {
    serve({ data: published(), fulfilledTimeStamp: 1 });
    const view = render(page());
    act(() => {
      h.lifecycle?.onReconnected?.();
    });
    expect(refetch).toHaveBeenCalledTimes(1);

    serve({ data: published(), error: failed(), fulfilledTimeStamp: 1 });
    view.rerender(page());
    await advance(0);

    expect(refetch).toHaveBeenCalledTimes(2);
    expect(screen.getAllByTestId('layout-tile')).toHaveLength(1);
  });

  it('Retries the frame’s re-read when the frame landed after the store fulfilled but before the render that shows it', async () => {
    serve({ data: published(), fulfilledTimeStamp: 1 });
    const view = render(page());
    const staleLifecycle = h.lifecycle;

    serve({ data: published(), fulfilledTimeStamp: 2 });
    act(() => {
      staleLifecycle?.onArchived?.(archivedFrame('cam-1', 1));
    });
    expect(refetch).toHaveBeenCalledTimes(1);

    serve({ data: published(), error: failed(), fulfilledTimeStamp: 2 });
    view.rerender(page());
    await advance(120_000);

    expect(refetch.mock.calls.length).toBeGreaterThan(1);
  });
});
