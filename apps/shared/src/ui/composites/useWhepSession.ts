import { useCallback, useEffect, useLayoutEffect, useRef, useState, useSyncExternalStore } from 'react';
import type { RefObject } from 'react';
import type { StreamState } from '@smart-sentinel-eye/shared/api/streams.api';
import { inboundVideoStatIn } from '../../observability/inboundVideoStat';
import { createSessionStatusStore } from './cameraViewer/sessionStatusStore';
import { logResilienceEvent } from '@smart-sentinel-eye/shared/observability/resilienceLog';
import { WhepClient, WhepError } from '@smart-sentinel-eye/shared/streaming/WhepClient';
import type { PlayoutTargetOutcome } from '@smart-sentinel-eye/shared/streaming/WhepClient';

export type CameraViewerStatus = 'idle' | 'connecting' | 'live' | 'reconnecting' | 'error' | 'offline';

export interface WhepSessionOptions {
  cameraIdentifier: string;
  whepUrl: string | undefined;
  streamState: StreamState | undefined;
  streamError: string | null;
  getToken: () => Promise<string | null>;
  /** The stream read answered 403 or 404: stop the session and take no new one until it succeeds. */
  streamReadRefused?: boolean;
  /** Told when the stream server terminally refuses this viewer (a 403). A 401 is retried and never reported. */
  onRefused?: (kind: 'forbidden') => void;
  /** Told when WHEP answers 401, at most once until the session next goes live: the owner re-reads the stream, whose 401 handling renews the session. */
  onUnauthorized?: () => void;
  /** Told when the session reaches live. */
  onLive?: () => void;
  /** Told when a refusal this session reported ends without going live (reconnect or unmount). */
  onRefusalLifted?: () => void;
}

export interface WhepSessionResult {
  videoRef: RefObject<HTMLVideoElement | null>;
  status: CameraViewerStatus;
  errorMessage: string | null;
  /**
   * The session's receiver statistics, or null when there is no connection
   * (spec 040).
   *
   * <p>
   * One leg of the latency budget can be observed nowhere else — `inbound-rtp`
   * is where the kiosk's decode timing lives. <b>Read-only:</b> it hands back a
   * report from a connection this hook already owns, and nothing about the
   * session, its retries or its teardown changes (FR-011).
   * </p>
   */
  stats: () => Promise<RTCStatsReport> | null;
  /**
   * Sets this tile's playout target in milliseconds, returning which of four
   * things happened — {@link PlayoutTargetOutcome} (spec 045, ADR-0128; spec
   * 142 widened this from a boolean).
   *
   * <p>
   * The actuator a wall uses to bring its tiles to a common instant. Like
   * {@link stats}, it reaches an object this hook already owns and changes
   * nothing about the session lifecycle.
   * </p>
   *
   * <p>
   * Only a wall calls this. `management-web` shows one camera at a time, has
   * nothing to align it with, and passes no target.
   * </p>
   */
  setPlayoutTarget: (milliseconds: number) => PlayoutTargetOutcome;
}

const RETRY_BASE_MS = 1_000;
const RETRY_CAP_MS = 15_000;
const DISCONNECT_GRACE_MS = 5_000;
// FR-001/FR-005: shown verbatim, so it must never carry the server's raw
// response body (MediaMTX's is JSON noise).
const REFUSED_MESSAGE = 'The stream server refused this viewer. This tile will not retry on its own.';
const READ_REFUSED_MESSAGE =
  'The streaming service no longer serves this camera to this viewer. The tile reconnects if that changes.';
const UNAUTHORIZED_MESSAGE = 'The stream server did not admit this viewer. Reconnecting…';
const NO_STREAM_MESSAGE = 'The camera is not sending a picture. Reconnecting…';
const NO_CONNECTION_MESSAGE = 'No connection to the stream server. Reconnecting…';
const FAILED_MESSAGE = 'The picture could not be started. Reconnecting…';
// Chromium reports nothing at all for an answer without a usable ICE candidate: the connection stays `new`.
// Longer than the browser needs to report `failed` by itself when the candidates cannot be reached.
const CONNECT_GIVE_UP_MS = 30_000;
// Spec 002 FR-013 budgets click → first decoded frame at 3 s p95: a session
// `connected` this long with no frame has already breached it on its own.
const MEDIA_WATCHDOG_MS = 3_000;
// Nothing decodes before a keyframe, and cameras send one every 10 s or less often. A new session
// starts that wait again, so arriving packets keep this one open, up to this limit.
const MEDIA_GIVE_UP_MS = 15_000;
// 1/12 of the window. A timer rather than requestAnimationFrame, which stops in
// a background tab and would let the watchdog demote a healthy backgrounded tile.
const MEDIA_POLL_MS = 250;

