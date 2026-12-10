import { useEffect } from 'react';
import { isRouteErrorResponse, useRouteError } from 'react-router-dom';
import { logResilienceEvent } from '@smart-sentinel-eye/shared/observability/resilienceLog';
import { KioskCrashRecovery } from './KioskCrashRecovery';

function describeRouteError(error: unknown): string {
  if (isRouteErrorResponse(error)) {
    return `${error.status} ${error.statusText}`;
  }
  return error instanceof Error ? error.message : String(error);
}

// The router catches render errors itself, so the App-level ErrorBoundary never
// sees them and React Router's own error screen would replace the recovery one.
export function RouteCrashRecovery() {
  const error = useRouteError();

  useEffect(() => {
    logResilienceEvent('crash', 'render-error', { message: describeRouteError(error) });
  }, [error]);

  return <KioskCrashRecovery />;
}
