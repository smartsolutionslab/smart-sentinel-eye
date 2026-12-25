import { StrictMode, useEffect } from 'react';
import { afterEach, beforeEach, expect, vi, type MockInstance } from 'vitest';
import { cleanup, render, screen, waitFor } from '@testing-library/react';
import { Provider } from 'react-redux';
import { UserManager, User, WebStorageStateStore, type UserManagerSettings } from 'oidc-client-ts';
import { virtualTimePerTest } from '@smart-sentinel-eye/shared/test/virtualTime';
import { delayForAttemptMs } from '../app/retrySchedule';

// The real react-oidc-context and oidc-client-ts, a real UserManager injected by mocking `app/auth`,
// and the router replaced by a stand-in wall that counts its mounts. The stand-in and the
// ReconnectingScreen wrapper can also stall the render of the commit that carries a failure.

const wall = vi.hoisted(() => ({ mounted: 0, unmounted: 0 }));
// A long task in the render of the commit that carries a failure; inert unless a block sets `ms`.
const stall = vi.hoisted(() => ({ ms: 0, fired: false }));
const stallOnce = vi.hoisted(() => () => {
  if (stall.ms === 0 || stall.fired) return;
  stall.fired = true;
  const until = Date.now() + stall.ms;
  while (Date.now() < until) {
    // a long task: nothing else runs, as on a weak kiosk device
  }
});

const authConfig = vi.hoisted(() => ({ oidcConfig: {} as Record<string, unknown> }));
vi.mock('../app/auth', () => authConfig);

vi.mock('../app/router', async () => {
  const { createMemoryRouter } = await import('react-router-dom');
  const { useAuth } = await import('react-oidc-context');

  function WallStandIn() {
    // Production's wall pages read useAuth, so they render on the commit that carries auth.error.
    const auth = useAuth();
    if (auth.error !== undefined) stallOnce();
    useEffect(() => {
      wall.mounted += 1;
      return () => {
        wall.unmounted += 1;
      };
    }, []);
    return <p data-testid="wall-stand-in">Wall</p>;
  }

  return { router: createMemoryRouter([{ path: '*', element: <WallStandIn /> }]) };
});

// Wraps the real screen, which the Try now cases need, so a restart can stall on its first render.
vi.mock('../features/auth/ReconnectingScreen', async (importOriginal) => {
  const original = await importOriginal<typeof import('../features/auth/ReconnectingScreen')>();
  return {
    ReconnectingScreen: (props: Parameters<typeof original.ReconnectingScreen>[0]) => {
      stallOnce();
      return <original.ReconnectingScreen {...props} />;
    },
  };
});

export const { App } = await import('../App');
export const { store } = await import('../app/store');
export const { renewSession, setAccessTokenProvider, setOnSessionExpired, setSessionRenewer } =
  await import('@smart-sentinel-eye/shared/api/gateway');
// The real configuration, read so that a fix to its discovery or timeout settings is seen here.
export const { oidcConfig: production } = await vi.importActual<{ oidcConfig: UserManagerSettings }>('../app/auth');

export const AUTHORITY = 'https://keycloak.test/realms/smart-sentinel-eye';
export const TOKEN_ENDPOINT = `${AUTHORITY}/protocol/openid-connect/token`;
export const DISCOVERY = `${AUTHORITY}/.well-known/openid-configuration`;
export const SEEDED_METADATA = {
  issuer: AUTHORITY,
  authorization_endpoint: `${AUTHORITY}/protocol/openid-connect/auth`,
  token_endpoint: TOKEN_ENDPOINT,
};
export const REDIRECT_GUARD = 'sse.auth.redirectGuard';
export const WAS_AUTHENTICATED = 'sse.auth.wasAuthenticated';
export const LAYOUT_PATH = '/layouts/7';
export const SESSION_ENDED = 'Token is not active';
// Older than the hook's 60 s redirect-guard window, which it does not export.
export const STALE_GUARD_AGE_MS = 61_000;
export const TIMEOUT_SECONDS = 2;
// What a case that rules out a redirect waits past: the commit that carries the last
// change, and the effects it runs, on a loaded machine. Not a wait of the hook's.
export const COMMIT_MARGIN_MS = 250;

