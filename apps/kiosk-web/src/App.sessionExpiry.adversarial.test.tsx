import { StrictMode, useEffect } from 'react';
import { afterEach, beforeEach, describe, expect, it, vi, type MockInstance } from 'vitest';
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { Provider } from 'react-redux';
import { UserManager, User, WebStorageStateStore, type UserManagerSettings } from 'oidc-client-ts';
import { delayForAttemptMs } from './app/retrySchedule';

// Same harness as App.sessionExpiry.test.tsx: the real react-oidc-context and
// oidc-client-ts, a real UserManager injected by mocking `./app/auth`, and the
// router replaced by a stand-in wall that counts its mounts. The stand-in and the
// ReconnectingScreen wrapper can also stall the render of the commit that carries a failure.

const wall = vi.hoisted(() => ({ mounted: 0, unmounted: 0 }));
// A long task in the render of the commit that carries a failure; inert unless a block sets `ms`.
const stall = vi.hoisted(() => ({ ms: 0, fired: false }));
const busy = vi.hoisted(() => (milliseconds: number) => {
  const until = Date.now() + milliseconds;
  while (Date.now() < until) {
    // a long task: nothing else runs, as on a weak kiosk device
  }
});

const authConfig = vi.hoisted(() => ({ oidcConfig: {} as Record<string, unknown> }));
vi.mock('./app/auth', () => authConfig);

