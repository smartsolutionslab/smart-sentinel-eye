import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { cleanup, render, screen, waitFor, fireEvent, act } from '@testing-library/react';
import { Provider } from 'react-redux';
import { UserManager, User, WebStorageStateStore } from 'oidc-client-ts';
import type { BaseQueryApi } from '@reduxjs/toolkit/query';
import { fireWindowFocus, installFocusListeners } from '@smart-sentinel-eye/shared/test/focusRefetch';

// The real react-oidc-context and oidc-client-ts, not doubles: the defect rests
// on what the real provider does with a refused renewal. A real UserManager is
// injected into the real App by mocking `./app/auth`.
vi.stubEnv('VITE_API_GATEWAY_URL', 'http://gateway.test');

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
// the auth gate, not the pages. Copied from App.test.tsx, not imported. The
// walls and audit clients stay real, so a page can make a real request.
vi.mock('@module-federation/runtime', () => ({
  registerRemotes: () => undefined,
  loadRemote: async () => ({
    default: () => (
      <section className="p-6">
        <header className="flex items-center justify-between mb-6">
          <h1 className="text-2xl font-semibold">Cameras</h1>
          <button>Register camera</button>
        </header>
      </section>
    ),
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
const { store, resetApiCaches } = await import('./app/store');
const { gatewayBaseQuery, renewSession, setAccessTokenProvider, setOnSessionExpired, setSessionRenewer } =
  await import('@smart-sentinel-eye/shared/api/gateway');

const AUTHORITY = 'https://keycloak.test/realms/smart-sentinel-eye';
const TOKEN_ENDPOINT = `${AUTHORITY}/protocol/openid-connect/token`;
const GATEWAY = 'http://gateway.test';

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

const grantedRenewal = (accessToken: string) =>
  json(200, {
    access_token: accessToken,
    token_type: 'Bearer',
    expires_in: 3600,
    refresh_token: `${accessToken}-REFRESH`,
  });

const unauthorized = () => new Response(null, { status: 401 });

const auditRow = () => ({
  auditIdentifier: '11111111-1111-1111-1111-111111111111',
  occurredAt: '2026-05-30T10:00:00Z',
  receivedAt: '2026-05-30T10:00:00Z',
  fab: 'munich',
  eventKind: 'CameraRegisteredV1',
  resourceKind: 'camera',
  resourceIdentifier: '33333333-3333-3333-3333-333333333333',
  actorIdentifier: '22222222-2222-2222-2222-222222222222',
  actorIsSystem: false,
  actorUsername: 'admin@munich.test',
  eventIdentifier: '44444444-4444-4444-4444-444444444444',
  payload: '{"cameraIdentifier":"33333333-3333-3333-3333-333333333333"}',
  payloadSizeBytes: 2,
  schemaVersion: 1,
});

// Each page's client gets the shape it reads, so a page that does reach the
// gateway renders rather than throwing on someone else's body.
const answerGatewayByRoute = (url: string): Response => {
  if (url.includes('/layout-composition/walls')) return json(200, []);
  if (url.includes('/audit-observability/audit')) return json(200, { rows: [auditRow()], nextCursor: null });
  return json(200, { items: [], count: 0, offset: 0, limit: 50 });
};

// Answers per test; fetch is routed by URL so one stub serves the manifest,
// the token endpoint and the gateway.
const answers = {
  token: (): Promise<Response> => Promise.resolve(refusedRenewal()),
  gateway: (url: string): Response => answerGatewayByRoute(url),
};
const tokenRequests = vi.hoisted(() => ({ count: 0 }));
const gatewayRequests: Array<{ url: string; authorization: string | null }> = [];

const requestsTo = (route: string) => gatewayRequests.filter((request) => request.url.includes(route));

// Refuses only the route a probe drives, so the page's own reads cannot start
// or join the renewal under test.
const refuseOnly =
  (route: string) =>
  (url: string): Response =>
    url.includes(route) ? unauthorized() : answerGatewayByRoute(url);

const urlOf = (input: unknown): string =>
  typeof input === 'string' ? input : input instanceof URL ? input.href : (input as Request).url;

const authorizationOf = (input: unknown): string | null =>
  typeof input === 'object' && input !== null && 'headers' in input
    ? (input as Request).headers.get('Authorization')
    : null;

const routedFetch = (input: unknown): Promise<Response> => {
  const url = urlOf(input);
  if (url.startsWith(TOKEN_ENDPOINT)) {
    tokenRequests.count += 1;
    return answers.token();
  }
  if (url.startsWith(GATEWAY)) {
    gatewayRequests.push({ url, authorization: authorizationOf(input) });
    return Promise.resolve(answers.gateway(url));
  }
  return Promise.resolve(navManifest());
};

// The token endpoint answers in the given order; a request past the script is
// answered with a refusal, and counted, so it shows up in the assertions.
const answerTokenInTurn = (...script: Array<() => Response>) => {
  answers.token = () => Promise.resolve((script.shift() ?? refusedRenewal)());
};

// Holds the next token answer until the test releases it; later requests are
// refused at once. Released in a `finally` by every caller, so the gateway's
// single-flight renewal can never stay pending into the next test.
const holdNextTokenAnswer = () => {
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

let manager: UserManager;

const startManager = async (options: { automaticSilentRenew: boolean; expiresInSeconds: number }) => {
  manager = new UserManager({
    authority: AUTHORITY,
    client_id: 'management-web',
    redirect_uri: 'http://localhost/',
    userStore: new WebStorageStateStore({ store: window.sessionStorage }),
    metadata: {
      issuer: AUTHORITY,
      authorization_endpoint: `${AUTHORITY}/protocol/openid-connect/auth`,
      token_endpoint: TOKEN_ENDPOINT,
    },
    automaticSilentRenew: options.automaticSilentRenew,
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

// Subscribed after the provider's own listener, so it runs after the
// provider's dispatch for the same event.
const nextSilentRenewError = () =>
  new Promise<void>((resolve) => {
    const handler = () => {
      manager.events.removeSilentRenewError(handler);
      resolve();
    };
    manager.events.addSilentRenewError(handler);
  });

const nextAccessTokenExpired = () =>
  new Promise<void>((resolve) => {
    const handler = () => {
      manager.events.removeAccessTokenExpired(handler);
      resolve();
    };
    manager.events.addAccessTokenExpired(handler);
  });

const consoleUpWithRenewalRequested = async () => {
  const link = await layoutsLink();
  await waitFor(() => expect(tokenRequests.count).toBe(1));
  return link;
};

// Unlike the red file's helper, this one subscribes straight after render and
// holds the refusal until the console is up: a first render slower than the
// one-second renewal timer must not leave the listener subscribed too late.
const startRefusedAutomaticRenewal = async () => {
  await startManager({ automaticSilentRenew: true, expiresInSeconds: 61 });
  const releaseToken = holdNextTokenAnswer();
  renderApp();
  const renewalFailed = nextSilentRenewError();
  const link = await consoleUpWithRenewalRequested().finally(() => releaseToken(refusedRenewal()));
  await renewalFailed;
  // Let the provider's own dispatch for that event reach the DOM.
  await act(async () => undefined);
  return link;
};

// Records which full-screen states were ever on the page, so a screen that is
// shown and then replaced cannot pass unseen.
const recordGateScreens = () => {
  const seen = new Set<string>();
  const look = () => {
    const text = document.body.textContent ?? '';
    if (text.includes('Sign-in failed')) seen.add('Sign-in failed');
    if (text.includes('Signing in')) seen.add('Signing in…');
  };
  const observer = new window.MutationObserver(look);
  observer.observe(document.body, { childList: true, subtree: true, characterData: true });
  return { seen, stop: () => observer.disconnect() };
};

const openNewLayoutEditorWithUnsavedName = async (name: string) => {
  fireEvent.click(await screen.findByRole('button', { name: /^new layout$/i }));
  fireEvent.change(await screen.findByLabelText(/^name$/i), { target: { value: name } });
  expect(screen.getByLabelText(/^name$/i)).toHaveValue(name);
};

const signInFromSessionExpired = () => fireEvent.click(screen.getByRole('button', { name: /^sign in$/i }));

describe('A failed renewal keeps the console, adversarially', () => {
  beforeEach(() => {
    window.history.pushState({}, '', '/layouts');
    tokenRequests.count = 0;
    gatewayRequests.length = 0;
    answers.token = () => Promise.resolve(refusedRenewal());
    answers.gateway = answerGatewayByRoute;
    vi.stubGlobal('fetch', vi.fn(routedFetch));
    vi.spyOn(console, 'info').mockImplementation(() => undefined);
  });

  afterEach(() => {
    cleanup();
    manager.stopSilentRenew();
    manager.events.unload();
    window.sessionStorage.clear();
    resetApiCaches(store.dispatch);
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
    setAccessTokenProvider(() => undefined);
    setSessionRenewer(() => Promise.resolve(undefined));
    setOnSessionExpired(() => undefined);
  });

  it('Unsaved input in an open editor survives a refused automatic renewal', async () => {
    await startManager({ automaticSilentRenew: true, expiresInSeconds: 61 });
    const releaseToken = holdNextTokenAnswer();
    renderApp();
    const renewalFailed = nextSilentRenewError();
    try {
      await layoutsLink();
      await openNewLayoutEditorWithUnsavedName('North hall, unsaved');
      await waitFor(() => expect(tokenRequests.count).toBe(1));
    } finally {
      releaseToken(refusedRenewal());
    }
    await renewalFailed;
    // Let the provider's own dispatch for that event reach the DOM.
    await act(async () => undefined);

    expect(screen.queryByRole('heading', { name: /sign-in failed/i })).not.toBeInTheDocument();
    expect(screen.getByLabelText(/^name$/i)).toHaveValue('North hall, unsaved');
  });

  it('Unsaved input in an open editor survives a renewal started by a refused request, while it runs and after it is granted', async () => {
    await startManager({ automaticSilentRenew: false, expiresInSeconds: 3600 });
    const releaseToken = holdNextTokenAnswer();
    renderApp();
    await layoutsLink();
    await openNewLayoutEditorWithUnsavedName('North hall, unsaved');

    const renewal = renewSession();
    try {
      await waitFor(() => expect(tokenRequests.count).toBe(1));

      expect(screen.queryByText(/signing in/i)).not.toBeInTheDocument();
      expect(screen.getByLabelText(/^name$/i)).toHaveValue('North hall, unsaved');
    } finally {
      releaseToken(grantedRenewal('NEW'));
    }

    await expect(renewal).resolves.toBe('NEW');
    expect(screen.getByLabelText(/^name$/i)).toHaveValue('North hall, unsaved');
  });

  it('A burst of five refused requests during one refused renewal makes one token request and ends on one Session expired', async () => {
    await startManager({ automaticSilentRenew: false, expiresInSeconds: 3600 });
    const releaseToken = holdNextTokenAnswer();
    answers.gateway = refuseOnly('/cameras/items');
    renderApp();
    await layoutsLink();
    const screens = recordGateScreens();

    const burst = Promise.all(Array.from({ length: 5 }, () => gatewayBaseQuery('cameras')('items', queryApi, {})));
    try {
      await waitFor(() => {
        expect(requestsTo('/cameras/items')).toHaveLength(5);
        expect(tokenRequests.count).toBe(1);
      });
    } finally {
      releaseToken(refusedRenewal());
    }
    await act(async () => {
      await burst;
    });
    await screen.findByRole('heading', { name: /session expired/i });
    screens.stop();

    expect(tokenRequests.count).toBe(1);
    expect(requestsTo('/cameras/items')).toHaveLength(5);
    expect(screen.getAllByRole('heading', { name: /session expired/i })).toHaveLength(1);
    expect([...screens.seen]).toEqual([]);
  });

  it('A refused automatic renewal, then a granted one, then a refused one still ends on Session expired on the same console', async () => {
    const link = await startRefusedAutomaticRenewal();

    expect(screen.getByRole('link', { name: /^layouts$/i })).toBe(link);

    answerTokenInTurn(() => grantedRenewal('NEW'), refusedRenewal);

    const recovery = [unauthorized, () => json(200, { items: [], count: 0, offset: 0, limit: 50 })];
    answers.gateway = (url) =>
      url.includes('/cameras/items') ? (recovery.shift() ?? unauthorized)() : answerGatewayByRoute(url);
    let recovered: Awaited<ReturnType<ReturnType<typeof gatewayBaseQuery>>> | undefined;
    await act(async () => {
      recovered = await gatewayBaseQuery('cameras')('items', queryApi, {});
    });

    expect(recovered?.error).toBeUndefined();
    expect(screen.getByRole('link', { name: /^layouts$/i })).toBe(link);
    expect(screen.queryByRole('heading', { name: /sign-in failed/i })).not.toBeInTheDocument();

    answers.gateway = refuseOnly('/cameras/items');
    await act(async () => {
      await gatewayBaseQuery('cameras')('items', queryApi, {});
    });

    expect(await screen.findByRole('heading', { name: /session expired/i })).toBeInTheDocument();
    expect(tokenRequests.count).toBe(3);
    // The retry and the later request both carry the renewed token, not the one
    // that failed.
    expect(requestsTo('/cameras/items').map((request) => request.authorization)).toEqual([
      'Bearer OLD-TOKEN',
      'Bearer NEW',
      'Bearer NEW',
    ]);
  });

  it('After a refused automatic renewal the next page the operator opens ends on Session expired and signing in returns to it', async () => {
    await startRefusedAutomaticRenewal();
    const signinRedirect = vi.spyOn(manager, 'signinRedirect').mockResolvedValue();
    answers.gateway = unauthorized;

    fireEvent.click(screen.getByRole('link', { name: /^walls$/i }));

    expect(await screen.findByRole('heading', { name: /session expired/i })).toBeInTheDocument();
    expect(requestsTo('/layout-composition/walls')[0]?.authorization).toBe('Bearer OLD-TOKEN');
    expect(tokenRequests.count).toBe(2);
    signInFromSessionExpired();
    expect(signinRedirect).toHaveBeenCalledWith({ state: { returnTo: '/walls' } });
  });

  it('An operator who navigates while a renewal runs is returned to the page they navigated to when it is refused', async () => {
    await startManager({ automaticSilentRenew: false, expiresInSeconds: 3600 });
    const releaseToken = holdNextTokenAnswer();
    answers.gateway = refuseOnly('/cameras/items');
    renderApp();
    await layoutsLink();
    const signinRedirect = vi.spyOn(manager, 'signinRedirect').mockResolvedValue();

    const refused = gatewayBaseQuery('cameras')('items', queryApi, {});
    try {
      await waitFor(() => expect(tokenRequests.count).toBe(1));
      fireEvent.click(screen.getByRole('link', { name: /^system variables$/i }));

      expect(await screen.findByRole('heading', { name: /^system variables$/i })).toBeInTheDocument();
      expect(window.location.pathname).toBe('/system-variables');
    } finally {
      releaseToken(refusedRenewal());
    }
    await act(async () => {
      await refused;
    });

    expect(await screen.findByRole('heading', { name: /session expired/i })).toBeInTheDocument();
    signInFromSessionExpired();
    expect(signinRedirect).toHaveBeenCalledWith({ state: { returnTo: '/system-variables' } });
  });

  it('An idle console past its token expiry keeps what it loaded, and its return refetches into Session expired', async () => {
    window.history.pushState({}, '', '/audit');
    installFocusListeners(store);
    await startManager({ automaticSilentRenew: true, expiresInSeconds: 3 });
    const releaseToken = holdNextTokenAnswer();
    renderApp();
    const renewalFailed = nextSilentRenewError();
    const tokenExpired = nextAccessTokenExpired();
    try {
      expect(await screen.findByText('CameraRegisteredV1')).toBeInTheDocument();
      await waitFor(() => expect(tokenRequests.count).toBe(1));
    } finally {
      releaseToken(refusedRenewal());
    }

    await renewalFailed;
    await tokenExpired;
    // Let the provider's own dispatch for the renewal error reach the DOM.
    await act(async () => undefined);

    // The library now holds an expired token and the provider still reports
    // the operator signed in: nothing re-reads expiry until a request is made.
    expect(screen.queryByRole('heading', { name: /sign-in failed/i })).not.toBeInTheDocument();
    expect(screen.getByText('CameraRegisteredV1')).toBeInTheDocument();

    answers.gateway = unauthorized;
    fireWindowFocus();

    expect(await screen.findByRole('heading', { name: /session expired/i })).toBeInTheDocument();
    expect(screen.queryByText('CameraRegisteredV1')).not.toBeInTheDocument();
    expect(requestsTo('/audit-observability/audit').at(-1)?.authorization).toBe('Bearer OLD-TOKEN');
  });

  it('A failed sign-in callback still shows Sign-in failed, even with a session left in storage', async () => {
    await startManager({ automaticSilentRenew: true, expiresInSeconds: 3600 });
    window.history.pushState({}, '', '/?code=replayed-code&state=unknown-state');

    renderApp();

    expect(await screen.findByRole('heading', { name: /sign-in failed/i })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /^try again$/i })).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: /^layouts$/i })).not.toBeInTheDocument();
  });
});