export const nowEpoch = () => Math.floor(Date.now() / 1000);

export const json = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), { status, headers: { 'content-type': 'application/json' } });

export const refusalBody = (description: string | undefined, code: string) =>
  json(400, description === undefined ? { error: code } : { error: code, error_description: description });

export const grantBody = (expiresIn: number) =>
  json(200, { access_token: 'NEW', token_type: 'Bearer', expires_in: expiresIn, refresh_token: 'REFRESH-2' });

export interface TokenRequest {
  at: number;
  // Only the hook's own renewals carry a signal: the library adds one only when a timeout is passed.
  bounded: boolean;
  settled: boolean;
  aborted: boolean;
}

export type TokenAnswer = (init: RequestInit | undefined, request: TokenRequest) => Promise<Response>;

export const tokens = { list: [] as TokenRequest[], maxInFlight: 0 };
export const discoveries = { list: [] as TokenRequest[] };
export const providerRequests = () => [...discoveries.list, ...tokens.list];
export const stillOut = (since = 0) =>
  providerRequests().filter((request) => request.at >= since && !request.settled).length;
export const requests = () => tokens.list.length;
export const boundedRequests = () => tokens.list.filter((request) => request.bounded).length;
export const abortedRequests = () => tokens.list.filter((request) => request.aborted).length;
export const settledRequests = () => tokens.list.filter((request) => request.settled).length;

// Every request the test can still end, so afterEach can end them all.
export const pending: { end: () => void; release: (answer: () => Response) => void }[] = [];
export const strays: string[] = [];

export const refusal =
  (description: string | undefined, code = 'invalid_grant'): TokenAnswer =>
  () =>
    Promise.resolve(refusalBody(description, code));

export const outage: TokenAnswer = () => Promise.reject(new TypeError('Failed to fetch'));

export const grant =
  (expiresIn = 3600): TokenAnswer =>
  () =>
    Promise.resolve(grantBody(expiresIn));

export const abortError = () => new globalThis.DOMException('aborted', 'AbortError');

// A hang that honours the signal, as a real fetch does.
export const hang: TokenAnswer = (init, request) =>
  new Promise<Response>((resolve, reject) => {
    pending.push({ end: () => reject(new TypeError('Failed to fetch')), release: (answer) => resolve(answer()) });
    init?.signal?.addEventListener(
      'abort',
      () => {
        request.aborted = true;
        reject(abortError());
      },
      { once: true },
    );
  });

// Held until the test releases it. Used only for the library's own renewal,
// which passes no signal and so has nothing to honour.
export const hold: TokenAnswer = () =>
  new Promise<Response>((resolve, reject) => {
    pending.push({ end: () => reject(new TypeError('Failed to fetch')), release: (answer) => resolve(answer()) });
  });

export const after =
  (milliseconds: number, answer: TokenAnswer): TokenAnswer =>
  (init, request) =>
    new Promise<Response>((resolve, reject) => {
      const timer = setTimeout(() => answer(init, request).then(resolve, reject), milliseconds);
      init?.signal?.addEventListener(
        'abort',
        () => {
          clearTimeout(timer);
          request.aborted = true;
          reject(abortError());
        },
        { once: true },
      );
    });

export const byBound =
  (answer: { bounded: TokenAnswer; unbounded: TokenAnswer }): TokenAnswer =>
  (init, request) =>
    (request.bounded ? answer.bounded : answer.unbounded)(init, request);

export const discoveryDocument: TokenAnswer = () => Promise.resolve(json(200, SEEDED_METADATA));

export const answers = { token: refusal(SESSION_ENDED), discovery: discoveryDocument };

export const urlOf = (input: unknown): string =>
  typeof input === 'string' ? input : input instanceof URL ? input.href : (input as Request).url;

