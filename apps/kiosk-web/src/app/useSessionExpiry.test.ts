import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { virtualTimePerTest } from '@smart-sentinel-eye/shared/test/virtualTime';
import { renderHook, waitFor, act } from '@testing-library/react';
import type { AuthContextProps } from 'react-oidc-context';
import { ErrorResponse } from 'oidc-client-ts';

const renewer = vi.hoisted(() => ({ current: undefined as (() => Promise<string | undefined>) | undefined }));
const expired = vi.hoisted(() => ({ current: undefined as (() => void) | undefined }));

vi.mock('@smart-sentinel-eye/shared/api/gateway', () => ({
  setSessionRenewer: (fn: () => Promise<string | undefined>) => {
    renewer.current = fn;
  },
  setOnSessionExpired: (fn: () => void) => {
    expired.current = fn;
  },
  setAccessTokenProvider: () => undefined,
}));

const { useSessionExpiry, WAS_AUTHENTICATED_STORAGE_KEY } = await import('./useSessionExpiry');

const noopUnsubscribe = () => undefined;

/** Auth as the library reports it for a screen whose session has gone. */
const authWith = (overrides: Partial<AuthContextProps> = {}) =>
  ({
    isAuthenticated: false,
    isLoading: false,
    error: undefined,
    user: undefined,
    activeNavigator: undefined,
    settings: { scope: 'openid', silentRequestTimeoutInSeconds: 10 },
    signinRedirect: vi.fn(() => Promise.resolve()),
    signinSilent: vi.fn(() => Promise.resolve(null)),
    events: {
      addSilentRenewError: vi.fn(() => noopUnsubscribe),
      addUserLoaded: vi.fn(() => noopUnsubscribe),
      addAccessTokenExpired: vi.fn(() => noopUnsubscribe),
    },
    ...overrides,
  }) as unknown as AuthContextProps;

virtualTimePerTest();

describe('The renewer keeps its contract', () => {
  beforeEach(() => {
    window.localStorage.clear();
    window.sessionStorage.clear();
    renewer.current = undefined;
    vi.spyOn(console, 'info').mockImplementation(() => undefined);
  });

  afterEach(() => vi.restoreAllMocks());

  // The gateway's 401 path retries with this token, not a boolean. This is the only place the real hook registers
  // its renewer, so it guards `staleBearerRetry.test.tsx`'s mirror against drifting from it.
  it('Still resolves the token when renewal succeeds', async () => {
    const auth = authWith({
      signinSilent: vi.fn(() => Promise.resolve({ access_token: 'a' })),
    } as unknown as Partial<AuthContextProps>);

    renderHook(() => useSessionExpiry(auth));

    await expect(renewer.current?.()).resolves.toBe('a');
  });

  it('Still resolves undefined when renewal returns no user', async () => {
    renderHook(() => useSessionExpiry(authWith()));

    await expect(renewer.current?.()).resolves.toBeUndefined();
  });

  // A failed renewal, not a success: a retry with no credential can only 401.
  it('Still resolves undefined when renewal returns a user with no access_token', async () => {
    const auth = authWith({
      signinSilent: vi.fn(() => Promise.resolve({})),
    } as unknown as Partial<AuthContextProps>);

    renderHook(() => useSessionExpiry(auth));

    await expect(renewer.current?.()).resolves.toBeUndefined();
  });
});

