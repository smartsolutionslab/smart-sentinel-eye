import { useGrantedScope } from '@smart-sentinel-eye/shared/hooks';
import { useState, type ReactNode } from 'react';
import { createBrowserRouter } from 'react-router-dom';
import { AuditPage } from '../features/audit/AuditPage';
import { LayoutsPage } from '../features/layouts/LayoutsPage';
import { OverlayCreatePage } from '../features/overlays/OverlayCreatePage';
import { OverlayEditPage } from '../features/overlays/OverlayEditPage';
import { OverlaysPage } from '../features/overlays/OverlaysPage';
import { RulesPage } from '../features/rules/RulesPage';
import { SystemVariablesPage } from '../features/systemVariables/SystemVariablesPage';
import { WallsPage } from '../features/walls/WallsPage';
import { WallDetailPage } from '../features/walls/WallDetailPage';
import { NotAvailable } from './navigation/NotAvailable';
import { useNavigation } from './navigation/NavigationProvider';
import { RemoteSurface } from './navigation/RemoteSurface';
import { RemoteUnavailable } from './navigation/RemoteUnavailable';
import { useVisibleEntries } from './navigation/useVisibleEntries';
import { ShellLayout, SurfaceCrash } from './ShellLayout';

/**
 * Spec 316 FR-013 — wraps one child route's element, rendering
 * {@link NotAvailable} instead when `path` is not (yet) in the session's
 * visible set. For the remote route this also keeps `<RemoteSurface>` from
 * ever mounting for an unentitled session, so it never registers or fetches
 * the remote's code (FR-003/FR-013): gating decides what is fetched as code,
 * not only what is shown.
 *
 * While a manifest that could still own `path` has not settled
 * (`useNavigation().status === 'loading'`), this renders the loading state
 * rather than `NotAvailable`: an entitlement that is merely unknown yet is
 * not the same thing FR-013's panel means by "not available to your
 * account", and a full-scope session must not see that panel flash (or, if
 * the remote's manifest never settles, stick) while its own entry is still
 * loading. The remote route still only fetches its code once `path` is
 * visible — this only changes what renders while that is undetermined, not
 * when the gate passes.
 */
function Gated({ path, remote, children }: { path: string; remote?: string; children: ReactNode }) {
  const { status, failedRemotes } = useNavigation();
  const visible = useVisibleEntries();

  if (visible.some((entry) => entry.path === path)) {
    return <>{children}</>;
  }

  if (status === 'loading') {
    return <Loading />;
  }

  if (remote !== undefined && failedRemotes.has(remote)) {
    return <RemoteUnavailable />;
  }

  return <NotAvailable />;
}

/** Opens a form only to a session that may save it. */
function WriteGated({ scope, children }: { scope: string; children: ReactNode }) {
  const granted = useGrantedScope(scope);
  // Once open it stays: a renewal that drops the scope must not take away what was typed. The server refuses the save.
  const [opened, setOpened] = useState(granted);
  if (granted && !opened) setOpened(true);

  return opened ? <>{children}</> : <NotAvailable />;
}

/**
 * Spec 316 FR-012 — the index route renders the first visible entry's
 * element directly, in manifest order, with no `<Navigate>` (preserving this
 * file's existing "no redirect flash" reasoning). While a manifest that
 * could still own an earlier-ordered entry has not settled, it shows
 * {@link Loading} rather than guessing from a partial set; with no visible
 * entry at all it shows the empty-navigation message.
 */
function FirstVisibleSurface() {
  const { status, failedRemotes } = useNavigation();
  const visible = useVisibleEntries();

  if (status === 'loading') {
    return <Loading />;
  }

  const first = visible[0];
  const element = first !== undefined ? SURFACE_ELEMENTS[first.path] : undefined;
  if (element !== undefined) {
    return <>{element}</>;
  }

  if (failedRemotes.size > 0) {
    return <RemoteUnavailable />;
  }

  return <Centered>No surfaces are available to your account.</Centered>;
}

/**
 * A `<section>`, not a `<main>`: {@link ShellLayout} is already one, and two
 * `main` landmarks is invalid ARIA and leaves `getByRole('main')` ambiguous.
 * No `min-h-screen` either — that forced a scrollbar inside the shell's own
 * `<main>`, which already fills the viewport.
 */
function Centered({ children }: { children: ReactNode }) {
  return (
    <section className="mx-auto mt-16 flex max-w-lg flex-col items-center gap-4 p-8 text-center">{children}</section>
  );
}

function Loading() {
  return (
    <Centered>
      <p role="status" className="text-fg-muted">
        Loading…
      </p>
    </Centered>
  );
}

