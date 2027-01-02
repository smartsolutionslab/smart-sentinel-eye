import { useEffect, useRef, useState, type ReactNode } from 'react';
import { ErrorResponse, User, type UserManagerSettings } from 'oidc-client-ts';
import { AuthProvider, useAuth } from 'react-oidc-context';
import { RouterProvider } from 'react-router-dom';
import { setAccessTokenProvider, setOnSessionExpired, setSessionRenewer } from '@smart-sentinel-eye/shared/api/gateway';
import { Button } from '@smart-sentinel-eye/shared/ui/primitives/Button';
import { oidcConfig } from './app/auth';
import { NavigationProvider } from './app/navigation/NavigationProvider';
import { useHeadingFocus } from './features/useHeadingFocus';
import { createAppRouter } from './app/router';
import { useResetApiCachesOnSubjectChange } from './app/useResetApiCachesOnSubjectChange';

export function App() {
  return (
    <AuthProvider {...oidcConfig}>
      <AuthGate />
    </AuthProvider>
  );
}

function withTimeout(renewal: Promise<string | undefined>, milliseconds: number): Promise<string | undefined> {
  let timer: ReturnType<typeof setTimeout> | undefined;
  const expiry = new Promise<undefined>((resolve) => {
    timer = setTimeout(() => resolve(undefined), milliseconds);
  });
  return Promise.race([renewal, expiry]).finally(() => clearTimeout(timer));
}

// A refused renewal may have lost a race to another one that was granted; the stored user then holds the valid token.
async function tokenGrantedElsewhere(settings: UserManagerSettings, used: string | undefined) {
  const stored = await settings.userStore?.get(`user:${settings.authority}:${settings.client_id}`);
  const user = stored ? User.fromStorageString(stored) : undefined;
  return user && !user.expired && user.access_token !== used ? user.access_token : undefined;
}

const DEFAULT_EXPIRING_NOTIFICATION_SECONDS = 60;

const RETRY_DELAY_MS = 1000;

const NEXT_RETRY_DELAY_MS = 5000;

const DEFAULT_RETRY_TIMEOUT_SECONDS = 10;

// Only an answer from the token endpoint is a refusal; a request that never completed says nothing about the session.
const isTransient = (error: { innerError?: unknown }): boolean =>
  error.innerError instanceof Error && !(error.innerError instanceof ErrorResponse);

function isDueForRenewal(user: User | null | undefined, settings: UserManagerSettings): boolean {
  const remaining = user?.expires_in;
  if (remaining === undefined) return true;
  return remaining <= (settings.accessTokenExpiringNotificationTimeInSeconds ?? DEFAULT_EXPIRING_NOTIFICATION_SECONDS);
}