export const answered = (list: TokenRequest[], answer: TokenAnswer, init?: RequestInit): Promise<Response> => {
  const request: TokenRequest = { at: Date.now(), bounded: init?.signal != null, settled: false, aborted: false };
  list.push(request);
  return answer(init, request).finally(() => {
    request.settled = true;
  });
};

export const routedFetch = (input: unknown, init?: RequestInit): Promise<Response> => {
  const url = urlOf(input);
  if (url === DISCOVERY) return answered(discoveries.list, answers.discovery, init);
  if (!url.startsWith(TOKEN_ENDPOINT)) {
    strays.push(url);
    return Promise.reject(new Error(`unexpected request to ${url}`));
  }

  const response = answered(tokens.list, answers.token, init);
  tokens.maxInFlight = Math.max(tokens.maxInFlight, tokens.list.filter((each) => !each.settled).length);
  return response;
};

// A slow first load: the provider's own read of the stored grant waits until
// the test opens the gate, so the library's timers can fire first.
export class GatedStore {
  private readonly inner = new WebStorageStateStore({ store: window.localStorage });
  private gate: Promise<void> | undefined;
  private openGate: () => void = () => undefined;

  close() {
    this.gate = new Promise<void>((resolve) => {
      this.openGate = resolve;
    });
  }

  open() {
    this.gate = undefined;
    this.openGate();
  }

  async get(key: string) {
    if (this.gate !== undefined) await this.gate;
    return this.inner.get(key);
  }

  set(key: string, value: string) {
    return this.inner.set(key, value);
  }

  remove(key: string) {
    return this.inner.remove(key);
  }

  getAllKeys() {
    return this.inner.getAllKeys();
  }
}

export interface ScreenOptions {
  wall: boolean;
  automaticSilentRenew: boolean;
  expiresInSeconds: number;
  scope?: string;
  grantScope?: string;
  timeoutSeconds?: number;
}

export const scopeOf = (options: ScreenOptions) => options.scope ?? (options.wall ? 'openid offline_access' : 'openid');
export const clientOf = (options: ScreenOptions) => (options.wall ? 'kiosk-wall' : 'kiosk-web');

export const settingsFor = (options: ScreenOptions) => ({
  authority: AUTHORITY,
  client_id: clientOf(options),
  redirect_uri: 'http://localhost/',
  scope: scopeOf(options),
  userStore: new WebStorageStateStore({ store: window.localStorage }),
  metadata: SEEDED_METADATA,
  automaticSilentRenew: options.automaticSilentRenew,
  silentRequestTimeoutInSeconds: options.timeoutSeconds ?? TIMEOUT_SECONDS,
});

// Every other case seeds discovery's answer, so none of them ever asks for it.
// Production seeds nothing, and a screen restored from storage has nothing
// cached, so its first renewal asks for discovery before the token request.
export const asConfiguredForProduction = (options: ScreenOptions): UserManagerSettings => ({
  ...settingsFor(options),
  // Production's own endpoints would be strays here; what matters is whether it seeds any.
  metadata: production.metadata === undefined ? undefined : SEEDED_METADATA,
  requestTimeoutInSeconds: production.requestTimeoutInSeconds,
  silentRequestTimeoutInSeconds: production.silentRequestTimeoutInSeconds,
  maxSilentRenewTimeoutRetries: production.maxSilentRenewTimeoutRetries,
});

export const seedGrant = async (target: UserManager, options: ScreenOptions) => {
  const expiresAt = nowEpoch() + options.expiresInSeconds;
  await target.storeUser(
    new User({
      access_token: 'OLD-TOKEN',
      refresh_token: 'REFRESH',
      token_type: 'Bearer',
      scope: options.grantScope ?? scopeOf(options),
      profile: { sub: 'screen', iss: AUTHORITY, aud: clientOf(options), exp: expiresAt, iat: nowEpoch() },
      expires_at: expiresAt,
    }),
  );
};

