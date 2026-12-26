// @vitest-environment jsdom
import { act, cleanup, render, screen } from '@testing-library/react';
import { Provider } from 'react-redux';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { Layout, LayoutTile } from '@smart-sentinel-eye/shared/api/layouts.api';
import { virtualTimePerTest } from '@smart-sentinel-eye/shared/test/virtualTime';

// gateway.ts resolves the API origin at module load, and Node's `Request` rejects a relative URL.
vi.stubEnv('VITE_API_GATEWAY_URL', 'http://gateway.test');

/**
 * A wall whose every tile is refused 401, through the real LayoutGrid, CameraTile, CameraViewer,
 * useWhepSession, WhepClient, stream query and gateway client. Only the edges are doubled: the
 * layout read, the OIDC user, the SignalR hub, the peer connection, the network and the renewer.
 */

const getLayoutMock = vi.fn();
const authToken = vi.hoisted(() => ({ current: 'old-token' }));

vi.mock('@smart-sentinel-eye/shared/api/layouts.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/layouts.api')>();
  return { ...actual, useGetLayoutQuery: (...args: unknown[]) => getLayoutMock(...args) };
});

vi.mock('@smart-sentinel-eye/shared/api/overlays.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/overlays.api')>();
  return { ...actual, useGetOverlayQuery: () => ({ data: undefined, isLoading: false }) };
});

vi.mock('@smart-sentinel-eye/shared/api/systemVariables.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/systemVariables.api')>();
  return { ...actual, useGetOverlaySnapshotQuery: () => ({ data: undefined, isLoading: false }) };
});

vi.mock('react-oidc-context', () => ({
  useAuth: () => ({ isAuthenticated: true, user: { access_token: authToken.current } }),
}));

vi.mock('@smart-sentinel-eye/shared/realtime/layoutHub', () => ({
  createLayoutHubClient: () => ({
    start: () => Promise.resolve(),
    stop: () => Promise.resolve(),
    state: () => 'Connected',
  }),
}));

const { store } = await import('../../app/store');
const { setAccessTokenProvider, setOnSessionExpired, setSessionRenewer } =
  await import('@smart-sentinel-eye/shared/api/gateway');
const { LayoutGrid } = await import('./LayoutGrid');

class FakePeerConnection {
  static instances: FakePeerConnection[] = [];
  ontrack: ((event: { streams: unknown[] }) => void) | null = null;
  onconnectionstatechange: (() => void) | null = null;
  connectionState = 'new';
  iceGatheringState = 'complete';
  closed = false;

  constructor() {
    FakePeerConnection.instances.push(this);
  }

  addTransceiver() {}
  async createOffer() {
    return { type: 'offer', sdp: 'v=0\r\no=fake 1 1 IN IP4 127.0.0.1\r\ns=-\r\n' };
  }
  async setLocalDescription() {}
  async setRemoteDescription() {}
  getReceivers() {
    return [];
  }
  addEventListener() {}
  removeEventListener() {}
  close() {
    this.closed = true;
  }
  setConnectionState(state: string) {
    this.connectionState = state;
    this.onconnectionstatechange?.();
  }
}

class FakeMediaStream {
  getTracks() {
    return [];
  }
  addTrack() {}
}

const CAMERAS = ['cam-a', 'cam-b'];
const whepUrl = (camera: string) => `http://sfu.test/whep/${camera}`;

interface Post {
  camera: string;
  authorization: string | undefined;
}

let posts: Post[];
let streamReads: Record<string, number>;
let renewer: ReturnType<typeof vi.fn<() => Promise<string | undefined>>>;
let sessionExpired: ReturnType<typeof vi.fn<() => void>>;
let view: ReturnType<typeof render>;

const authorizationOf = (request: Request) => request.headers.get('authorization');

// The stream server and the stream read both refuse the old bearer; the first stream read per camera is let
// through so that the 401 reaches the viewer through WHEP rather than through the read.
const fetchStub = async (input: RequestInfo | URL, init?: RequestInit): Promise<Response> => {
  if (input instanceof Request) {
    const camera = input.url.slice(input.url.lastIndexOf('/') + 1);
    const reads = (streamReads[camera] = (streamReads[camera] ?? 0) + 1);
    if (authorizationOf(input) === 'Bearer old-token' && reads > 1) return new Response('', { status: 401 });
    return Response.json({
      cameraIdentifier: camera,
      state: 'Healthy',
      whepUrl: whepUrl(camera),
      transcodeMode: 'Passthrough',
      lastSuccessAt: null,
      error: null,
    });
  }
  if (init?.method === 'DELETE') return { ok: true, status: 200 } as Response;
  const authorization = (init?.headers as Record<string, string> | undefined)?.Authorization;
  const camera = CAMERAS.find((candidate) => String(input) === whepUrl(candidate))!;
  posts.push({ camera, authorization });
  if (authorization !== 'Bearer new-token') return { ok: false, status: 401, text: async () => '' } as Response;
  return {
    ok: true,
    status: 200,
    headers: { get: (name: string) => (name.toLowerCase() === 'location' ? `${input}/session-1` : null) },
    text: async () => 'v=0\r\no=mediamtx 1 1 IN IP4 127.0.0.1\r\ns=-\r\n',
  } as unknown as Response;
};

