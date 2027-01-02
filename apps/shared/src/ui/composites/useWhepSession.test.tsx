// @vitest-environment jsdom
import { act, cleanup, render } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { StrictMode } from 'react';
import { useWhepSession } from './useWhepSession';
import type { WhepSessionOptions, WhepSessionResult } from './useWhepSession';

/** The real hook over the real WhepClient; only the browser's peer connection and `fetch` are faked. */
class FakePeerConnection {
  static instances: FakePeerConnection[] = [];
  onconnectionstatechange: (() => void) | null = null;
  ontrack: unknown = null;
  connectionState = 'new';
  iceGatheringState = 'complete';
  localDescription: { type: string; sdp: string } | null = null;
  closed = false;
  packets = 0;

  constructor() {
    FakePeerConnection.instances.push(this);
  }
  addTransceiver() {}
  async createOffer() {
    return { type: 'offer', sdp: 'v=0\r\n' };
  }
  async setLocalDescription(description: { type: string; sdp: string }) {
    this.localDescription = description;
  }
  async setRemoteDescription() {}
  getReceivers() {
    return [];
  }
  addEventListener() {}
  removeEventListener() {}
  async getStats() {
    return new Map([['v', { type: 'inbound-rtp', kind: 'video', packetsReceived: this.packets }]]);
  }
  close() {
    this.closed = true;
  }
}

const answer = () => ({
  ok: true,
  status: 200,
  headers: { get: () => 'http://sfu.test/session-1' },
  text: async () => 'v=0\r\n',
});
const refusal = (status: number) => ({ ok: false, status, text: async () => 'no' });

const REFUSED = 'The stream server refused this viewer. This tile will not retry on its own.';
const READ_REFUSED =
  'The streaming service no longer serves this camera to this viewer. The tile reconnects if that changes.';
const UNAUTHORIZED = 'The stream server did not admit this viewer. Reconnecting…';
const FAILED = 'Connection failed. Reconnecting…';
const LOST = 'Connection lost. Reconnecting…';
const NO_VIDEO = 'No video received. Reconnecting…';

let producedFrames = 0;
let fetchMock: ReturnType<typeof vi.fn>;
/** Answers for the next POSTs, in order; an empty queue means a good answer. A DELETE never takes one. */
let postAnswers: unknown[] = [];
let logged: ReturnType<typeof vi.spyOn>;

function installFrameCounter() {
  Object.defineProperty(window.HTMLVideoElement.prototype, 'getVideoPlaybackQuality', {
    configurable: true,
    value: () => ({ totalVideoFrames: producedFrames }),
  });
}

function removeFrameCounter() {
  delete (window.HTMLVideoElement.prototype as unknown as Record<string, unknown>)['getVideoPlaybackQuality'];
}

const BASE: WhepSessionOptions = {
  cameraIdentifier: 'cam-1',
  whepUrl: 'http://sfu.test/cam-1/whep',
  streamState: 'Healthy',
  streamError: null,
  getToken: async () => 'token',
};

/** Renders the hook with a real `<video>`, and records every distinct (status, message) pair it committed. */
function start(overrides: Partial<WhepSessionOptions> = {}) {
  let options: WhepSessionOptions = { ...BASE, ...overrides };
  let latest!: WhepSessionResult;
  const committed: [string, string | null][] = [];

  function Harness({ value }: { value: WhepSessionOptions }) {
    const result = useWhepSession(value);
    latest = result;
    const previous = committed[committed.length - 1];
    if (!previous || previous[0] !== result.status || previous[1] !== result.errorMessage) {
      committed.push([result.status, result.errorMessage]);
    }
    return <video ref={result.videoRef} />;
  }

  const view = render(<Harness value={options} />);
  return {
    committed,
    get result() {
      return latest;
    },
    get video() {
      return view.container.querySelector('video')!;
    },
    get state(): [string, string | null] {
      return [latest.status, latest.errorMessage];
    },
    set(next: Partial<WhepSessionOptions>) {
      options = { ...options, ...next };
      view.rerender(<Harness value={options} />);
    },
    unmount: () => view.unmount(),
  };
}

async function flush() {
  await act(async () => {
    for (let i = 0; i < 20; i += 1) {
      await Promise.resolve();
    }
  });
}

async function advance(ms: number) {
  await act(async () => {
    await vi.advanceTimersByTimeAsync(ms);
  });
  await flush();
}

const sessions = () => FakePeerConnection.instances;
const session = () => sessions()[sessions().length - 1]!;

