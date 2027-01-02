import { layoutsApi } from '@smart-sentinel-eye/shared/api/layouts.api';
import { useGetWallQuery, useSwitchWallSceneMutation, wallsApi } from '@smart-sentinel-eye/shared/api/walls.api';
import { CONFLICT_FALLBACK, isStaleConflict, problemDetail } from '@smart-sentinel-eye/shared/api/problemDetail';
import { useGrantedScope } from '@smart-sentinel-eye/shared/hooks';
import { createLayoutHubClient } from '@smart-sentinel-eye/shared/realtime/layoutHub';
import { FaultNotice } from '@smart-sentinel-eye/shared/ui/composites/FaultNotice';
import { RetryBanner } from '@smart-sentinel-eye/shared/ui/composites/RetryBanner';
import { Button } from '@smart-sentinel-eye/shared/ui/primitives/Button';
import { type ComponentRef, useEffect, useRef, useState } from 'react';
import { useAuth } from 'react-oidc-context';
import { useDispatch } from 'react-redux';
import { useParams } from 'react-router-dom';
import type { AppDispatch } from '../../app/store';
import { useIsUnpublished, useLayoutName } from '../useLayoutName';

/**
 * Spec 258 US1: an admin's Next/Show controls for one wall, and the
 * live-updated Showing badge. This page holds its own `WallSceneChanged`
 * subscription (T060's `onWallSceneChanged`, the same hook `WallPage` uses
 * kiosk-side) and invalidates the cached wall on a frame that names it, so a
 * switch made from another admin session or from the kiosk itself shows up
 * here without a manual refresh — on top of the mutation-success
 * invalidation RTK Query already does for a switch made from *this* page. It
 * also invalidates on the hub's very first `connected` state, not only on
 * reconnect (mirroring `WallPage.tsx`, kiosk-side): `GET /walls/{id}`
 * usually resolves before SignalR finishes negotiating, so a switch landing
 * in that gap would otherwise go unnoticed until the next switch happens to
 * fire `onWallSceneChanged`.
 * On a stale `If-Match` (`409 WALL_STALE`) it shows the shared conflict
 * fallback and re-fetches once, without retrying the switch automatically
 * (ADR-0113 — resubmitting would replay the same stale intent over whoever
 * wrote in between).
 */
