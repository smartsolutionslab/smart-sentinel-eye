import { useEffect } from 'react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { virtualTimePerTest } from '@smart-sentinel-eye/shared/test/virtualTime';
import { cleanup, render, screen, waitFor, fireEvent, act } from '@testing-library/react';
import { Provider } from 'react-redux';
import { UserManager, User, WebStorageStateStore, type UserManagerSettings } from 'oidc-client-ts';
import type { BaseQueryApi } from '@reduxjs/toolkit/query';

// The real react-oidc-context and oidc-client-ts, not doubles: the defect rests
// on what the real provider does with a refused renewal. A real UserManager is
// injected into the real App by mocking `./app/auth`.
vi.stubEnv('VITE_API_GATEWAY_URL', 'http://gateway.test');

// What the cameras remote's stream stand-in saw: the lifecycle in which the
// real viewer closes its WHEP session.
const streamStandIn = vi.hoisted(() => ({ mounted: 0, unmounted: 0 }));

const authConfig = vi.hoisted(() => ({ oidcConfig: {} as Record<string, unknown> }));
vi.mock('./app/auth', () => authConfig);

const ALL_21_SCOPES = [
  'sse.variables.write',
  'sse.identity.kiosks.read',
  'sse.identity.devices.read',
  'sse.audit.read',
  'sse.cameras.read',
  'sse.overlays.read',
  'sse.identity.devices.write',
  'sse.rules.read',
  'sse.overlays.write',
  'sse.events.read',
  'sse.streams.write',
  'sse.layouts.write',
  'sse.variables.read',
  'sse.events.write',
  'sse.identity.kiosks.write',
  'sse.rules.write',
  'sse.webhooks.write',
  'sse.cameras.write',
  'sse.streams.read',
  'sse.events.types.write',
  'sse.layouts.read',
].join(' ');

// The remote and the shared API hooks are stand-ins: the property under test is
// the auth gate, not the pages. Copied from App.test.tsx, not imported.
vi.mock('@module-federation/runtime', () => ({
  registerRemotes: () => undefined,
  loadRemote: async () => ({
    default: function StreamStandIn() {
      useEffect(() => {
        streamStandIn.mounted += 1;
        return () => {
          streamStandIn.unmounted += 1;
        };
      }, []);
      return (
        <section className="p-6">
          <header className="flex items-center justify-between mb-6">
            <h1 className="text-2xl font-semibold">Cameras</h1>
            <button>Register camera</button>
          </header>
        </section>
      );
    },
  }),
  getInstance: () => null,
}));

vi.mock('@smart-sentinel-eye/shared/api/cameras.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/cameras.api')>();
  return {
    ...actual,
    useListCamerasQuery: () => ({
      data: { items: [], count: 0, offset: 0, limit: 50 },
      isLoading: false,
      isFetching: false,
      error: undefined,
      refetch: vi.fn(),
    }),
    useRegisterCameraMutation: () => [
      vi.fn(async () => ({ data: 'noop' })),
      { isLoading: false, error: undefined, reset: vi.fn() },
    ],
  };
});

vi.mock('@smart-sentinel-eye/shared/api/streams.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/streams.api')>();
  return {
    ...actual,
    useGetStreamQuery: () => ({ data: undefined, isLoading: false, error: undefined }),
    useListStreamsQuery: () => ({ data: [], isLoading: false, error: undefined }),
  };
});

vi.mock('@smart-sentinel-eye/shared/api/layouts.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/layouts.api')>();
  return {
    ...actual,
    useListLayoutsQuery: () => ({
      data: { chains: [], published: [] },
      isLoading: false,
      isFetching: false,
      error: undefined,
      refetch: vi.fn(),
    }),
    useCreateLayoutDraftMutation: () => [
      vi.fn(async () => ({ data: 'noop' })),
      { isLoading: false, error: undefined, reset: vi.fn() },
    ],
    usePublishRevisionMutation: () => [vi.fn(async () => ({ data: 1 })), { isLoading: false }],
    useArchiveRevisionMutation: () => [vi.fn(async () => ({ data: 1 })), { isLoading: false }],
    useBranchDraftRevisionMutation: () => [vi.fn(async () => ({ data: 2 })), { isLoading: false }],
    useRevertRevisionMutation: () => [vi.fn(async () => ({ data: 1 })), { isLoading: false }],
  };
});