describe('The gateway reports an expired session straight after a renewal that resolved null', () => {
  beforeEach(() => {
    window.localStorage.clear();
    window.sessionStorage.clear();
    renewer.current = undefined;
    expired.current = undefined;
    vi.spyOn(console, 'info').mockImplementation(() => undefined);
  });

  afterEach(() => vi.restoreAllMocks());

  /** The gateway's 401 path: renew, get nothing usable, report expiry in the same tick. */
  const gatewayFailsARenewal = async () => {
    const renewed = await renewer.current?.();
    expect(renewed).toBeUndefined();
    act(() => expired.current?.());
  };

  it('a renewal that resolves null and then reports invalid_grant ends refused and never redirects', async () => {
    window.localStorage.setItem(WAS_AUTHENTICATED_STORAGE_KEY, 'true');
    const auth = authWith({ isAuthenticated: true });
    const { result, rerender } = renderHook(({ current }) => useSessionExpiry(current), {
      initialProps: { current: auth },
    });

    await gatewayFailsARenewal();

    // The binding commits the cause with the null; rerender delivers it in the same commit as the pending bump.
    const error = new ErrorResponse({ error: 'invalid_grant', error_description: 'User disabled' });
    rerender({
      current: authWith({
        isAuthenticated: true,
        error,
        signinRedirect: auth.signinRedirect,
      } as unknown as Partial<AuthContextProps>),
    });

    await waitFor(() => expect(result.current.identityFailure).toBe('refused'));
    // Outlasts the fallback's commit and microtask, so a redirect the verdict failed to suppress would have fired.
    await new Promise((resolve) => setTimeout(resolve, 400));
    expect(auth.signinRedirect).not.toHaveBeenCalled();
  });

  it('a renewal that resolves null with no cause ever arriving still redirects once settled', async () => {
    window.localStorage.setItem(WAS_AUTHENTICATED_STORAGE_KEY, 'true');
    const auth = authWith({ isAuthenticated: true });
    renderHook(() => useSessionExpiry(auth));

    await gatewayFailsARenewal();

    await waitFor(() => expect(auth.signinRedirect).toHaveBeenCalledTimes(1), { timeout: 2000 });
  });
});

describe('A wall that shows Session expired while the library goes on renewing', () => {
  beforeEach(() => {
    window.localStorage.clear();
    window.sessionStorage.clear();
    vi.spyOn(console, 'info').mockImplementation(() => undefined);
  });

  afterEach(() => vi.restoreAllMocks());

  it('gives the wall back at the next granted renewal', () => {
    const userLoaded: Array<() => void> = [];
    const auth = authWith({
      isAuthenticated: true,
      settings: { scope: 'openid offline_access', silentRequestTimeoutInSeconds: 10 },
      events: {
        addSilentRenewError: vi.fn(() => noopUnsubscribe),
        addUserLoaded: vi.fn((handler: () => void) => {
          userLoaded.push(handler);
          return noopUnsubscribe;
        }),
        addAccessTokenExpired: vi.fn(() => noopUnsubscribe),
      },
    } as unknown as Partial<AuthContextProps>);
    const { result } = renderHook(() => useSessionExpiry(auth));
    act(() => expired.current?.());
    expect(result.current.sessionExpired).toBe(true);

    act(() => userLoaded.forEach((handler) => handler()));

    expect(result.current.sessionExpired).toBe(false);
  });
});

describe('A renewal whose answer never completes', () => {
  const LADDER_TEST_TIMEOUT = 60_000;

  beforeEach(() => {
    window.localStorage.clear();
    window.sessionStorage.clear();
    vi.spyOn(console, 'info').mockImplementation(() => undefined);
    vi.spyOn(Math, 'random').mockReturnValue(0.5);
  });

  afterEach(() => vi.restoreAllMocks());

  it(
    'ends at a deadline, is recoverable, and lets the ladder send the next attempt',
    async () => {
      window.localStorage.setItem(WAS_AUTHENTICATED_STORAGE_KEY, 'true');
      const held: Held[] = [];
      const signinSilent = vi.fn().mockImplementation(() => {
        const attemptHeld = {} as Held;
        const promise = new Promise((resolve, reject) => {
          attemptHeld.resolve = resolve;
          attemptHeld.reject = reject;
        });
        held.push(attemptHeld);
        return promise;
      });
      const auth = authWith({
        settings: { scope: 'openid', silentRequestTimeoutInSeconds: 3 },
        signinSilent,
      } as unknown as Partial<AuthContextProps>);

      const { result } = renderHook(() => useSessionExpiry(auth));

      await waitFor(() => expect(result.current.identityFailure).toBe('recoverable'));
      await waitFor(() => expect(signinSilent.mock.calls.length).toBeGreaterThanOrEqual(2));
      expect(auth.signinRedirect).not.toHaveBeenCalled();
    },
    LADDER_TEST_TIMEOUT,
  );

  it(
    'resolves the gateway renewer at the deadline, so the next caller sends a new request',
    async () => {
      const held: Held[] = [];
      const signinSilent = vi.fn().mockImplementation(() => {
        const attemptHeld = {} as Held;
        const promise = new Promise((resolve, reject) => {
          attemptHeld.resolve = resolve;
          attemptHeld.reject = reject;
        });
        held.push(attemptHeld);
        return promise;
      });
      const auth = authWith({
        settings: { scope: 'openid', silentRequestTimeoutInSeconds: 3 },
        signinSilent,
      } as unknown as Partial<AuthContextProps>);
      renderHook(() => useSessionExpiry(auth));

      await expect(renewer.current?.()).resolves.toBeUndefined();

      held[0]?.resolve({ access_token: 'late' });
      held[0]?.reject(new Error('late'));
      await expect(renewer.current?.()).resolves.toBeUndefined();
      expect(signinSilent.mock.calls.length).toBe(2);
    },
    LADDER_TEST_TIMEOUT,
  );
});

