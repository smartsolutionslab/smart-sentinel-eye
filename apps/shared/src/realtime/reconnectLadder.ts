const RECONNECT_LADDER_MS: readonly number[] = [0, 2_000, 5_000, 10_000, 30_000];

/** Delay before the retry after `position` earlier ones: ±20% jitter on the ladder step, the last step repeating without end. */
export function jitteredReconnectDelayMs(position: number): number {
  const base = RECONNECT_LADDER_MS[Math.min(position, RECONNECT_LADDER_MS.length - 1)] ?? 30_000;
  return Math.round(base * (0.8 + Math.random() * 0.4));
}