function retryMessage(cause: unknown): string {
  const kind = cause instanceof WhepError ? cause.kind : undefined;
  if (kind === 'no-stream') return NO_STREAM_MESSAGE;
  return kind === 'network' ? NO_CONNECTION_MESSAGE : FAILED_MESSAGE;
}

/**
 * Whether a `connect()` rejection is a terminal refusal: a 403. A 401 is not
 * one — the token may be stale or not yet issued — and, like
 * `'stream-unavailable'`, stays on the retry ladder.
 */
function isTerminalRefusal(cause: unknown): cause is WhepError & { kind: 'forbidden' } {
  return cause instanceof WhepError && cause.kind === 'forbidden';
}

function jitteredRetryDelay(attempt: number): number {
  const base = Math.min(RETRY_BASE_MS * 2 ** attempt, RETRY_CAP_MS);
  // Full ±20% jitter keeps 16+ tiles from synchronizing their reconnect
  // attempts after a shared outage (spec 011 SC-005).
  return base * (0.8 + Math.random() * 0.4);
}

/**
 * Whether this browser can be asked how many frames the tile has decoded —
 * absent from jsdom and Firefox, so checked rather than assumed: gating Live on
 * an absent instrument says "not live" over good video, forever (FR-005).
 */
function canObserveFrames(videoEl: HTMLVideoElement): boolean {
  return typeof videoEl.getVideoPlaybackQuality === 'function';
}

/**
 * Frames this element's decoder has produced, or 0 where it cannot be asked.
 * The instrument spec 077 §3 decided, read the same way by
 * `e2e/click-to-first-frame.spec.ts`.
 *
 * <p>
 * <b>Counted per element, not per session.</b> `totalVideoFrames` is reset only
 * by the media element load algorithm — a write to `srcObject`, which only
 * `WhepClient`'s `ontrack` performs — so callers compare it against a baseline
 * rather than against zero (FR-002).
 * </p>
 */
function framesProduced(videoEl: HTMLVideoElement): number {
  if (!canObserveFrames(videoEl)) return 0;
  try {
    return videoEl.getVideoPlaybackQuality().totalVideoFrames;
  } catch {
    // Swallowed deliberately: Safari has thrown InvalidStateError for an element
    // carrying no video, and this runs inside a timer callback, where an
    // uncaught throw stops the poll while the watchdog still fires. "Cannot be
    // read" is already what the watchdog path is for.
    return 0;
  }
}

/** Video packets this session has received, or 0 where the browser cannot say. */
async function videoPacketsReceived(client: WhepClient): Promise<number> {
  try {
    const report = await client.stats();
    const packets = report && inboundVideoStatIn(report as unknown as Map<string, unknown>)?.['packetsReceived'];
    return typeof packets === 'number' ? packets : 0;
  } catch {
    // Unreadable statistics mean no evidence of packets, so the session is retried.
    return 0;
  }
}

/** Why no session should be tried, or null when one should. */
function offlineMessageFor(streamState: StreamState | undefined, streamError: string | null): string | null {
  if (streamState === 'Retired') return 'This camera has been retired.';
  return streamState === 'Offline' ? (streamError ?? 'Stream is offline.') : null;
}

/**
 * Owns the per-tile stream session state machine (spec 011 data-model §1).
 * "Live" means a frame was decoded into this tile's element — never the WHEP
 * POST succeeding, and never the transport state alone, which is a fact about a
 * socket that left Live standing over black (spec 094, #2111). Failed sessions,
 * and sessions that never produce a picture, are retried indefinitely with
 * jittered exponential backoff (FR-001…FR-005) — except a 403 (`WhepError` of
 * kind `'forbidden'`), which ends the session as a terminal `'error'` instead
 * of re-entering the ladder. A 401 retries on the ladder.
 */
