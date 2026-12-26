import { useEffect } from 'react';
import { afterEach, beforeEach, describe, expect, it, vi, type MockInstance } from 'vitest';
import { virtualTimePerTest } from '@smart-sentinel-eye/shared/test/virtualTime';
import { act, cleanup, render, screen, waitFor } from '@testing-library/react';
import { Provider } from 'react-redux';
import { UserManager, User, WebStorageStateStore } from 'oidc-client-ts';

// The real react-oidc-context and oidc-client-ts, not doubles: every defect here
// lives in what the real binding does with a refused, failed or hung renewal.
// A real UserManager is injected into the real App by mocking `./app/auth`.

// What the router's stand-in wall saw: a wall that is unmounted has been sent away.
const wall = vi.hoisted(() => ({ mounted: 0, unmounted: 0 }));

const authConfig = vi.hoisted(() => ({ oidcConfig: {} as Record<string, unknown> }));
vi.mock('./app/auth', () => authConfig);

// The property under test is the auth gate and the hook, not the pages.
vi.mock('./app/router', async () => {
  const { createMemoryRouter } = await import('react-router-dom');

  function WallStandIn() {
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

const { App } = await import('./App');
const { store } = await import('./app/store');
const { renewSession, setAccessTokenProvider, setOnSessionExpired, setSessionRenewer } =
  await import('@smart-sentinel-eye/shared/api/gateway');

const AUTHORITY = 'https://keycloak.test/realms/smart-sentinel-eye';
const TOKEN_ENDPOINT = `${AUTHORITY}/protocol/openid-connect/token`;
const REDIRECT_GUARD = 'sse.auth.redirectGuard';
const WAS_AUTHENTICATED = 'sse.auth.wasAuthenticated';
const LAYOUT_PATH = '/layouts/7';

const nowEpoch = () => Math.floor(Date.now() / 1000);

const json = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), { status, headers: { 'content-type': 'application/json' } });

const refusal = (description: string) => () =>
  Promise.resolve(json(400, { error: 'invalid_grant', error_description: description }));

const grant = () =>
  json(200, { access_token: 'NEW', token_type: 'Bearer', expires_in: 3600, refresh_token: 'REFRESH-2' });

type TokenAnswer = (init: RequestInit | undefined) => Promise<Response>;

const tokens = {
  requests: 0,
  times: [] as number[],
  aborted: 0,
  inFlight: 0,
  maxInFlight: 0,
  completed: 0,
};
// Every request that can still be settled by the test, so afterEach can end them all.
const pending: { reject: () => void; resolve: () => void }[] = [];
const strays: string[] = [];

const answers = { token: refusal('Token is not active') as TokenAnswer };

const outage: TokenAnswer = () => Promise.reject(new TypeError('Failed to fetch'));

// A hang that honours the signal, as a real fetch does.
const hang: TokenAnswer = (init) =>
  new Promise<Response>((_resolve, reject) => {
    pending.push({ reject: () => reject(new TypeError('Failed to fetch')), resolve: () => undefined });
    init?.signal?.addEventListener(
      'abort',
      () => {
        tokens.aborted += 1;
        reject(new globalThis.DOMException('aborted', 'AbortError'));
      },
      { once: true },
    );
  });

// Held until the test releases it, ignoring the signal.
const hold: TokenAnswer = () =>
  new Promise<Response>((resolve, reject) => {
    pending.push({ reject: () => reject(new TypeError('Failed to fetch')), resolve: () => resolve(grant()) });
  });

const slowOutage =
  (afterMs: number): TokenAnswer =>
  (init) =>
    new Promise<Response>((_resolve, reject) => {
      const timer = setTimeout(() => reject(new TypeError('Failed to fetch')), afterMs);
      init?.signal?.addEventListener(
        'abort',
        () => {
          clearTimeout(timer);
          tokens.aborted += 1;
          reject(new globalThis.DOMException('aborted', 'AbortError'));
        },
        { once: true },
      );
    });

const urlOf = (input: unknown): string =>
  typeof input === 'string' ? input : input instanceof URL ? input.href : (input as Request).url;

const routedFetch = (input: unknown, init?: RequestInit): Promise<Response> => {
  const url = urlOf(input);
  if (!url.startsWith(TOKEN_ENDPOINT)) {
    strays.push(url);
    return Promise.reject(new Error(`unexpected request to ${url}`));
  }

  tokens.requests += 1;
  tokens.times.push(Date.now());
  tokens.inFlight += 1;
  tokens.maxInFlight = Math.max(tokens.maxInFlight, tokens.inFlight);
  return answers.token(init).finally(() => {
    tokens.inFlight -= 1;
    tokens.completed += 1;
  });
};

let manager: UserManager;
let signinRedirect: MockInstance<UserManager['signinRedirect']>;

const startManager = async (options: { wall: boolean; automaticSilentRenew: boolean; expiresInSeconds: number }) => {
  const scope = options.wall ? 'openid offline_access' : 'openid';
  const clientIdentifier = options.wall ? 'kiosk-wall' : 'kiosk-web';
  manager = new UserManager({
    authority: AUTHORITY,
    client_id: clientIdentifier,
    redirect_uri: 'http://localhost/',
    scope,
    userStore: new WebStorageStateStore({ store: window.localStorage }),
    metadata: {
      issuer: AUTHORITY,
      authorization_endpoint: `${AUTHORITY}/protocol/openid-connect/auth`,
      token_endpoint: TOKEN_ENDPOINT,
    },
    automaticSilentRenew: options.automaticSilentRenew,
    // Short, so the timeout cases take seconds; the real default is ten.
    silentRequestTimeoutInSeconds: 2,
  });
  const expiresAt = nowEpoch() + options.expiresInSeconds;
  await manager.storeUser(
    new User({
      access_token: 'OLD-TOKEN',
      refresh_token: 'REFRESH',
      token_type: 'Bearer',
      scope,
      profile: { sub: 'screen', iss: AUTHORITY, aud: clientIdentifier, exp: expiresAt, iat: nowEpoch() },
      expires_at: expiresAt,
    }),
  );
  signinRedirect = vi.spyOn(manager, 'signinRedirect').mockReturnValue(new Promise<void>(() => {}));
  Object.assign(authConfig.oidcConfig, { userManager: manager });
};

const renderApp = () =>
  render(
    <Provider store={store}>
      <App />
    </Provider>,
  );

// Testing-library's one-second default is shorter than the library's own timers
// plus a loaded machine's jitter, so every settle on a timer-driven event carries
// an explicit bound well above them.
const SETTLE = { timeout: 30_000 };
const LADDER = { timeout: 45_000 };
// Above the sum of any one test's waits, so the wait that ran out is what fails and is named.
const TEST_TIMEOUT = 240_000;

const notAuthorized = () => screen.queryByTestId('identity-not-authorized');
const redirected = () => signinRedirect.mock.calls.length > 0;

const sessionExpired = () => screen.queryByRole('heading', { name: /session expired/i });

const settleOnRedirectOrRefusalOrExpiry = () =>
  waitFor(() => expect(redirected() || notAuthorized() !== null || sessionExpired() !== null).toBe(true), SETTLE);

// Subscribed straight after render, never after an awaited link: a first render
// slower than a one-second library timer must not leave the probe subscribed
// after the event has fired.
const countEvents = (subscribe: (handler: () => void) => () => void) => {
  const seen = { count: 0 };
  subscribe(() => {
    seen.count += 1;
  });
  return seen;
};

const endEveryPendingRequest = () => {
  for (const request of pending.splice(0)) request.reject();
};

// Ending a request lets its continuation run a moment later, and that continuation can start another;
// settled once a short flush after the last ending finds nothing new in flight.
const settleEndedRequests = async () => {
  do {
    endEveryPendingRequest();
    await new Promise<void>((resolve) => setTimeout(resolve, 100));
  } while (pending.length > 0);
};

const releaseEveryPendingRequest = () => {
  for (const request of pending.splice(0)) request.resolve();
};

virtualTimePerTest();

describe('A spent session, an expiring token and an absent provider on a kiosk screen', () => {
  beforeEach(() => {
    window.history.replaceState({}, '', LAYOUT_PATH);
    tokens.requests = 0;
    tokens.times = [];
    tokens.aborted = 0;
    tokens.inFlight = 0;
    tokens.maxInFlight = 0;
    tokens.completed = 0;
    pending.length = 0;
    strays.length = 0;
    wall.mounted = 0;
    wall.unmounted = 0;
    answers.token = refusal('Token is not active');
    vi.stubGlobal('fetch', vi.fn(routedFetch));
    vi.spyOn(console, 'info').mockImplementation(() => undefined);
  });

  afterEach(async () => {
    // First, so a request left hanging cannot leak into the next test through
    // the gateway's single-flight renewal.
    endEveryPendingRequest();
    manager.stopSilentRenew();
    await manager.events.unload();
    cleanup();
    // While this test still owns the spies and the storage the continuations write to.
    await settleEndedRequests();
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

  const startRefusedAutomaticRenewal = async (options: { wall: boolean; description: string }) => {
    await startManager({ wall: options.wall, automaticSilentRenew: true, expiresInSeconds: 61 });
    answers.token = refusal(options.description);
    renderApp();
    await settleOnRedirectOrRefusalOrExpiry();
  };

  const startRestart = async (options: { automaticSilentRenew?: boolean } = {}) => {
    window.localStorage.setItem(WAS_AUTHENTICATED, 'true');
    await startManager({
      wall: false,
      automaticSilentRenew: options.automaticSilentRenew ?? false,
      expiresInSeconds: -100,
    });
  };

  it('A non-wall screen whose session ran out is sent to sign in, not told it is no longer authorized', async () => {
    await startRefusedAutomaticRenewal({ wall: false, description: 'Token is not active' });

    expect(signinRedirect).toHaveBeenCalledTimes(1);
    expect(signinRedirect).toHaveBeenCalledWith({ state: { returnTo: LAYOUT_PATH } });
    expect(notAuthorized()).not.toBeInTheDocument();
  });

  it(
    'A non-wall screen that outlived an outage longer than its session is sent to sign in once the provider answers',
    async () => {
      vi.spyOn(Math, 'random').mockReturnValue(0.5);
      await startRestart();
      answers.token = outage;
      renderApp();
      await screen.findByTestId('identity-reconnecting', undefined, SETTLE);

      answers.token = refusal('Token is not active');
      await settleOnRedirectOrRefusalOrExpiry();

      expect(signinRedirect).toHaveBeenCalledTimes(1);
      expect(screen.queryByTestId('identity-reconnecting')).not.toBeInTheDocument();
      expect(notAuthorized()).not.toBeInTheDocument();
    },
    TEST_TIMEOUT,
  );

  it('A non-wall screen whose session ran out while a sign-in is fresh shows Session expired instead of redirecting again', async () => {
    window.sessionStorage.setItem(REDIRECT_GUARD, String(Date.now()));
    await startRefusedAutomaticRenewal({ wall: false, description: 'Token is not active' });

    expect(screen.queryByRole('heading', { name: /session expired/i })).toBeInTheDocument();
    expect(signinRedirect).not.toHaveBeenCalled();
    expect(notAuthorized()).not.toBeInTheDocument();
  });

  it('A non-wall screen whose account is disabled is still told it is no longer authorized, and is not redirected', async () => {
    await startRefusedAutomaticRenewal({ wall: false, description: 'User disabled' });

    expect(notAuthorized()).toBeInTheDocument();
    expect(signinRedirect).not.toHaveBeenCalled();
  });

  it('A wall display whose grant ran out is still told it is no longer authorized, and is not redirected', async () => {
    await startRefusedAutomaticRenewal({ wall: true, description: 'Token is not active' });

    expect(notAuthorized()).toBeInTheDocument();
    expect(signinRedirect).not.toHaveBeenCalled();
  });

  it('A non-wall screen whose sessions were signed out is sent to sign in, not told it is no longer authorized', async () => {
    await startRefusedAutomaticRenewal({ wall: false, description: 'Session not active' });

    expect(signinRedirect).toHaveBeenCalledTimes(1);
    expect(signinRedirect).toHaveBeenCalledWith({ state: { returnTo: LAYOUT_PATH } });
    expect(notAuthorized()).not.toBeInTheDocument();
  });

  it('A wall display whose sessions were signed out is still told it is no longer authorized, and is not redirected', async () => {
    await startRefusedAutomaticRenewal({ wall: true, description: 'Session not active' });

    expect(notAuthorized()).toBeInTheDocument();
    expect(signinRedirect).not.toHaveBeenCalled();
  });

  it.each([
    { name: 'wall display', wall: true },
    { name: 'non-wall screen', wall: false },
  ])(
    'A screen whose token expires while the provider hangs is not redirected and keeps its wall ($name)',
    async ({ wall: isWall }) => {
      await startManager({ wall: isWall, automaticSilentRenew: true, expiresInSeconds: 3 });
      answers.token = hang;
      renderApp();
      const expired = countEvents((handler) => {
        manager.events.addAccessTokenExpired(handler);
        return () => manager.events.removeAccessTokenExpired(handler);
      });
      await screen.findByTestId('wall-stand-in', undefined, SETTLE);

      await waitFor(() => expect(expired.count).toBeGreaterThan(0), SETTLE);
      await waitFor(() => expect(redirected() || tokens.requests >= 2).toBe(true), SETTLE);
      expect(signinRedirect).not.toHaveBeenCalled();

      await waitFor(() => expect(tokens.aborted).toBeGreaterThanOrEqual(1), SETTLE);
      expect(signinRedirect).not.toHaveBeenCalled();
      expect(wall.mounted).toBe(1);
      expect(wall.unmounted).toBe(0);
      expect(notAuthorized()).not.toBeInTheDocument();
    },
    TEST_TIMEOUT,
  );

  it(
    'A screen whose token expires during a slow renewal that is then granted keeps its wall',
    async () => {
      await startManager({ wall: true, automaticSilentRenew: true, expiresInSeconds: 3 });
      answers.token = hold;
      renderApp();
      const expired = countEvents((handler) => {
        manager.events.addAccessTokenExpired(handler);
        return () => manager.events.removeAccessTokenExpired(handler);
      });
      const loaded = countEvents((handler) => {
        manager.events.addUserLoaded(handler);
        return () => manager.events.removeUserLoaded(handler);
      });
      await screen.findByTestId('wall-stand-in', undefined, SETTLE);

      await waitFor(() => expect(expired.count).toBeGreaterThan(0), SETTLE);
      await waitFor(() => expect(redirected() || tokens.requests >= 2).toBe(true), SETTLE);
      expect(signinRedirect).not.toHaveBeenCalled();

      const loadedBeforeRelease = loaded.count;
      releaseEveryPendingRequest();
      answers.token = () => Promise.resolve(grant());
      await waitFor(() => expect(loaded.count).toBeGreaterThan(loadedBeforeRelease), SETTLE);

      expect(signinRedirect).not.toHaveBeenCalled();
      expect(wall.mounted).toBe(1);
      expect(wall.unmounted).toBe(0);
    },
    TEST_TIMEOUT,
  );

  it(
    "A renewal started by a refused request ends within the provider's timeout when the provider hangs",
    async () => {
      await startManager({ wall: false, automaticSilentRenew: false, expiresInSeconds: 3600 });
      answers.token = hang;
      renderApp();
      await screen.findByTestId('wall-stand-in', undefined, SETTLE);

      let settled = false;
      const renewal = renewSession().then((token) => {
        settled = true;
        return token;
      });
      try {
        await waitFor(() => expect(settled).toBe(true), { timeout: 6_000 });
        expect(tokens.aborted).toBe(1);
      } finally {
        // Always end the request, so a renewal that never settles cannot leak
        // into the next test through the gateway's single-flight renewal.
        endEveryPendingRequest();
        await expect(renewal).resolves.toBeUndefined();
      }
    },
    TEST_TIMEOUT,
  );

  it(
    'A screen whose token expires after its renewal failed for an outage keeps trying and is not redirected',
    async () => {
      await startManager({ wall: true, automaticSilentRenew: true, expiresInSeconds: 3 });
      answers.token = outage;
      renderApp();
      const expired = countEvents((handler) => {
        manager.events.addAccessTokenExpired(handler);
        return () => manager.events.removeAccessTokenExpired(handler);
      });
      await screen.findByTestId('wall-stand-in', undefined, SETTLE);

      await waitFor(() => expect(expired.count).toBeGreaterThan(0), SETTLE);

      expect(signinRedirect).not.toHaveBeenCalled();
      expect(screen.getByTestId('wall-stand-in')).toBeInTheDocument();
      expect(wall.unmounted).toBe(0);
    },
    TEST_TIMEOUT,
  );

  it(
    'The wait between attempts doubles while the provider stays away',
    async () => {
      vi.spyOn(Math, 'random').mockReturnValue(0.5);
      await startRestart();
      answers.token = outage;
      renderApp();

      await waitFor(
        () => expect(screen.getByTestId('identity-reconnecting-attempt')).toHaveTextContent('Attempt 3'),
        LADDER,
      );

      const gap = (tokens.times.at(-1) ?? 0) - (tokens.times.at(-2) ?? 0);
      expect(gap).toBeGreaterThanOrEqual(3_500);
    },
    TEST_TIMEOUT,
  );

  it(
    'A slow provider never has two attempts from one screen in flight',
    async () => {
      vi.spyOn(Math, 'random').mockReturnValue(0.5);
      await startRestart();
      answers.token = slowOutage(2_500);
      renderApp();

      await waitFor(() => expect(tokens.completed).toBeGreaterThanOrEqual(2), LADDER);

      expect(tokens.maxInFlight).toBe(1);
    },
    TEST_TIMEOUT,
  );

  it(
    'An attempt the provider never answers is abandoned at the timeout and the ladder carries on',
    async () => {
      await startRestart();
      answers.token = hang;
      renderApp();

      await waitFor(() => expect(tokens.aborted).toBeGreaterThanOrEqual(2), LADDER);

      expect(screen.getByTestId('identity-reconnecting')).toBeInTheDocument();
      expect(signinRedirect).not.toHaveBeenCalled();
    },
    TEST_TIMEOUT,
  );

  it(
    "A refused request during a ladder attempt sends no second request and is answered with the attempt's token",
    async () => {
      vi.spyOn(Math, 'random').mockReturnValue(0.5);
      await startRestart();
      answers.token = outage;
      const signinSilent = vi.spyOn(manager, 'signinSilent');
      renderApp();
      await screen.findByTestId('identity-reconnecting', undefined, SETTLE);
      const loaded = countEvents((handler) => {
        manager.events.addUserLoaded(handler);
        return () => manager.events.removeUserLoaded(handler);
      });

      answers.token = hold;
      await waitFor(() => expect(pending.length).toBeGreaterThan(0), LADDER);
      const requestsBefore = tokens.requests;
      const callsBefore = signinSilent.mock.calls.length;

      const renewal = renewSession();
      const callsAfter = signinSilent.mock.calls.length;

      answers.token = () => Promise.resolve(grant());
      releaseEveryPendingRequest();
      const token = await renewal;
      await waitFor(() => expect(loaded.count).toBeGreaterThan(0), SETTLE);

      expect(callsAfter, 'signinSilent calls the refused request started').toBe(callsBefore);
      expect(token).toBe('NEW');
      expect(tokens.requests - requestsBefore, 'token requests after the attempt began').toBe(0);
      expect(tokens.maxInFlight).toBe(1);
    },
    TEST_TIMEOUT,
  );

  it(
    'A ladder attempt the provider has not answered keeps Reconnecting, the attempt number and Try now on screen',
    async () => {
      vi.spyOn(Math, 'random').mockReturnValue(0.5);
      await startRestart();
      answers.token = outage;
      renderApp();
      await screen.findByTestId('identity-reconnecting', undefined, SETTLE);

      answers.token = hold;
      await waitFor(() => expect(pending.length).toBeGreaterThan(0), LADDER);

      expect(screen.getByTestId('identity-reconnecting')).toBeInTheDocument();
      expect(screen.getByTestId('identity-reconnecting-attempt')).toHaveTextContent(/Attempt \d+/);
      expect(screen.queryByText('Signing in…')).not.toBeInTheDocument();

      act(() => screen.getByRole('button', { name: 'Try now' }).click());
      expect(screen.getByTestId('identity-reconnecting-attempt')).toHaveTextContent('Trying now…');
    },
    TEST_TIMEOUT,
  );

  it('A screen with no verdict yet shows Signing in… while the provider answers', async () => {
    await startRestart();
    answers.token = hold;
    renderApp();

    await screen.findByText('Signing in…', undefined, SETTLE);

    expect(screen.queryByTestId('identity-reconnecting')).not.toBeInTheDocument();
  });
});