async function transport(state: string, peer = session()) {
  act(() => {
    peer.connectionState = state;
    peer.onconnectionstatechange?.();
  });
  await flush();
}

/** Connects the newest session and lets it decode a frame. */
async function goLive() {
  await flush();
  await transport('connected');
  producedFrames += 1;
  await advance(250);
}

function events(): Record<string, unknown>[] {
  return logged.mock.calls
    .filter((call: unknown[]) => call[0] === '[resilience]')
    .map((call: unknown[]) => call[1] as Record<string, unknown>);
}

const transitions = () =>
  events()
    .map((event) => String(event['transition']))
    .filter((transition) => transition.includes('→'));

const requests = (method: string) => fetchMock.mock.calls.filter((call) => (call[1] as RequestInit).method === method);

beforeEach(() => {
  vi.useFakeTimers();
  producedFrames = 0;
  FakePeerConnection.instances = [];
  vi.stubGlobal('RTCPeerConnection', FakePeerConnection);
  postAnswers = [];
  fetchMock = vi.fn(async (_url: string, init: RequestInit) =>
    init.method === 'POST' ? (postAnswers.shift() ?? answer()) : { ok: true },
  );
  vi.stubGlobal('fetch', fetchMock);
  logged = vi.spyOn(console, 'info').mockImplementation(() => {});
  // Jitter factor 1.0, so the ladder's delays are the base delays.
  vi.spyOn(Math, 'random').mockReturnValue(0.5);
  installFrameCounter();
});