export let manager: UserManager;
export let signinRedirect: MockInstance<UserManager['signinRedirect']>;
export let info: MockInstance<typeof console.info>;
// What the screen had logged, and how many token answers it had, at each redirect.
export const redirects: { transitions: string[]; settled: number }[] = [];

export const transitions = () =>
  info.mock.calls
    .filter((call) => call[0] === '[resilience]')
    .map((call) => String((call[1] as { transition?: unknown }).transition));
export const verdictsLogged = () => transitions().filter((transition) => transition.startsWith('renewal→'));

export const adoptManager = (next: UserManager) => {
  manager = next;
  signinRedirect = vi.spyOn(manager, 'signinRedirect').mockImplementation(() => {
    redirects.push({ transitions: transitions(), settled: settledRequests() });
    // A real redirect never returns: the page navigates away.
    return new Promise<void>(() => undefined);
  });
  Object.assign(authConfig.oidcConfig, { userManager: manager });
};

export const startManager = async (options: ScreenOptions) => {
  const next = new UserManager(settingsFor(options));
  await seedGrant(next, options);
  adoptManager(next);
};

export const startRestart = async (options: { wall: boolean; timeoutSeconds?: number }) => {
  window.localStorage.setItem(WAS_AUTHENTICATED, 'true');
  await startManager({
    wall: options.wall,
    automaticSilentRenew: false,
    expiresInSeconds: -100,
    timeoutSeconds: options.timeoutSeconds,
  });
};

export const startAsConfiguredForProduction = async (options: ScreenOptions) => {
  const next = new UserManager(asConfiguredForProduction(options));
  await seedGrant(next, options);
  adoptManager(next);
};

export const startRestartAsConfiguredForProduction = async (options: { wall: boolean }) => {
  window.localStorage.setItem(WAS_AUTHENTICATED, 'true');
  await startAsConfiguredForProduction({ wall: options.wall, automaticSilentRenew: false, expiresInSeconds: -100 });
};

// The stale grant is on disk before the manager exists, so its constructor
// arms the one-second expired timer, and the provider's first load is held
// until that timer has fired.
export const startRestartWhoseExpiryFiresFirst = async (options: { wall: boolean }) => {
  window.localStorage.setItem(WAS_AUTHENTICATED, 'true');
  const screenOptions = { wall: options.wall, automaticSilentRenew: true, expiresInSeconds: -100 };
  await seedGrant(new UserManager({ ...settingsFor(screenOptions), automaticSilentRenew: false }), screenOptions);
  const gated = new GatedStore();
  const next = new UserManager({ ...settingsFor(screenOptions), userStore: gated });
  gated.close();
  next.events.addAccessTokenExpired(() => gated.open());
  adoptManager(next);
};

export const renderApp = (options: { strict?: boolean } = {}) => {
  const app = (
    <Provider store={store}>
      <App />
    </Provider>
  );
  return render(options.strict === true ? <StrictMode>{app}</StrictMode> : app);
};

// Every settle on a timer-driven event carries an explicit bound well above
// the library's timers and the hook's schedule.
export const SETTLE = { timeout: 30_000 };
export const LADDER = { timeout: 45_000 };
// Above the sum of any one test's waits, so the wait that ran out is what fails and is named.
export const TEST_TIMEOUT = 240_000;

// The waits the ladder asks the timer for, in order: what it asks does not depend on when a loaded
// machine gets round to it.
export const recordLadderWaits = (random: number) => {
  const ladder = [1, 2, 3, 4, 5].map((attempt) => delayForAttemptMs(attempt, () => random));
  const timers = vi.spyOn(window, 'setTimeout');
  return () => timers.mock.calls.flatMap(([, delay]) => ladder.filter((wait) => wait === delay));
};

export const notAuthorized = () => screen.queryByTestId('identity-not-authorized');
export const reconnecting = () => screen.queryByTestId('identity-reconnecting');
export const sessionExpiredHeading = () => screen.queryByRole('heading', { name: /session expired/i });
export const redirected = () => signinRedirect.mock.calls.length > 0;
export const attemptShown = () =>
  screen.queryByTestId('identity-reconnecting-attempt')?.textContent?.replace(/\s+/g, ' ');

