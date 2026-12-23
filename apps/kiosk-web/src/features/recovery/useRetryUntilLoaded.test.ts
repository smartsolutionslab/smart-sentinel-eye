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

  it('Starts the ladder at zero, logs a new episode and counts attempts afresh when the identifier changes while failing', async () => {
    const refetch = vi.fn(() => Promise.resolve());
    const failure = { status: 502 };
    const view = renderHook(
      ({ identifier, error, data }: Props & { identifier: string }) =>
        useRetryUntilLoaded({ query: 'layout', identifier, error, data, refetch }),
      { initialProps: { identifier: 'l-a', error: failure as unknown, data: undefined as unknown } },
    );
    for (const step of [0, 2_000, 5_000, 10_000]) {
      await vi.advanceTimersByTimeAsync(step);
    }
    expect(refetch).toHaveBeenCalledTimes(4);

    view.rerender({ identifier: 'l-b', error: { status: 503 }, data: undefined });
    await vi.advanceTimersByTimeAsync(0);

    expect(refetch).toHaveBeenCalledTimes(5);
    const retrying = logResilienceEvent.mock.calls.filter((call) => call[1] === 'failed→retrying');
    expect(retrying.map((call) => (call[2] as { identifier: string }).identifier)).toEqual(['l-a', 'l-b']);

    view.rerender({ identifier: 'l-b', error: undefined, data: { name: 'x' } });

    const recovered = logResilienceEvent.mock.calls.filter((call) => call[1] === 'retrying→recovered');
    expect(recovered).toHaveLength(1);
    expect(recovered[0]![2]).toEqual(expect.objectContaining({ identifier: 'l-b', attempts: 1 }));
  });

  it('Starts no second request while the previous attempt is still pending, and carries on once it settles', async () => {
    let settle: () => void = () => undefined;
    const pending = new Promise<void>((resolve) => {
      settle = resolve;
    });
    const refetch = vi
      .fn()
      .mockReturnValueOnce(pending)
      .mockImplementation(() => Promise.resolve());
    const failure = { status: 502 };
    const view = renderHook(
      ({ error, data }: Props) => useRetryUntilLoaded({ query: 'layout', identifier: 'l-1', error, data, refetch }),
      { initialProps: { error: failure as unknown, data: undefined as unknown } },
    );
    await vi.advanceTimersByTimeAsync(0);
    expect(refetch).toHaveBeenCalledTimes(1);

    view.rerender({ error: undefined, data: undefined });
    view.rerender({ error: failure, data: undefined });
    await vi.advanceTimersByTimeAsync(60_000);
    expect(refetch).toHaveBeenCalledTimes(1);

    settle();
    await vi.advanceTimersByTimeAsync(30_000);
    expect(refetch.mock.calls.length).toBeGreaterThanOrEqual(2);
  });

  it('A read that succeeds while the held layout is still unpublished ends the episode, so the next failure retries at once and is logged', async () => {
    const refetch = vi.fn(() => Promise.resolve());
    const held = { name: 'x' };
    const view = renderHook(
      ({ error, data }: Props) =>
        useRetryUntilLoaded({ query: 'layout', identifier: 'l-1', error, data, refetch, retryWhileHeld: true }),
      { initialProps: { error: { status: 502 } as unknown, data: held as unknown } },
    );
    for (const step of [0, 2_000, 5_000, 10_000, 30_000]) {
      await vi.advanceTimersByTimeAsync(step);
    }
    const before = refetch.mock.calls.length;

    view.rerender({ error: undefined, data: held });
    await vi.advanceTimersByTimeAsync(60_000);
    expect(refetch).toHaveBeenCalledTimes(before);

    view.rerender({ error: { status: 502 }, data: held });
    await vi.advanceTimersByTimeAsync(0);

    expect(refetch).toHaveBeenCalledTimes(before + 1);
    expect(logResilienceEvent.mock.calls.map((call) => call[1])).toEqual([
      'failed→retrying',
      'retrying→recovered',
      'failed→retrying',
    ]);
  });
});
