import { layoutsApi, useListLayoutsQuery } from '@smart-sentinel-eye/shared/api/layouts.api';
import { useListWallsQuery, type Wall } from '@smart-sentinel-eye/shared/api/walls.api';
import { ambiguousNamesOf, fabLabel } from '@smart-sentinel-eye/shared/format/fabLabel';
import { Button } from '@smart-sentinel-eye/shared/ui/primitives/Button';
import { useAuth } from 'react-oidc-context';
import { useDispatch } from 'react-redux';
import { useNavigate } from 'react-router-dom';
import type { AppDispatch } from '../../app/store';
import { FullScreen } from '../FullScreen';
import { useRetryUntilLoaded } from '../recovery/useRetryUntilLoaded';
import { LiveUpdatesBadge } from '../revocation/LiveUpdatesBadge';
import { useLayoutLifecycle } from '../revocation/useLayoutLifecycle';

/** Creating a wall sends no live update to the kiosks, so the picker asks for the walls while it is open. */
const WALL_POLL_MS = 30_000;

/**
 * Kiosk picker (spec 003 US2). Lists Published layouts and routes to
 * the cell view on tap. Live updates via the SignalR hub:
 * ``LayoutRevisionPublished`` invalidates the cache so the picker
 * picks up newly-published layouts within ~1 s. The degraded badge
 * (spec 011 FR-007) renders in every picker state, so an unattended
 * display always shows when live updates are down.
 */
export function PickerPage() {
  const auth = useAuth();
  const navigate = useNavigate();
  const dispatch = useDispatch<AppDispatch>();
  const { data, isLoading, error, refetch } = useListLayoutsQuery('Published');
  useRetryUntilLoaded({
    query: 'layout-list',
    identifier: 'Published',
    error,
    data,
    refetch,
    retryWhileHeld: true,
  });
  // Spec 258 US1: walls are listed alongside layouts. A wall's own scene
  // pointer moves via SignalR once the kiosk is on `/walls/:id` (WallPage);
  // the picker just needs the current list to route to one.
  const {
    data: walls,
    error: wallsError,
    refetch: refetchWalls,
  } = useListWallsQuery(undefined, {
    pollingInterval: WALL_POLL_MS,
  });
  useRetryUntilLoaded({
    query: 'wall-list',
    identifier: 'ALL',
    error: wallsError,
    data: walls,
    refetch: refetchWalls,
    retryWhileHeld: true,
  });

  // Not `refetch`: that does nothing while a read is running, and the running read can predate this change.
  const readLayoutsAgain = () => {
    dispatch(layoutsApi.util.invalidateTags([{ type: 'LayoutList', id: 'ALL' }]));
  };

  const { degraded } = useLayoutLifecycle({
    accessTokenFactory: () => auth.user?.access_token ?? '',
    enabled: auth.isAuthenticated,
    onPublished: readLayoutsAgain,
    onArchived: readLayoutsAgain,
  });

  return (
    <>
      <PickerBody
        // RTK reports loading again for every retry; the failure stays on screen until one succeeds.
        isLoading={isLoading && error === undefined}
        hasError={error !== undefined && data === undefined}
        published={data?.published ?? []}
        walls={walls ?? []}
        wallsFailed={wallsError !== undefined && walls === undefined}
        onRetry={() => void refetch()}
        onRetryWalls={() => void refetchWalls()}
        onOpen={(layoutIdentifier) => navigate(`/layouts/${layoutIdentifier}`)}
        onOpenWall={(wallIdentifier) => navigate(`/walls/${wallIdentifier}`)}
      />
      <LiveUpdatesBadge degraded={degraded} />
    </>
  );
}

interface PickerBodyProps {
  isLoading: boolean;
  hasError: boolean;
  published: { layoutIdentifier: string; fab: string; name: string; revisionNumber: number }[];
  walls: Wall[];
  wallsFailed: boolean;
  onRetry: () => void;
  onRetryWalls: () => void;
  onOpen: (layoutIdentifier: string) => void;
  onOpenWall: (wallIdentifier: string) => void;
}

function LoadFailure({ message, onRetry }: { message: string; onRetry: () => void }) {
  return (
    <div className="flex items-center gap-4">
      <p className="text-lg">{message}</p>
      <RetryButton onRetry={onRetry} />
    </div>
  );
}

function RetryButton({ onRetry }: { onRetry: () => void }) {
  return (
    <Button variant="secondary" size="touch" onClick={onRetry}>
      Retry
    </Button>
  );
}

function PickerBody({
  isLoading,
  hasError,
  published,
  walls,
  wallsFailed,
  onRetry,
  onRetryWalls,
  onOpen,
  onOpenWall,
}: PickerBodyProps) {
  if (isLoading) {
    return <FullScreen message="Loading layouts…" />;
  }
  if (hasError && walls.length === 0) {
    return <FullScreen message="Could not load layouts." action={<RetryButton onRetry={onRetry} />} />;
  }
  if (!hasError && !wallsFailed && published.length === 0 && walls.length === 0) {
    return (
      <FullScreen
        message="No layouts published yet."
        action={<p className="text-sm text-fg-muted">Ask your administrator to publish one.</p>}
      />
    );
  }

  const ambiguousLayouts = ambiguousNamesOf(published);
  const ambiguousWalls = ambiguousNamesOf(walls);

  return (
    <main className="min-h-screen bg-bg-base p-8">
      <h1 className="mb-6 text-3xl font-semibold">Pick a layout</h1>
      {hasError && <LoadFailure message="Could not load layouts." onRetry={onRetry} />}
      <ul className="grid grid-cols-1 gap-4 md:grid-cols-2 lg:grid-cols-3">
        {published.map((layout) => (
          <li key={layout.layoutIdentifier}>
            <button
              type="button"
              onClick={() => onOpen(layout.layoutIdentifier)}
              className="w-full rounded-lg border border-fg-muted/30 bg-bg-elevated p-6 text-left hover:border-accent"
            >
              <h2 className="text-xl font-medium">{fabLabel(layout, ambiguousLayouts)}</h2>
              <p className="mt-1 text-xs text-fg-muted">v{layout.revisionNumber}</p>
            </button>
          </li>
        ))}
      </ul>

      {(walls.length > 0 || wallsFailed) && (
        <>
          <h2 className="mb-6 mt-10 text-3xl font-semibold">Walls</h2>
          {wallsFailed && <LoadFailure message="Could not load walls." onRetry={onRetryWalls} />}
          <ul className="grid grid-cols-1 gap-4 md:grid-cols-2 lg:grid-cols-3">
            {walls.map((wall) => (
              <li key={wall.wallIdentifier}>
                <button
                  type="button"
                  onClick={() => onOpenWall(wall.wallIdentifier)}
                  className="w-full rounded-lg border border-fg-muted/30 bg-bg-elevated p-6 text-left hover:border-accent"
                >
                  <h2 className="text-xl font-medium">{fabLabel(wall, ambiguousWalls)}</h2>
                </button>
              </li>
            ))}
          </ul>
        </>
      )}
    </main>
  );
}