vi.mock('@smart-sentinel-eye/shared/api/overlays.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/overlays.api')>();
  return {
    ...actual,
    useListOverlaysQuery: () => ({
      data: { chains: [], published: [] },
      isLoading: false,
      isFetching: false,
      error: undefined,
      refetch: vi.fn(),
    }),
    useCreateOverlayDraftMutation: () => [
      vi.fn(async () => ({ data: 'noop' })),
      { isLoading: false, error: undefined, reset: vi.fn() },
    ],
    usePublishOverlayRevisionMutation: () => [vi.fn(async () => ({ data: 1 })), { isLoading: false }],
    useArchiveOverlayRevisionMutation: () => [vi.fn(async () => ({ data: 1 })), { isLoading: false }],
    useBranchDraftOverlayRevisionMutation: () => [vi.fn(async () => ({ data: 2 })), { isLoading: false }],
    useRevertOverlayRevisionMutation: () => [vi.fn(async () => ({ data: 1 })), { isLoading: false }],
  };
});

vi.mock('@smart-sentinel-eye/shared/api/systemVariables.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/systemVariables.api')>();
  return {
    ...actual,
    useListVariablesQuery: () => ({
      data: [],
      isLoading: false,
      isFetching: false,
      error: undefined,
      refetch: vi.fn(),
    }),
    useGetVariableQuery: () => ({ data: undefined, isLoading: false }),
    useGetOverlaySnapshotQuery: () => ({ data: undefined, isLoading: false }),
    useDefineVariableMutation: () => [
      vi.fn(async () => ({ data: 'noop' })),
      { isLoading: false, error: undefined, reset: vi.fn() },
    ],
    useSetVariableValueMutation: () => [vi.fn(async () => ({ data: 'noop' })), { isLoading: false }],
    useArchiveVariableMutation: () => [vi.fn(async () => ({ data: 'noop' })), { isLoading: false }],
  };
});

const { App } = await import('./App');
const { store } = await import('./app/store');
const { BoundedUserManager } = await import('./app/boundedUserManager');
const { oidcConfig: productionConfig } = await vi.importActual<{ oidcConfig: Partial<UserManagerSettings> }>(
  './app/auth',
);
const { gatewayBaseQuery, renewSession, setAccessTokenProvider, setOnSessionExpired, setSessionRenewer } =
  await import('@smart-sentinel-eye/shared/api/gateway');

const AUTHORITY = 'https://keycloak.test/realms/smart-sentinel-eye';
const TOKEN_ENDPOINT = `${AUTHORITY}/protocol/openid-connect/token`;

const nowEpoch = () => Math.floor(Date.now() / 1000);

const queryApi = {
  signal: new globalThis.AbortController().signal,
  abort: () => undefined,
  dispatch: () => undefined,
  getState: () => ({}),
  extra: undefined,
  endpoint: 'test',
  type: 'query',
  forced: false,
} as unknown as BaseQueryApi;

const json = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), { status, headers: { 'content-type': 'application/json' } });

const navManifest = () =>
  json(200, {
    schemaVersion: 1,
    remote: 'cameras',
    basePath: '/cameras',
    entries: [{ path: '/cameras', label: 'Cameras', order: 10, requiredScopes: ['sse.cameras.read'] }],
  });

const refusedRenewal = () => json(400, { error: 'invalid_grant', error_description: 'Token is not active' });

type FetchInit = Parameters<typeof fetch>[1];

// Answers per test; fetch is routed by URL so one stub serves the manifest,
// the token endpoint and the gateway.
const answers = {
  token: (_init?: FetchInit): Promise<Response> => Promise.resolve(refusedRenewal()),
  discovery: (_init?: FetchInit): Promise<Response> => Promise.reject(new TypeError('Failed to fetch')),
  gateway: (): Response => json(200, { items: [], count: 0, offset: 0, limit: 50 }),
};
const tokenRequests = vi.hoisted(() => ({ count: 0 }));
const gatewayRequestCount = vi.hoisted(() => ({ count: 0 }));

const urlOf = (input: unknown): string =>
  typeof input === 'string' ? input : input instanceof URL ? input.href : (input as Request).url;

