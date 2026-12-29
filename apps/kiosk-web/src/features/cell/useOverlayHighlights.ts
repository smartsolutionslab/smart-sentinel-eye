import { useCallback, useEffect, useRef, useState } from 'react';

export interface OverlayHighlights {
  /** Stable. */
  start: (overlay: string, fab: string, durationMs: number) => void;
  isLit: (overlay: string, fab: string) => boolean;
}

/**
 * The highlights now running, whether or not a tile shows their overlay: on a wall, the scene that
 * does can follow a moment later. A wall page therefore keeps them above the grid it remounts.
 */
export function useOverlayHighlights(): OverlayHighlights {
  const [lit, setLit] = useState<ReadonlySet<string>>(() => new Set());
  // performance.now(), never Date.now(): fab clocks are PTP-stepped and an epoch comparison can pin a
  // highlight on forever or clear it early.
  const expiriesRef = useRef<Map<string, number>>(new Map());
  const timersRef = useRef<Set<number>>(new Set());

  useEffect(() => {
    const timers = timersRef.current;
    return () => {
      for (const timer of timers) {
        window.clearTimeout(timer);
      }
      timers.clear();
    };
  }, []);

  const start = useCallback((overlay: string, fab: string, durationMs: number) => {
    const key = keyOf(overlay, fab);
    const expireAt = performance.now() + durationMs;
    const expiries = expiriesRef.current;
    expiries.set(key, Math.max(expiries.get(key) ?? 0, expireAt));
    setLit((current) => (current.has(key) ? current : new Set([...current, key])));

    const timer = window.setTimeout(() => {
      timersRef.current.delete(timer);
      // Only the latest expiry ends it. Not measured against the clock: it can read a hair before the expiry when the
      // timer runs, and nothing would look again.
      if ((expiries.get(key) ?? 0) <= expireAt) {
        expiries.delete(key);
        setLit((current) => new Set([...current].filter((other) => other !== key)));
      }
    }, durationMs);
    timersRef.current.add(timer);
  }, []);

  return { start, isLit: (overlay, fab) => lit.has(keyOf(overlay, fab)) };
}

const keyOf = (overlay: string, fab: string) => `${fab}/${overlay}`;