afterEach(async () => {
  cleanup();
  // The release of a closed session is sent a few microtasks later; let it meet the fake, not the network.
  await flush();
  removeFrameCounter();
  vi.useRealTimers();
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('useWhepSession connecting and live', () => {
  it('Stays_idle_and_opens_no_session_without_a_stream_address', async () => {
    const hook = start({ whepUrl: undefined, streamState: undefined });
    await advance(20_000);

    expect(hook.committed).toEqual([['idle', null]]);
    expect(sessions()).toHaveLength(0);
    expect(events()).toEqual([]);
    expect(hook.result.stats()).toBeNull();
    expect(hook.result.setPlayoutTarget(100)).toBe('not-connected');
  });

  it('Goes_from_idle_to_connecting_to_live_only_once_a_frame_is_decoded', async () => {
    const onLive = vi.fn();
    const hook = start({ onLive });
    await flush();

    await transport('connected');
    await advance(1_000);
    expect(hook.state).toEqual(['connecting', null]);
    expect(onLive).not.toHaveBeenCalled();

    producedFrames = 1;
    await advance(250);

    expect(hook.committed).toEqual([
      ['idle', null],
      ['connecting', null],
      ['live', null],
    ]);
    expect(transitions()).toEqual(['idle→connecting', 'connecting→live']);
    expect(events()[0]).toEqual({ subsystem: 'stream', transition: 'idle→connecting', cameraIdentifier: 'cam-1' });
    expect(onLive).toHaveBeenCalledTimes(1);
  });

  it('Goes_live_on_connected_where_frames_cannot_be_counted', async () => {
    removeFrameCounter();
    const hook = start();
    await flush();
    await transport('connected');

    expect(hook.state).toEqual(['live', null]);
  });

  it('Starts_connecting_once_a_stream_address_arrives', async () => {
    const hook = start({ whepUrl: undefined, streamState: undefined });
    hook.set({ whepUrl: BASE.whepUrl, streamState: 'Healthy' });
    await flush();

    expect(hook.state).toEqual(['connecting', null]);
    expect(sessions()).toHaveLength(1);
  });

  it('Keeps_one_session_and_stable_accessors_across_rerenders_with_new_callbacks', async () => {
    const hook = start();
    await goLive();
    const { stats, setPlayoutTarget } = hook.result;

    const onLive = vi.fn();
    hook.set({ getToken: async () => 'other', onLive });
    await flush();

    expect(sessions()).toHaveLength(1);
    expect(hook.result.stats).toBe(stats);
    expect(hook.result.setPlayoutTarget).toBe(setPlayoutTarget);
    expect(onLive).not.toHaveBeenCalled();
    await expect(hook.result.stats()).resolves.toBeInstanceOf(Map);
  });
});

describe('useWhepSession reconnect ladder', () => {
  it('Retries_after_1_2_4_8_15_and_15_seconds', async () => {
    const hook = start();
    await flush();

    for (const delay of [1_000, 2_000, 4_000, 8_000, 15_000, 15_000]) {
      const before = sessions().length;
      await transport('failed');
      expect(hook.state).toEqual(['reconnecting', FAILED]);
      await advance(delay - 1);
      expect(sessions()).toHaveLength(before);
      await advance(1);
      expect(sessions()).toHaveLength(before + 1);
      expect(hook.state).toEqual(['connecting', null]);
    }
  });

  it.each([
    [0, 800],
    [1, 1_200],
  ])('Jitters_the_first_delay_by_a_fifth_when_the_draw_is_%s', async (draw, delay) => {
    vi.spyOn(Math, 'random').mockReturnValue(draw);
    start();
    await flush();
    await transport('failed');

    await advance(delay - 1);
    expect(sessions()).toHaveLength(1);
    await advance(1);
    expect(sessions()).toHaveLength(2);
  });

  it('Schedules_one_retry_when_the_transport_fails_twice', async () => {
    start();
    await flush();
    await transport('failed');
    await transport('failed');
    await advance(60_000);

    // The second session never connects, so a third could only come from the first one's second failure.
    expect(sessions()).toHaveLength(2);
  });

  it('Starts_the_ladder_over_once_a_session_goes_live', async () => {
    start();
    await flush();
    await transport('failed');
    await advance(1_000);
    await transport('failed');
    await advance(2_000);
    await goLive();

    await transport('failed');
    await advance(1_000);

    expect(sessions()).toHaveLength(4);
  });

  it('Retries_a_lost_connection_only_after_five_seconds_of_grace', async () => {
    const hook = start();
    await goLive();
    await transport('disconnected');
    await transport('disconnected');

    await advance(4_999);
    expect(hook.state).toEqual(['live', null]);
    await advance(1);
    expect(hook.state).toEqual(['reconnecting', LOST]);
    await advance(1_000);
    expect(sessions()).toHaveLength(2);
  });

  it('Stays_live_when_the_connection_heals_within_the_grace', async () => {
    const hook = start();
    await goLive();
    await transport('disconnected');
    await advance(4_000);
    await transport('connected');
    await advance(20_000);

    expect(hook.state).toEqual(['live', null]);
    expect(sessions()).toHaveLength(1);
    expect(transitions()).toEqual(['idle→connecting', 'connecting→live']);
  });

  it('Retries_when_the_stream_server_cannot_be_reached_and_shows_why', async () => {
    fetchMock.mockRejectedValueOnce(new Error('boom'));
    const hook = start();
    await flush();

    expect(hook.state).toEqual(['reconnecting', 'No connection to the stream server. Reconnecting…']);
    await advance(1_000);
    expect(hook.state).toEqual(['connecting', null]);
  });

  it('Retries_when_the_stream_server_accepts_and_never_answers', async () => {
    fetchMock.mockImplementationOnce(
      (_url: string, init: RequestInit) =>
        new Promise((_resolve, reject) => init.signal!.addEventListener('abort', () => reject(new Error('aborted')))),
    );
    const hook = start();
    await advance(9_999);
    expect(hook.state).toEqual(['connecting', null]);
    await advance(1);

    expect(hook.state).toEqual(['reconnecting', 'No connection to the stream server. Reconnecting…']);
  });
});

describe('useWhepSession silent stream', () => {
  it('Retries_when_the_answer_never_leads_to_a_connection', async () => {
    const hook = start();
    await flush();

    await advance(29_000);
    expect(hook.state).toEqual(['connecting', null]);
    await advance(1_000);

    expect(hook.state).toEqual(['reconnecting', 'No connection to the stream server. Reconnecting…']);
    await advance(1_200);
    expect(sessions()).toHaveLength(2);
  });

  it('Does_not_give_up_on_a_connection_that_was_made_in_time', async () => {
    const hook = start();
    await flush();
    await advance(20_000);
    await transport('connected');
    producedFrames += 1;
    await advance(250);

    await advance(60_000);

    expect(hook.state).toEqual(['live', null]);
    expect(sessions()).toHaveLength(1);
  });

  it('Retries_a_connected_session_that_receives_nothing_for_three_seconds', async () => {
    const hook = start();
    await flush();
    await transport('connected');

    await advance(2_999);
    expect(hook.state).toEqual(['connecting', null]);
    await advance(1);
    expect(hook.state).toEqual(['reconnecting', NO_VIDEO]);
    await advance(1_000);
    expect(sessions()).toHaveLength(2);
  });

  it('Gives_up_on_arriving_packets_without_a_picture_after_fifteen_seconds', async () => {
    const hook = start();
    await flush();
    await transport('connected');

    for (let window = 0; window < 4; window += 1) {
      session().packets += 10;
      await advance(3_000);
      expect(hook.state).toEqual(['connecting', null]);
    }
    session().packets += 10;
    await advance(2_999);
    expect(hook.state).toEqual(['connecting', null]);
    await advance(1);
    expect(hook.state).toEqual(['reconnecting', NO_VIDEO]);
  });

  it('Does_not_count_frames_the_previous_session_left_on_the_element', async () => {
    const hook = start();
    await goLive();
    await transport('failed');
    await advance(1_000);
    await transport('connected');
    await advance(2_999);

    expect(hook.state).toEqual(['connecting', null]);
  });
});

describe('useWhepSession auth refusal', () => {
  it('Retries_a_401_and_asks_the_owner_once_until_live_again', async () => {
    postAnswers.push(refusal(401), refusal(401));
    const onUnauthorized = vi.fn();
    const hook = start({ onUnauthorized });
    await flush();

    expect(hook.state).toEqual(['reconnecting', UNAUTHORIZED]);
    await advance(1_000);
    expect(hook.state).toEqual(['reconnecting', UNAUTHORIZED]);
    expect(onUnauthorized).toHaveBeenCalledTimes(1);
    expect(events().filter((event) => event['transition'] === 'whep-unauthorized')).toHaveLength(2);

    await advance(2_000);
    await goLive();
    postAnswers.push(refusal(401));
    await transport('failed');
    await advance(1_000);

    expect(onUnauthorized).toHaveBeenCalledTimes(2);
  });

  it('Reads_the_newest_token_when_it_retries', async () => {
    const hook = start();
    await flush();
    hook.set({ getToken: async () => 'renewed' });
    await transport('failed');
    await advance(1_000);

    const post = requests('POST')[1]![1] as { headers: Record<string, string> };
    expect(post.headers['Authorization']).toBe('Bearer renewed');
  });

  it('Ends_in_error_on_a_403_without_a_retry', async () => {
    postAnswers.push(refusal(403));
    const onRefused = vi.fn();
    const onRefusalLifted = vi.fn();
    const hook = start({ onRefused, onRefusalLifted });
    await advance(60_000);

    expect(hook.state).toEqual(['error', REFUSED]);
    expect(sessions()).toHaveLength(1);
    expect(onRefused).toHaveBeenCalledWith('forbidden');
    expect(onRefused).toHaveBeenCalledTimes(1);
    expect(onRefusalLifted).not.toHaveBeenCalled();
    expect(events()).toContainEqual({
      subsystem: 'stream',
      transition: 'whep-refused',
      cameraIdentifier: 'cam-1',
      kind: 'forbidden',
    });

    hook.unmount();
    expect(onRefusalLifted).toHaveBeenCalledTimes(1);
  });

  it('Lifts_a_refusal_when_the_camera_changes', async () => {
    postAnswers.push(refusal(403));
    const onRefusalLifted = vi.fn();
    const hook = start({ onRefusalLifted });
    await flush();

    hook.set({ cameraIdentifier: 'cam-2', whepUrl: 'http://sfu.test/cam-2/whep' });
    await flush();

    expect(hook.state).toEqual(['connecting', null]);
    expect(onRefusalLifted).toHaveBeenCalledTimes(1);
  });

  it('Stops_the_session_while_the_stream_read_is_refused_and_restarts_the_ladder_after', async () => {
    const hook = start();
    await flush();
    await transport('failed');
    await advance(1_000);
    await goLive();
    await transport('failed');
    hook.video.srcObject = {} as MediaStream;

    hook.set({ streamReadRefused: true });
    await advance(30_000);

    expect(hook.state).toEqual(['error', READ_REFUSED]);
    expect(hook.video.srcObject).toBeNull();
    expect(sessions()).toHaveLength(2);
    expect(session().closed).toBe(true);
    expect(events().filter((event) => event['transition'] === 'stream-read-refused')).toHaveLength(1);

    hook.set({ streamReadRefused: false });
    await flush();
    expect(hook.state).toEqual(['connecting', null]);
    await transport('failed');
    await advance(1_000);
    expect(sessions()).toHaveLength(4);
  });
});

describe('useWhepSession offline and online', () => {
  it('Closes_the_session_offline_and_opens_a_new_one_online', async () => {
    const hook = start();
    await goLive();
    const first = session();

    hook.set({ streamState: 'Offline', streamError: 'Camera unplugged.' });
    await flush();

    expect(hook.state).toEqual(['offline', 'Camera unplugged.']);
    expect(first.closed).toBe(true);
    expect(requests('DELETE')).toHaveLength(1);
    expect(hook.result.stats()).toBeNull();
    await advance(30_000);
    expect(sessions()).toHaveLength(1);

    hook.set({ streamState: 'Healthy', streamError: null });
    await goLive();

    expect(hook.state).toEqual(['live', null]);
    expect(transitions()).toEqual([
      'idle→connecting',
      'connecting→live',
      'live→offline',
      'offline→connecting',
      'connecting→live',
    ]);
  });

  it('Retries_after_a_second_again_once_an_offline_camera_is_back', async () => {
    const hook = start();
    for (const delay of [1_000, 2_000, 4_000]) {
      await flush();
      await transport('failed');
      await advance(delay);
    }
    hook.set({ streamState: 'Offline' });
    await flush();

    hook.set({ streamState: 'Healthy' });
    await flush();
    const opened = sessions().length;
    await transport('failed');
    await advance(1_000);

    expect(sessions()).toHaveLength(opened + 1);
  });

  it('Updates_the_offline_message_without_logging_a_second_transition', async () => {
    const hook = start({ streamState: 'Offline' });
    expect(hook.state).toEqual(['offline', 'Stream is offline.']);

    hook.set({ streamError: 'Camera unplugged.' });
    await flush();

    expect(hook.state).toEqual(['offline', 'Camera unplugged.']);
    expect(transitions()).toEqual(['idle→offline']);
    expect(sessions()).toHaveLength(0);
  });

  it('Says_a_retired_camera_is_retired', () => {
    const hook = start({ streamState: 'Retired', streamError: 'ignored' });

    expect(hook.state).toEqual(['offline', 'This camera has been retired.']);
  });

  it('Cancels_a_pending_retry_when_the_stream_goes_offline', async () => {
    const hook = start();
    await flush();
    await transport('failed');
    hook.set({ streamState: 'Offline' });
    await advance(30_000);

    expect(hook.state).toEqual(['offline', 'Stream is offline.']);
    expect(sessions()).toHaveLength(1);
  });
});

describe('useWhepSession degraded source', () => {
  it('Shows_a_live_tile_as_reconnecting_and_rebuilds_on_recovery', async () => {
    const hook = start();
    await goLive();

    hook.set({ streamState: 'Degraded' });
    await advance(30_000);
    expect(hook.state).toEqual(['reconnecting', 'Source unreachable. Reconnecting…']);
    expect(sessions()).toHaveLength(1);

    hook.set({ streamError: 'No packets.' });
    hook.set({ streamState: 'Healthy', streamError: null });
    await flush();

    expect(sessions()).toHaveLength(2);
    expect(hook.state).toEqual(['connecting', null]);
  });

  it('Does_not_read_live_when_the_connection_heals_while_the_source_is_degraded', async () => {
    const hook = start();
    await goLive();
    hook.set({ streamState: 'Degraded' });
    await flush();

    await transport('disconnected');
    await transport('connected');

    expect(hook.state).toEqual(['reconnecting', 'Source unreachable. Reconnecting…']);
  });

  it('Leaves_a_tile_that_is_not_live_alone', async () => {
    const hook = start();
    await flush();
    hook.set({ streamState: 'Degraded', streamError: 'No packets.' });
    await flush();

    expect(hook.state).toEqual(['connecting', null]);
    expect(sessions()).toHaveLength(1);
  });
});

describe('useWhepSession changed camera', () => {
  it('Drops_a_session_still_connecting_and_ignores_its_late_answer', async () => {
    let answerLate!: (response: unknown) => void;
    fetchMock.mockImplementationOnce(() => new Promise((resolve) => (answerLate = resolve)));
    const onRefused = vi.fn();
    const hook = start({ onRefused });
    await flush();
    const first = session();

    hook.set({ cameraIdentifier: 'cam-2', whepUrl: 'http://sfu.test/cam-2/whep' });
    await flush();
    answerLate(refusal(403));
    await transport('failed', first);

    expect(first.closed).toBe(true);
    expect(sessions()).toHaveLength(2);
    expect(hook.state).toEqual(['connecting', null]);
    expect(onRefused).not.toHaveBeenCalled();
    expect(transitions()).toEqual(['idle→connecting']);
  });

  it('Clears_the_picture_and_reads_connecting_until_the_new_stream_is_read', async () => {
    const hook = start();
    await goLive();
    hook.video.srcObject = {} as MediaStream;

    hook.set({ cameraIdentifier: 'cam-2', whepUrl: undefined, streamState: undefined });
    await flush();

    expect(hook.video.srcObject).toBeNull();
    expect(hook.state).toEqual(['connecting', null]);
    expect(events().at(-1)).toEqual({ subsystem: 'stream', transition: 'live→connecting', cameraIdentifier: 'cam-2' });
  });

  it('Reads_offline_when_the_new_camera_is_already_known_to_be_offline', async () => {
    const hook = start();
    await goLive();

    hook.set({ cameraIdentifier: 'cam-2', whepUrl: 'http://sfu.test/cam-2/whep', streamState: 'Offline' });
    await flush();

    expect(hook.committed).toEqual([
      ['idle', null],
      ['connecting', null],
      ['live', null],
      ['offline', 'Stream is offline.'],
    ]);
    expect(transitions()).toEqual(['idle→connecting', 'connecting→live', 'live→connecting', 'connecting→offline']);
  });

  it('Gives_the_new_camera_its_own_retry_ladder', async () => {
    const hook = start();
    await flush();
    await transport('failed');
    await advance(1_000);
    await transport('failed');

    hook.set({ cameraIdentifier: 'cam-2', whepUrl: 'http://sfu.test/cam-2/whep' });
    await flush();
    await transport('failed');
    await advance(1_000);

    expect(sessions()).toHaveLength(4);
  });
});

describe('useWhepSession unmount', () => {
  const phases: [string, () => Promise<unknown>][] = [
    ['connecting', async () => {}],
    ['waiting_for_a_picture', () => transport('connected')],
    ['live', goLive],
    ['in_the_grace_window', () => transport('disconnected')],
    ['waiting_to_retry', () => transport('failed')],
  ];

  it.each(phases)('Releases_everything_when_unmounted_while_%s', async (_phase, reach) => {
    const onLive = vi.fn();
    const hook = start({ onLive });
    await flush();
    await reach();
    const peer = session();
    const logCount = events().length;
    const liveCount = onLive.mock.calls.length;

    hook.unmount();
    producedFrames += 1;
    await transport('connected', peer);
    await transport('failed', peer);
    await advance(60_000);

    expect(peer.closed).toBe(true);
    expect(sessions()).toHaveLength(1);
    expect(events()).toHaveLength(logCount);
    expect(onLive).toHaveBeenCalledTimes(liveCount);
  });

  it('Reports_nothing_when_unmounted_before_the_answer_arrives', async () => {
    let answerLate!: (response: unknown) => void;
    fetchMock.mockImplementationOnce(() => new Promise((resolve) => (answerLate = resolve)));
    const onUnauthorized = vi.fn();
    const hook = start({ onUnauthorized });
    await flush();

    hook.unmount();
    answerLate(refusal(401));
    await advance(60_000);

    expect(onUnauthorized).not.toHaveBeenCalled();
    expect(transitions()).toEqual(['idle→connecting']);
  });
});

describe('useWhepSession resilience log', () => {
  it('Logs_each_change_of_status_exactly_once', async () => {
    const hook = start();
    await goLive();
    await transport('connected');
    await transport('failed');
    await transport('failed');
    await advance(1_000);
    await goLive();
    hook.set({ streamState: 'Degraded' });
    hook.set({ streamError: 'No packets.' });
    await flush();

    expect(transitions()).toEqual([
      'idle→connecting',
      'connecting→live',
      'live→reconnecting',
      'reconnecting→connecting',
      'connecting→live',
      'live→reconnecting',
    ]);
  });
});

describe('useWhepSession under strict mode', () => {
  it('Logs_one_transition_and_keeps_one_open_session_when_effects_run_twice', async () => {
    let latest!: WhepSessionResult;
    function Harness() {
      latest = useWhepSession(BASE);
      return <video ref={latest.videoRef} />;
    }
    render(
      <StrictMode>
        <Harness />
      </StrictMode>,
    );
    await goLive();

    expect(latest.status).toBe('live');
    expect(sessions().filter((peer) => !peer.closed)).toHaveLength(1);
    expect(transitions()).toEqual(['idle→connecting', 'connecting→live']);
  });
});
