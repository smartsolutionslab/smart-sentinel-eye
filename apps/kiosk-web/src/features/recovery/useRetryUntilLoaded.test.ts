import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { renderHook } from '@testing-library/react';

const logResilienceEvent = vi.hoisted(() => vi.fn());
vi.mock('@smart-sentinel-eye/shared/observability/resilienceLog', () => ({
  logResilienceEvent: (...args: unknown[]) => logResilienceEvent(...args),
}));

const { useRetryUntilLoaded } = await import('./useRetryUntilLoaded');

interface Props {
  error: unknown;
  data: unknown;
}

describe('useRetryUntilLoaded', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    vi.useFakeTimers();
    vi.spyOn(Math, 'random').mockReturnValue(0.5);
  });

  afterEach(() => {
    vi.useRealTimers();
    vi.restoreAllMocks();
  });

  it('Logs retrying-to-recovered when data arrives before the first ladder timer has fired', () => {
    const refetch = vi.fn(() => Promise.resolve());
    const view = renderHook(
      ({ error, data }: Props) => useRetryUntilLoaded({ query: 'layout', identifier: 'l-1', error, data, refetch }),
      { initialProps: { error: { status: 502 } as unknown, data: undefined as unknown } },
    );
    expect(logResilienceEvent.mock.calls.map((call) => call[1])).toEqual(['failed→retrying']);

    view.rerender({ error: undefined, data: { name: 'x' } });

    expect(logResilienceEvent.mock.calls.map((call) => call[1])).toEqual(['failed→retrying', 'retrying→recovered']);
  });
});