const routedFetch = (input: unknown, init?: FetchInit): Promise<Response> => {
  const url = urlOf(input);
  if (url.includes('/.well-known/openid-configuration')) {
    return answers.discovery(init);
  }
  if (url.startsWith(TOKEN_ENDPOINT)) {
    tokenRequests.count += 1;
    return answers.token(init);
  }
  if (url.startsWith('http://gateway.test')) {
    gatewayRequestCount.count += 1;
    return Promise.resolve(answers.gateway());
  }
  return Promise.resolve(navManifest());
};

let manager: UserManager;

const startManager = async (options: {
  automaticSilentRenew: boolean;
  expiresInSeconds: number;
  silentRequestTimeoutInSeconds?: number;
  seedMetadata?: boolean;
  asConfiguredForProduction?: boolean;
}) => {
  const Manager = options.asConfiguredForProduction === true ? BoundedUserManager : UserManager;
  manager = new Manager({
    ...(options.asConfiguredForProduction === true ? productionConfig : {}),
    authority: AUTHORITY,
    client_id: 'management-web',
    redirect_uri: 'http://localhost/',
    userStore: new WebStorageStateStore({ store: window.sessionStorage }),
    ...(options.seedMetadata === false
      ? {}
      : {
          metadata: {
            issuer: AUTHORITY,
            authorization_endpoint: `${AUTHORITY}/protocol/openid-connect/auth`,
            token_endpoint: TOKEN_ENDPOINT,
          },
        }),
    automaticSilentRenew: options.automaticSilentRenew,
    ...(options.silentRequestTimeoutInSeconds === undefined
      ? {}
      : { silentRequestTimeoutInSeconds: options.silentRequestTimeoutInSeconds }),
  });
  await manager.storeUser(
    new User({
      access_token: 'OLD-TOKEN',
      refresh_token: 'REFRESH',
      token_type: 'Bearer',
      scope: ALL_21_SCOPES,
      profile: {
        sub: 'operator',
        iss: AUTHORITY,
        aud: 'management-web',
        exp: nowEpoch() + options.expiresInSeconds,
        iat: nowEpoch(),
      },
      expires_at: nowEpoch() + options.expiresInSeconds,
    }),
  );
  Object.assign(authConfig.oidcConfig, { userManager: manager });
};

const renderApp = () =>
  render(
    <Provider store={store}>
      <App />
    </Provider>,
  );

const layoutsLink = () => screen.findByRole('link', { name: /^layouts$/i });

// Subscribed after the provider's own listener, so it runs after the provider's
// dispatch for the same event. Probes never remove themselves: the library
// iterates its handler array while raising, so a self-removal skips the next one.
const nextSilentRenewError = () =>
  new Promise<void>((resolve) => {
    manager.events.addSilentRenewError(() => resolve());
  });

// Subscribes straight after render and holds the refusal until the console is
// up: a first render slower than the one-second renewal timer must not leave
// the probe subscribed after the event has fired.
const startRefusedAutomaticRenewal = async () => {
  await startManager({ automaticSilentRenew: true, expiresInSeconds: 61 });
  let release: (response: Response) => void = () => undefined;
  answers.token = () => {
    answers.token = () => Promise.resolve(refusedRenewal());
    return new Promise<Response>((resolve) => {
      release = resolve;
    });
  };
  renderApp();
  const renewalFailed = nextSilentRenewError();
  try {
    await layoutsLink();
    await waitFor(() => expect(tokenRequests.count).toBe(1));
  } finally {
    release(refusedRenewal());
  }
  await renewalFailed;
  // Let the provider's own dispatch for that event reach the DOM.
  await act(async () => undefined);
};

const nextAccessTokenExpired = () =>
  new Promise<void>((resolve) => {
    manager.events.addAccessTokenExpired(() => resolve());
  });

const nextUserLoaded = () =>
  new Promise<void>((resolve) => {
    manager.events.addUserLoaded(() => resolve());
  });

// Holds the first token answer until released; later requests are refused.
const holdFirstTokenAnswer = () => {
  let release: (response: Response) => void = () => undefined;
  const held = new Promise<Response>((resolve) => {
    release = resolve;
  });
  answers.token = () => {
    answers.token = () => Promise.resolve(refusedRenewal());
    return held;
  };
  return (response: Response) => release(response);
};

const grantedRenewal = () =>
  json(200, { access_token: 'NEW-TOKEN', token_type: 'Bearer', expires_in: 3600, refresh_token: 'REFRESH-2' });

