import { useCallback, useEffect, useRef, useState } from 'react';
import type { AuthContextProps } from 'react-oidc-context';
import { setOnSessionExpired, setSessionRenewer } from '@smart-sentinel-eye/shared/api/gateway';
import { logResilienceEvent } from '@smart-sentinel-eye/shared/observability/resilienceLog';
import { recordRenewalAnswer } from './renewalAnswer';
import { classifyRenewalFailure, codeOf, type GrantKind, type IdentityFailureVerdict } from './identityFailure';
import { delayForAttemptMs } from './retrySchedule';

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
 * itself. It lived with the browser process until spec 049, so a rebooted kiosk
 * reported that it had never signed in — and then showed the *first-boot* manual
 * sign-in button rather than recovering on its own. Moving the grant and leaving
 * this behind fixed half a mechanism: the screen held a usable grant and
 * displayed a button asking someone to press it.
 * </p>
 */
export const hasBeenAuthenticated = (): boolean => window.localStorage.getItem(WAS_AUTHENTICATED_STORAGE_KEY) !== null;

// The only place a cause becomes text: the library's error keeps the posted form, refresh token included.
// Goes to the resilience log, never to the wall.
const describeCause = (cause: unknown): string => {
  if (typeof cause !== 'object' || cause === null) return typeof cause;

  const code = codeOf(cause);
  if (code !== undefined) return code;

  const { name } = cause as { name?: unknown };
  return typeof name === 'string' && name !== '' ? name : 'unknown';
};

const grantOf = (scope: string | undefined): GrantKind =>
  (scope ?? '').split(' ').includes('offline_access') ? 'outlives-session' : 'session-bound';

export interface SessionExpiryResult {
  /** Interactive credentials are genuinely required (data-model §3 expired-final). */
  sessionExpired: boolean;
  /**
   * Why renewal failed, and therefore what the screen should do (spec 051).
   * `undefined` while nothing has failed.
   */
  identityFailure: Exclude<IdentityFailureVerdict, 'interactive'> | undefined;
  /** Which attempt the retry loop is on, for a screen that wants to say so. */
  attempt: number;
  /** Manual retry from the session-expired screen: clears the loop guard first. */
  retrySignIn: () => void;
  /**
   * Try again now from the reconnecting screen.
   *
   * <p>
   * Resets the schedule rather than starting a second one. The retry lives in a
   * single effect keyed on the attempt number, so moving that number cancels the
   * pending timer and schedules one replacement — there is no arrangement here
   * that can leave two loops running (FR-013).
   * </p>
   */
  retryNow: () => void;
}

/**
 * Kiosk sign-in session machine (spec 011 data-model §3): silent renewal via
 * the gateway-registered renewer, automatic re-sign-in with deep-link
 * restoration on expiry, and a loop-guarded full-screen expired state when
 * the provider requires interaction (FR-011…014).
 */
