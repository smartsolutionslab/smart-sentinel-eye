import { useLayoutEffect, useRef } from 'react';
import { isRouteErrorResponse, useRouteError } from 'react-router-dom';
import { logResilienceEvent } from '@smart-sentinel-eye/shared/observability/resilienceLog';
import { KioskCrashRecovery } from './KioskCrashRecovery';

function describeRouteError(error: unknown): string {
  if (isRouteErrorResponse(error)) {
    return `${error.status} ${error.statusText}`;
  }
  return error instanceof Error ? error.message : String(error);
}

const NOTHING_LOGGED = Symbol('nothing-logged');

// The router catches render errors itself, so the App-level ErrorBoundary never
// sees them and React Router's own error screen would replace the recovery one.
export function RouteCrashRecovery() {
  const error = useRouteError();

  const logged = useRef<unknown>(NOTHING_LOGGED);

  // A layout effect runs before the child's passive effect that schedules the reload, so
  // render-error is logged first; the latch keeps StrictMode's second run from logging again.
  useLayoutEffect(() => {
    if (logged.current === error) return;
    logged.current = error;
    logResilienceEvent('crash', 'render-error', { message: describeRouteError(error), path: window.location.pathname });
  }, [error]);

  return <KioskCrashRecovery />;
}
