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
}

/** Re-reads a query that failed with nothing to show, on the hub's ladder, until it has data or unmounts. */
export function useRetryUntilLoaded({ query, identifier, error, data, refetch }: UseRetryUntilLoadedOptions): void {
  const latestRefetchRef = useRef(refetch);
  // eslint-disable-next-line react-hooks/refs -- the timer reads the latest refetch without restarting on its identity
  latestRefetchRef.current = refetch;

  // A ref, not an effect-local counter: an effect that restarts (error briefly absent) must resume
  // where the ladder was, or it would hammer the server from 0 ms.
  const positionRef = useRef(0);
  const attemptsRef = useRef(0);
  const episodeRef = useRef(false);

  const failing = error !== undefined && data === undefined;
  const loaded = data !== undefined;

  useEffect(() => {
    if (loaded) {
      if (episodeRef.current && attemptsRef.current > 0) {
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
        void Promise.resolve(latestRefetchRef.current())
          .catch(() => undefined)
          .then(() => {
            if (!cancelled) {
              schedule();
            }
          });
      }, jitteredDelayMs(positionRef.current));
    };
    schedule();

    return () => {
      cancelled = true;
      if (timer !== undefined) {
        clearTimeout(timer);
      }
    };
  }, [failing, query, identifier]);
}