vi.mock('./app/router', async () => {
  const { createMemoryRouter } = await import('react-router-dom');
  const { useAuth } = await import('react-oidc-context');

  function WallStandIn() {
    // Production's wall pages read useAuth, so they render on the commit that carries auth.error.
    const auth = useAuth();
    if (stall.ms > 0 && !stall.fired && auth.error !== undefined) {
      stall.fired = true;
      busy(stall.ms);
    }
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
vi.mock('./features/auth/ReconnectingScreen', async (importOriginal) => {
  const original = await importOriginal<typeof import('./features/auth/ReconnectingScreen')>();
  return {
    ReconnectingScreen: (props: Parameters<typeof original.ReconnectingScreen>[0]) => {
      if (stall.ms > 0 && !stall.fired) {
        stall.fired = true;
        busy(stall.ms);
      }
      return <original.ReconnectingScreen {...props} />;
    },
  };
});

const { App } = await import('./App');
const { store } = await import('./app/store');
const { renewSession, setAccessTokenProvider, setOnSessionExpired, setSessionRenewer } =
  await import('@smart-sentinel-eye/shared/api/gateway');
// The real configuration, read so that a fix to its discovery or timeout settings is seen here.
const { oidcConfig: production } = await vi.importActual<{ oidcConfig: UserManagerSettings }>('./app/auth');

const AUTHORITY = 'https://keycloak.test/realms/smart-sentinel-eye';
const TOKEN_ENDPOINT = `${AUTHORITY}/protocol/openid-connect/token`;
const DISCOVERY = `${AUTHORITY}/.well-known/openid-configuration`;
const SEEDED_METADATA = {
  issuer: AUTHORITY,
  authorization_endpoint: `${AUTHORITY}/protocol/openid-connect/auth`,
  token_endpoint: TOKEN_ENDPOINT,
};
const REDIRECT_GUARD = 'sse.auth.redirectGuard';
const WAS_AUTHENTICATED = 'sse.auth.wasAuthenticated';
const LAYOUT_PATH = '/layouts/7';
const SESSION_ENDED = 'Token is not active';
// Older than the hook's 60 s redirect-guard window, which it does not export.
const STALE_GUARD_AGE_MS = 61_000;
const TIMEOUT_SECONDS = 2;
// What a case that rules out a redirect waits past: the commit that carries the last
// change, and the effects it runs, on a loaded machine. Not a wait of the hook's.
const COMMIT_MARGIN_MS = 250;

const nowEpoch = () => Math.floor(Date.now() / 1000);

const json = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), { status, headers: { 'content-type': 'application/json' } });

const refusalBody = (description: string | undefined, code: string) =>
  json(400, description === undefined ? { error: code } : { error: code, error_description: description });

const grantBody = (expiresIn: number) =>
  json(200, { access_token: 'NEW', token_type: 'Bearer', expires_in: expiresIn, refresh_token: 'REFRESH-2' });

interface TokenRequest {
  at: number;
  // Only the hook's own renewals carry a signal: the library adds one only when a timeout is passed.
  bounded: boolean;
  settled: boolean;
  aborted: boolean;
}

type TokenAnswer = (init: RequestInit | undefined, request: TokenRequest) => Promise<Response>;

const tokens = { list: [] as TokenRequest[], maxInFlight: 0 };
const discoveries = { list: [] as TokenRequest[] };
const providerRequests = () => [...discoveries.list, ...tokens.list];
const stillOut = (since = 0) => providerRequests().filter((request) => request.at >= since && !request.settled).length;
const requests = () => tokens.list.length;
const boundedRequests = () => tokens.list.filter((request) => request.bounded).length;
const abortedRequests = () => tokens.list.filter((request) => request.aborted).length;
const settledRequests = () => tokens.list.filter((request) => request.settled).length;

// Every request the test can still end, so afterEach can end them all.
const pending: { end: () => void; release: (answer: () => Response) => void }[] = [];
const strays: string[] = [];

const refusal =
  (description: string | undefined, code = 'invalid_grant'): TokenAnswer =>
  () =>
    Promise.resolve(refusalBody(description, code));

const outage: TokenAnswer = () => Promise.reject(new TypeError('Failed to fetch'));

const grant =
  (expiresIn = 3600): TokenAnswer =>
  () =>
    Promise.resolve(grantBody(expiresIn));

const abortError = () => new globalThis.DOMException('aborted', 'AbortError');

// A hang that honours the signal, as a real fetch does.
const hang: TokenAnswer = (init, request) =>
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
const hold: TokenAnswer = () =>
  new Promise<Response>((resolve, reject) => {
    pending.push({ end: () => reject(new TypeError('Failed to fetch')), release: (answer) => resolve(answer()) });
  });

const after =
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

const byBound =
  (answer: { bounded: TokenAnswer; unbounded: TokenAnswer }): TokenAnswer =>
  (init, request) =>
    (request.bounded ? answer.bounded : answer.unbounded)(init, request);

const discoveryDocument: TokenAnswer = () => Promise.resolve(json(200, SEEDED_METADATA));

const answers = { token: refusal(SESSION_ENDED), discovery: discoveryDocument };

const urlOf = (input: unknown): string =>
  typeof input === 'string' ? input : input instanceof URL ? input.href : (input as Request).url;

const answered = (list: TokenRequest[], answer: TokenAnswer, init?: RequestInit): Promise<Response> => {
  const request: TokenRequest = { at: Date.now(), bounded: init?.signal != null, settled: false, aborted: false };
  list.push(request);
  return answer(init, request).finally(() => {
    request.settled = true;
  });
};

const routedFetch = (input: unknown, init?: RequestInit): Promise<Response> => {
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
class GatedStore {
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

interface ScreenOptions {
  wall: boolean;
  automaticSilentRenew: boolean;
  expiresInSeconds: number;
  scope?: string;
  grantScope?: string;
  timeoutSeconds?: number;
}

const scopeOf = (options: ScreenOptions) => options.scope ?? (options.wall ? 'openid offline_access' : 'openid');
const clientOf = (options: ScreenOptions) => (options.wall ? 'kiosk-wall' : 'kiosk-web');

const settingsFor = (options: ScreenOptions) => ({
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
const asConfiguredForProduction = (options: ScreenOptions): UserManagerSettings => ({
  ...settingsFor(options),
  // Production's own endpoints would be strays here; what matters is whether it seeds any.
  metadata: production.metadata === undefined ? undefined : SEEDED_METADATA,
  requestTimeoutInSeconds: production.requestTimeoutInSeconds,
  silentRequestTimeoutInSeconds: production.silentRequestTimeoutInSeconds,
  maxSilentRenewTimeoutRetries: production.maxSilentRenewTimeoutRetries,
});

const seedGrant = async (target: UserManager, options: ScreenOptions) => {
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

let manager: UserManager;
let signinRedirect: MockInstance<UserManager['signinRedirect']>;
let info: MockInstance<typeof console.info>;
// What the screen had logged, and how many token answers it had, at each redirect.
const redirects: { transitions: string[]; settled: number }[] = [];

const transitions = () =>
  info.mock.calls
    .filter((call) => call[0] === '[resilience]')
    .map((call) => String((call[1] as { transition?: unknown }).transition));
const verdictsLogged = () => transitions().filter((transition) => transition.startsWith('renewal→'));

const adoptManager = (next: UserManager) => {
  manager = next;
  signinRedirect = vi.spyOn(manager, 'signinRedirect').mockImplementation(() => {
    redirects.push({ transitions: transitions(), settled: settledRequests() });
    // A real redirect never returns: the page navigates away.
    return new Promise<void>(() => undefined);
  });
  Object.assign(authConfig.oidcConfig, { userManager: manager });
};

const startManager = async (options: ScreenOptions) => {
  const next = new UserManager(settingsFor(options));
  await seedGrant(next, options);
  adoptManager(next);
};

const startRestart = async (options: { wall: boolean; timeoutSeconds?: number }) => {
  window.localStorage.setItem(WAS_AUTHENTICATED, 'true');
  await startManager({
    wall: options.wall,
    automaticSilentRenew: false,
    expiresInSeconds: -100,
    timeoutSeconds: options.timeoutSeconds,
  });
};

const startAsConfiguredForProduction = async (options: ScreenOptions) => {
  const next = new UserManager(asConfiguredForProduction(options));
  await seedGrant(next, options);
  adoptManager(next);
};

const startRestartAsConfiguredForProduction = async (options: { wall: boolean }) => {
  window.localStorage.setItem(WAS_AUTHENTICATED, 'true');
  await startAsConfiguredForProduction({ wall: options.wall, automaticSilentRenew: false, expiresInSeconds: -100 });
};

// The stale grant is on disk before the manager exists, so its constructor
// arms the one-second expired timer, and the provider's first load is held
// until that timer has fired.
const startRestartWhoseExpiryFiresFirst = async (options: { wall: boolean }) => {
  window.localStorage.setItem(WAS_AUTHENTICATED, 'true');
  const screenOptions = { wall: options.wall, automaticSilentRenew: true, expiresInSeconds: -100 };
  await seedGrant(new UserManager({ ...settingsFor(screenOptions), automaticSilentRenew: false }), screenOptions);
  const gated = new GatedStore();
  const next = new UserManager({ ...settingsFor(screenOptions), userStore: gated });
  gated.close();
  next.events.addAccessTokenExpired(() => gated.open());
  adoptManager(next);
};

const renderApp = (options: { strict?: boolean } = {}) => {
  const app = (
    <Provider store={store}>
      <App />
    </Provider>
  );
  return render(options.strict === true ? <StrictMode>{app}</StrictMode> : app);
};

// Every settle on a timer-driven event carries an explicit bound well above
// the library's timers and the hook's schedule.
const SETTLE = { timeout: 30_000 };
const LADDER = { timeout: 45_000 };
// Above the sum of any one test's waits, so the wait that ran out is what fails and is named.
const TEST_TIMEOUT = 240_000;

// The waits the ladder asks the timer for, in order: what it asks does not depend on when a loaded
// machine gets round to it.
const recordLadderWaits = (random: number) => {
  const ladder = [1, 2, 3, 4, 5].map((attempt) => delayForAttemptMs(attempt, () => random));
  const timers = vi.spyOn(window, 'setTimeout');
  return () => timers.mock.calls.flatMap(([, delay]) => ladder.filter((wait) => wait === delay));
};

const notAuthorized = () => screen.queryByTestId('identity-not-authorized');
const reconnecting = () => screen.queryByTestId('identity-reconnecting');
const sessionExpiredHeading = () => screen.queryByRole('heading', { name: /session expired/i });
const redirected = () => signinRedirect.mock.calls.length > 0;
const attemptShown = () => screen.queryByTestId('identity-reconnecting-attempt')?.textContent?.replace(/\s+/g, ' ');

const settleOnAnOutcome = () =>
  waitFor(
    () =>
      expect(
        redirected() || notAuthorized() !== null || sessionExpiredHeading() !== null || reconnecting() !== null,
      ).toBe(true),
    SETTLE,
  );

// ADR-0150's asserted absence: nothing positive follows, so the wait is bounded
// by the latest moment the thing being ruled out could still happen.
const outlast = (milliseconds: number) => new Promise<void>((resolve) => setTimeout(resolve, milliseconds));
const outlastTheCommitAndItsEffects = () => outlast(COMMIT_MARGIN_MS + 500);

// Listeners never remove themselves: the library's Event.raise iterates the
// live array, so a self-removing listener makes the next one skip.
const countEvents = (subscribe: (handler: () => void) => void) => {
  const seen = { count: 0 };
  subscribe(() => {
    seen.count += 1;
  });
  return seen;
};

const endEveryPendingRequest = () => {
  for (const request of pending.splice(0)) request.end();
};

const releaseEveryPendingRequest = (answer: () => Response) => {
  for (const request of pending.splice(0)) request.release(answer);
};

const expectNeverRedirectedAndStillRefused = () => {
  expect(signinRedirect).not.toHaveBeenCalled();
  expect(transitions()).not.toContain('expired→redirecting');
  expect(verdictsLogged()).not.toContain('renewal→interactive');
  expect(notAuthorized()).toBeInTheDocument();
};

// A revoked client is answered 401, unlike a refused grant's 400.
const revokedClient: TokenAnswer = () =>
  Promise.resolve(
    json(401, { error: 'invalid_client', error_description: 'Invalid client or Invalid client credentials' }),
  );

const loggedCauses = () =>
  info.mock.calls
    .filter((call) => call[0] === '[resilience]')
    .map((call) => call[1] as { transition?: unknown; cause?: unknown })
    .filter((entry) => String(entry.transition).startsWith('renewal→'))
    .map((entry) => ({ transition: String(entry.transition), cause: entry.cause }));

describe('A spent session, an expiring token and an absent provider, attacked', () => {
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

  const failAutomaticRenewal = async (options: ScreenOptions, answer: TokenAnswer) => {
    await startManager(options);
    answers.token = answer;
    renderApp();
    // Both the raw renew-error event and auth.error are classified, so a
    // refused or recoverable failure logs twice; an interactive one redirects.
    await waitFor(() => expect(redirected() || verdictsLogged().length >= 2).toBe(true), SETTLE);
  };

  describe('The session-ended answer is matched exactly, on the code and the description', () => {
    // Guards: green before and after. Any other description stays refused.
    it.each([
      { name: 'lower case', description: 'token is not active' },
      { name: 'upper case', description: 'TOKEN IS NOT ACTIVE' },
      { name: 'leading space', description: ' Token is not active' },
      { name: 'trailing space', description: 'Token is not active ' },
      { name: 'trailing full stop', description: 'Token is not active.' },
      { name: 'a longer description containing it', description: 'Refresh token is not active' },
      { name: 'a localised provider', description: 'Token ist nicht aktiv' },
      { name: 'an offline session that ended', description: 'Offline session not active' },
      { name: 'an empty description', description: '' },
      { name: 'no description at all', description: undefined },
    ])('A non-wall screen refused with invalid_grant and $name stays not authorized', async ({ description }) => {
      await failAutomaticRenewal(
        { wall: false, automaticSilentRenew: true, expiresInSeconds: 61 },
        refusal(description),
      );

      expectNeverRedirectedAndStillRefused();
      expect(verdictsLogged().every((verdict) => verdict === 'renewal→refused')).toBe(true);
    });

    // Guard: the description alone is not the rule; the code is half of it.
    it('A non-wall screen whose client is refused with the session-ended description stays not authorized', async () => {
      await failAutomaticRenewal(
        { wall: false, automaticSilentRenew: true, expiresInSeconds: 61 },
        refusal(SESSION_ENDED, 'invalid_client'),
      );

      expectNeverRedirectedAndStillRefused();
    });

    // Guards: an answer the classifier calls recoverable stays recoverable,
    // whatever its description says.
    it.each([
      { name: 'the description sent as the code', description: undefined, code: SESSION_ENDED },
      { name: 'a temporary refusal', description: SESSION_ENDED, code: 'temporarily_unavailable' },
      { name: 'the code in upper case', description: SESSION_ENDED, code: 'INVALID_GRANT' },
    ])(
      'A non-wall screen answered with $name keeps trying and is not sent to sign in',
      async ({ description, code }) => {
        await failAutomaticRenewal(
          { wall: false, automaticSilentRenew: true, expiresInSeconds: 61 },
          refusal(description, code),
        );

        expect(signinRedirect).not.toHaveBeenCalled();
        expect(verdictsLogged().every((verdict) => verdict === 'renewal→recoverable')).toBe(true);
        expect(screen.getByTestId('wall-stand-in')).toBeInTheDocument();
      },
    );
  });

  describe('A wall is told apart by its configured scope', () => {
    // Guards: green before and after. A4: the configured scope decides, read as a set of words.
    it.each([
      { name: 'its offline scope first', scope: 'offline_access openid', grantScope: undefined },
      {
        name: 'a further scope after its offline scope',
        scope: 'openid offline_access profile',
        grantScope: undefined,
      },
      { name: 'a stored grant that does not echo the offline scope', scope: undefined, grantScope: 'openid' },
    ])(
      'A wall display configured with $name and refused as session-ended is not redirected',
      async ({ scope, grantScope }) => {
        await failAutomaticRenewal(
          { wall: true, automaticSilentRenew: true, expiresInSeconds: 61, scope, grantScope },
          refusal(SESSION_ENDED),
        );

        expectNeverRedirectedAndStillRefused();
      },
    );

    // Red on unfixed: the not-authorized screen. A wrong fix that reads the
    // grant's scope rather than the configuration stays refused here.
    it('A non-wall screen whose stored grant happens to carry the offline scope is still sent to sign in', async () => {
      await failAutomaticRenewal(
        { wall: false, automaticSilentRenew: true, expiresInSeconds: 61, grantScope: 'openid offline_access' },
        refusal(SESSION_ENDED),
      );
      await outlastTheCommitAndItsEffects();

      expect(signinRedirect).toHaveBeenCalledTimes(1);
      expect(signinRedirect).toHaveBeenCalledWith({ state: { returnTo: LAYOUT_PATH } });
      expect(sessionExpiredHeading()).not.toBeInTheDocument();
      expect(notAuthorized()).not.toBeInTheDocument();
    });
  });

  // A screen the provider shuts out, or a wall, never reaches a sign-in, whichever renewal hears the answer.
  describe('No path sends a wall, a disabled account or a signed-out account to sign in', () => {
    const shutOut = [
      { cause: 'a wall whose grant ended', wall: true, description: SESSION_ENDED },
      { cause: 'a disabled account', wall: false, description: 'User disabled' },
      { cause: 'a signed-out account', wall: false, description: 'Session not active' },
    ];

    // Guards: green before and after.
    it.each(shutOut)(
      'The restart attempt refused for $cause ends not authorized',
      async ({ wall: isWall, description }) => {
        await startRestart({ wall: isWall });
        answers.token = refusal(description);
        renderApp();
        await settleOnAnOutcome();
        await outlastTheCommitAndItsEffects();

        expectNeverRedirectedAndStillRefused();
      },
    );

    it.each(shutOut)(
      'A ladder attempt refused for $cause ends not authorized',
      async ({ wall: isWall, description }) => {
        vi.spyOn(Math, 'random').mockReturnValue(0.5);
        await startRestart({ wall: isWall });
        answers.token = outage;
        renderApp();
        await screen.findByTestId('identity-reconnecting', undefined, SETTLE);

        answers.token = refusal(description);
        await waitFor(() => expect(redirected() || notAuthorized() !== null).toBe(true), LADDER);
        await outlastTheCommitAndItsEffects();

        expectNeverRedirectedAndStillRefused();
      },
      TEST_TIMEOUT,
    );

    it.each(shutOut)(
      "The gateway's renewal refused for $cause ends not authorized",
      async ({ wall: isWall, description }) => {
        await startManager({ wall: isWall, automaticSilentRenew: false, expiresInSeconds: 3600 });
        answers.token = refusal(description);
        renderApp();
        await screen.findByTestId('wall-stand-in', undefined, SETTLE);

        await expect(renewSession()).resolves.toBeUndefined();
        await settleOnAnOutcome();
        await outlastTheCommitAndItsEffects();

        expectNeverRedirectedAndStillRefused();
      },
    );

    // Red on unfixed: the expiry event redirects while the library's renewal is out.
    it.each(shutOut)(
      'The renewal an expiry starts, refused for $cause, ends not authorized',
      async ({ wall: isWall, description }) => {
        await startManager({ wall: isWall, automaticSilentRenew: true, expiresInSeconds: 3 });
        answers.token = byBound({ unbounded: hold, bounded: refusal(description) });
        renderApp();
        const expired = countEvents((handler) => manager.events.addAccessTokenExpired(handler));
        await screen.findByTestId('wall-stand-in', undefined, SETTLE);

        await waitFor(() => expect(expired.count).toBeGreaterThan(0), SETTLE);
        await waitFor(() => expect(redirected() || notAuthorized() !== null).toBe(true), SETTLE);
        await outlastTheCommitAndItsEffects();

        expectNeverRedirectedAndStillRefused();
      },
      TEST_TIMEOUT,
    );

    // Guard: green on unfixed. A refused verdict is terminal;
    // a later answer that the session ended must not turn a shut-out screen
    // into a sign-in form.
    it('A screen already shut out is not sent to sign in by a late answer that its session ended', async () => {
      await startManager({ wall: false, automaticSilentRenew: true, expiresInSeconds: 61 });
      let first = true;
      answers.token = (init, request) => {
        if (first) {
          first = false;
          return hold(init, request);
        }
        return refusal('User disabled')(init, request);
      };
      renderApp();
      const renewErrors = countEvents((handler) => manager.events.addSilentRenewError(handler));
      await screen.findByTestId('wall-stand-in', undefined, SETTLE);
      await waitFor(() => expect(requests()).toBe(1), SETTLE);

      await expect(renewSession()).resolves.toBeUndefined();
      await screen.findByTestId('identity-not-authorized', undefined, SETTLE);

      releaseEveryPendingRequest(() => refusalBody(SESSION_ENDED, 'invalid_grant'));
      await waitFor(() => expect(renewErrors.count).toBeGreaterThan(0), SETTLE);
      // The gateway's refusal, then the late answer from the event and from auth.error.
      await waitFor(() => expect(redirected() || verdictsLogged().length >= 3).toBe(true), SETTLE);
      await outlastTheCommitAndItsEffects();

      expect(signinRedirect).not.toHaveBeenCalled();
      expect(transitions()).not.toContain('expired→redirecting');
      expect(notAuthorized()).toBeInTheDocument();
    });
  });

  describe('A spent session reaches sign-in through every renewal the hook starts', () => {
    const paths = [
      {
        path: 'the restart attempt',
        start: async () => {
          await startRestart({ wall: false });
          answers.token = refusal(SESSION_ENDED);
          renderApp();
        },
      },
      {
        path: "the gateway's renewal",
        start: async () => {
          await startManager({ wall: false, automaticSilentRenew: false, expiresInSeconds: 3600 });
          answers.token = refusal(SESSION_ENDED);
          renderApp();
          await screen.findByTestId('wall-stand-in', undefined, SETTLE);
          await expect(renewSession()).resolves.toBeUndefined();
        },
      },
      {
        path: 'the renewal an expiry starts',
        start: async () => {
          await startManager({ wall: false, automaticSilentRenew: true, expiresInSeconds: 3 });
          answers.token = byBound({ unbounded: hold, bounded: refusal(SESSION_ENDED) });
          renderApp();
          const expired = countEvents((handler) => manager.events.addAccessTokenExpired(handler));
          await waitFor(() => expect(expired.count).toBeGreaterThan(0), SETTLE);
        },
      },
    ];

    // Red on unfixed: not authorized (restart, gateway), or a redirect on the
    // expiry event before any answer (expiry). These three renewals hold the
    // in-flight mark while the cause arrives, so a fix that routes the
    // interactive verdict through the cause-less branch never redirects here.
    it.each(paths)(
      'A non-wall screen whose session ended, heard by $path, is sent to sign in once',
      async ({ start }) => {
        await start();
        await settleOnAnOutcome();
        await outlastTheCommitAndItsEffects();

        expect(signinRedirect).toHaveBeenCalledTimes(1);
        expect(signinRedirect).toHaveBeenCalledWith({ state: { returnTo: LAYOUT_PATH } });
        expect(sessionExpiredHeading()).not.toBeInTheDocument();
        expect(redirects[0]?.transitions).toContain('renewal→interactive');
        expect(verdictsLogged()).not.toContain('renewal→refused');
        expect(notAuthorized()).not.toBeInTheDocument();
      },
      TEST_TIMEOUT,
    );

    // Red on unfixed: not authorized (restart, gateway), or "Session expired"
    // reached by the expiry event without any answer (expiry).
    it.each(paths)(
      'A non-wall screen whose session ended, heard by $path while a sign-in is fresh, shows Session expired',
      async ({ start }) => {
        window.sessionStorage.setItem(REDIRECT_GUARD, String(Date.now()));
        await start();
        await settleOnAnOutcome();
        await outlastTheCommitAndItsEffects();

        expect(sessionExpiredHeading()).toBeInTheDocument();
        expect(signinRedirect).not.toHaveBeenCalled();
        expect(verdictsLogged()).toContain('renewal→interactive');
        expect(verdictsLogged()).not.toContain('renewal→refused');
        expect(notAuthorized()).not.toBeInTheDocument();
      },
      TEST_TIMEOUT,
    );

    // Red on unfixed: not authorized. Under StrictMode, as main.tsx renders it.
    it('A non-wall screen whose session ran out under StrictMode is sent to sign in once', async () => {
      await startManager({ wall: false, automaticSilentRenew: true, expiresInSeconds: 61 });
      answers.token = refusal(SESSION_ENDED);
      renderApp({ strict: true });
      await settleOnAnOutcome();
      await outlastTheCommitAndItsEffects();

      expect(signinRedirect).toHaveBeenCalledTimes(1);
      expect(signinRedirect).toHaveBeenCalledWith({ state: { returnTo: LAYOUT_PATH } });
      expect(sessionExpiredHeading()).not.toBeInTheDocument();
      expect(notAuthorized()).not.toBeInTheDocument();
    });
  });

  describe('Expiry', () => {
    // Probe 1. Guard: green before and after. The gateway's renewal holds the
    // in-flight mark, so the expiry must not start a second request beside it.
    // The provider's default timeout keeps that renewal out past the expiry.
    it.each([
      { name: 'wall display', wall: true },
      { name: 'non-wall screen', wall: false },
    ])(
      "A token that expires while the gateway's renewal is out makes no second request and sends nobody away ($name)",
      async ({ wall: isWall }) => {
        await startManager({ wall: isWall, automaticSilentRenew: false, expiresInSeconds: 3, timeoutSeconds: 10 });
        answers.token = hang;
        renderApp();
        const expired = countEvents((handler) => manager.events.addAccessTokenExpired(handler));
        await screen.findByTestId('wall-stand-in', undefined, SETTLE);

        const renewal = renewSession();
        try {
          await waitFor(() => expect(requests()).toBe(1), SETTLE);
          await waitFor(() => expect(expired.count).toBeGreaterThan(0), SETTLE);
          expect(requests()).toBe(1);
          expect(signinRedirect).not.toHaveBeenCalled();
        } finally {
          endEveryPendingRequest();
          await renewal;
        }

        // The renewal ended for an outage; the ladder's first attempt comes after the renewal's failure is classified.
        await waitFor(() => expect(requests()).toBeGreaterThanOrEqual(2), SETTLE);
        expect(signinRedirect).not.toHaveBeenCalled();
        expect(wall.unmounted).toBe(0);
      },
      TEST_TIMEOUT,
    );

    // Guard: green before and after. The in-flight mark also covers the
    // restart attempt, the renewal the expired event raced.
    it('A token that expires while the restart attempt is out makes no second request and sends nobody away', async () => {
      await startManager({ wall: false, automaticSilentRenew: true, expiresInSeconds: -100 });
      window.localStorage.setItem(WAS_AUTHENTICATED, 'true');
      answers.token = after(TIMEOUT_SECONDS * 1000 - 500, outage);
      renderApp();
      const expired = countEvents((handler) => manager.events.addAccessTokenExpired(handler));

      await waitFor(() => expect(expired.count).toBeGreaterThan(0), SETTLE);
      expect(requests()).toBe(1);
      await waitFor(() => expect(reconnecting() !== null || redirected()).toBe(true), SETTLE);
      expect(signinRedirect).not.toHaveBeenCalled();
    });

    // Probe 2. Red on unfixed: the expiry redirects before anything answered.
    it.each([
      { name: 'a non-wall screen whose session ended', wall: false, answer: refusal(SESSION_ENDED) },
      { name: 'a wall display whose grant ended', wall: true, answer: refusal(SESSION_ENDED) },
      { name: 'a non-wall screen whose provider is away', wall: false, answer: outage },
    ])(
      'A restart whose expiry fires before the restart attempt acts only on an answer, for $name',
      async ({ wall: isWall, answer }) => {
        await startRestartWhoseExpiryFiresFirst({ wall: isWall });
        answers.token = answer;
        renderApp();
        await settleOnAnOutcome();
        await outlastTheCommitAndItsEffects();

        for (const redirect of redirects) {
          expect(redirect.settled, 'a redirect before any answer was classified').toBeGreaterThanOrEqual(1);
          expect(redirect.transitions).toContain('renewal→interactive');
        }
        expect(signinRedirect.mock.calls.length).toBe(isWall || answer === outage ? 0 : 1);
        expect(transitions()).not.toContain('expired→final');
      },
      TEST_TIMEOUT,
    );

    // Red on unfixed: the restart effect sends the stored grant again after the expiry's renewal did.
    it.each([
      {
        name: 'a non-wall screen whose session ended',
        wall: false,
        line: 'renewal→interactive',
      },
      {
        name: 'a wall display whose grant ended',
        wall: true,
        line: 'renewal→refused',
      },
    ])(
      'A restart whose expiry fires first presents its stored grant once, for $name',
      async ({ wall: isWall, line }) => {
        await startRestartWhoseExpiryFiresFirst({ wall: isWall });
        answers.token = refusal(SESSION_ENDED);
        renderApp();
        await settleOnAnOutcome();
        await outlastTheCommitAndItsEffects();

        expect(requests()).toBe(1);
        expect(verdictsLogged()).toEqual([line]);
      },
      TEST_TIMEOUT,
    );

    // Red on unfixed: a redirect at expiry. A fix that falls back without a
    // cause the moment the timed-out renewal returns redirects at the abort.
    it(
      'A wall whose expiry renewal times out, and whose late grant then arrives, stays mounted and recovers',
      async () => {
        await startManager({ wall: true, automaticSilentRenew: true, expiresInSeconds: 3 });
        answers.token = byBound({ unbounded: hold, bounded: hang });
        renderApp();
        const expired = countEvents((handler) => manager.events.addAccessTokenExpired(handler));
        const loaded = countEvents((handler) => manager.events.addUserLoaded(handler));
        await screen.findByTestId('wall-stand-in', undefined, SETTLE);

        await waitFor(() => expect(expired.count).toBeGreaterThan(0), SETTLE);
        await waitFor(() => expect(redirected() || abortedRequests() >= 1).toBe(true), SETTLE);
        expect(signinRedirect).not.toHaveBeenCalled();
        await waitFor(() => expect(verdictsLogged()).toContain('renewal→recoverable'), SETTLE);

        answers.token = grant();
        releaseEveryPendingRequest(() => grantBody(3600));
        await waitFor(() => expect(loaded.count).toBeGreaterThan(0), SETTLE);
        await waitFor(() => expect(transitions()).toContain('renewal→recovered'), SETTLE);

        expect(signinRedirect).not.toHaveBeenCalled();
        expect(wall.mounted).toBe(1);
        expect(wall.unmounted).toBe(0);
        expect(notAuthorized()).not.toBeInTheDocument();
      },
      TEST_TIMEOUT,
    );

    // Red on unfixed: a redirect at the first expiry. A once-only expiry
    // renewal, or an in-flight mark left set after a grant, never renews twice.
    it(
      'A wall whose token expires twice in a row renews on each expiry and is never redirected',
      async () => {
        await startManager({ wall: true, automaticSilentRenew: true, expiresInSeconds: 3 });
        answers.token = byBound({ unbounded: hold, bounded: grant(3) });
        renderApp();
        const expired = countEvents((handler) => manager.events.addAccessTokenExpired(handler));
        await screen.findByTestId('wall-stand-in', undefined, SETTLE);

        await waitFor(() => expect(expired.count).toBeGreaterThan(0), SETTLE);
        await waitFor(() => expect(redirected() || (expired.count >= 2 && boundedRequests() >= 2)).toBe(true), SETTLE);

        expect(signinRedirect).not.toHaveBeenCalled();
        expect(boundedRequests()).toBeGreaterThanOrEqual(2);
        expect(wall.mounted).toBe(1);
        expect(wall.unmounted).toBe(0);
      },
      TEST_TIMEOUT,
    );

    // Guard: green before and after. A refused verdict stands through expiry
    // and makes no further request (the verdict guard).
    it('A wall already refused makes no request and no redirect when its token then expires', async () => {
      await startManager({ wall: true, automaticSilentRenew: true, expiresInSeconds: 3 });
      answers.token = refusal('User disabled');
      renderApp();
      const expired = countEvents((handler) => manager.events.addAccessTokenExpired(handler));
      await screen.findByTestId('identity-not-authorized', undefined, SETTLE);
      expect(requests()).toBe(1);

      await waitFor(() => expect(expired.count).toBeGreaterThan(0), SETTLE);
      await outlastTheCommitAndItsEffects();

      expect(requests()).toBe(1);
      expectNeverRedirectedAndStillRefused();
    });
  });

  describe('The bound', () => {
    // Guards: green before and after. The bound is the provider's configured
    // timeout and no shorter: a provider that answers inside it is not cut off.
    it('A gateway renewal the provider answers just inside its timeout is not aborted', async () => {
      await startManager({ wall: true, automaticSilentRenew: false, expiresInSeconds: 3600 });
      answers.token = after(TIMEOUT_SECONDS * 1000 - 500, grant());
      renderApp();
      await screen.findByTestId('wall-stand-in', undefined, SETTLE);

      await expect(renewSession()).resolves.toBe('NEW');
      expect(abortedRequests()).toBe(0);
    });

    it('A restart attempt the provider answers just inside its timeout brings the wall up', async () => {
      await startRestart({ wall: true });
      answers.token = after(TIMEOUT_SECONDS * 1000 - 500, grant());
      renderApp();

      await screen.findByTestId('wall-stand-in', undefined, SETTLE);
      expect(abortedRequests()).toBe(0);
      expect(reconnecting()).not.toBeInTheDocument();
    });
  });

  // Red on unfixed, and under a fix that only passes the timeout to
  // signinSilent: that timeout bounds the token request, while the discovery
  // request before it is bounded by requestTimeoutInSeconds, which the kiosk
  // does not set. Discovery hangs here, honouring its signal as a real fetch does.
  describe('A renewal that has to ask for discovery first', () => {
    const boundMs = () => manager.settings.silentRequestTimeoutInSeconds * 1000;
    const withinTheBound = () => ({ timeout: boundMs() + 2_000 });

    beforeEach(() => {
      answers.discovery = hang;
      answers.token = hang;
    });

    it(
      'A wall restarted from storage whose discovery hangs ends its restart attempt within the bound',
      async () => {
        await startRestartAsConfiguredForProduction({ wall: true });
        renderApp();
        await waitFor(() => expect(providerRequests().length).toBeGreaterThan(0), SETTLE);

        await waitFor(() => expect(stillOut(), 'requests still out after the bound').toBe(0), withinTheBound());
        await screen.findByTestId('identity-reconnecting', undefined, SETTLE);
        expect(signinRedirect).not.toHaveBeenCalled();
      },
      TEST_TIMEOUT,
    );

    it(
      'A ladder attempt whose discovery hangs ends within the bound and the ladder carries on',
      async () => {
        vi.spyOn(Math, 'random').mockReturnValue(0.5);
        await startRestartAsConfiguredForProduction({ wall: false });
        // Both hops, so the restart fails whether or not the configuration skips discovery.
        answers.discovery = outage;
        answers.token = outage;
        renderApp();
        await screen.findByTestId('identity-reconnecting', undefined, SETTLE);
        const beforeTheLadder = providerRequests().length;
        answers.discovery = hang;
        answers.token = hang;

        await waitFor(() => expect(providerRequests().length).toBeGreaterThan(beforeTheLadder), LADDER);
        await waitFor(() => expect(stillOut(), 'requests still out after the bound').toBe(0), withinTheBound());
        await waitFor(() => expect(providerRequests().length).toBeGreaterThan(beforeTheLadder + 1), LADDER);
        expect(signinRedirect).not.toHaveBeenCalled();
      },
      TEST_TIMEOUT,
    );

    it(
      'A wall whose token expires while discovery hangs ends the renewal its expiry starts within the bound',
      async () => {
        await startAsConfiguredForProduction({ wall: true, automaticSilentRenew: true, expiresInSeconds: 3 });
        const expiry = { at: 0 };
        manager.events.addAccessTokenExpired(() => {
          expiry.at = Date.now();
        });
        renderApp();
        await screen.findByTestId('wall-stand-in', undefined, SETTLE);
        await waitFor(() => expect(expiry.at).toBeGreaterThan(0), SETTLE);

        await waitFor(
          () =>
            expect(
              providerRequests().filter((request) => request.at >= expiry.at).length,
              'a renewal started by the expiry',
            ).toBeGreaterThan(0),
          SETTLE,
        );
        await waitFor(
          () => expect(stillOut(expiry.at), 'requests the expiry started still out after the bound').toBe(0),
          withinTheBound(),
        );
        expect(signinRedirect).not.toHaveBeenCalled();
        expect(wall.mounted).toBe(1);
      },
      TEST_TIMEOUT,
    );

    it(
      "The gateway's renewal on a screen restored from storage resolves within the bound when discovery hangs",
      async () => {
        await startAsConfiguredForProduction({ wall: false, automaticSilentRenew: false, expiresInSeconds: 3600 });
        renderApp();
        await screen.findByTestId('wall-stand-in', undefined, SETTLE);

        const renewal = { settled: false, value: 'not yet' as unknown };
        void renewSession().then((value) => {
          renewal.settled = true;
          renewal.value = value;
        });

        await waitFor(
          () => expect(renewal.settled, "the gateway's renewal still out after the bound").toBe(true),
          withinTheBound(),
        );
        expect(renewal.value).toBeUndefined();
        expect(stillOut()).toBe(0);
      },
      TEST_TIMEOUT,
    );

    it(
      'A wall whose automatic renewal meets a hanging discovery hands the timeout to the ladder instead of retrying every five seconds',
      async () => {
        await startAsConfiguredForProduction({ wall: true, automaticSilentRenew: true, expiresInSeconds: 61 });
        const renewErrors = countEvents((handler) => manager.events.addSilentRenewError(handler));
        renderApp();
        await screen.findByTestId('wall-stand-in', undefined, SETTLE);
        await waitFor(() => expect(discoveries.list.length).toBeGreaterThan(0), SETTLE);

        await waitFor(() => expect(renewErrors.count, 'silentRenewError within the bound').toBeGreaterThan(0), {
          timeout: boundMs() + 3_000,
        });
        expect(manager.settings.maxSilentRenewTimeoutRetries).toBe(0);
        expect(verdictsLogged()).toContain('renewal→recoverable');
        expect(signinRedirect).not.toHaveBeenCalled();
        expect(wall.mounted).toBe(1);
      },
      TEST_TIMEOUT,
    );
  });

  describe('The ladder', () => {
    // Guard: green before and after. The ladder starts at the first wait every
    // time the verdict becomes recoverable, including after a recovery.
    it(
      'Each outage starts the ladder at the first wait, the second after a recovery included',
      async () => {
        // Off centre, so that no library timer of a round length can pass for a ladder wait.
        const random = 0.45;
        const firstLadderWait = delayForAttemptMs(1, () => random);
        vi.spyOn(Math, 'random').mockReturnValue(random);
        await startRestart({ wall: false });
        const waitsAsked = recordLadderWaits(random);
        answers.token = outage;
        renderApp();
        await waitFor(() => expect(requests()).toBeGreaterThanOrEqual(2), LADDER);
        expect(waitsAsked()[0]).toBe(firstLadderWait);
        const firstWait = (tokens.list[1]?.at ?? 0) - (tokens.list[0]?.at ?? 0);

        answers.token = grant();
        await waitFor(() => expect(transitions()).toContain('renewal→recovered'), LADDER);
        await screen.findByTestId('wall-stand-in', undefined, SETTLE);

        answers.token = outage;
        const beforeSecondOutage = requests();
        const waitsBeforeSecondOutage = waitsAsked().length;
        await expect(renewSession()).resolves.toBeUndefined();
        await waitFor(() => expect(requests()).toBeGreaterThanOrEqual(beforeSecondOutage + 2), LADDER);
        expect(waitsAsked()[waitsBeforeSecondOutage]).toBe(firstLadderWait);
        const secondWait = (tokens.list[beforeSecondOutage + 1]?.at ?? 0) - (tokens.list[beforeSecondOutage]?.at ?? 0);

        // A minimum only: a loaded machine fires a timer late, never early.
        for (const wait of [firstWait, secondWait]) {
          expect(wait).toBeGreaterThanOrEqual(firstLadderWait - 250);
        }
      },
      TEST_TIMEOUT,
    );

    // Probe 3. Red on unfixed: not authorized rather than Session expired. A
    // fix that leaves the verdict recoverable keeps the ladder asking.
    it(
      'A ladder answered that the session ended, while a sign-in is fresh, stops asking',
      async () => {
        vi.spyOn(Math, 'random').mockReturnValue(0.5);
        await startRestart({ wall: false });
        answers.token = outage;
        renderApp();
        await screen.findByTestId('identity-reconnecting', undefined, SETTLE);
        const attempt = Number(/\d+/.exec(attemptShown() ?? '')?.[0] ?? '1');

        window.sessionStorage.setItem(REDIRECT_GUARD, String(Date.now()));
        answers.token = refusal(SESSION_ENDED);
        await waitFor(() => expect(sessionExpiredHeading() !== null || notAuthorized() !== null).toBe(true), LADDER);
        expect(sessionExpiredHeading()).toBeInTheDocument();
        const requestsAtVerdict = requests();

        await outlast(delayForAttemptMs(attempt + 1, () => 0.5) + 1_000);

        expect(requests()).toBe(requestsAtVerdict);
        expect(signinRedirect).not.toHaveBeenCalled();
      },
      TEST_TIMEOUT,
    );

    // Probe 4. Red on unfixed: the counter never passes 2, so the ceiling is never reached.
    it(
      'Try now at the ceiling makes one attempt at once and then waits the first wait again',
      async () => {
        // The shortest jitter, so the ceiling arrives in 21 s rather than 30 s.
        vi.spyOn(Math, 'random').mockReturnValue(0);
        await startRestart({ wall: false });
        answers.token = outage;
        renderApp();
        await waitFor(() => expect(attemptShown()).toBe('Attempt 5'), { timeout: 90_000 });

        const waitsAsked = recordLadderWaits(0);
        const waitsAskedAtRequest: number[][] = [];
        answers.token = (...request) => {
          waitsAskedAtRequest.push(waitsAsked());
          return outage(...request);
        };

        const beforeTryNow = requests();
        fireEvent.click(screen.getByRole('button', { name: /try now/i }));
        await waitFor(() => expect(requests()).toBe(beforeTryNow + 1), SETTLE);
        await waitFor(() => expect(requests()).toBe(beforeTryNow + 2), SETTLE);

        expect(waitsAskedAtRequest[0], 'asked at once').toEqual([]);
        expect(waitsAskedAtRequest[1], 'then after the first wait').toEqual([delayForAttemptMs(1, () => 0)]);
        expect(tokens.maxInFlight).toBe(1);
      },
      TEST_TIMEOUT,
    );

    // Red on unfixed: two in flight. Under StrictMode, as main.tsx renders it,
    // and with a bound longer than the first wait, as in production: with the
    // bound equal to the wait, every slow attempt is cut off before a timer
    // re-armed by the provider's state change can fire, and a ladder still
    // keyed on that state passes.
    it(
      'A provider slower than the first wait but inside the bound never has two attempts in flight under StrictMode',
      async () => {
        vi.spyOn(Math, 'random').mockReturnValue(0.5);
        await startRestart({ wall: false, timeoutSeconds: 5 });
        answers.token = after(3_000, outage);
        renderApp({ strict: true });

        await waitFor(() => expect(settledRequests()).toBeGreaterThanOrEqual(2), LADDER);

        expect(tokens.maxInFlight).toBe(1);
      },
      TEST_TIMEOUT,
    );
  });

  describe('A refusal is final for the life of the page', () => {
    it(
      'A non-wall screen already shut out is not sent to sign in after an outage and a later answer that its session ended',
      async () => {
        vi.spyOn(Math, 'random').mockReturnValue(0.5);
        await startManager({ wall: false, automaticSilentRenew: false, expiresInSeconds: 3600 });
        answers.token = refusal('User disabled');
        renderApp();
        await screen.findByTestId('wall-stand-in', undefined, SETTLE);
        await expect(renewSession()).resolves.toBeUndefined();
        await screen.findByTestId('identity-not-authorized', undefined, SETTLE);

        answers.token = outage;
        await expect(renewSession()).resolves.toBeUndefined();
        await waitFor(() => expect(verdictsLogged()).toContain('renewal→recoverable'), SETTLE);

        // Delivered through the gateway's renewal: the ladder never starts on a refused screen.
        answers.token = refusal(SESSION_ENDED);
        await expect(renewSession()).resolves.toBeUndefined();
        await waitFor(
          () => expect(redirected() || verdictsLogged().includes('renewal→interactive')).toBe(true),
          LADDER,
        );
        await outlastTheCommitAndItsEffects();

        expect(signinRedirect).not.toHaveBeenCalled();
        expect(transitions()).not.toContain('expired→redirecting');
        expect(notAuthorized()).toBeInTheDocument();
      },
      TEST_TIMEOUT,
    );

    it.each([
      { kind: 'meets an outage', later: outage },
      { kind: 'times out', later: hang },
    ])(
      'A wall whose client was refused is not mounted again when a later renewal $kind, and sends the refused client nothing more',
      async ({ later }) => {
        vi.spyOn(Math, 'random').mockReturnValue(0.5);
        await startManager({ wall: true, automaticSilentRenew: false, expiresInSeconds: 3600 });
        answers.token = revokedClient;
        renderApp();
        await screen.findByTestId('wall-stand-in', undefined, SETTLE);
        await expect(renewSession()).resolves.toBeUndefined();
        await screen.findByTestId('identity-not-authorized', undefined, SETTLE);
        const mountsWhenRefused = wall.mounted;

        answers.token = later;
        await expect(renewSession()).resolves.toBeUndefined();
        await waitFor(() => expect(verdictsLogged()).toContain('renewal→recoverable'), SETTLE);
        const requestsAfterLater = requests();

        answers.token = revokedClient;
        await outlast(delayForAttemptMs(1, () => 0.5) + COMMIT_MARGIN_MS + 1_000);

        expect(wall.mounted).toBe(mountsWhenRefused);
        expect(requests()).toBe(requestsAfterLater);
        expect(notAuthorized()).toBeInTheDocument();
        expect(signinRedirect).not.toHaveBeenCalled();
      },
      TEST_TIMEOUT,
    );

    it(
      "A wall refused while the library's renewal is still out stays not authorized when that renewal then fails",
      async () => {
        vi.spyOn(Math, 'random').mockReturnValue(0.5);
        await startManager({ wall: true, automaticSilentRenew: true, expiresInSeconds: 61 });
        const renewErrors = countEvents((handler) => manager.events.addSilentRenewError(handler));
        let libraryRenewalTaken = false;
        answers.token = (init, request) => {
          if (libraryRenewalTaken) return refusal('User disabled')(init, request);
          libraryRenewalTaken = true;
          return hold(init, request);
        };
        renderApp();
        await screen.findByTestId('wall-stand-in', undefined, SETTLE);
        await waitFor(() => expect(requests()).toBe(1), SETTLE);
        await expect(renewSession()).resolves.toBeUndefined();
        await screen.findByTestId('identity-not-authorized', undefined, SETTLE);
        const mountsWhenRefused = wall.mounted;
        const requestsWhenRefused = requests();

        endEveryPendingRequest();
        await waitFor(() => expect(renewErrors.count).toBeGreaterThanOrEqual(1), SETTLE);
        await waitFor(() => expect(verdictsLogged()).toContain('renewal→recoverable'), SETTLE);
        await outlast(delayForAttemptMs(1, () => 0.5) + COMMIT_MARGIN_MS + 1_000);

        expect(notAuthorized()).toBeInTheDocument();
        expect(wall.mounted).toBe(mountsWhenRefused);
        expect(requests()).toBe(requestsWhenRefused);
        expect(signinRedirect).not.toHaveBeenCalled();
      },
      TEST_TIMEOUT,
    );

    it.each([
      { attempt: "the ladder's own attempt", joined: false },
      { attempt: 'a gateway renewal the ladder joined', joined: true },
    ])(
      'A ladder attempt granted after the screen was refused neither brings the wall back nor logs a recovery ($attempt)',
      async ({ joined }) => {
        vi.spyOn(Math, 'random').mockReturnValue(0.5);
        await startManager({ wall: true, automaticSilentRenew: true, expiresInSeconds: 61 });
        const bounded = { answer: outage };
        answers.token = byBound({ unbounded: hold, bounded: (init, request) => bounded.answer(init, request) });
        renderApp();
        await screen.findByTestId('wall-stand-in', undefined, SETTLE);
        await waitFor(() => expect(pending.length).toBe(1), SETTLE);
        const libraryRenewal = pending[0];

        await expect(renewSession()).resolves.toBeUndefined();
        await waitFor(() => expect(verdictsLogged()).toContain('renewal→recoverable'), SETTLE);

        bounded.answer = hold;
        let ladderJoined: Promise<string | undefined> | undefined;
        if (joined) {
          ladderJoined = renewSession();
          await waitFor(() => expect(pending.length).toBe(2), SETTLE);
          const requestsWhenHeld = requests();
          await outlast(delayForAttemptMs(1, () => 0.5) + 1_000);
          expect(requests()).toBe(requestsWhenHeld);
        } else {
          await waitFor(() => expect(pending.length).toBe(2), LADDER);
        }

        libraryRenewal?.release(() => refusalBody('User disabled', 'invalid_grant'));
        await screen.findByTestId('identity-not-authorized', undefined, SETTLE);
        const mountsWhenRefused = wall.mounted;

        const loaded = countEvents((handler) => manager.events.addUserLoaded(handler));
        for (const request of pending.splice(0)) if (request !== libraryRenewal) request.release(() => grantBody(3600));
        await ladderJoined;
        await waitFor(() => expect(loaded.count).toBeGreaterThan(0), SETTLE);
        await outlastTheCommitAndItsEffects();

        expect(notAuthorized()).toBeInTheDocument();
        expect(wall.mounted).toBe(mountsWhenRefused);
        expect(signinRedirect).not.toHaveBeenCalled();
        expect(transitions()).not.toContain('renewal→recovered');
      },
      TEST_TIMEOUT,
    );
  });

  describe('The resilience log names the cause', () => {
    it.each([
      {
        answer: 'a wall client that was revoked',
        code: 'invalid_client',
        transition: 'renewal→refused',
        wall: true,
        token: revokedClient,
        settle: () => screen.findByTestId('identity-not-authorized', undefined, SETTLE),
      },
      {
        answer: 'a disabled account',
        code: 'invalid_grant',
        transition: 'renewal→refused',
        wall: false,
        token: refusal('User disabled'),
        settle: () => screen.findByTestId('identity-not-authorized', undefined, SETTLE),
      },
      {
        answer: 'a session that ended',
        code: 'invalid_grant',
        transition: 'renewal→interactive',
        wall: false,
        token: refusal(SESSION_ENDED),
        settle: () => waitFor(() => expect(redirected()).toBe(true), SETTLE),
      },
    ])(
      'The resilience log names $answer by its code',
      async ({ code, transition, wall: isWall, token, settle }) => {
        await startManager({ wall: isWall, automaticSilentRenew: false, expiresInSeconds: 3600 });
        answers.token = token;
        renderApp();
        await screen.findByTestId('wall-stand-in', undefined, SETTLE);
        await expect(renewSession()).resolves.toBeUndefined();
        await settle();
        await outlastTheCommitAndItsEffects();

        const logged = loggedCauses();
        expect(logged.length).toBeGreaterThan(0);
        expect(logged.map((entry) => entry.transition)).toContain(transition);
        expect(logged.map((entry) => entry.cause)).toEqual(logged.map(() => code));
      },
      TEST_TIMEOUT,
    );

    it(
      'The resilience log names an automatic renewal that was refused by its code, on both lines it logs',
      async () => {
        await startManager({ wall: true, automaticSilentRenew: true, expiresInSeconds: 61 });
        answers.token = revokedClient;
        renderApp();
        await waitFor(() => expect(verdictsLogged().length).toBeGreaterThanOrEqual(2), SETTLE);
        await outlastTheCommitAndItsEffects();

        const logged = loggedCauses();
        expect(logged.length).toBeGreaterThanOrEqual(2);
        expect(logged.map((entry) => entry.cause)).toEqual(logged.map(() => 'invalid_client'));
      },
      TEST_TIMEOUT,
    );

    it.each([
      { failure: 'an outage', name: 'TypeError', answer: outage },
      { failure: 'a request that timed out', name: 'ErrorTimeout', answer: hang },
    ])(
      'The resilience log names a failure that carries no code by its error name ($failure)',
      async ({ name, answer }) => {
        await startManager({ wall: true, automaticSilentRenew: false, expiresInSeconds: 3600 });
        answers.token = answer;
        renderApp();
        await screen.findByTestId('wall-stand-in', undefined, SETTLE);
        await expect(renewSession()).resolves.toBeUndefined();
        await waitFor(() => expect(verdictsLogged()).toContain('renewal→recoverable'), SETTLE);

        const causes = loggedCauses()
          .filter((entry) => entry.transition === 'renewal→recoverable')
          .map((entry) => entry.cause);
        expect(causes.length).toBeGreaterThan(0);
        expect(causes).toEqual(causes.map(() => name));
      },
      TEST_TIMEOUT,
    );
  });
  describe('A slow commit cannot let the cause-less fallback pre-empt the cause', () => {
    const SLOW_COMMIT_MS = 400;

    const resetStall = () => {
      stall.ms = 0;
      stall.fired = false;
    };
    beforeEach(resetStall);
    afterEach(resetStall);

    const expectNeverRedirected = () => {
      expect(signinRedirect).not.toHaveBeenCalled();
      expect(transitions()).not.toContain('expired→redirecting');
      expect(verdictsLogged()).not.toContain('renewal→interactive');
    };

    const expectStillRefused = () => {
      expect(stall.fired).toBe(true);
      expectNeverRedirectedAndStillRefused();
    };

    const expectStayedRecoverable = (screenShown: () => HTMLElement | null) => {
      expect(stall.fired).toBe(true);
      expectNeverRedirected();
      expect(verdictsLogged()).toContain('renewal→recoverable');
      expect(notAuthorized()).not.toBeInTheDocument();
      expect(screenShown()).toBeInTheDocument();
    };

    const wallStandIn = () => screen.queryByTestId('wall-stand-in');

    it.each([
      {
        name: 'A wall whose gateway renewal is refused stays not authorized when the commit that carries the cause is slow',
        token: revokedClient,
        expectOutcome: expectStillRefused,
      },
      {
        name: 'A wall whose gateway renewal meets an outage stays mounted and recoverable when the commit that carries the cause is slow',
        token: outage,
        expectOutcome: () => expectStayedRecoverable(wallStandIn),
      },
    ])(
      '$name',
      async ({ token, expectOutcome }) => {
        await startManager({ wall: true, automaticSilentRenew: false, expiresInSeconds: 3600 });
        answers.token = token;
        renderApp();
        await screen.findByTestId('wall-stand-in', undefined, SETTLE);
        stall.ms = SLOW_COMMIT_MS;

        await expect(renewSession()).resolves.toBeUndefined();
        await waitFor(() => expect(redirected() || verdictsLogged().length >= 1).toBe(true), SETTLE);
        await outlastTheCommitAndItsEffects();

        expectOutcome();
      },
      TEST_TIMEOUT,
    );

    it.each([
      {
        name: 'A wall whose restart attempt is refused stays not authorized when the commit that carries the cause is slow',
        token: refusal(SESSION_ENDED),
        expectOutcome: expectStillRefused,
      },
      {
        name: 'A wall whose restart attempt meets an outage shows reconnecting when the commit that carries the cause is slow',
        token: outage,
        expectOutcome: () => expectStayedRecoverable(reconnecting),
      },
    ])(
      '$name',
      async ({ token, expectOutcome }) => {
        await startRestart({ wall: true });
        answers.token = token;
        // It fires in the reconnecting screen, which the commit that carries the unclassified cause renders.
        stall.ms = SLOW_COMMIT_MS;

        renderApp();
        await settleOnAnOutcome();
        await outlastTheCommitAndItsEffects();

        expectOutcome();
      },
      TEST_TIMEOUT,
    );

    it(
      'A wall whose expiry renewal is refused stays not authorized when the commit that carries the cause is slow',
      async () => {
        await startManager({ wall: true, automaticSilentRenew: true, expiresInSeconds: 3 });
        answers.token = byBound({ unbounded: hold, bounded: refusal(SESSION_ENDED) });
        const expired = countEvents((handler) => manager.events.addAccessTokenExpired(handler));
        renderApp();
        await screen.findByTestId('wall-stand-in', undefined, SETTLE);
        stall.ms = SLOW_COMMIT_MS;

        await waitFor(() => expect(expired.count).toBeGreaterThan(0), SETTLE);
        await waitFor(() => expect(redirected() || notAuthorized() !== null).toBe(true), SETTLE);
        await outlastTheCommitAndItsEffects();

        expectStillRefused();
      },
      TEST_TIMEOUT,
    );
  });

  describe('An answer is acted on once', () => {
    it.each([
      { source: "its own renewal's answer", automaticSilentRenew: false, expiresInSeconds: 3600, verdicts: 1 },
      {
        source: "the library's renewal, reported twice",
        automaticSilentRenew: true,
        expiresInSeconds: 61,
        verdicts: 2,
      },
    ])(
      'A screen that showed Session expired is not sent to sign in by a later change that carries no new answer ($source)',
      async ({ automaticSilentRenew, expiresInSeconds, verdicts }) => {
        await startManager({ wall: false, automaticSilentRenew, expiresInSeconds });
        answers.token = refusal(SESSION_ENDED);
        window.sessionStorage.setItem(REDIRECT_GUARD, String(Date.now()));
        renderApp();
        await screen.findByTestId('wall-stand-in', undefined, SETTLE);
        if (!automaticSilentRenew) await expect(renewSession()).resolves.toBeUndefined();
        await waitFor(() => expect(sessionExpiredHeading()).toBeInTheDocument(), SETTLE);
        await waitFor(() => expect(verdictsLogged().length).toBeGreaterThanOrEqual(verdicts), SETTLE);
        await outlastTheCommitAndItsEffects();
        expect(signinRedirect).not.toHaveBeenCalled();
        const verdictsBefore = verdictsLogged().length;

        window.sessionStorage.setItem(REDIRECT_GUARD, String(Date.now() - STALE_GUARD_AGE_MS));
        answers.token = hold;
        void renewSession();
        await waitFor(() => expect(stillOut()).toBe(1), SETTLE);
        await outlastTheCommitAndItsEffects();

        expect(signinRedirect).not.toHaveBeenCalled();
        expect(verdictsLogged().length).toBe(verdictsBefore);
        expect(sessionExpiredHeading()).toBeInTheDocument();
      },
      TEST_TIMEOUT,
    );
  });
});