/**
 * Keyed by each in-shell/remote entry's `path` (plan.md §4.3's "Entry"
 * table). The two `<RemoteSurface>` entries below carry an explicit `key`
 * distinct from one another (should-fix 4, PR #2856 review): `
 * FirstVisibleSurface` picks one of these elements by `visible[0].path`, and
 * if the first-visible entry ever changes after mount — a token renewal that
 * changes which scopes the session holds, FR-009's own live-narrowing case —
 * React would otherwise see the same `RemoteSurface` component type at the
 * same tree position and merely update its `remote` prop rather than
 * remount. `RemoteSurface`'s own cache-hit check in that case returns early
 * without calling `setComponent`, so the stale surface would keep rendering
 * under the new remote's slot indefinitely. A distinct `key` per remote
 * forces React to unmount and remount cleanly instead, re-running
 * `RemoteSurface`'s lazy state initializer against the *new* `remote`.
 */
const SURFACE_ELEMENTS: Readonly<Record<string, ReactNode>> = {
  '/cameras': <RemoteSurface key="cameras" remote="cameras" />,
  '/event-ingestion': <RemoteSurface key="eventIngestion" remote="eventIngestion" />,
  '/layouts': <LayoutsPage />,
  '/walls': <WallsPage />,
  '/overlays': <OverlaysPage />,
  '/rules': <RulesPage />,
  '/system-variables': <SystemVariablesPage />,
  '/audit': <AuditPage />,
};

/**
 * Mirrors `apps/kiosk-web/src/app/router.tsx` so the two apps stay recognisable
 * to each other. This app's OIDC redirect_uri is the origin root rather than
 * a dedicated callback path, so unlike kiosk-web it needs no route for one —
 * react-oidc-context strips the code and state from `/` before the router
 * matches it.
 *
 * <p>
 * A factory rather than the module-level constant kiosk-web exports. A data
 * router owns its own history from the moment it is created, so a shared
 * instance keeps whatever location the last render left it at and ignores the
 * real one — which makes it untestable across more than one render in a file.
 * `App` builds one and holds it, so production still has exactly one router.
 * </p>
 *
 * <p>
 * A layout route rather than six standalone ones: the nav has to be visible on
 * every surface and outside the error boundary, which is what
 * {@link ShellLayout} arranges.
 * </p>
 */
export const createAppRouter = () =>
  createBrowserRouter([
    {
      path: '/',
      element: <ShellLayout />,
      children: [
        // Spec 316 US2 (FR-012): the first *visible* entry in manifest order,
        // rendered directly rather than redirected to its own path. A
        // `<Navigate>` costs an extra render cycle before anything appears,
        // which is a real flash on a cold load and not only a test
        // inconvenience. For a full-scope session that is still Cameras, as
        // before this feature.
        { index: true, element: <FirstVisibleSurface />, errorElement: <SurfaceCrash /> },
        {
          path: 'cameras/*',
          element: (
            <Gated path="/cameras" remote="cameras">
              <RemoteSurface key="cameras" remote="cameras" />
            </Gated>
          ),
          errorElement: <SurfaceCrash />,
        },
        {
          path: 'event-ingestion/*',
          element: (
            <Gated path="/event-ingestion" remote="eventIngestion">
              <RemoteSurface key="eventIngestion" remote="eventIngestion" />
            </Gated>
          ),
          errorElement: <SurfaceCrash />,
        },
        {
          path: 'layouts',
          element: (
            <Gated path="/layouts">
              <LayoutsPage />
            </Gated>
          ),
          errorElement: <SurfaceCrash />,
        },
        {
          path: 'walls',
          element: (
            <Gated path="/walls">
              <WallsPage />
            </Gated>
          ),
          errorElement: <SurfaceCrash />,
        },
        {
          path: 'walls/:wallIdentifier',
          element: (
            <Gated path="/walls">
              <WallDetailPage />
            </Gated>
          ),
          errorElement: <SurfaceCrash />,
        },
        {
          path: 'overlays',
          element: (
            <Gated path="/overlays">
              <OverlaysPage />
            </Gated>
          ),
          errorElement: <SurfaceCrash />,
        },
        {
          path: 'overlays/new',
          element: (
            <Gated path="/overlays">
              <WriteGated key="new" scope="sse.overlays.write">
                <OverlayCreatePage />
              </WriteGated>
            </Gated>
          ),
          errorElement: <SurfaceCrash />,
        },
        {
          path: 'overlays/:overlayIdentifier/revisions/:revisionNumber/edit',
          element: (
            <Gated path="/overlays">
              <WriteGated key="edit" scope="sse.overlays.write">
                <OverlayEditPage />
              </WriteGated>
            </Gated>
          ),
          errorElement: <SurfaceCrash />,
        },
        {
          path: 'rules',
          element: (
            <Gated path="/rules">
              <RulesPage />
            </Gated>
          ),
          errorElement: <SurfaceCrash />,
        },
        {
          path: 'system-variables',
          element: (
            <Gated path="/system-variables">
              <SystemVariablesPage />
            </Gated>
          ),
          errorElement: <SurfaceCrash />,
        },
        {
          path: 'audit',
          element: (
            <Gated path="/audit">
              <AuditPage />
            </Gated>
          ),
          errorElement: <SurfaceCrash />,
        },
      ],
    },
  ]);