export function useSessionExpiry(auth: AuthContextProps): SessionExpiryResult {
  const [sessionExpired, setSessionExpired] = useState(false);
  const [identityFailure, setIdentityFailure] = useState<Exclude<IdentityFailureVerdict, 'interactive'> | undefined>(
    undefined,
  );
  // Where the retry loop has got to. Zero means "try now" — see retryNow.
  const [attempt, setAttempt] = useState(0);
  const redirectStarted = useRef(false);
  // Whether a renewal is in flight. While one is, the cause it will produce is
  // the better answer than anything a cause-less event could say.
  const renewalInFlight = useRef(false);
  // The verdict, mirrored: a deferred caller reads the current one, not the one its closure captured.
  const verdict = useRef<IdentityFailureVerdict | undefined>(undefined);
  const [nullRenewals, setNullRenewals] = useState(0);
  const nullRenewalsSettled = useRef(0);
  const ladderAttempts = useRef(0);

  // The library drops its own timeout when none is passed.
  const signinSilent = auth.signinSilent;
  const settings = auth.settings;
  // Single flight: a second caller joins the request in the air instead of sending another.
  const inFlightRenewal = useRef<ReturnType<typeof signinSilent> | undefined>(undefined);
  const renew = useCallback(() => {
    if (inFlightRenewal.current !== undefined) return inFlightRenewal.current;
    const request = signinSilent({
      silentRequestTimeoutInSeconds: settings.silentRequestTimeoutInSeconds,
    });
    // The library's timeout stops at the response headers; a body that stalls would hold every caller.
    const deadlineMs =
      ((settings.silentRequestTimeoutInSeconds ?? DEFAULT_RENEWAL_TIMEOUT_SECONDS) + DEADLINE_GRACE_SECONDS) * 1000;
    const renewal: typeof request = new Promise((resolve, reject) => {
      const timer = window.setTimeout(() => reject(new RenewalDeadlineError()), deadlineMs);
      // A settled promise ignores the late answer, and handling it here keeps its rejection from going unhandled.
      request.then(resolve, reject).finally(() => window.clearTimeout(timer));
    });
    const release = () => {
      if (inFlightRenewal.current === renewal) inFlightRenewal.current = undefined;
    };
    renewal.then(release, release);
    inFlightRenewal.current = renewal;
    return renewal;
  }, [signinSilent, settings]);

  /**
   * Decide what a failed renewal means, and act on it.
   *
   * <p>
   * <b>One verdict from two disjoint sources</b> (spec 051 FR-012). Where a
   * cause exists it decides, because it says exactly what the provider did.
   * Where there is none — a redirect that completed and still landed
   * unauthenticated — only the loop guard can speak, and what it says is that a
   * person is needed. They never both decide the same failure, so they cannot
   * disagree.
   * </p>
   */
  const beginReauthentication = useCallback(
    (cause?: unknown) => {
      // A redirect that failed never left the page, so nothing is coming back; only a person can try again.
      const redirectFailed = () => {
        redirectStarted.current = false;
        logResilienceEvent('session', 'expired→final');
        setSessionExpired(true);
      };
      if ((cause as { source?: unknown } | undefined)?.source === 'signinRedirect') {
        redirectFailed();
        return;
      }
      if (redirectStarted.current) {
        return;
      }

      const askForSignIn = () => {
        if (redirectGuardIsFresh()) {
          logResilienceEvent('session', 'expired→final');
          setSessionExpired(true);
          return;
        }

        redirectStarted.current = true;
        window.sessionStorage.setItem(REDIRECT_GUARD_STORAGE_KEY, String(Date.now()));
        logResilienceEvent('session', 'expired→redirecting', { returnTo: window.location.pathname });
        auth.signinRedirect({ state: { returnTo: window.location.pathname } }).catch(redirectFailed);
      };

      if (cause !== undefined) {
        // A first sign-in that timed out has no grant for the ladder to renew; only a new sign-in can succeed.
        const classified =
          !auth.user && !hasBeenAuthenticated() && describeCause(cause) === 'ErrorTimeout'
            ? 'interactive'
            : classifyRenewalFailure(cause, grantOf(auth.settings.scope));
        logResilienceEvent('session', 'renewal→' + classified, { cause: describeCause(cause) });
        // Refused is terminal for the page; a later answer is logged, not acted on.
        if (verdict.current === 'refused') {
          return;
        }
        if (classified === 'interactive') {
          verdict.current = 'interactive';
          setIdentityFailure(undefined);
          askForSignIn();
          return;
        }
        const wasRecoverable = verdict.current === 'recoverable';
        verdict.current = classified;
        setIdentityFailure(classified);
        if (classified === 'recoverable' && !wasRecoverable) {
          setAttempt(1);
        }
        return;
      }

      // A caller with no cause must not pre-empt the cause that is on its way.
      if (renewalInFlight.current || verdict.current !== undefined) {
        return;
      }

      askForSignIn();
    },
    [auth],
  );

  // The ladder's timer must not re-arm on every change of `auth`, so it reaches the latest callback through this ref.
  const beginReauthenticationRef = useRef(beginReauthentication);
  useEffect(() => {
    beginReauthenticationRef.current = beginReauthentication;
  }, [beginReauthentication]);

  // Registered during render for the same reason as setAccessTokenProvider in
  // AuthGate: an effect would race the first query's 401 renewal path.
  // **The renewer now resolves the token itself** (spec 205, #2301) — the
  // gateway's 401 path depends on it and cannot see any of the screens this
  // feature adds — but the rejection is classified on the way past instead of
  // being discarded. That one thrown-away value is what made every identity
  // failure look alike.
  //
  // Registered during render for the reason given above, and the callback now
  // closes over `beginReauthentication` — which reads the redirect guard's ref.
  // The ref is only ever read when the renewer actually runs, which is during a
  // request, never during a render.
  // eslint-disable-next-line react-hooks/refs -- registered during render on purpose; see above
  setSessionRenewer(() => {
    renewalInFlight.current = true;
    recordRenewalAnswer(false);
    return renew()
      .then((user) => {
        recordRenewalAnswer(user !== null && !user.access_token);
        if (user === null) {
          // Null carries its cause on auth.error, committed with the bump; the in-flight mark
          // stays held until the error effect has ruled.
          setNullRenewals((count) => count + 1);
          return undefined;
        }
        renewalInFlight.current = false;
        // A user with no access_token counts as a failed renewal (spec 205 A2):
        // a retry with no credential can only 401.
        return user?.access_token;
      })
      .catch((cause: unknown) => {
        renewalInFlight.current = false;
        beginReauthentication(cause);
        return undefined;
      });
  });
  // Registered during render on purpose, for the reason given above: moving
  // this into an effect races the first query's 401 renewal path.
  // eslint-disable-next-line react-hooks/refs -- see above
  setOnSessionExpired(beginReauthentication);

  const silentAttempted = useRef(false);

  const renewOnExpiry = useCallback(() => {
    if (redirectStarted.current || verdict.current !== undefined || renewalInFlight.current) return;

    renewalInFlight.current = true;
    // On a restart this renewal is the stored grant's one attempt; the restart effect must not send it again.
    silentAttempted.current = true;
    void renew()
      .then((user) => {
        if (user !== null) {
          renewalInFlight.current = false;
          return;
        }
        setNullRenewals((count) => count + 1);
      })
      .catch((cause: unknown) => {
        renewalInFlight.current = false;
        beginReauthentication(cause);
      });
  }, [renew, beginReauthentication]);

  useEffect(() => {
    // The renew-error event hands over the error; the expiry event has none to
    // give. That asymmetry is precisely the two sources described above, and it
    // is why the second passes nothing rather than passing something empty.
    const removeRenewError = auth.events.addSilentRenewError((cause: unknown) => beginReauthentication(cause));
    const removeExpired = auth.events.addAccessTokenExpired(() => renewOnExpiry());
    return () => {
      removeRenewError();
      removeExpired();
    };
  }, [auth.events, beginReauthentication, renewOnExpiry]);

  // A stale error is re-read on every change of the provider's state; classifying it again could ask for sign-in again.
  const lastClassifiedError = useRef<unknown>(undefined);

  /**
   * **Where the cause actually arrives.**
   *
   * <p>
   * <c>signinSilent</c> from <c>react-oidc-context</c> <b>does not reject</b>
   * when renewal fails: it catches the error, resolves <c>null</c>, and puts the
   * cause on <c>auth.error</c>. So the rejection handlers below are the
   * exception rather than the rule, and a design resting only on them classifies
   * almost nothing — the screen fell through to a redirect and the wall was
   * handed to the provider's login form exactly as before.
   * </p>
   *
   * <p>
   * Registered <b>before</b> the null fallback so that in a commit carrying a
   * cause with a <c>null</c>, its microtask is queued first and the cause is
   * ruled first. A mid-run expiry's fallback calls synchronously and does not wait.
   * </p>
   */
  useEffect(() => {
    if (auth.error === undefined) return undefined;

    // Queued rather than called straight from the effect body: classifying sets
    // state, and doing that synchronously here cascades renders. The fallback
    // effect below queues its microtask after this one, so a cause committed with a null is ruled first.
    let classified = true;
    window.queueMicrotask(() => {
      if (!classified || lastClassifiedError.current === auth.error) return;
      lastClassifiedError.current = auth.error;
      beginReauthentication(auth.error);
    });

    return () => {
      classified = false;
    };
  }, [auth.error, beginReauthentication]);

  // Declared after the error effect: in the commit that carries the cause, its microtask runs second.
  useEffect(() => {
    if (nullRenewals === nullRenewalsSettled.current) return;
    nullRenewalsSettled.current = nullRenewals;
    window.queueMicrotask(() => {
      renewalInFlight.current = false;
      beginReauthentication();
    });
  }, [nullRenewals, beginReauthentication]);

  useEffect(() => {
    if (auth.isAuthenticated) {
      // Both records of "this screen has a session": one that outlives the
      // process, and one that distinguishes a restart from a mid-run expiry.
      // Set here rather than during render — a ref written while rendering is
      // exactly the pattern the lint rule forbids, and it caught this.
      authenticatedThisLife.current = true;
      window.localStorage.setItem(WAS_AUTHENTICATED_STORAGE_KEY, 'true');
    }
  }, [auth.isAuthenticated]);

  // Whether this page has held a session since it loaded. It distinguishes a
  // *restart* — signed in before, never in this page's life — from a session
  // expiring mid-run, which already had a path and keeps it.
  const authenticatedThisLife = useRef(false);

  // **Spend the stored grant before asking a person** (spec 049).
  //
  // A kiosk that restarts holds a grant on disk whose access token has usually
  // expired, and the OIDC library will not renew it by itself: its silent-renew
  // service listens for a token *about to* expire, and a token that loads
  // already expired cancels that timer instead of raising it. So nothing tried
  // the refresh token, the expired event fired, and the screen went straight to
  // an interactive redirect — which after a restart has no sign-in cookie to
  // ride on, and lands on the login form.
  //
  // Attempted once, and only for a screen that has signed in before, so a
  // first-boot kiosk still asks for credentials rather than silently failing.
  useEffect(() => {
    if (auth.isAuthenticated || auth.isLoading || auth.activeNavigator !== undefined) return;
    if (!hasBeenAuthenticated() || silentAttempted.current || authenticatedThisLife.current) return;

    silentAttempted.current = true;
    renewalInFlight.current = true;
    logResilienceEvent('session', 'restart→silent');
    void renew()
      .then((user) => {
        if (user !== null) {
          renewalInFlight.current = false;
          return;
        }
        // Null is how this library reports a failed renewal. The binding dispatches the cause
        // first, so it is committed with this bump and the error effect rules on it before the
        // cause-less fallback runs. If none ever arrives, the grant is spent and a person is needed.
        setNullRenewals((count) => count + 1);
      })
      .catch((cause: unknown) => {
        renewalInFlight.current = false;
        // **The cause is passed on rather than assumed.** A spent grant and an
        // absent provider both arrive here, and only one of them needs a person.
        // Treating them alike is how a restart during an outage ended up at a
        // login form on an unattended wall.
        beginReauthentication(cause);
      });
  }, [auth, beginReauthentication, renew]);

  // The interactive fallback, once the stored grant has been tried and failed.
  useEffect(() => {
    if (
      !auth.isAuthenticated &&
      !auth.isLoading &&
      auth.activeNavigator === undefined &&
      hasBeenAuthenticated() &&
      // **Only the mid-run case.** A restart is handled entirely by the silent
      // attempt above, which asks for a person itself if the grant is spent.
      //
      // Gating this on "a silent attempt has started" instead raced it: both
      // effects run in the same commit, so this one saw the attempt flagged and
      // the session still absent, and redirected before the exchange could
      // resolve. The refresh was succeeding with a 200 while the screen was
      // already on its way to a login form — which looked exactly like the
      // refresh failing, and cost two wrong diagnoses before instrumentation
      // showed the token call succeeding.
      authenticatedThisLife.current
    ) {
      // Reacts to an external system settling — the OIDC library finishing its
      // load and reporting no session — which is what effects are for. There is
      // nothing to derive during render: the trigger is the transition into
      // that state, not the state itself.
      beginReauthentication();
    }
  }, [auth.isAuthenticated, auth.isLoading, auth.activeNavigator, beginReauthentication]);

  /**
   * **The wall coming back by itself** (spec 051 US1).
   *
   * <p>
   * One effect, keyed on the attempt number. Every failure moves that number,
   * which cancels the pending timer and schedules its replacement — so the loop
   * cannot fork, and a manual retry is simply a move to zero. That is the whole
   * of FR-013's "must not leave two loops running": there is no arrangement of
   * this code that starts a second one.
   * </p>
   */
  useEffect(() => {
    if (identityFailure !== 'recoverable') return undefined;

    // An attempt that Try now replaced can share its answer with its replacement, which acts on it.
    ladderAttempts.current += 1;
    const thisAttempt = ladderAttempts.current;

    const timer = window.setTimeout(
      () => {
        void renew()
          .then((user) => {
            if (ladderAttempts.current !== thisAttempt) return;
            if (user === null) {
              setAttempt((previous) => previous + 1);
              return;
            }
            // A renewal that started before the refusal can still land after it.
            if (verdict.current === 'refused') return;
            logResilienceEvent('session', 'renewal→recovered', { attempt });
            verdict.current = undefined;
            setIdentityFailure(undefined);
            setAttempt(0);
          })
          .catch((cause: unknown) => {
            if (ladderAttempts.current !== thisAttempt) return;
            // A rejection is an answer like any other and is classified by the same rule.
            if (classifyRenewalFailure(cause, grantOf(settings.scope)) === 'recoverable') {
              setAttempt((previous) => previous + 1);
              return;
            }
            beginReauthenticationRef.current(cause);
          });
      },
      attempt === 0 ? 0 : delayForAttemptMs(attempt),
    );

    return () => window.clearTimeout(timer);
  }, [identityFailure, attempt, renew, settings]);

  /**
   * **A refused screen stops asking altogether**, not merely stops its own loop.
   *
   * <p>
   * The identity library runs a renewal timer of its own, and switching this
   * screen's loop off leaves that one running — so a shut-out display went on
   * calling the provider every few seconds while showing a screen that says
   * waiting will not help. Found by the end-to-end test asserting the request
   * count had not moved; the screen itself looked right throughout.
   * </p>
   */
  useEffect(() => {
    if (identityFailure === 'refused') {
      auth.stopSilentRenew?.();
    }
  }, [identityFailure, auth]);

  const retryNow = useCallback(() => setAttempt(0), []);

  const retrySignIn = useCallback(() => {
    window.sessionStorage.removeItem(REDIRECT_GUARD_STORAGE_KEY);
    redirectStarted.current = false;
    void auth.signinRedirect({ state: { returnTo: window.location.pathname } });
  }, [auth]);

  return { sessionExpired, identityFailure, attempt, retrySignIn, retryNow };
}
