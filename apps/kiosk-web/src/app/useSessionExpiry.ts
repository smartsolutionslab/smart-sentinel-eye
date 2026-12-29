import { useEffect, useState } from 'react';
import type { AuthContextProps } from 'react-oidc-context';
import { setOnSessionExpired, setSessionRenewer } from '@smart-sentinel-eye/shared/api/gateway';
import { logResilienceEvent } from '@smart-sentinel-eye/shared/observability/resilienceLog';
import type { GrantKind, IdentityFailureVerdict } from './identityFailure';
import { delayForAttemptMs } from './retrySchedule';
import {
  initialSessionState,
  stepSession,
  type SessionEffect,
  type SessionEvent,
  type SessionState,
  type SessionWorld,
} from './sessionMachine';

export const REDIRECT_GUARD_STORAGE_KEY = 'sse.auth.redirectGuard';
export const WAS_AUTHENTICATED_STORAGE_KEY = 'sse.auth.wasAuthenticated';

// A redirect younger than this that still landed us back unauthenticated means
// the provider needs interaction — redirecting again would just loop.
const REDIRECT_GUARD_WINDOW_MS = 60_000;

const DEFAULT_RENEWAL_TIMEOUT_SECONDS = 10;

// Past the library's own timeout, so a request it can still abort reports its own cause first.
const DEADLINE_GRACE_SECONDS = 5;

class RenewalDeadlineError extends Error {
  constructor() {
    super('The renewal did not complete in time');
    this.name = 'RenewalDeadlineError';
  }
}

const redirectGuardIsFresh = (): boolean => {
  const raw = window.sessionStorage.getItem(REDIRECT_GUARD_STORAGE_KEY);
  return raw !== null && Date.now() - Number(raw) < REDIRECT_GUARD_WINDOW_MS;
};

/**
 * Whether this screen has ever signed in.
 *
 * <p>
 * <b>Kept where a restart cannot destroy it</b> (ADR-0131), alongside the grant
 * itself: a rebooted kiosk that reported it had never signed in showed the
 * first-boot manual sign-in button instead of recovering on its own.
 * </p>
 */
export const hasBeenAuthenticated = (): boolean => window.localStorage.getItem(WAS_AUTHENTICATED_STORAGE_KEY) !== null;

const grantOf = (scope: string | undefined): GrantKind =>
  (scope ?? '').split(' ').includes('offline_access') ? 'outlives-session' : 'session-bound';

const worldOf = (auth: AuthContextProps): SessionWorld => ({
  loopGuardFresh: redirectGuardIsFresh(),
  everSignedIn: hasBeenAuthenticated(),
  hasUser: Boolean(auth.user),
  grant: grantOf(auth.settings.scope),
  returnTo: window.location.pathname,
});

/**
 * Runs the machine's effects and feeds it what the library reports. Everything that is decided lives in
 * {@link stepSession}; what is left here is the one renewal in the air, the ladder's timer and the calls out.
 */
