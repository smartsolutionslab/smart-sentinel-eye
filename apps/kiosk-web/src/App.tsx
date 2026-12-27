import { AuthProvider, useAuth } from 'react-oidc-context';
import { RouterProvider } from 'react-router-dom';
import { setAccessTokenProvider } from '@smart-sentinel-eye/shared/api/gateway';
import { logResilienceEvent } from '@smart-sentinel-eye/shared/observability/resilienceLog';
import { ErrorBoundary } from '@smart-sentinel-eye/shared/ui/composites/ErrorBoundary';
import { Button } from '@smart-sentinel-eye/shared/ui/primitives/Button';
import { oidcConfig } from './app/auth';
import { router } from './app/router';
import { hasBeenAuthenticated, useSessionExpiry } from './app/useSessionExpiry';
import { NotAuthorizedScreen } from './features/auth/NotAuthorizedScreen';
import { ReconnectingScreen } from './features/auth/ReconnectingScreen';
import { KioskCrashRecovery } from './features/recovery/KioskCrashRecovery';

export function App() {
  return (
    <AuthProvider {...oidcConfig}>
      <AuthGate />
    </AuthProvider>
  );
}

function AuthGate() {
  const auth = useAuth();

  // Register the bearer getter synchronously, before any child query dispatches,
  // so the first authenticated REST call already carries the token. A useEffect
  // here fires after the child's mount effect and races the token (ADR-0007/0008).
  // useSessionExpiry registers the session renewer/expiry handlers the same way.
  setAccessTokenProvider(() => auth.user?.access_token);
  const { sessionExpired, identityFailure, attempt, retrySignIn, retryNow } = useSessionExpiry(auth);

  // **Refused comes first, and is not conditioned on being unauthenticated.**
  // A screen the provider has shut out must stop showing a wall it is no longer
  // entitled to, whatever token is still in hand (spec 051 US2).
  if (identityFailure === 'refused') {
    return <NotAuthorizedScreen />;
  }

  if (sessionExpired) {
    return (
      <main className="flex min-h-screen flex-col items-center justify-center gap-4 bg-bg-base text-fg-primary">
        <h1 className="text-3xl font-semibold">Session expired</h1>
        <p className="text-fg-muted">Automatic sign-in did not complete. Sign in again to resume the wall.</p>
        <Button variant="secondary" size="touch" onClick={retrySignIn}>
          Sign in again
        </Button>
      </main>
    );
  }

  // A standing verdict outranks `isLoading`: each ladder attempt raises it, and
  // swapping the screen for "Signing in…" would hide the attempt number and Try now.
  // **A screen that still holds a working token keeps showing its wall.** A
  // renewal failing in the background is not a reason to blank a display that
  // has something valid to show; only losing the session is.
  if (identityFailure === 'recoverable' && !auth.isAuthenticated) {
    return <ReconnectingScreen attempt={attempt} onRetryNow={retryNow} />;
  }

  // `isLoading` is also raised for the whole of a silent renewal; a display that
  // holds a session keeps its wall through it (spec 439), or the wall's own
  // notice and renewal state would be unmounted by the very renewal they started.
  if (auth.isLoading && !auth.isAuthenticated) {
    return (
      <main className="flex min-h-screen items-center justify-center bg-bg-base text-fg-primary">
        <p>Signing in…</p>
      </main>
    );
  }

  // Anything that reached the provider layer without being classified is
  // treated as recoverable, which is the asymmetric default (FR-005). It also
  // retires the screen that printed the library's own words — "Failed to
  // fetch" — above a button nobody was there to press.
  if (auth.error !== undefined && !auth.isAuthenticated) {
    return <ReconnectingScreen attempt={attempt} onRetryNow={retryNow} />;
  }

  if (!auth.isAuthenticated) {
    // A previously authenticated kiosk re-authenticates automatically
    // (useSessionExpiry); only first boot shows the manual sign-in button.
    if (hasBeenAuthenticated()) {
      return (
        <main className="flex min-h-screen items-center justify-center bg-bg-base text-fg-primary">
          <p>Session expired — signing in again…</p>
        </main>
      );
    }
    return (
      <main className="flex min-h-screen flex-col items-center justify-center gap-4 bg-bg-base text-fg-primary">
        <h1 className="text-3xl font-semibold">Smart Sentinel Eye — Kiosk</h1>
        <Button
          variant="secondary"
          size="touch"
          onClick={() => void auth.signinRedirect({ state: { returnTo: window.location.pathname } })}
        >
          Sign in
        </Button>
      </main>
    );
  }

  return (
    <ErrorBoundary
      onError={(error) =>
        logResilienceEvent('crash', 'render-error', {
          message: error instanceof Error ? error.message : String(error),
          path: window.location.pathname,
        })
      }
      fallback={() => <KioskCrashRecovery />}
    >
      <RouterProvider router={router} />
    </ErrorBoundary>
  );
}