export function useWhepSession(options: WhepSessionOptions): WhepSessionResult {
  const {
    cameraIdentifier,
    whepUrl,
    streamState,
    streamError,
    getToken,
    streamReadRefused = false,
    onRefused,
    onUnauthorized,
    onLive,
    onRefusalLifted,
  } = options;
  const videoRef = useRef<HTMLVideoElement>(null);
  // Spec 040: the live client, so a caller can read receiver statistics.
  // Read-only access to an object this hook already owns.
  const clientRef = useRef<WhepClient | null>(null);
  const [statusStore] = useState(createSessionStatusStore);
  const { status, errorMessage } = useSyncExternalStore(statusStore.subscribe, statusStore.read);
  const [retryNonce, setRetryNonce] = useState(0);
  const attemptRef = useRef(0);
  const previousStreamStateRef = useRef<StreamState | undefined>(undefined);
  // Spec 157 FR-003/FR-004: mirrors `previousStreamStateRef` above — this
  // file's own idiom for "did this prop actually change", so the effect below
  // is a no-op on first mount and fires only on a genuine camera swap.
  const previousCameraRef = useRef(cameraIdentifier);

  // Callers commonly pass getToken as a fresh inline closure
  // (e.g. () => Promise.resolve(auth.user?.access_token)), so its identity
  // changes on every parent render. Hold the latest reference and read it
  // at connect time, so the effect below doesn't tear down and renegotiate
  // the RTCPeerConnection on every render — only when the stream changes.
  // Layout, not passive (#2740, ADR-0167): the session cleanup below reads
  // this ref during teardown, and passive cleanups run before passive
  // setups in the same commit — a plain `useEffect` here would still be
  // holding the previous render's token when that cleanup fires.
  const getTokenRef = useRef(getToken);
  useLayoutEffect(() => {
    getTokenRef.current = getToken;
  });
  const onRefusedRef = useRef(onRefused);
  useLayoutEffect(() => {
    onRefusedRef.current = onRefused;
  });
  const onUnauthorizedRef = useRef(onUnauthorized);
  useLayoutEffect(() => {
    onUnauthorizedRef.current = onUnauthorized;
  });
  // Cleared when the session goes live, so a ladder that keeps getting 401 asks once rather than every step.
  const unauthorizedReportedRef = useRef(false);
  const onLiveRef = useRef(onLive);
  const onRefusalLiftedRef = useRef(onRefusalLifted);
  useLayoutEffect(() => {
    onLiveRef.current = onLive;
    onRefusalLiftedRef.current = onRefusalLifted;
  });

  const transitionTo = useCallback(
    (next: CameraViewerStatus, message: string | null = null) => {
      const changed = statusStore.transitionTo(next, message, cameraIdentifier);
      if (changed && next === 'live') unauthorizedReportedRef.current = false;
    },
    [cameraIdentifier, statusStore],
  );

  const offlineMessage = offlineMessageFor(streamState, streamError);

  // Spec 157 FR-003/FR-006: a camera change must never leave the previous
  // camera's picture on the element, and must never leave `status` at `live`
  // once there is no session behind it. `currentData` alone is not enough —
  // it produces a frozen last frame still labelled Live, the shape the
  // decision explicitly rejected (spec § "the gap is not empty, it is A").
  //
  // Declared ABOVE the session effect below, and that ordering is
  // load-bearing — but not because it keeps this effect's setup clear of the
  // session effect's cleanup; React runs *all* cleanups before *all* setups
  // regardless of declaration order, so that race cannot occur either way.
  // The reason is that both effects' SETUPS call `transitionTo`. Ordinarily
  // the new camera's stream read is still in flight when these effects first
  // run, so only this effect's `transitionTo('connecting')` fires in that
  // commit. But when the new camera's data is already warm in the RTK Query
  // cache — a camera permuted between tiles, or shown anywhere in the last
  // `keepUnusedDataFor` window — `currentData` resolves in the SAME commit as
  // the prop change, so the session effect's `offlineMessage` branch below
  // also fires in that commit, and whichever `transitionTo` call runs last is
  // the one that sticks. Declared first, this effect's `'connecting'` runs
  // before the session effect's `'offline'`, so `'offline'` is the last
  // writer and wins. Declared second, `'connecting'` would be the last writer
  // instead, and an offline camera B would read "Connecting…" forever under
  // its own name — #2370's own defect class. Guarded by
  // `CameraTile.test.tsx`'s "Reads Stream is offline, not
  // Connecting forever, when camera B is already warm in the cache".
  useEffect(() => {
    const previousCamera = previousCameraRef.current;
    previousCameraRef.current = cameraIdentifier;
    if (previousCamera === cameraIdentifier) return;

    const videoEl = videoRef.current;
    if (videoEl) videoEl.srcObject = null;
    transitionTo('connecting');
    // FR-006: the new camera starts its own retry ladder rather than
    // inheriting whatever backoff position the previous camera left behind —
    // otherwise its first retry can start at the 15 s cap.
    attemptRef.current = 0;
  }, [cameraIdentifier, transitionTo]);

  useEffect(() => {
    void retryNonce; // dep only: each bump forces a fresh connection attempt
    // FR-004: the teardown below currently rides on `transitionTo`'s own
    // `[cameraIdentifier]` dependency, which exists only so a log line can
    // name the camera. This file already holds three other collaborators
    // behind refs for exactly the reason someone would do it to a fourth —
    // `getTokenRef` above, `onLagMeasuredRef` and `accessTokenRef` elsewhere
    // in this composite family — and the moment `cameraIdentifier` follows
    // them, the coupling that tears this session down on a camera change
    // silently stops existing. Stated as an explicit dependency so that
    // regression is a merge conflict, not a silent behaviour change.
    void cameraIdentifier; // dep only: see above — the body reads whepUrl, not this
    const videoEl = videoRef.current;
    if (!whepUrl || !videoEl) return undefined;
    if (streamReadRefused) {
      logResilienceEvent('stream', 'stream-read-refused', { cameraIdentifier });
      // Otherwise the last decoded frame stays under the scrim.
      videoEl.srcObject = null;
      // Recovery restarts the backoff ladder, as a camera swap does.
      attemptRef.current = 0;
      transitionTo('error', READ_REFUSED_MESSAGE);
      return undefined;
    }
    if (offlineMessage !== null) {
      attemptRef.current = 0;
      transitionTo('offline', offlineMessage);
      return undefined;
    }

    const controller = new AbortController();
    let disposed = false;
    // Per session: whether this session told the owner it was refused, so the
    // teardown below lifts exactly what it reported and nothing else.
    let refusalReported = false;
    let retryTimer: ReturnType<typeof setTimeout> | null = null;
    let graceTimer: ReturnType<typeof setTimeout> | null = null;
    let connectTimer: ReturnType<typeof setTimeout> | null = null;
    let mediaTimer: ReturnType<typeof setTimeout> | null = null;
    let watchdogTimer: ReturnType<typeof setTimeout> | null = null;
    // Per session, and only ever set to true: a local of this effect's closure,
    // created fresh for each WhepClient and unable to outlive one (FR-006).
    let mediaConfirmed = false;
    // The element's frame count when this session armed its watch. The frames
    // this session decoded are the ones above it (FR-002).
    let mediaBaseline = 0;

    const clearMediaTimers = () => {
      if (mediaTimer !== null) clearTimeout(mediaTimer);
      if (watchdogTimer !== null) clearTimeout(watchdogTimer);
      mediaTimer = null;
      watchdogTimer = null;
    };

    const clearConnectTimer = () => {
      if (connectTimer !== null) clearTimeout(connectTimer);
      connectTimer = null;
    };

    const scheduleRetry = (message: string | null) => {
      if (disposed || retryTimer !== null) return;
      // FR-010: nothing promotes to Live once a retry is scheduled. A receiver's
      // tracks can still tick a frame between `failed` and teardown, and a poll
      // left running would confirm media for a session already being replaced —
      // going `live` behind the retry and resetting the ladder as it went.
      clearConnectTimer();
      clearMediaTimers();
      transitionTo('reconnecting', message);
      const delay = jitteredRetryDelay(attemptRef.current);
      attemptRef.current += 1;
      retryTimer = setTimeout(() => setRetryNonce((nonce) => nonce + 1), delay);
    };

    const confirmMedia = () => {
      mediaConfirmed = true;
      clearMediaTimers();
      // FR-004: reset where the session demonstrably succeeded. `connected` fires
      // on every retry of a mediumless source, so resetting there would flatten
      // the backoff ladder to a fixed cadence forever.
      attemptRef.current = 0;
      transitionTo('live');
    };

    const pollForMedia = () => {
      if (disposed) return;
      const produced = framesProduced(videoEl);
      if (produced > mediaBaseline) {
        confirmMedia();
        return;
      }
      // A decrease is the load algorithm resetting the counter — `ontrack`
      // writing `srcObject` — not a frame. That write normally lands before
      // `connected`, but nothing orders the two, and a baseline left above a
      // post-reset count would hold a tile that is showing video on
      // `Reconnecting…` for thousands of frames.
      if (produced < mediaBaseline) mediaBaseline = produced;
      mediaTimer = setTimeout(pollForMedia, MEDIA_POLL_MS);
    };

    // Every path out of `connected` ends in a picture, another wait or the retry ladder.
    const watchForPackets = (packetsBefore: number, waitLeft: number) => {
      watchdogTimer = setTimeout(() => {
        void videoPacketsReceived(client).then((packets) => {
          if (disposed || mediaConfirmed || retryTimer !== null) return;
          if (packets > packetsBefore && waitLeft > 0) {
            watchForPackets(packets, waitLeft - MEDIA_WATCHDOG_MS);
            return;
          }
          scheduleRetry('No video received. Reconnecting…');
        });
      }, MEDIA_WATCHDOG_MS);
    };

    const armMediaWatch = () => {
      // FR-006: confirmation is sticky, so nothing re-arms the watch once a
      // picture arrived; a blip before one keeps the window already open.
      if (mediaConfirmed || mediaTimer !== null || watchdogTimer !== null) return;
      // FR-002: this session must add a frame. The counter belongs to the
      // element and survives teardown — `WhepClient.teardownLocally` stops the
      // receiver tracks and closes the connection, and never clears
      // `srcObject` — so a tile that has ever shown a picture would otherwise
      // read the previous session's frames as this one's and go Live over
      // black, which is #2111 again in the case a fab wall meets most often.
      mediaBaseline = framesProduced(videoEl);
      mediaTimer = setTimeout(pollForMedia, MEDIA_POLL_MS);
      watchForPackets(0, MEDIA_GIVE_UP_MS - MEDIA_WATCHDOG_MS);
    };

    const onConnectionStateChange = (state: RTCPeerConnectionState) => {
      if (disposed) return;
      if (state === 'connected') {
        clearConnectTimer();
        if (graceTimer !== null) {
          clearTimeout(graceTimer);
          graceTimer = null;
        }
        if (mediaConfirmed) {
          // The picture is as old as the source's fault; its recovery opens a new session.
          if (previousStreamStateRef.current === 'Degraded') return;
          // A transport blip on a tile that is already showing video (FR-006).
          transitionTo('live');
          return;
        }
        if (!canObserveFrames(videoEl)) {
          // FR-005: absence of a measurement is not evidence of absence of media.
          // This browser keeps today's behaviour exactly, and there `connected`
          // is the strongest evidence of success available.
          attemptRef.current = 0;
          transitionTo('live');
          return;
        }
        armMediaWatch();
        return;
      }
      if (state === 'failed') {
        scheduleRetry('Connection failed. Reconnecting…');
        return;
      }
      if (state === 'disconnected' && graceTimer === null && retryTimer === null) {
        // Grace window: ICE consent checks can self-heal a micro-blip, so
        // retrying instantly would churn sessions (spec 011 research R1).
        graceTimer = setTimeout(() => {
          graceTimer = null;
          scheduleRetry('Connection lost. Reconnecting…');
        }, DISCONNECT_GRACE_MS);
      }
    };

    // Spec 040: held so the caller can read receiver statistics. Read-only —
    // nothing about the session lifecycle changes (FR-011).
    clientRef.current = null;
    const client = new WhepClient({
      whepUrl,
      getToken: () => getTokenRef.current(),
      onConnectionStateChange,
    });
    clientRef.current = client;
    transitionTo('connecting');
    connectTimer = setTimeout(() => scheduleRetry(NO_CONNECTION_MESSAGE), CONNECT_GIVE_UP_MS);
    client.connect(videoEl, controller.signal).catch((cause: unknown) => {
      if (disposed || controller.signal.aborted) return;
      if (cause instanceof WhepError && cause.kind === 'unauthorized') {
        // Not renewed here: the stream read's 401 handling owns renewal, and the
        // retry reads the token current at POST time (ADR-0133).
        // A refused POST creates no session, so a retry duplicates nothing (ADR-0143).
        logResilienceEvent('stream', 'whep-unauthorized', { cameraIdentifier });
        if (!unauthorizedReportedRef.current) {
          unauthorizedReportedRef.current = true;
          onUnauthorizedRef.current?.();
        }
        scheduleRetry(UNAUTHORIZED_MESSAGE);
        return;
      }
      if (isTerminalRefusal(cause)) {
        // Terminal, not a retry — only an outside change (camera swap, whepUrl
        // change, Offline→non-Offline, Degraded→Healthy, remount) leaves this
        // state. No timer is armed here.
        clearConnectTimer();
        logResilienceEvent('stream', 'whep-refused', { cameraIdentifier, kind: cause.kind });
        transitionTo('error', REFUSED_MESSAGE);
        refusalReported = true;
        onRefusedRef.current?.(cause.kind);
        return;
      }
      logResilienceEvent('stream', 'whep-failed', {
        cameraIdentifier,
        error: cause instanceof Error ? cause.message : String(cause),
      });
      scheduleRetry(retryMessage(cause));
    });

    return () => {
      disposed = true;
      if (refusalReported) onRefusalLiftedRef.current?.();
      if (retryTimer !== null) clearTimeout(retryTimer);
      if (graceTimer !== null) clearTimeout(graceTimer);
      clearConnectTimer();
      clearMediaTimers();
      controller.abort();
      client.close();
      clientRef.current = null;
    };
  }, [whepUrl, offlineMessage, streamReadRefused, retryNonce, transitionTo, cameraIdentifier]);

  useEffect(() => {
    if (status === 'live') onLiveRef.current?.();
  }, [status]);

  useEffect(() => {
    const previous = previousStreamStateRef.current;
    previousStreamStateRef.current = streamState;
    if (streamState === 'Degraded' && statusStore.read().status === 'live') {
      transitionTo('reconnecting', streamError ?? 'Source unreachable. Reconnecting…');
      return;
    }
    if (previous === 'Degraded' && streamState === 'Healthy') {
      // FR-005: a health recovery re-establishes a real session — the label
      // only returns to Live once the new peer connection reports connected.
      setRetryNonce((nonce) => nonce + 1);
    }
  }, [streamState, streamError, transitionTo, statusStore]);

  // Stable across renders, deliberately. Callers put this in effect dependency
  // arrays, and a fresh identity each render tears their effect down and rebuilds
  // it — which silently killed the decode sampler: its 5 s interval was cleared
  // before it could fire twice, and its "previous sample" was reset every time,
  // so it reported nothing at all against real video (issue 1889).
  const stats = useCallback(() => clientRef.current?.stats() ?? null, []);

  // Stable for the same reason as `stats` above, and it is the same trap: a
  // fresh identity each render rebuilds the caller's effect, and the wall
  // controller's sampling interval would be cleared before it could take a
  // second sample — which is exactly what silently killed the decode sampler
  // (issue 1889). A controller that never samples twice reports nothing and
  // aligns nothing, while looking entirely healthy.
  const setPlayoutTarget = useCallback(
    (milliseconds: number) => clientRef.current?.setPlayoutTarget(milliseconds) ?? 'not-connected',
    [],
  );

  return { videoRef, status, errorMessage, stats, setPlayoutTarget };
}