describe('A first sign-in whose code exchange timed out', () => {
  const timeout = () => Object.assign(new Error('Timed out in fetchWithTimeout'), { name: 'ErrorTimeout' });

  beforeEach(() => {
    window.localStorage.clear();
    window.sessionStorage.clear();
    vi.spyOn(console, 'info').mockImplementation(() => undefined);
  });

  afterEach(() => vi.restoreAllMocks());

  it('asks for sign-in once instead of starting a ladder that has no grant to renew', async () => {
    const auth = authWith({ error: timeout() } as unknown as Partial<AuthContextProps>);

    const { result } = renderHook(() => useSessionExpiry(auth));

    await waitFor(() => expect(auth.signinRedirect).toHaveBeenCalledTimes(1));
    expect(result.current.identityFailure).toBeUndefined();
    expect(auth.signinSilent).not.toHaveBeenCalled();
  });

  it('shows the expired screen while the loop guard is fresh instead of redirecting again', async () => {
    window.sessionStorage.setItem('sse.auth.redirectGuard', String(Date.now()));
    const auth = authWith({ error: timeout() } as unknown as Partial<AuthContextProps>);

    const { result } = renderHook(() => useSessionExpiry(auth));

    await waitFor(() => expect(result.current.sessionExpired).toBe(true));
    expect(auth.signinRedirect).not.toHaveBeenCalled();
  });

  it('stays recoverable for a screen that signed in before, even when the provider holds no user yet', async () => {
    window.localStorage.setItem(WAS_AUTHENTICATED_STORAGE_KEY, 'true');
    const auth = authWith({ error: timeout() } as unknown as Partial<AuthContextProps>);

    const { result } = renderHook(() => useSessionExpiry(auth));

    await waitFor(() => expect(result.current.identityFailure).toBe('recoverable'));
    expect(auth.signinRedirect).not.toHaveBeenCalled();
  });

  it('shows the sign-in screen when the binding reports the redirect failed', async () => {
    const auth = authWith({ error: timeout() } as unknown as Partial<AuthContextProps>);
    const { result, rerender } = renderHook(({ current }) => useSessionExpiry(current), {
      initialProps: { current: auth },
    });
    await waitFor(() => expect(auth.signinRedirect).toHaveBeenCalledTimes(1));

    const failed = Object.assign(new Error('discovery timed out'), { name: 'ErrorTimeout', source: 'signinRedirect' });
    rerender({ current: authWith({ error: failed } as unknown as Partial<AuthContextProps>) });

    await waitFor(() => expect(result.current.sessionExpired).toBe(true));
  });

  it('still treats a timeout as recoverable when a grant is stored', async () => {
    const auth = authWith({
      error: timeout(),
      user: { access_token: 'old', refresh_token: 'r', expired: true },
    } as unknown as Partial<AuthContextProps>);

    const { result } = renderHook(() => useSessionExpiry(auth));

    await waitFor(() => expect(result.current.identityFailure).toBe('recoverable'));
    expect(auth.signinRedirect).not.toHaveBeenCalled();
  });
});

interface Held {
  resolve: (value: unknown) => void;
  reject: (reason: unknown) => void;
}