describe('A failed renewal keeps the console', () => {
  virtualTimePerTest();

  beforeEach(() => {
    window.history.pushState({}, '', '/layouts');
    tokenRequests.count = 0;
    gatewayRequestCount.count = 0;
    streamStandIn.mounted = 0;
    streamStandIn.unmounted = 0;
    answers.token = () => Promise.resolve(refusedRenewal());
    answers.discovery = () => Promise.reject(new TypeError('Failed to fetch'));
    answers.gateway = () => json(200, { items: [], count: 0, offset: 0, limit: 50 });
    vi.stubGlobal('fetch', vi.fn(routedFetch));
    vi.spyOn(console, 'info').mockImplementation(() => undefined);
  });

  afterEach(() => {
    cleanup();
    manager.stopSilentRenew();
    manager.events.unload();
    window.sessionStorage.clear();
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
    setAccessTokenProvider(() => undefined);
    setSessionRenewer(() => Promise.resolve(undefined));
    setOnSessionExpired(() => undefined);
  });

  it('A refused automatic renewal leaves a signed-in operator on the console', async () => {
    await startRefusedAutomaticRenewal();

    expect(screen.getByRole('link', { name: /^layouts$/i })).toBeInTheDocument();
    expect(screen.queryByRole('heading', { name: /sign-in failed/i })).not.toBeInTheDocument();
    expect(window.location.pathname).toBe('/layouts');
  });

  it('A renewal started by a refused request keeps the console mounted while it runs', async () => {
    await startManager({ automaticSilentRenew: false, expiresInSeconds: 3600 });
    let release: (response: Response) => void = () => undefined;
    answers.token = () =>
      new Promise<Response>((resolve) => {
        release = resolve;
      });
    renderApp();
    const link = await layoutsLink();

    const renewal = renewSession();
    const renewed = json(200, {
      access_token: 'NEW',
      token_type: 'Bearer',
      expires_in: 3600,
      refresh_token: 'REFRESH-2',
    });
    try {
      await waitFor(() => expect(tokenRequests.count).toBe(1));

      expect(screen.queryByText(/signing in/i)).not.toBeInTheDocument();
      expect(screen.getByRole('link', { name: /^layouts$/i })).toBe(link);
    } finally {
      // Always answer, so a failed assertion cannot leave the gateway's
      // single-flight renewal pending for the next test.
      release(renewed);
    }

    await expect(renewal).resolves.toBe('NEW');
    expect(screen.getByRole('link', { name: /^layouts$/i })).toBe(link);
  });

  it('After a refused renewal a refused request ends on Session expired and signing in returns to the same page', async () => {
    await startRefusedAutomaticRenewal();
    const signinRedirect = vi.spyOn(manager, 'signinRedirect').mockResolvedValue();
    answers.gateway = () => new Response(null, { status: 401 });

    await act(async () => {
      await gatewayBaseQuery('cameras')('items', queryApi, {});
    });

    expect(await screen.findByRole('heading', { name: /session expired/i })).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: /^sign in$/i }));
    expect(signinRedirect).toHaveBeenCalledWith({ state: { returnTo: '/layouts' } });
  });

  it('A first load shows Signing in until the stored session is read', async () => {
    await startManager({ automaticSilentRenew: false, expiresInSeconds: 3600 });

    renderApp();

    expect(screen.getByText(/signing in/i)).toBeInTheDocument();
    expect(await layoutsLink()).toBeInTheDocument();
  });

  it('A console whose automatic renewal was refused ends on Session expired when its token expires, and what it streamed is unmounted', async () => {
    window.history.pushState({}, '', '/cameras');
    await startManager({ automaticSilentRenew: true, expiresInSeconds: 3 });
    renderApp();
    const expired = nextAccessTokenExpired();
    await screen.findByRole('link', { name: /^layouts$/i });
    await waitFor(() => expect(streamStandIn.mounted).toBeGreaterThan(0));
    const signinRedirect = vi.spyOn(manager, 'signinRedirect').mockResolvedValue();

    await expired;
    await act(async () => undefined);

    expect(await screen.findByRole('heading', { name: /session expired/i })).toBeInTheDocument();
    await waitFor(() => expect(streamStandIn.unmounted).toBeGreaterThan(0));
    expect(screen.queryByRole('heading', { name: /sign-in failed/i })).not.toBeInTheDocument();
    expect(gatewayRequestCount.count).toBe(0);
    fireEvent.click(screen.getByRole('button', { name: /^sign in$/i }));
    expect(signinRedirect).toHaveBeenCalledWith({ state: { returnTo: '/cameras' } });
  });

  it('A token that expires while its automatic renewal is in flight ends on Session expired once that renewal is refused', async () => {
    await startManager({ automaticSilentRenew: true, expiresInSeconds: 4 });
    const release = holdFirstTokenAnswer();
    renderApp();
    const expired = nextAccessTokenExpired();
    const link = await layoutsLink();
    try {
      await waitFor(() => expect(tokenRequests.count).toBe(1));
      await expired;
      await act(async () => undefined);

      expect(screen.getByRole('link', { name: /^layouts$/i })).toBe(link);
      expect(screen.queryByRole('heading', { name: /session expired/i })).not.toBeInTheDocument();
    } finally {
      release(refusedRenewal());
    }

    expect(await screen.findByRole('heading', { name: /session expired/i })).toBeInTheDocument();
    expect(screen.queryByRole('heading', { name: /sign-in failed/i })).not.toBeInTheDocument();
  });

  it('A token that expires while its automatic renewal is in flight keeps the console when that renewal is granted', async () => {
    window.history.pushState({}, '', '/cameras');
    await startManager({ automaticSilentRenew: true, expiresInSeconds: 4 });
    const release = holdFirstTokenAnswer();
    renderApp();
    const expired = nextAccessTokenExpired();
    const loaded = nextUserLoaded();
    const link = await layoutsLink();
    try {
      await waitFor(() => expect(streamStandIn.mounted).toBe(1));
      await waitFor(() => expect(tokenRequests.count).toBe(1));
      await expired;
      await act(async () => undefined);
      expect(screen.getByRole('link', { name: /^layouts$/i })).toBe(link);
    } finally {
      release(grantedRenewal());
    }
    await loaded;
    await act(async () => undefined);

    expect(screen.getByRole('link', { name: /^layouts$/i })).toBe(link);
    expect(screen.queryByRole('heading', { name: /session expired/i })).not.toBeInTheDocument();
    expect(streamStandIn.mounted).toBe(1);
    expect(streamStandIn.unmounted).toBe(0);
  });

  it('A Sign in that fails on Session expired leaves the console ended, and what it streamed is not mounted again', async () => {
    window.history.pushState({}, '', '/cameras');
    await startManager({ automaticSilentRenew: true, expiresInSeconds: 3 });
    renderApp();
    const expired = nextAccessTokenExpired();
    await layoutsLink();
    await waitFor(() => expect(streamStandIn.mounted).toBe(1));
    await expired;
    await act(async () => undefined);
    expect(await screen.findByRole('heading', { name: /session expired/i })).toBeInTheDocument();
    const signinRedirect = vi.spyOn(manager, 'signinRedirect').mockRejectedValue(new TypeError('Failed to fetch'));

    await act(async () => {
      fireEvent.click(screen.getByRole('button', { name: /^sign in$/i }));
      await (signinRedirect.mock.results[0]?.value as Promise<unknown>).catch(() => undefined);
    });
    await act(async () => undefined);

    expect(screen.getByRole('heading', { name: /session expired/i })).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: /^layouts$/i })).not.toBeInTheDocument();
    expect(streamStandIn.mounted).toBe(1);
    expect(streamStandIn.unmounted).toBe(1);
  });

  // The console's own renewal, started by a refused request after the automatic
  // renewal was refused, is held across the token's expiry.
  const startOwnRenewalHeldAcrossExpiry = async (gateway: () => Response) => {
    window.history.pushState({}, '', '/cameras');
    await startManager({ automaticSilentRenew: true, expiresInSeconds: 4 });
    renderApp();
    const automaticRenewalRefused = nextSilentRenewError();
    const expired = nextAccessTokenExpired();
    const loaded = nextUserLoaded();
    const link = await layoutsLink();
    await waitFor(() => expect(streamStandIn.mounted).toBe(1));
    await automaticRenewalRefused;
    await act(async () => undefined);

    const release = holdFirstTokenAnswer();
    answers.gateway = gateway;
    const request = gatewayBaseQuery('cameras')('items', queryApi, {});
    await waitFor(() => expect(tokenRequests.count).toBe(2));
    await expired;
    await act(async () => undefined);
    return { link, release, request, loaded };
  };

  it("A token that expires while the console's own renewal is in flight waits for that renewal, and ends on Session expired when it is refused", async () => {
    const { link, release, request } = await startOwnRenewalHeldAcrossExpiry(() => new Response(null, { status: 401 }));
    try {
      expect(screen.queryByRole('heading', { name: /session expired/i })).not.toBeInTheDocument();
      expect(screen.getByRole('link', { name: /^layouts$/i })).toBe(link);
      expect(streamStandIn.unmounted).toBe(0);
    } finally {
      release(refusedRenewal());
      await act(async () => {
        await request;
      });
    }

    expect(await screen.findByRole('heading', { name: /session expired/i })).toBeInTheDocument();
    expect(screen.queryByRole('heading', { name: /sign-in failed/i })).not.toBeInTheDocument();
  });

  it("A token that expires while the console's own renewal is in flight keeps the same console when that renewal is granted", async () => {
    let refused = false;
    const { link, release, request, loaded } = await startOwnRenewalHeldAcrossExpiry(() => {
      if (refused) {
        return json(200, { items: [], count: 0, offset: 0, limit: 50 });
      }
      refused = true;
      return new Response(null, { status: 401 });
    });
    try {
      expect(screen.queryByRole('heading', { name: /session expired/i })).not.toBeInTheDocument();
      expect(screen.getByRole('link', { name: /^layouts$/i })).toBe(link);
    } finally {
      release(grantedRenewal());
      await act(async () => {
        await request;
      });
    }
    await loaded;
    await act(async () => undefined);

    expect(screen.getByRole('link', { name: /^layouts$/i })).toBe(link);
    expect(screen.queryByRole('heading', { name: /session expired/i })).not.toBeInTheDocument();
    expect(streamStandIn.mounted).toBe(1);
    expect(streamStandIn.unmounted).toBe(0);
  });

  it("A renewal started by a refused request ends on Session expired within the provider's timeout when the identity provider never answers", async () => {
    await startManager({ automaticSilentRenew: false, expiresInSeconds: 3600, silentRequestTimeoutInSeconds: 2 });
    const hung: Array<(reason: unknown) => void> = [];
    const signals: Array<NonNullable<FetchInit>['signal']> = [];
    const abortError = () => new globalThis.DOMException('The operation was aborted.', 'AbortError');
    answers.token = (init) =>
      new Promise<Response>((_resolve, reject) => {
        hung.push(reject);
        signals.push(init?.signal);
        init?.signal?.addEventListener('abort', () => reject(abortError()));
      });
    answers.gateway = () => new Response(null, { status: 401 });
    renderApp();
    await layoutsLink();

    const request = gatewayBaseQuery('cameras')('items', queryApi, {});
    try {
      await waitFor(() => expect(tokenRequests.count).toBe(1));

      expect(await screen.findByRole('heading', { name: /session expired/i }, { timeout: 6_000 })).toBeInTheDocument();
      expect(signals[0]?.aborted).toBe(true);
    } finally {
      hung.forEach((reject) => reject(abortError()));
      await act(async () => {
        await request;
      });
    }
  });

  it("A console restored from storage ends on Session expired within the provider's timeout when its own renewal stalls on discovery", async () => {
    window.history.pushState({}, '', '/cameras');
    await startManager({
      automaticSilentRenew: true,
      expiresInSeconds: 4,
      silentRequestTimeoutInSeconds: 2,
      seedMetadata: false,
    });
    const hung: Array<(reason: unknown) => void> = [];
    let discoveryRequests = 0;
    const abortError = () => new globalThis.DOMException('The operation was aborted.', 'AbortError');
    renderApp();
    const automaticRenewalRefused = nextSilentRenewError();
    await layoutsLink();
    await waitFor(() => expect(streamStandIn.mounted).toBe(1));
    await automaticRenewalRefused;
    await act(async () => undefined);

    answers.discovery = (init) =>
      new Promise<Response>((_resolve, reject) => {
        discoveryRequests += 1;
        hung.push(reject);
        init?.signal?.addEventListener('abort', () => reject(abortError()));
      });
    answers.gateway = () => new Response(null, { status: 401 });
    const request = gatewayBaseQuery('cameras')('items', queryApi, {});
    try {
      await waitFor(() => expect(discoveryRequests).toBe(1));

      expect(await screen.findByRole('heading', { name: /session expired/i }, { timeout: 4_000 })).toBeInTheDocument();
      await waitFor(() => expect(streamStandIn.unmounted).toBe(1));
    } finally {
      hung.forEach((reject) => reject(abortError()));
      await act(async () => {
        await request;
      });
    }
  });

  // Never answers, and rejects only when its signal aborts, as a real fetch does.
  const hangingRequests = () => {
    const pending: Array<() => void> = [];
    const answer = (init?: FetchInit) =>
      new Promise<Response>((_resolve, reject) => {
        const abort = () => reject(new globalThis.DOMException('The operation was aborted.', 'AbortError'));
        pending.push(abort);
        init?.signal?.addEventListener('abort', abort);
      });
    return { answer, count: () => pending.length, rejectAll: () => pending.forEach((abort) => abort()) };
  };

  // Not one long act: React commits nothing until an act ends.
  const wait = (seconds: number) => {
    const until = Date.now() + seconds * 1000;
    return waitFor(() => expect(Date.now()).toBeGreaterThanOrEqual(until), { timeout: (seconds + 5) * 1000 });
  };

  it.each([
    { stall: 'token endpoint', seedMetadata: true },
    { stall: 'discovery document', seedMetadata: false },
  ])(
    'An automatic renewal whose $stall never answers keeps the console until its token expires, then ends it',
    async ({ seedMetadata }) => {
      window.history.pushState({}, '', '/cameras');
      await startManager({
        automaticSilentRenew: true,
        expiresInSeconds: 90,
        seedMetadata,
        asConfiguredForProduction: true,
      });
      const provider = hangingRequests();
      answers.token = provider.answer;
      answers.discovery = provider.answer;
      renderApp();
      const expired = nextAccessTokenExpired();
      const link = await layoutsLink();
      await waitFor(() => expect(streamStandIn.mounted).toBe(1));
      const signinRedirect = vi.spyOn(manager, 'signinRedirect').mockResolvedValue();
      try {
        await wait(80);
        expect(screen.getByRole('link', { name: /^layouts$/i })).toBe(link);
        expect(streamStandIn.unmounted).toBe(0);

        await act(async () => {
          await expired;
        });

        expect(await screen.findByRole('heading', { name: /session expired/i })).toBeInTheDocument();
        await waitFor(() => expect(streamStandIn.unmounted).toBe(1));
        await wait(60);
        // The automatic renewal and the console's one retry.
        expect(provider.count()).toBe(2);
        fireEvent.click(screen.getByRole('button', { name: /^sign in$/i }));
        expect(signinRedirect).toHaveBeenCalledWith({ state: { returnTo: '/cameras' } });
      } finally {
        provider.rejectAll();
        await act(async () => undefined);
      }
    },
    240_000,
  );

  it('A renewal is given up ten seconds after it started, however its requests share the time', async () => {
    await startManager({
      automaticSilentRenew: true,
      expiresInSeconds: 90,
      seedMetadata: false,
      asConfiguredForProduction: true,
    });
    const provider = hangingRequests();
    let startedAt = 0;
    answers.discovery = async () => {
      startedAt = Date.now();
      await new Promise((resolve) => setTimeout(resolve, 7_000));
      return json(200, { issuer: AUTHORITY, token_endpoint: TOKEN_ENDPOINT });
    };
    answers.token = provider.answer;
    renderApp();
    let givenUpAfter: number | undefined;
    void nextSilentRenewError().then(() => {
      givenUpAfter = Date.now() - startedAt;
    });
    await layoutsLink();
    try {
      await wait(60);

      expect(givenUpAfter).toBeGreaterThanOrEqual(9_500);
      expect(givenUpAfter).toBeLessThan(12_000);
    } finally {
      provider.rejectAll();
      await act(async () => undefined);
    }
  }, 240_000);

  it('A provider that answers again after one stalled renewal keeps the console past its first token', async () => {
    await startManager({ automaticSilentRenew: true, expiresInSeconds: 90, asConfiguredForProduction: true });
    const provider = hangingRequests();
    answers.token = (init) => {
      answers.token = () => Promise.resolve(grantedRenewal());
      return provider.answer(init);
    };
    renderApp();
    const link = await layoutsLink();
    try {
      await wait(120);

      expect(screen.getByRole('link', { name: /^layouts$/i })).toBe(link);
      expect(screen.queryByRole('heading', { name: /session expired/i })).not.toBeInTheDocument();
      expect(tokenRequests.count).toBe(2);
    } finally {
      provider.rejectAll();
      await act(async () => undefined);
    }
  }, 240_000);
});