function AuthGate() {
  const auth = useAuth();
  useResetApiCachesOnSubjectChange();
  const [sessionExpired, setSessionExpired] = useState(false);
  const [tokenExpired, setTokenExpired] = useState(false);
  const [retryFailed, setRetryFailed] = useState(false);
  // Counts grants, so a retry can tell that the token it was for has since been replaced.
  const grants = useRef(0);
  const expiredNow = useRef(false);

  // An established stream is never re-authorised and the server accepts an expired token for minutes,
  // so a token that expired after its automatic renewal was refused must take the pages down itself.
  const { events } = auth;
  useEffect(() => {
    const expired = () => {
      expiredNow.current = true;
      setTokenExpired(true);
    };
    const loaded = () => {
      grants.current += 1;
      expiredNow.current = false;
      setTokenExpired(false);
      setRetryFailed(false);
    };
    events.addAccessTokenExpired(expired);
    events.addUserLoaded(loaded);
    return () => {
      events.removeAccessTokenExpired(expired);
      events.removeUserLoaded(loaded);
    };
  }, [events]);

  // A renewal error is stored until the next one replaces it, so only one that arrived while the current
  // token was due for renewal is about that token; an earlier one belonged to a token already replaced.
  const [seenError, setSeenError] = useState<unknown>(undefined);
  const [errorOfCurrentToken, setErrorOfCurrentToken] = useState<unknown>(undefined);
  const [transientError, setTransientError] = useState<unknown>(undefined);
  if (auth.error !== seenError) {
    setSeenError(auth.error);
    if (auth.error !== undefined && isDueForRenewal(auth.user, auth.settings)) {
      setErrorOfCurrentToken(auth.error);
      if (auth.error.source === 'renewSilent' && isTransient(auth.error)) setTransientError(auth.error);
    }
  }

  // The provider never refused: after a network failure the console keeps trying for as long as its token lasts.
  const signinSilent = useRef(auth.signinSilent);
  const silentTimeout = auth.settings.silentRequestTimeoutInSeconds;
  useEffect(() => {
    signinSilent.current = auth.signinSilent;
  });
  useEffect(() => {
    if (transientError === undefined) return undefined;
    const grantsAtSchedule = grants.current;
    let timer: ReturnType<typeof setTimeout>;
    let stopped = false;
    const isOver = () => stopped || grants.current !== grantsAtSchedule;
    const attempt = () => {
      if (isOver()) return;
      const retry = signinSilent
        .current({ silentRequestTimeoutInSeconds: silentTimeout })
        .then((user) => user?.access_token)
        .catch(() => undefined);
      void withTimeout(retry, (silentTimeout ?? DEFAULT_RETRY_TIMEOUT_SECONDS) * 1000).then((token) => {
        if (token !== undefined || isOver()) return;
        setRetryFailed(true);
        timer = setTimeout(() => {
          if (!expiredNow.current) attempt();
        }, NEXT_RETRY_DELAY_MS);
      });
    };
    timer = setTimeout(attempt, RETRY_DELAY_MS);
    return () => {
      stopped = true;
      clearTimeout(timer);
    };
  }, [transientError, silentTimeout]);

  // Register the bearer getter synchronously, before any child query dispatches,
  // so the first authenticated REST call already carries the token (ADR-0007/
  // 0008). A useEffect here fires AFTER the child query's mount effect (effects
  // run child-first), which races the token and 401s the first request. Setting
  // a module-level getter during render is idempotent. The session renewer and
  // expiry escalation (spec 011 FR-012/014) register the same way.
  setAccessTokenProvider(() => auth.user?.access_token);
  setSessionRenewer(() => {
    const seconds = auth.settings.silentRequestTimeoutInSeconds;
    const used = auth.user?.access_token;
    // The library's timeouts are per request, so the whole renewal is raced against one bound.
    const renewal = auth
      .signinSilent({ silentRequestTimeoutInSeconds: seconds })
      .then((user) => user?.access_token)
      .catch(() => undefined)
      .then((token) => token ?? tokenGrantedElsewhere(auth.settings, used));
    return seconds === undefined ? renewal : withTimeout(renewal, seconds * 1000);
  });
  setOnSessionExpired(() => setSessionExpired(true));

  // Waits for the console's own renewal, whose refusal the gateway reports; latched so nothing brings the console back.
  const refusedRenewal =
    auth.error === errorOfCurrentToken && auth.error?.source === 'renewSilent' && auth.error !== transientError;
  // A failed retry ends it at once: its own call may never settle, and the navigator it holds would keep the console up.
  const expiredUnrenewed = tokenExpired && (retryFailed || (refusedRenewal && auth.activeNavigator !== 'signinSilent'));
  if (expiredUnrenewed && !sessionExpired) {
    setSessionExpired(true);
  }

  const signIn = () => void auth.signinRedirect({ state: { returnTo: window.location.pathname } });

  if (sessionExpired || expiredUnrenewed) {
    return (
      <SessionExpired
        signInError={auth.error?.source === 'signinRedirect' ? auth.error.message : undefined}
        onSignIn={signIn}
      />
    );
  }

  if (!auth.isAuthenticated && auth.activeNavigator === 'signoutRedirect') {
    return <Centered>Signing out…</Centered>;
  }

  // The library forgets the user before it reaches the provider, so a provider that never answered still has the session.
  if (!auth.isAuthenticated && auth.error?.source === 'signoutRedirect') {
    return (
      <Centered>
        <h1 className="text-2xl font-semibold">Sign-out not finished</h1>
        <p className="text-fg-muted">
          The sign-in service could not be reached, so your session there may still be open. Try again before you leave
          this computer.
        </p>
        <Button variant="primary" onClick={() => void auth.signoutRedirect()}>
          Try again
        </Button>
      </Centered>
    );
  }

  // A failed or running renewal of a live session is not a sign-in: the console stays mounted.
  if (auth.isLoading && !auth.isAuthenticated) {
    return <Centered>Signing in…</Centered>;
  }

  if (auth.error !== undefined && !auth.isAuthenticated) {
    return (
      <Centered>
        <h1 className="text-2xl font-semibold">Sign-in failed</h1>
        <p className="text-fg-muted">{auth.error.message}</p>
        <Button variant="secondary" onClick={signIn}>
          Try again
        </Button>
      </Centered>
    );
  }

  if (!auth.isAuthenticated) {
    return (
      <Centered>
        <h1 className="text-3xl font-semibold">Smart Sentinel Eye — Management</h1>
        <Button variant="primary" onClick={signIn}>
          Sign in
        </Button>
      </Centered>
    );
  }

  return <RoutedApp />;
}

/**
 * Builds the router, and does it here rather than in {@link AuthGate}.
 *
 * <p>
 * A data router reads the location once, when it is created. `oidcConfig`'s
 * `onSigninCallback` restores the stashed `returnTo` with a raw
 * `history.replaceState` while the sign-in is still resolving — so a router
 * created before that point would have already read `/?code=…` and would never
 * see where the operator was actually going.
 * </p>
 *
 * <p>
 * Mounting only once authenticated puts the router's creation after that
 * replace. It did not matter before this feature, because the `useState` shell
 * ignored the path entirely and `returnTo` only ever changed the address bar.
 * </p>
 */
function RoutedApp() {
  // Held rather than rebuilt: a router recreated on each render would reset
  // navigation to wherever the location currently points.
  const [router] = useState(createAppRouter);

  // Spec 316 §4.3: mounted here, after authentication — the navigation gate
  // (US2) needs a signed-in session's granted scopes, which exist only once
  // AuthGate has already let this component mount.
  return (
    <NavigationProvider>
      <RouterProvider router={router} />
    </NavigationProvider>
  );
}

function SessionExpired({ signInError, onSignIn }: { signInError: string | undefined; onSignIn: () => void }) {
  const { headingRef, focusHeading } = useHeadingFocus();
  // The screen replaces the console on a timer, so focus would otherwise fall to <body> unannounced.
  useEffect(focusHeading, [focusHeading]);
  return (
    <Centered>
      <h1 ref={headingRef} tabIndex={-1} className="text-2xl font-semibold focus:outline-none">
        Session expired
      </h1>
      <p className="text-fg-muted">Your session could not be renewed. Sign in to continue.</p>
      {signInError !== undefined && <p role="alert">{signInError}</p>}
      <Button variant="primary" onClick={onSignIn}>
        Sign in
      </Button>
    </Centered>
  );
}

function Centered({ children }: { children: ReactNode }) {
  return (
    <main className="flex min-h-screen flex-col items-center justify-center gap-4 bg-bg-base text-fg-primary">
      {children}
    </main>
  );
}
