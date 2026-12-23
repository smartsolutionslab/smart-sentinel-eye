import { useEffect, useRef } from 'react';
import { logResilienceEvent } from '@smart-sentinel-eye/shared/observability/resilienceLog';

// The values layoutHub.ts uses for its reconnect ladder; copied because that helper is private and kiosk tests mock the module.
const LADDER_MS: readonly number[] = [0, 2_000, 5_000, 10_000, 30_000];

function jitteredDelayMs(position: number): number {
  const base = LADDER_MS[Math.min(position, LADDER_MS.length - 1)]!;
  return Math.round(base * (0.8 + Math.random() * 0.4));
}

export interface UseRetryUntilLoadedOptions {
  query: 'layout' | 'wall';
  identifier: string;
  error: unknown;
  data: unknown;
  refetch: () => unknown;
  /** A re-read was asked for and has not been answered: retry its failure even while data is held; the episode stays open until it is answered. */
  owed?: boolean;
  /** Retry a failure even while data is held; a successful read still ends the episode. */
  retryWhileHeld?: boolean;
}

/** Re-reads a failed query on the hub's ladder until it has data or unmounts; also retries an owed re-read while data is held. */
export function useRetryUntilLoaded({
  query,
  identifier,
  error,
  data,
  refetch,
  owed = false,
  retryWhileHeld = false,
}: UseRetryUntilLoadedOptions): void {
  const latestRefetchRef = useRef(refetch);
  // eslint-disable-next-line react-hooks/refs -- the timer reads the latest refetch without restarting on its identity
  latestRefetchRef.current = refetch;

  // A ref, not an effect-local counter: an effect that restarts (error briefly absent) must resume
  // where the ladder was, or it would hammer the server from 0 ms.
  const positionRef = useRef(0);
  const attemptsRef = useRef(0);
  const episodeRef = useRef(false);
  // The refetch still awaiting its answer; no attempt may start while it is pending.
  const inFlightRef = useRef<Promise<void> | undefined>(undefined);

  const failing = error !== undefined && (data === undefined || owed || retryWhileHeld);
  const loaded = data !== undefined && !owed && !failing;

  // Declared first so it runs before the effects below when the identifier changes: a new identifier is a new episode.
  useEffect(() => {
    episodeRef.current = false;
    positionRef.current = 0;
    attemptsRef.current = 0;
  }, [identifier]);

  useEffect(() => {
    if (loaded) {
      if (episodeRef.current) {
        logResilienceEvent('query', 'retrying→recovered', { query, identifier, attempts: attemptsRef.current });
      }
      episodeRef.current = false;
      positionRef.current = 0;
      attemptsRef.current = 0;
    }
  }, [loaded, query, identifier]);

  useEffect(() => {
    if (!failing) {
      return;
    }
    if (!episodeRef.current) {
      episodeRef.current = true;
      logResilienceEvent('query', 'failed→retrying', { query, identifier });
    }

    let cancelled = false;
    let timer: ReturnType<typeof setTimeout> | undefined;

    const schedule = (): void => {
      timer = setTimeout(() => {
        positionRef.current += 1;
        attemptsRef.current += 1;
        const attempt: Promise<void> = Promise.resolve()
          .then(() => latestRefetchRef.current())
          .catch(() => undefined)
          .then(() => {
            if (inFlightRef.current === attempt) {
              inFlightRef.current = undefined;
            }
            if (!cancelled) {
              schedule();
            }
          });
        inFlightRef.current = attempt;
      }, jitteredDelayMs(positionRef.current));
    };
    const pending = inFlightRef.current;
    if (pending === undefined) {
      schedule();
    } else {
      void pending.then(() => {
        if (!cancelled) {
          schedule();
        }
      });
    }

    return () => {
      cancelled = true;
      if (timer !== undefined) {
        clearTimeout(timer);
      }
    };
  }, [failing, query, identifier]);
}