const createSessionRunner = (initial: AuthContextProps, publish: (state: SessionState) => void) => {
  let auth = initial;
  let state = initialSessionState;
  let ladderTimer: number | undefined;
  let listening = false;
  // Single flight: a second caller joins the request in the air instead of sending another.
  let inFlight: ReturnType<AuthContextProps['signinSilent']> | undefined;

  const renew = () => {
    if (inFlight !== undefined) return inFlight;

    const { signinSilent, settings } = auth;
    // The library drops its own timeout when none is passed.
    const request = signinSilent({ silentRequestTimeoutInSeconds: settings.silentRequestTimeoutInSeconds });
    // The library's timeout stops at the response headers; a body that stalls would hold every caller.
    const deadlineMs =
      ((settings.silentRequestTimeoutInSeconds ?? DEFAULT_RENEWAL_TIMEOUT_SECONDS) + DEADLINE_GRACE_SECONDS) * 1000;
    const renewal: typeof request = new Promise((resolve, reject) => {
      const timer = window.setTimeout(() => reject(new RenewalDeadlineError()), deadlineMs);
      // A settled promise ignores the late answer, and handling it here keeps its rejection from going unhandled.
      request.then(resolve, reject).finally(() => window.clearTimeout(timer));
    });
    const release = () => {
      if (inFlight === renewal) inFlight = undefined;
    };
    renewal.then(release, release);
    inFlight = renewal;
    return renewal;
  };

  const run = (effect: SessionEffect) => {
    switch (effect.type) {
      case 'log':
        logResilienceEvent('session', effect.transition, effect.detail);
        return;
      case 'redirect':
        window.sessionStorage.setItem(REDIRECT_GUARD_STORAGE_KEY, String(Date.now()));
        void auth.signinRedirect({ state: { returnTo: effect.returnTo } });
        return;
      case 'sign-in-again':
        window.sessionStorage.removeItem(REDIRECT_GUARD_STORAGE_KEY);
        void auth.signinRedirect({ state: { returnTo: effect.returnTo } });
        return;
      case 'renew':
        void renewAndReport();
        return;
      case 'arm-ladder':
        window.clearTimeout(ladderTimer);
        // An attempt can be answered after the unmount; a StrictMode remount arms again through `started`.
        if (!listening) return;
        ladderTimer = window.setTimeout(
          () => {
            const answer = (granted: boolean) => send({ type: 'ladder-answered', run: effect.run, granted });
            renew().then(
              (user) => answer(user !== null),
              () => answer(false),
            );
          },
          effect.attempt === 0 ? 0 : delayForAttemptMs(effect.attempt),
        );
        return;
      case 'disarm-ladder':
        window.clearTimeout(ladderTimer);
        return;
      case 'remember-signed-in':
        window.localStorage.setItem(WAS_AUTHENTICATED_STORAGE_KEY, 'true');
        return;
      case 'stop-silent-renew':
        auth.stopSilentRenew?.();
        return;
    }
  };

  function send(event: SessionEvent) {
    const step = stepSession(state, event, worldOf(auth));
    if (step.state !== state) {
      state = step.state;
      publish(state);
    }
    step.effects.forEach(run);
  }

  // A user with no access_token counts as a failed renewal for the caller: a retry with no credential can only 401.
  function renewAndReport(): Promise<string | undefined> {
    return renew().then(
      (user) => {
        send({ type: user === null ? 'renewal-empty' : 'renewal-granted' });
        return user?.access_token;
      },
      (cause: unknown) => {
        send({ type: 'renewal-rejected', cause });
        return undefined;
      },
    );
  }

  return {
    // The gateway's 401 path resolves the token itself, not a boolean: it retries with it.
    renewer: () => {
      // A refused client is not asked again, not even by a request that was sent before the refusal.
      if (state.verdict === 'refused') return Promise.resolve(undefined);
      send({ type: 'renewal-started' });
      return renewAndReport();
    },
    gatewayGaveUp: () => send({ type: 'gateway-gave-up' }),
    retryNow: () => send({ type: 'try-now' }),
    retrySignIn: () => send({ type: 'retry-sign-in' }),
    listen: (events: AuthContextProps['events']) => {
      listening = true;
      const removeRenewError = events.addSilentRenewError((cause: unknown) => send({ type: 'renew-error', cause }));
      const removeExpired = events.addAccessTokenExpired(() => send({ type: 'token-expired' }));
      const removeUserLoaded = events.addUserLoaded(() => send({ type: 'grant-loaded' }));
      send({ type: 'started' });
      return () => {
        removeRenewError();
        removeExpired();
        removeUserLoaded();
        listening = false;
        window.clearTimeout(ladderTimer);
      };
    },
    observe: (next: AuthContextProps, nullAnswers: number) => {
      auth = next;
      send({
        type: 'observed',
        auth: {
          isAuthenticated: next.isAuthenticated,
          isLoading: next.isLoading,
          navigating: next.activeNavigator !== undefined,
          error: next.error,
          nullAnswers,
        },
      });
    },
  };
};

export interface SessionExpiryResult {
  /** Interactive credentials are genuinely required. */
  sessionExpired: boolean;
  /** Why renewal failed, and therefore what the screen should do; `undefined` while nothing has failed. */
  identityFailure: Exclude<IdentityFailureVerdict, 'interactive'> | undefined;
  /** Which attempt the retry loop is on, for a screen that wants to say so. */
  attempt: number;
  /** Manual retry from the session-expired screen: clears the loop guard first. */
  retrySignIn: () => void;
  /** Try again now from the reconnecting screen: resets the schedule rather than starting a second one. */
  retryNow: () => void;
}

/**
 * Kiosk sign-in session: silent renewal via the gateway-registered renewer, automatic re-sign-in with deep-link
 * restoration on expiry, and a loop-guarded full-screen expired state when the provider requires interaction.
 */
export function useSessionExpiry(auth: AuthContextProps): SessionExpiryResult {
  const [session, setSession] = useState(initialSessionState);
  const [runner] = useState(() => createSessionRunner(auth, setSession));

  // Registered during render, as setAccessTokenProvider is in AuthGate: an effect would race the first query's 401.
  setSessionRenewer(runner.renewer);
  setOnSessionExpired(runner.gatewayGaveUp);

  useEffect(() => runner.listen(auth.events), [runner, auth.events]);

  // `signinSilent` resolves null and puts the cause on `auth.error`, in the same batch as the count of nulls below,
  // so the commit that counts a null is the one that carries its cause.
  useEffect(() => runner.observe(auth, session.nullAnswers), [runner, auth, session.nullAnswers]);

  return {
    sessionExpired: session.expired,
    identityFailure: session.verdict === 'interactive' ? undefined : session.verdict,
    attempt: session.attempt,
    retrySignIn: runner.retrySignIn,
    retryNow: runner.retryNow,
  };
}
