// @vitest-environment jsdom
import { act, cleanup, render, screen } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { StreamHealth } from '@smart-sentinel-eye/shared/api/streams.api';

const { CameraViewer } = await import('@smart-sentinel-eye/shared/ui/composites/CameraViewer');

class FakePeerConnection {
  static instances: FakePeerConnection[] = [];
  static lastInstance(): FakePeerConnection {
    return FakePeerConnection.instances[FakePeerConnection.instances.length - 1]!;
  }
  ontrack: ((event: { streams: unknown[] }) => void) | null = null;
  onconnectionstatechange: (() => void) | null = null;
  connectionState = 'new';
  iceGatheringState = 'complete';
  localDescription: { type: string; sdp: string } | null = null;
  closed = false;

  constructor() {
    FakePeerConnection.instances.push(this);
  }

  addTransceiver() {}

  async createOffer() {
    return { type: 'offer', sdp: 'v=0\r\no=fake 1 1 IN IP4 127.0.0.1\r\ns=-\r\n' };
  }

  async setLocalDescription(desc: { type: string; sdp: string }) {
    this.localDescription = desc;
  }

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

/** Minimal duck-typed successful WHEP answer; jsdom has no Response constructor. */
function sdpResponse(location: string | null) {
  return {
    ok: true,
    status: 200,
    headers: { get: (name: string) => (name.toLowerCase() === 'location' ? location : null) },
    text: async () => 'v=0\r\no=mediamtx 1 1 IN IP4 127.0.0.1\r\ns=-\r\n',
  };
}

/** Minimal duck-typed refused/transient WHEP answer. */
function errorResponse(status: number, body: string) {
  return { ok: false, status, text: async () => body };
}

const UNAUTHORIZED_HINT = 'The stream server did not admit this viewer. Reconnecting…';

let streamHealthByCamera: Record<string, StreamHealth | undefined>;

function setHealth(cameraIdentifier: string, state: StreamHealth['state'], error: string | null = null) {
  streamHealthByCamera[cameraIdentifier] = {
    cameraIdentifier,
    state,
    whepUrl: `http://sfu.test/${cameraIdentifier}/whep`,
    transcodeMode: 'Passthrough',
    lastSuccessAt: null,
    error,
  };
}

const READ_REFUSED_HINT =
  'The streaming service no longer serves this camera to this viewer. The tile reconnects if that changes.';
const FAILED_READ_HINT = 'Could not reach the streaming service.';
const WHEP_URL = 'http://sfu.test/cam-42/whep';

function element(options: { queryError?: unknown; stream?: StreamHealth | undefined; onRefused?: () => void } = {}) {
  const stream = 'stream' in options ? options.stream : streamHealthByCamera['cam-42'];
  return (
    <CameraViewer
      cameraIdentifier="cam-42"
      getToken={async () => 'token'}
      stream={stream}
      queryError={options.queryError}
      onRefused={options.onRefused}
    />
  );
}

async function flushMicrotasks() {
  await act(async () => {
    for (let i = 0; i < 12; i += 1) {
      await Promise.resolve();
    }
  });
}

async function advance(ms: number) {
  await act(async () => {
    await vi.advanceTimersByTimeAsync(ms);
  });
}

describe('CameraViewer when its stream read is refused', () => {
  let fetchMock: ReturnType<typeof vi.fn>;
  let infoSpy: ReturnType<typeof vi.spyOn>;

  beforeEach(() => {
    vi.useFakeTimers();
    FakePeerConnection.instances = [];
    (globalThis as unknown as { RTCPeerConnection: typeof FakePeerConnection }).RTCPeerConnection = FakePeerConnection;
    fetchMock = vi.fn().mockResolvedValue(sdpResponse('http://sfu.test/cam-42/whep/session-1'));
    globalThis.fetch = fetchMock as unknown as typeof fetch;
    streamHealthByCamera = {};
    vi.spyOn(Math, 'random').mockReturnValue(0.5);
    infoSpy = vi.spyOn(console, 'info').mockImplementation(() => undefined);
  });

  afterEach(() => {
    cleanup();
    vi.useRealTimers();
    vi.restoreAllMocks();
  });

  function resilienceLines(transition: string) {
    return infoSpy.mock.calls.filter(
      (call: unknown[]) =>
        call[0] === '[resilience]' && (call[1] as { transition?: unknown } | undefined)?.transition === transition,
    );
  }

  function posts() {
    return fetchMock.mock.calls.filter(([, init]) => (init as RequestInit | undefined)?.method !== 'DELETE');
  }

  function deletes() {
    return fetchMock.mock.calls.filter(([, init]) => (init as RequestInit | undefined)?.method === 'DELETE');
  }

  function expectLive() {
    for (const label of ['Connecting…', 'Reconnecting…', 'Access refused', 'Viewer error', 'Stream is offline']) {
      expect(screen.queryByText(label), `expected the tile to be Live, but it shows "${label}"`).toBeNull();
    }
  }

  async function renderLive(options: { onRefused?: () => void } = {}) {
    setHealth('cam-42', 'Healthy');
    const view = render(element(options));
    await flushMicrotasks();
    act(() => FakePeerConnection.lastInstance().setConnectionState('connected'));
    await flushMicrotasks();
    expectLive();
    return view;
  }

  async function renderOnTheLadder() {
    fetchMock.mockResolvedValue(errorResponse(401, '{"error":"unauthorized body noise"}'));
    setHealth('cam-42', 'Healthy');
    const view = render(element());
    await flushMicrotasks();
    await advance(1000);
    await flushMicrotasks();
    expect(posts()).toHaveLength(2);
    expect(screen.getByText('Reconnecting…')).toBeVisible();
    return view;
  }

  describe('a 403 or 404 on the read stops the tile', () => {
    it('Closes a live session and reads Access refused when the stream read answers 403', async () => {
      const view = await renderLive();
      const connection = FakePeerConnection.lastInstance();

      view.rerender(element({ queryError: { status: 403 } }));
      await flushMicrotasks();

      expect(screen.getByText('Access refused')).toBeVisible();
      expect(connection.closed).toBe(true);
      expect(deletes()).toHaveLength(1);
    });

    it('Releases the last decoded frame from the video element when the stream read answers 403', async () => {
      const view = await renderLive();
      const video = view.container.querySelector('video')!;
      const stream = { getTracks: () => [] };
      act(() => FakePeerConnection.lastInstance().ontrack?.({ streams: [stream] }));
      expect(video.srcObject).toBe(stream);

      view.rerender(element({ queryError: { status: 403 } }));
      await flushMicrotasks();

      expect(screen.getByText('Access refused')).toBeVisible();
      expect(video.srcObject).toBeNull();
    });

    it('Does the same when the stream read answers 404', async () => {
      const view = await renderLive();
      const connection = FakePeerConnection.lastInstance();

      view.rerender(element({ queryError: { status: 404 } }));
      await flushMicrotasks();

      expect(screen.getByText('Access refused')).toBeVisible();
      expect(connection.closed).toBe(true);
      expect(deletes()).toHaveLength(1);
    });

    it('Makes no further WHEP POST over sixty seconds once the read is refused, though WHEP answers 401', async () => {
      const view = await renderOnTheLadder();

      view.rerender(element({ queryError: { status: 403 } }));
      await flushMicrotasks();
      const postsAtRefusal = posts().length;
      expect(postsAtRefusal).toBe(2);

      await advance(60_000);
      await flushMicrotasks();

      expect(posts().length).toBe(postsAtRefusal);
    });

    it("Shows the read-refusal hint, not the server's body or the failed-read hint", async () => {
      const view = await renderOnTheLadder();

      view.rerender(element({ queryError: { status: 403, data: { detail: 'body noise from the read' } } }));
      await flushMicrotasks();

      const text = screen.getByTestId('camera-viewer-status').textContent;
      expect(text).toContain(READ_REFUSED_HINT);
      expect(text).not.toContain(FAILED_READ_HINT);
      expect(text).not.toContain(UNAUTHORIZED_HINT);
      expect(text).not.toContain('noise');
    });

    it('Logs one stream-read-refused line on entering the state', async () => {
      const view = await renderLive();

      view.rerender(element({ queryError: { status: 403 } }));
      await flushMicrotasks();
      view.rerender(element({ queryError: { status: 403 } }));
      await advance(10_000);

      const lines = resilienceLines('stream-read-refused');
      expect(lines).toHaveLength(1);
      expect(lines[0]![1]).toMatchObject({ subsystem: 'stream', cameraIdentifier: 'cam-42' });
    });

    it('Reads Access refused, not Stream is offline, when a retained Offline read is refused', async () => {
      setHealth('cam-42', 'Offline', 'camera unplugged');
      const view = render(element());
      await flushMicrotasks();
      expect(screen.getByText('Stream is offline')).toBeVisible();

      view.rerender(element({ queryError: { status: 403 } }));
      await flushMicrotasks();

      expect(screen.getByText('Access refused')).toBeVisible();
      expect(screen.queryByText('Stream is offline')).toBeNull();
    });

    it('POSTs at once and goes Live when a refused read succeeds again', async () => {
      const view = await renderLive();
      view.rerender(element({ queryError: { status: 403 } }));
      await flushMicrotasks();
      expect(screen.getByText('Access refused')).toBeVisible();
      const postsWhileRefused = posts().length;

      view.rerender(element());
      await flushMicrotasks();
      act(() => FakePeerConnection.lastInstance().setConnectionState('connected'));
      await flushMicrotasks();

      expect(posts().length).toBe(postsWhileRefused + 1);
      expectLive();
    });

    it('Restarts the backoff ladder at its first step when a refused read succeeds again', async () => {
      const view = await renderOnTheLadder();
      for (let second = 0; second < 120; second += 1) {
        await advance(1000);
        await flushMicrotasks();
      }
      const postsOnTheLadder = posts().length;
      expect(postsOnTheLadder).toBeGreaterThanOrEqual(6);

      view.rerender(element({ queryError: { status: 403 } }));
      await flushMicrotasks();
      view.rerender(element());
      await flushMicrotasks();
      const postsAfterRecovery = posts().length;
      expect(postsAfterRecovery).toBe(postsOnTheLadder + 1);

      await advance(1200);
      await flushMicrotasks();

      expect(posts().length).toBe(postsAfterRecovery + 1);
    });
  });

  describe('a read that failed any other way changes nothing', () => {
    it('Keeps the ladder on the last good whepUrl when the read fails with 503', async () => {
      const view = await renderOnTheLadder();

      view.rerender(element({ queryError: { status: 503 } }));
      await flushMicrotasks();
      await advance(2000);
      await flushMicrotasks();

      expect(posts()).toHaveLength(3);
      expect(posts()[2]![0]).toBe(WHEP_URL);
      expect(screen.getByText('Reconnecting…')).toBeVisible();
      expect(screen.queryByText('Access refused')).toBeNull();
      expect(resilienceLines('stream-read-refused')).toHaveLength(0);
    });

    it('Keeps the ladder on the last good whepUrl when the read is rate limited with 429', async () => {
      const view = await renderOnTheLadder();

      view.rerender(element({ queryError: { status: 429 } }));
      await flushMicrotasks();
      await advance(2000);
      await flushMicrotasks();

      expect(posts()).toHaveLength(3);
      expect(posts()[2]![0]).toBe(WHEP_URL);
      expect(screen.getByText('Reconnecting…')).toBeVisible();
      expect(screen.queryByText('Access refused')).toBeNull();
      expect(resilienceLines('stream-read-refused')).toHaveLength(0);
    });

    it('Keeps the ladder and does not read Access refused when the read answers 401', async () => {
      const view = await renderOnTheLadder();

      view.rerender(element({ queryError: { status: 401 } }));
      await flushMicrotasks();
      await advance(2000);
      await flushMicrotasks();

      expect(posts()).toHaveLength(3);
      expect(screen.queryByText('Access refused')).toBeNull();
      expect(resilienceLines('stream-read-refused')).toHaveLength(0);
    });

    it('Keeps the ladder on the last good whepUrl when the read fails at the network level', async () => {
      const view = await renderOnTheLadder();

      view.rerender(element({ queryError: { status: 'FETCH_ERROR', error: 'TypeError: Failed to fetch' } }));
      await flushMicrotasks();
      await advance(2000);
      await flushMicrotasks();

      expect(posts()).toHaveLength(3);
      expect(posts()[2]![0]).toBe(WHEP_URL);
      expect(screen.getByText('Reconnecting…')).toBeVisible();
      expect(screen.queryByText('Access refused')).toBeNull();
      expect(resilienceLines('stream-read-refused')).toHaveLength(0);
    });

    it('Keeps Viewer error when the first read answers 404 and nothing was ever loaded', async () => {
      render(element({ stream: undefined, queryError: { status: 404 } }));
      await flushMicrotasks();

      expect(screen.getByText('Viewer error')).toBeVisible();
      expect(screen.getByTestId('camera-viewer-status').textContent).toContain(FAILED_READ_HINT);
      expect(screen.queryByText('Access refused')).toBeNull();
      expect(posts()).toHaveLength(0);
    });

    it('Does not report a read refusal through onRefused', async () => {
      const onRefused = vi.fn();
      const view = await renderLive({ onRefused });

      view.rerender(element({ queryError: { status: 403 }, onRefused }));
      await flushMicrotasks();
      await advance(60_000);

      expect(onRefused).not.toHaveBeenCalled();
    });
  });
});
