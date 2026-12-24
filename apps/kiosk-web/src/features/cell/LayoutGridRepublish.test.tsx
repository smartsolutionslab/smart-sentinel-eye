import { describe, it, expect, vi, beforeEach } from 'vitest';
import { act, render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { Provider } from 'react-redux';
import type { Layout } from '@smart-sentinel-eye/shared/api/layouts.api';
import type { UseLayoutLifecycleOptions } from '../revocation/useLayoutLifecycle';
import { store } from '../../app/store';
import { layoutOf, tileAt } from './layoutGridGapFixtures';
import { archivedFrame, deferredRefetchResult, publishedFrame, refetchResult } from './layoutFrameFixtures';
import { withCurrentData } from '../../test/withCurrentData';

const h = vi.hoisted(() => ({
  layoutQuery: vi.fn(),
  overlayQuery: vi.fn(),
  snapshotQuery: vi.fn(),
  navigate: vi.fn(),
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

interface PageProps {
  onUnavailable?: () => void;
  headerTitle?: string;
}

function page(props: PageProps = {}) {
  return (
    <Provider store={store}>
      <MemoryRouter>
        <LayoutGrid layoutIdentifier="cam-1" onUnavailable={props.onUnavailable} headerTitle={props.headerTitle} />
      </MemoryRouter>
    </Provider>
  );
}

function wallPage(onUnavailable: () => void) {
  return page({ onUnavailable, headerTitle: 'Line 3 rotation' });
}

function serve(result: { data?: unknown; isLoading?: boolean; error?: unknown; fulfilledTimeStamp?: number }) {
  h.layoutQuery.mockReturnValue({ data: undefined, isLoading: false, error: undefined, refetch, ...result });
}

const published = () => layoutOf([tileAt(0, 0)]);
const archived = () => layoutOf([tileAt(0, 0)], { state: 'Archived' });
const bothArchived = (): Layout => {
  const layout = republished();
  return { ...layout, revisions: layout.revisions.map((revision) => ({ ...revision, state: 'Archived' })) };
};
function republished(): Layout {
  const first = layoutOf([tileAt(0, 0)], { state: 'Archived' });
  const second = layoutOf([tileAt(0, 0), tileAt(0, 1)], { cols: 2 });
  return {
    ...second,
    revisions: [first.revisions[0]!, { ...second.revisions[0]!, revisionIdentifier: 'r2', revisionNumber: 2 }],
  };
}

const tilesShown = () =>
  screen.getAllByTestId('layout-tile').map((tile) => tile.getAttribute('data-camera-identifier'));
const revisionTwoTiles = ['cam-0-0', 'cam-0-1'];

describe('LayoutGrid — a republish and a withdrawal, told apart by a re-read', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    h.lifecycle = undefined;
    let requests = 0;
    refetch.mockImplementation(() => refetchResult(`q${++requests}`));
    h.overlayQuery.mockReturnValue({ data: undefined });
    h.snapshotQuery.mockReturnValue({ data: undefined, refetch: vi.fn() });
  });

  it('Stays on a republished layout when the superseded revision’s archive frame arrives first, and shows the new revision', () => {
    serve({ data: published() });
    const view = render(page());

    act(() => {
      h.lifecycle?.onArchived?.(archivedFrame('cam-1', 1));
    });
    expect(refetch).toHaveBeenCalledTimes(1);
    expect(h.navigate).not.toHaveBeenCalled();

    serve({ data: republished() });
    view.rerender(page());
    act(() => {
      h.lifecycle?.onPublished?.(publishedFrame('cam-1', 2));
    });
    serve({ data: republished() });
    view.rerender(page());

    expect(h.navigate).not.toHaveBeenCalled();
    expect(tilesShown()).toEqual(revisionTwoTiles);
  });

  it('Stays on a republished layout when the new revision’s publish frame arrives before the superseded revision’s archive frame', () => {
    serve({ data: published() });
    const view = render(page());

    act(() => {
      h.lifecycle?.onPublished?.(publishedFrame('cam-1', 2));
    });
    expect(refetch).toHaveBeenCalled();
    serve({ data: republished() });
    view.rerender(page());
    expect(tilesShown()).toEqual(revisionTwoTiles);

    act(() => {
      h.lifecycle?.onArchived?.(archivedFrame('cam-1', 1));
    });

    expect(h.navigate).not.toHaveBeenCalled();
  });

  it('Stays on a republished layout when every frame arrives twice and an archive copy arrives after the new revision is shown', () => {
    serve({ data: published() });
    const view = render(page());

    const frames = [
      () => h.lifecycle?.onPublished?.(publishedFrame('cam-1', 2)),
      () => h.lifecycle?.onArchived?.(archivedFrame('cam-1', 1)),
      () => h.lifecycle?.onPublished?.(publishedFrame('cam-1', 2)),
      () => h.lifecycle?.onArchived?.(archivedFrame('cam-1', 1)),
    ];
    for (const fire of frames) {
      act(fire);
      serve({ data: republished() });
      view.rerender(page());
    }

    expect(h.navigate).not.toHaveBeenCalled();
    expect(tilesShown()).toEqual(revisionTwoTiles);
    expect(refetch.mock.calls.length).toBeGreaterThanOrEqual(1);
    expect(refetch.mock.calls.length).toBeLessThanOrEqual(4);
  });

  it('Leaves for the picker only once the re-read an archive frame asked for finds no Published revision', () => {
    serve({ data: published() });
    const view = render(page());

    act(() => {
      h.lifecycle?.onArchived?.(archivedFrame('cam-1', 1));
    });
    expect(refetch).toHaveBeenCalledTimes(1);
    expect(h.navigate).not.toHaveBeenCalled();

    serve({ data: archived() });
    view.rerender(page());

    expect(h.navigate).toHaveBeenCalledTimes(1);
    expect(h.navigate).toHaveBeenCalledWith('/', { replace: true });
  });

  it('Re-reads on an archive frame for a revision it is not showing, and leaves when no revision is Published', () => {
    serve({ data: published() });
    const view = render(page());

    act(() => {
      h.lifecycle?.onArchived?.(archivedFrame('cam-1', 2));
    });
    expect(refetch).toHaveBeenCalledTimes(1);
    expect(h.navigate).not.toHaveBeenCalled();

    serve({ data: bothArchived() });
    view.rerender(page());

    expect(h.navigate).toHaveBeenCalledTimes(1);
  });

  it('A wall re-reads its layout on a publish frame and shows the new revision’s tile set under its own name', () => {
    const onUnavailable = vi.fn();
    serve({ data: published() });
    const view = render(wallPage(onUnavailable));

    act(() => {
      h.lifecycle?.onPublished?.(publishedFrame('cam-1', 2));
    });
    expect(refetch).toHaveBeenCalledTimes(1);
    serve({ data: republished() });
    view.rerender(wallPage(onUnavailable));

    expect(tilesShown()).toEqual(revisionTwoTiles);
    expect(screen.getByText('Line 3 rotation')).toBeInTheDocument();
    expect(onUnavailable).not.toHaveBeenCalled();
  });

  it('A wall shows the placeholder under its own name, and stays, once an archive frame’s re-read finds no Published revision', () => {
    const onUnavailable = vi.fn();
    serve({ data: published() });
    const view = render(wallPage(onUnavailable));

    act(() => {
      h.lifecycle?.onArchived?.(archivedFrame('cam-1', 1));
    });
    expect(refetch).toHaveBeenCalledTimes(1);
    expect(onUnavailable).not.toHaveBeenCalled();
    serve({ data: archived() });
    view.rerender(wallPage(onUnavailable));

    expect(screen.getByText('Layout is no longer available.')).toBeInTheDocument();
    expect(screen.getByText('Line 3 rotation')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Back to picker' })).not.toBeInTheDocument();
    expect(onUnavailable).toHaveBeenCalledTimes(1);
    expect(h.navigate).not.toHaveBeenCalled();
  });

  it('Re-reads once more when a publish frame’s re-read is answered by a read that was already in flight, and ends on the new revision', async () => {
    serve({ data: published(), fulfilledTimeStamp: 1 });
    const view = render(page());
    refetch.mockReturnValueOnce(refetchResult('q1', { requestId: 'q0', fulfilledTimeStamp: 2 }));

    await act(async () => {
      h.lifecycle?.onPublished?.(publishedFrame('cam-1', 2));
    });
    serve({ data: published(), fulfilledTimeStamp: 2 });
    view.rerender(page());

    expect(tilesShown()).toEqual(['cam-0-0']);
    expect(h.navigate).not.toHaveBeenCalled();
    expect(refetch).toHaveBeenCalledTimes(2);

    serve({ data: republished(), fulfilledTimeStamp: 3 });
    view.rerender(page());

    expect(tilesShown()).toEqual(revisionTwoTiles);
    expect(h.navigate).not.toHaveBeenCalled();
  });

  it('Does not re-read after it has unmounted when a folded re-read answers late', async () => {
    serve({ data: published() });
    const view = render(page());
    const deferred = deferredRefetchResult('q1');
    refetch.mockReturnValueOnce(deferred.result);

    await act(async () => {
      h.lifecycle?.onArchived?.(archivedFrame('cam-1', 1));
    });
    expect(refetch).toHaveBeenCalledTimes(1);

    view.unmount();
    await act(async () => {
      deferred.answer({ requestId: 'q0', fulfilledTimeStamp: 2 });
    });

    expect(refetch).toHaveBeenCalledTimes(1);
  });

  it('Neither re-reads nor leaves on a publish or archive frame that names another layout', () => {
    serve({ data: published() });
    render(page());

    act(() => {
      h.lifecycle?.onPublished?.(publishedFrame('other', 4));
      h.lifecycle?.onArchived?.(archivedFrame('other', 3));
    });

    expect(refetch).not.toHaveBeenCalled();
    expect(h.navigate).not.toHaveBeenCalled();
  });
});