export function WallDetailPage() {
  const { wallIdentifier = '' } = useParams<{ wallIdentifier: string }>();
  const auth = useAuth();
  const canChange = useGrantedScope('sse.layouts.write');
  const dispatch = useDispatch<AppDispatch>();
  const headingRef = useRef<ComponentRef<'h1'>>(null);
  const {
    data: wall,
    isLoading,
    isFetching,
    error,
    refetch,
  } = useGetWallQuery(wallIdentifier, { skip: wallIdentifier === '' });
  const [switchWallScene, switchState] = useSwitchWallSceneMutation();

  // Same rationale as WallPage's own accessTokenRef (kiosk-web): a fresh
  // function each render would restart the hub-connect effect below on
  // every silent token renewal. Optional chaining throughout this
  // component's use of `auth`: `useAuth()` returns `undefined` (rather than
  // throwing) outside an `<AuthProvider>`, which `WallDetailPage.test.tsx`
  // deliberately doesn't render one of.
  const accessTokenRef = useRef(auth?.user?.access_token);
  // eslint-disable-next-line react-hooks/refs -- see above
  accessTokenRef.current = auth?.user?.access_token;

  const [liveUpdatesDown, setLiveUpdatesDown] = useState(false);

  useEffect(() => {
    if (auth?.isAuthenticated !== true || wallIdentifier === '') {
      return undefined;
    }

    // The list too: it names the scene each wall shows, and the operator goes back to it from here.
    const readAgain = () =>
      dispatch(
        wallsApi.util.invalidateTags([
          { type: 'Wall', id: wallIdentifier },
          { type: 'WallList', id: 'ALL' },
        ]),
      );

    const readLayoutsAgain = () => dispatch(layoutsApi.util.invalidateTags([{ type: 'LayoutList', id: 'ALL' }]));

    const hub = createLayoutHubClient(
      { accessTokenFactory: () => accessTokenRef.current ?? '' },
      {
        onWallSceneChanged: (message) => {
          if (message.wall !== wallIdentifier) return;
          readAgain();
        },
        onPublished: readLayoutsAgain,
        onArchived: readLayoutsAgain,
        onReconnected: () => {
          readAgain();
        },
        // Same reasoning as WallPage's own onStateChange (kiosk-web): also
        // re-read on the hub's very first connect, not only on recovery —
        // `GET /walls/{id}` usually resolves before SignalR finishes
        // negotiating, so a switch landing in that gap would otherwise never
        // be received until the next switch happens to fire
        // `onWallSceneChanged`.
        onStateChange: (state) => {
          setLiveUpdatesDown(state === 'degraded');
          if (state === 'connected') {
            readAgain();
          }
        },
      },
    );

    // Same StrictMode-safe deferred start as WallPage/useLayoutLifecycle
    // (spec 011): a tick's delay lets the dev double-mount's cleanup cancel
    // this start before it begins negotiating.
    let started = false;
    const startTimer = setTimeout(() => {
      started = true;
      void hub.start();
    }, 0);

    return () => {
      clearTimeout(startTimer);
      if (started) {
        void hub.stop().catch(() => undefined);
      }
    };
  }, [auth?.isAuthenticated, wallIdentifier, dispatch]);

  const switchError = switchState.error;
  const staleConflict = isStaleConflict(switchError);

  // "Wall changed, refreshed" — re-read once on a stale conflict, never
  // retry the switch itself (the "Try again" advice would replay the same
  // stale intent over whoever wrote in between).
  useEffect(() => {
    if (staleConflict) {
      void refetch();
    }
  }, [staleConflict, refetch]);

  const nameFor = useLayoutName();
  const isUnpublished = useIsUnpublished();

  if (isLoading) {
    return <p className="p-6 text-sm text-fg-muted">Loading…</p>;
  }
  if (wall === undefined) {
    return (
      <section className="p-6">
        <h1 className="mb-6 text-2xl font-semibold">Wall</h1>
        <RetryBanner message="Could not load this wall." retrying={isFetching} onRetry={() => refetch()} />
      </section>
    );
  }

  const backendError =
    switchError !== undefined
      ? problemDetail(switchError, staleConflict ? CONFLICT_FALLBACK : 'Could not switch the scene. Try again.')
      : null;

  return (
    <section className="p-6">
      <header className="mb-2 flex items-center justify-between">
        <h1 ref={headingRef} tabIndex={-1} className="text-2xl font-semibold focus:outline-none">
          {wall.name}
        </h1>
        {canChange && (
          <Button
            unavailable={switchState.isLoading}
            onClick={() => {
              if (switchState.isLoading) return;
              void switchWallScene({ wallIdentifier: wall.wallIdentifier, version: wall.version, target: 'next' });
            }}
          >
            Next
          </Button>
        )}
      </header>

      <RetryBanner
        failed={error !== undefined}
        retrying={isFetching}
        onRecovered={() => headingRef.current?.focus()}
        message="Could not refresh this wall."
        onRetry={() => refetch()}
      />

      <p className="text-sm text-fg-muted">Fab: {wall.fab}</p>
      <p data-testid="wall-showing" className="mb-4 text-sm text-fg-muted">
        Showing: {nameFor(wall.showing)}
      </p>
      {isUnpublished(wall.showing) && (
        <p className="mb-4 text-sm text-accent-warning">
          This layout is no longer published. The wall shows no picture until{' '}
          {canChange ? 'you switch to another scene' : 'another scene is shown'}.
        </p>
      )}

      {/* Mounted before its text: a live region inserted together with its text is not reliably announced. */}
      <p role="status" className={liveUpdatesDown ? 'mb-4 text-sm text-fg-muted' : 'sr-only'}>
        {liveUpdatesDown && 'Live updates are unavailable. A switch made elsewhere may not show here.'}
      </p>

      {backendError !== null && <FaultNotice>{backendError}</FaultNotice>}

      <ul className="flex flex-col gap-2">
        {wall.scenes.map((scene) => {
          // ADR-0151: hoisted once so Show's `unavailable` prop and its guard
          // read the same value.
          const showUnavailable = switchState.isLoading || scene === wall.showing;
          return (
            <li
              key={scene}
              className="flex items-center justify-between rounded-md border border-fg-muted/30 bg-bg-elevated px-4 py-3"
            >
              <span>
                {nameFor(scene)}
                {isUnpublished(scene) && ' (no longer published)'}
              </span>
              {canChange && (
                <Button
                  variant="secondary"
                  unavailable={showUnavailable}
                  onClick={() => {
                    if (showUnavailable) return;
                    void switchWallScene({
                      wallIdentifier: wall.wallIdentifier,
                      version: wall.version,
                      target: 'layout',
                      layout: scene,
                    });
                  }}
                >
                  Show
                </Button>
              )}
            </li>
          );
        })}
      </ul>
    </section>
  );
}
