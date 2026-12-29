import { useEffect, useState } from 'react';
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { virtualTimePerTest } from '@smart-sentinel-eye/shared/test/virtualTime';
import { renderHook, waitFor, act } from '@testing-library/react';
import type { AuthContextProps } from 'react-oidc-context';
import { delayForAttemptMs } from './retrySchedule';

vi.mock('@smart-sentinel-eye/shared/api/gateway', () => ({
  setSessionRenewer: () => undefined,
  setOnSessionExpired: () => undefined,
  setAccessTokenProvider: () => undefined,
}));

const { useSessionExpiry, WAS_AUTHENTICATED_STORAGE_KEY } = await import('./useSessionExpiry');

const noopUnsubscribe = () => undefined;

// What the binding hands over on every state change: new object, same functions, settings and events.
const bindingLike = (error?: unknown) => {
  const signinSilent = vi.fn(() => Promise.resolve(null));
  const signinRedirect = vi.fn(() => Promise.resolve());
  const settings = { scope: 'openid', silentRequestTimeoutInSeconds: 10 };
  const events = {
    addSilentRenewError: vi.fn(() => noopUnsubscribe),
    addUserLoaded: vi.fn(() => noopUnsubscribe),
    addAccessTokenExpired: vi.fn(() => noopUnsubscribe),
  };
  const fresh = () =>
    ({
      isAuthenticated: false,
      isLoading: false,
      error,
      user: undefined,
      activeNavigator: undefined,
      settings,
      events,
      signinRedirect,
      signinSilent,
    }) as unknown as AuthContextProps;
  return { fresh, signinSilent, signinRedirect };
};

virtualTimePerTest();

describe('An auth object that changes identity on every render', () => {
  beforeEach(() => {
    window.localStorage.clear();
    window.sessionStorage.clear();
    window.localStorage.setItem(WAS_AUTHENTICATED_STORAGE_KEY, 'true');
    vi.spyOn(console, 'info').mockImplementation(() => undefined);
    vi.spyOn(Math, 'random').mockReturnValue(0.5);
  });

  afterEach(() => vi.restoreAllMocks());

  it('spends the stored grant once and asks for sign-in once', async () => {
    const { fresh, signinSilent, signinRedirect } = bindingLike();
    const { rerender } = renderHook(() => useSessionExpiry(fresh()));

    for (let render = 0; render < 5; render += 1) rerender();
    await waitFor(() => expect(signinRedirect).toHaveBeenCalledTimes(1));
    for (let render = 0; render < 5; render += 1) rerender();
    await act(async () => {
      await new Promise((resolve) => setTimeout(resolve, 500));
    });

    expect(signinSilent).toHaveBeenCalledTimes(1);
    expect(signinRedirect).toHaveBeenCalledTimes(1);
  });

  it('does not move the ladder: each attempt arrives one scheduled wait after the last', async () => {
    const { fresh, signinSilent } = bindingLike(new TypeError('Failed to fetch'));
    const at: number[] = [];
    signinSilent.mockImplementation(() => {
      at.push(Date.now());
      return Promise.resolve(null);
    });
    // A render every 300 ms, far more often than the waits the ladder asks for.
    renderHook(() => {
      const [, tick] = useState(0);
      useEffect(() => {
        const timer = setInterval(() => tick((count) => count + 1), 300);
        return () => clearInterval(timer);
      }, []);
      return useSessionExpiry(fresh());
    });

    await waitFor(() => expect(at.length).toBeGreaterThanOrEqual(4), { timeout: 60_000 });
    expect(at.length).toBeGreaterThanOrEqual(4);
    const gaps = at.slice(1).map((time, index) => time - (at[index] ?? 0));
    gaps.forEach((gap, index) => {
      expect(gap).toBeGreaterThanOrEqual(delayForAttemptMs(index + 1, () => 0.5));
      expect(gap).toBeLessThan(delayForAttemptMs(index + 1, () => 0.5) + 400);
    });
  });
});

describe('A hook that is gone', () => {
  beforeEach(() => {
    window.localStorage.clear();
    window.sessionStorage.clear();
    window.localStorage.setItem(WAS_AUTHENTICATED_STORAGE_KEY, 'true');
    vi.spyOn(console, 'info').mockImplementation(() => undefined);
  });

  afterEach(() => vi.restoreAllMocks());

  it('does not go on with the ladder when an attempt is answered after it unmounted', async () => {
    const { fresh, signinSilent } = bindingLike(new TypeError('Failed to fetch'));
    const auth = fresh();
    const { unmount } = renderHook(() => useSessionExpiry(auth));
    let answerAttempt: (user: null) => void = () => undefined;
    const attempt = new Promise<null>((resolve) => (answerAttempt = resolve));
    await waitFor(() => expect(signinSilent).toHaveBeenCalledTimes(1));
    signinSilent.mockReturnValue(attempt);
    await waitFor(() => expect(signinSilent).toHaveBeenCalledTimes(2), { timeout: 5_000 });

    unmount();
    answerAttempt(null);
    await new Promise((resolve) => setTimeout(resolve, 20_000));

    expect(signinSilent).toHaveBeenCalledTimes(2);
  });
});