const tile = (camera: string, col: number): LayoutTile => ({
  cameraIdentifier: camera,
  overlayIdentifier: '',
  row: 0,
  col,
  rowSpan: 1,
  colSpan: 1,
});

const wallLayout = (): Layout => ({
  layoutIdentifier: 'layout-1',
  version: 0,
  name: 'Line-1',
  fab: 'munich',
  createdAt: '2026-05-26T10:00:00Z',
  createdBy: '00000000-0000-0000-0000-000000000001',
  revisions: [
    {
      revisionIdentifier: 'r1',
      revisionNumber: 1,
      state: 'Published',
      gridRows: 1,
      gridCols: 2,
      tiles: CAMERAS.map(tile),
      createdAt: '2026-05-26T10:00:00Z',
      createdBy: '00000000-0000-0000-0000-000000000001',
      publishedAt: '2026-05-26T10:00:00Z',
      archivedAt: null,
    },
  ],
});

const wall = () => (
  <Provider store={store}>
    <MemoryRouter>
      <LayoutGrid layoutIdentifier="layout-1" />
    </MemoryRouter>
  </Provider>
);

async function waitUntil(condition: () => boolean, description: string, timeoutMs = 20_000): Promise<void> {
  const deadline = Date.now() + timeoutMs;
  while (!condition()) {
    if (Date.now() >= deadline) throw new Error(`Timed out after ${timeoutMs}ms waiting for ${description}.`);
    await act(async () => {
      await new Promise((resolve) => setTimeout(resolve, 10));
    });
  }
}

describe('A wall whose every tile is refused 401', () => {
  virtualTimePerTest();

  beforeEach(() => {
    FakePeerConnection.instances = [];
    posts = [];
    streamReads = {};
    authToken.current = 'old-token';
    (globalThis as unknown as { RTCPeerConnection: typeof FakePeerConnection }).RTCPeerConnection = FakePeerConnection;
    vi.stubGlobal('fetch', vi.fn(fetchStub));
    vi.spyOn(Math, 'random').mockReturnValue(0.5);
    vi.spyOn(console, 'info').mockImplementation(() => undefined);
    getLayoutMock.mockReturnValue({ data: wallLayout(), isLoading: false, error: undefined, refetch: vi.fn() });
    setAccessTokenProvider(() => authToken.current);
    sessionExpired = vi.fn();
    setOnSessionExpired(sessionExpired);
  });

  afterEach(() => {
    cleanup();
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
    setAccessTokenProvider(() => undefined);
    setSessionRenewer(() => Promise.resolve(undefined));
    setOnSessionExpired(() => undefined);
  });

  it('Renews the session once, and every tile goes live on the renewed bearer, with no wall notice', async () => {
    renewer = vi.fn(async () => {
      authToken.current = 'new-token';
      act(() => view.rerender(wall()));
      return 'new-token';
    });
    setSessionRenewer(renewer);

    view = render(wall());
    await waitUntil(
      () =>
        CAMERAS.every((camera) =>
          posts.some((post) => post.camera === camera && post.authorization === 'Bearer new-token'),
        ),
      'both tiles to be admitted with the renewed bearer',
    );
    for (const connection of FakePeerConnection.instances.filter((candidate) => !candidate.closed)) {
      act(() => {
        connection.ontrack?.({ streams: [new FakeMediaStream()] });
        connection.setConnectionState('connected');
      });
    }

    await waitUntil(
      () => screen.queryByText('Reconnecting…') === null && screen.queryByText('Connecting…') === null,
      'both tiles to leave Reconnecting…',
    );
    expect(
      posts.filter((post) => post.authorization === 'Bearer old-token').length,
      'the old bearer was refused 401 at least once per tile',
    ).toBeGreaterThanOrEqual(CAMERAS.length);
    expect(renewer).toHaveBeenCalledTimes(1);
    expect(sessionExpired).not.toHaveBeenCalled();
    expect(screen.queryByTestId('wall-credential-state')).toBeNull();
    expect(screen.queryByText('Access refused')).toBeNull();
  });

  it('Ends the session and shows no wall notice when the provider refuses the renewal', async () => {
    renewer = vi.fn(async () => undefined);
    setSessionRenewer(renewer);

    view = render(wall());
    await waitUntil(() => sessionExpired.mock.calls.length > 0, 'the session to be declared expired');

    expect(renewer).toHaveBeenCalled();
    expect(posts.every((post) => post.authorization === 'Bearer old-token')).toBe(true);
    expect(screen.getAllByTestId('layout-tile')).toHaveLength(CAMERAS.length);
    expect(screen.queryByTestId('wall-credential-state')).toBeNull();
    expect(screen.queryByText(/re-enrol/i)).toBeNull();
  });
});