export const settleOnAnOutcome = () =>
  waitFor(
    () =>
      expect(
        redirected() || notAuthorized() !== null || sessionExpiredHeading() !== null || reconnecting() !== null,
      ).toBe(true),
    SETTLE,
  );

// ADR-0150's asserted absence: nothing positive follows, so the wait is bounded
// by the latest moment the thing being ruled out could still happen.
export const outlast = (milliseconds: number) => new Promise<void>((resolve) => setTimeout(resolve, milliseconds));
export const outlastTheCommitAndItsEffects = () => outlast(COMMIT_MARGIN_MS + 500);

// Listeners never remove themselves: the library's Event.raise iterates the
// live array, so a self-removing listener makes the next one skip.
export const countEvents = (subscribe: (handler: () => void) => void) => {
  const seen = { count: 0 };
  subscribe(() => {
    seen.count += 1;
  });
  return seen;
};

export const endEveryPendingRequest = () => {
  for (const request of pending.splice(0)) request.end();
};

export const releaseEveryPendingRequest = (answer: () => Response) => {
  for (const request of pending.splice(0)) request.release(answer);
};

export const expectNeverRedirectedAndStillRefused = () => {
  expect(signinRedirect).not.toHaveBeenCalled();
  expect(transitions()).not.toContain('expired→redirecting');
  expect(verdictsLogged()).not.toContain('renewal→interactive');
  expect(notAuthorized()).toBeInTheDocument();
};

// A revoked client is answered 401, unlike a refused grant's 400.
export const revokedClient: TokenAnswer = () =>
  Promise.resolve(
    json(401, { error: 'invalid_client', error_description: 'Invalid client or Invalid client credentials' }),
  );

export const loggedCauses = () =>
  info.mock.calls
    .filter((call) => call[0] === '[resilience]')
    .map((call) => call[1] as { transition?: unknown; cause?: unknown })
    .filter((entry) => String(entry.transition).startsWith('renewal→'))
    .map((entry) => ({ transition: String(entry.transition), cause: entry.cause }));

export const failAutomaticRenewal = async (options: ScreenOptions, answer: TokenAnswer) => {
  await startManager(options);
  answers.token = answer;
  renderApp();
  // Both the raw renew-error event and auth.error are classified, so a
  // refused or recoverable failure logs twice; an interactive one redirects.
  await waitFor(() => expect(redirected() || verdictsLogged().length >= 2).toBe(true), SETTLE);
};

/** Called once per file, inside its outermost describe. */
export const freshScreenPerTest = () => {
  virtualTimePerTest();

  beforeEach(() => {
    window.history.replaceState({}, '', LAYOUT_PATH);
    tokens.list = [];
    tokens.maxInFlight = 0;
    discoveries.list = [];
    pending.length = 0;
    strays.length = 0;
    redirects.length = 0;
    wall.mounted = 0;
    wall.unmounted = 0;
    answers.token = refusal(SESSION_ENDED);
    answers.discovery = discoveryDocument;
    vi.stubGlobal('fetch', vi.fn(routedFetch));
    info = vi.spyOn(console, 'info').mockImplementation(() => undefined);
  });

  afterEach(async () => {
    answers.token = outage;
    answers.discovery = outage;
    endEveryPendingRequest();
    manager.stopSilentRenew();
    await manager.events.unload();
    cleanup();
    // The continuations of the requests ended above run after the unmount; let them
    // finish while this test still owns the spies and the storage they write to.
    await outlastTheCommitAndItsEffects();
    endEveryPendingRequest();
    window.localStorage.clear();
    window.sessionStorage.clear();
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
    setAccessTokenProvider(() => undefined);
    setSessionRenewer(() => Promise.resolve(undefined));
    setOnSessionExpired(() => undefined);
    for (const key of Object.keys(authConfig.oidcConfig)) delete authConfig.oidcConfig[key];
    expect(strays).toEqual([]);
  });
};

export { wall, stall };
