import { afterEach, describe, expect, it, vi } from 'vitest';
import { jitteredReconnectDelayMs } from './reconnectLadder';

describe('jitteredReconnectDelayMs', () => {
  afterEach(() => {
    vi.restoreAllMocks();
  });

  it('walks the ladder and repeats the last step without end', () => {
    vi.spyOn(Math, 'random').mockReturnValue(0.5);
    const delays = [0, 1, 2, 3, 4, 5, 50].map(jitteredReconnectDelayMs);
    expect(delays).toEqual([0, 2_000, 5_000, 10_000, 30_000, 30_000, 30_000]);
  });

  it('spreads each step by 20% either side', () => {
    const random = vi.spyOn(Math, 'random');
    random.mockReturnValue(0);
    expect(jitteredReconnectDelayMs(1)).toBe(1_600);
    random.mockReturnValue(1);
    expect(jitteredReconnectDelayMs(1)).toBe(2_400);
  });
});
