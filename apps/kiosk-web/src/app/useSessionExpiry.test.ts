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

const { recordRenewalAnswer, renewalAnsweredWithoutCredential } = await import('./renewalAnswer');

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
      addAccessTokenExpired: vi.fn(() => noopUnsubscribe),
    },
    ...overrides,
  }) as unknown as AuthContextProps;

virtualTimePerTest();

describe('The renewer keeps its contract (spec 051 T011)', () => {
  beforeEach(() => {
    window.localStorage.clear();
    window.sessionStorage.clear();
    renewer.current = undefined;
    vi.spyOn(console, 'info').mockImplementation(() => undefined);
  });

  afterEach(() => vi.restoreAllMocks());

  /**
   * **The gateway's 401 path depends on this token, not a boolean.** #2301: a
   * boolean told the retry a renewal happened and withheld the one thing it
   * needed to retry with — the token itself.
   *
   * <p>
   * Classifying the rejection means touching the one line that used to discard
   * it. If that changed what the renewer resolves to, every authenticated
   * request would misread a failed renewal — and nothing on any screen would
   * show it.
   * </p>
   *
   * <p>
   * This is the only place the <b>real</b> {@link useSessionExpiry} registers
   * its renewer, so it is the guard against `staleBearerRetry.test.tsx`'s
   * mirror drifting from the original it copies.
   * </p>
   */
  it('Still resolves undefined when renewal fails, having classified the cause on the way past', async () => {
    const auth = authWith({
      signinSilent: vi.fn(() => Promise.reject(new TypeError('Failed to fetch'))),
    } as Partial<AuthContextProps>);

    renderHook(() => useSessionExpiry(auth));

    expect(renewer.current).toBeDefined();
    await expect(renewer.current?.()).resolves.toBeUndefined();
  });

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

  /**
   * Spec 205 (#2301) assumption A2: a user with no access_token is a FAILED
   * renewal, not a success — a retry with no credential can only 401. The
   * previous contract (`user !== null`) could not distinguish this from the
   * success case above; this is the one case that actually exercises the
   * mapping the fix changed, rather than the two boundaries either side of it.
   */
  it('Still resolves undefined when renewal returns a user with no access_token', async () => {
    const auth = authWith({
      signinSilent: vi.fn(() => Promise.resolve({})),
    } as unknown as Partial<AuthContextProps>);

    renderHook(() => useSessionExpiry(auth));

    await expect(renewer.current?.()).resolves.toBeUndefined();
  });

  /**
   * Review of #2781 item 2 — RED. The wall's second notice needs one positive
   * signal: the provider answered, with a user holding no credential. An
   * unreachable provider (a rejection) and the library's swallowed failure (a
   * null user, classified a commit later from `auth.error`) are not it.
   */
  it('Records that the provider answered with a user holding no access_token', async () => {
    const auth = authWith({
      signinSilent: vi.fn(() => Promise.resolve({})),
    } as unknown as Partial<AuthContextProps>);
    renderHook(() => useSessionExpiry(auth));

    await renewer.current?.();

    expect(renewalAnsweredWithoutCredential()).toBe(true);
  });

  it.each([
    ['an unreachable provider', () => Promise.reject(new TypeError('Failed to fetch'))],
    ['a null user', () => Promise.resolve(null)],
    ['a user with a token', () => Promise.resolve({ access_token: 'a' })],
  ])('Records no answer-without-credential for %s', async (_name, signinSilent) => {
    recordRenewalAnswer(true);
    const auth = authWith({ signinSilent: vi.fn(signinSilent) } as unknown as Partial<AuthContextProps>);
    renderHook(() => useSessionExpiry(auth));

    await renewer.current?.();

    expect(renewalAnsweredWithoutCredential()).toBe(false);
  });
});

// #2536 guard constant. Must clear the old 1000 ms `asyncUtilTimeout` default
// by a clear margin, matching the precedent set for #2520/#2419 in
// apps/management-web/src/features/overlays/OverlayEditorDialogResolvePreview.test.tsx.
const SLOW_REJECTION_MS = 1500;

describe('A refused screen is never redirected (spec 051 US2)', () => {
  beforeEach(() => {
    window.localStorage.clear();
    window.sessionStorage.clear();
    vi.spyOn(console, 'info').mockImplementation(() => undefined);
  });

  afterEach(() => vi.restoreAllMocks());

  /**
   * **The mechanism behind FR-007, asserted directly.** Redirecting a refused
   * screen is what puts the provider's login form on a factory wall. The verdict
   * has to be known before that call, and this fails if the call happens anyway.
   */
  it('Reaches the refused verdict without calling signinRedirect', async () => {
    window.localStorage.setItem(WAS_AUTHENTICATED_STORAGE_KEY, 'true');
    const auth = authWith({
      signinSilent: vi.fn(() =>
        Promise.reject(new ErrorResponse({ error: 'invalid_grant', error_description: 'User disabled' })),
      ),
    } as Partial<AuthContextProps>);

    const { result } = renderHook(() => useSessionExpiry(auth));

    await waitFor(() => expect(result.current.identityFailure).toBe('refused'));
    expect(auth.signinRedirect).not.toHaveBeenCalled();
  });

  /**
   * The other side of it: an absent provider must not be mistaken for a refusal,
   * and must start the retry loop rather than asking for a person.
   */
  it('Reaches the recoverable verdict for an absent provider, and starts trying', async () => {
    window.localStorage.setItem(WAS_AUTHENTICATED_STORAGE_KEY, 'true');
    const auth = authWith({
      signinSilent: vi.fn(() => Promise.reject(new TypeError('Failed to fetch'))),
    } as Partial<AuthContextProps>);

    const { result } = renderHook(() => useSessionExpiry(auth));

    await waitFor(() => expect(result.current.identityFailure).toBe('recoverable'));
    expect(auth.signinRedirect).not.toHaveBeenCalled();
    await waitFor(() => expect(result.current.attempt).toBeGreaterThanOrEqual(1));
  });

  /**
   * #2536 guard. The test above already covers the recoverable verdict for an
   * absent provider whose `signinSilent` rejects promptly; this guards the
   * same verdict under real latency. `SLOW_REJECTION_MS` (1.5 s) clears
   * Testing Library's OLD 1000 ms `asyncUtilTimeout` default by a clear
   * margin, so a future reduction of that value (kiosk-web's
   * `src/test/setup.ts`) below roughly this mark fails the build here instead
   * of on someone else's unrelated pull request. The bound itself is not
   * asserted directly — `configure(...)`'s value is this guard's input, and
   * asserting it back would only prove the input was read, not that it does
   * anything (MEMORY: an assertion must not check its own input).
   *
   * The delay is a real `setTimeout` inside the `signinSilent` stub, injecting
   * latency — not a fixed-count settle before an assertion and not inside a
   * loop, so it falls outside ADR-0150 §2's selectors (a separate, related
   * rule; not conflated with this one).
   */
  it('Still reaches the recoverable verdict when the provider fails too slowly for the old deadline (#2536)', async () => {
    window.localStorage.setItem(WAS_AUTHENTICATED_STORAGE_KEY, 'true');
    const auth = authWith({
      signinSilent: vi.fn(
        () =>
          new Promise((_resolve, reject) => {
            setTimeout(() => reject(new TypeError('Failed to fetch')), SLOW_REJECTION_MS);
          }),
      ),
    } as Partial<AuthContextProps>);

    const { result } = renderHook(() => useSessionExpiry(auth));

    await waitFor(() => expect(result.current.identityFailure).toBe('recoverable'));
  });

  /**
   * **The wall coming back, with nothing touched** (US1). The provider starts
   * refusing, then recovers; the verdict must clear without any manual call.
   */
  it('Clears the failure by itself once the provider answers again', async () => {
    window.localStorage.setItem(WAS_AUTHENTICATED_STORAGE_KEY, 'true');
    let healthy = false;
    const auth = authWith({
      signinSilent: vi.fn(() =>
        healthy ? Promise.resolve({ access_token: 'a' }) : Promise.reject(new TypeError('Failed to fetch')),
      ),
    } as unknown as Partial<AuthContextProps>);

    const { result } = renderHook(() => useSessionExpiry(auth));
    await waitFor(() => expect(result.current.identityFailure).toBe('recoverable'));

    healthy = true;

    // **Nothing is touched.** No button is pressed and `retryNow` is not called
    // — the loop has to arrive on its own, which is the entire claim. An earlier
    // version of this test called `retryNow` to shorten the wait, and would have
    // passed against a screen that only ever recovers when somebody presses
    // something. That screen is the defect.
    await waitFor(() => expect(result.current.identityFailure).toBeUndefined());
    expect(auth.signinRedirect).not.toHaveBeenCalled();
  });

  /**
   * The manual control still works, and resetting the schedule is all it does —
   * there is no second loop to start (FR-013).
   */
  it('Lets a person shorten the wait without starting a second loop', async () => {
    window.localStorage.setItem(WAS_AUTHENTICATED_STORAGE_KEY, 'true');
    let healthy = false;
    const silent = vi.fn(() =>
      healthy ? Promise.resolve({ access_token: 'a' }) : Promise.reject(new TypeError('Failed to fetch')),
    );
    const auth = authWith({ signinSilent: silent } as unknown as Partial<AuthContextProps>);

    const { result } = renderHook(() => useSessionExpiry(auth));
    await waitFor(() => expect(result.current.identityFailure).toBe('recoverable'));

    healthy = true;
    const before = silent.mock.calls.length;
    act(() => result.current.retryNow());

    await waitFor(() => expect(result.current.identityFailure).toBeUndefined());
    // One replacement attempt, not a second loop running alongside the first.
    expect(silent.mock.calls.length).toBeLessThanOrEqual(before + 2);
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

describe("A ladder attempt's rejection is classified like any other answer", () => {
  const SESSION_ENDED = new ErrorResponse({ error: 'invalid_grant', error_description: 'Token is not active' });
  const DISABLED = new ErrorResponse({ error: 'invalid_grant', error_description: 'User disabled' });
  const LADDER_TEST_TIMEOUT = 20_000;

  beforeEach(() => {
    window.localStorage.clear();
    window.sessionStorage.clear();
    vi.spyOn(console, 'info').mockImplementation(() => undefined);
    // The first wait is 2 s with the jitter at its midpoint.
    vi.spyOn(Math, 'random').mockReturnValue(0.5);
  });

  afterEach(() => vi.restoreAllMocks());

  /** Fails like an absent provider until the test switches it to the rejection under test. */
  const ladderRejecting = async (scope: string, rejection: ErrorResponse) => {
    window.localStorage.setItem(WAS_AUTHENTICATED_STORAGE_KEY, 'true');
    let reject: Error = new TypeError('Failed to fetch');
    const auth = authWith({
      settings: { scope, silentRequestTimeoutInSeconds: 10 },
      signinSilent: vi.fn(() => Promise.reject(reject)),
    } as unknown as Partial<AuthContextProps>);

    const { result } = renderHook(() => useSessionExpiry(auth));
    await waitFor(() => expect(result.current.identityFailure).toBe('recoverable'));

    reject = rejection;
    // Either outcome ends the wait, so a failure below is an assertion and not a timeout.
    await waitFor(() =>
      expect(vi.mocked(auth.signinRedirect).mock.calls.length > 0 || result.current.identityFailure === 'refused').toBe(
        true,
      ),
    );
    return { auth, result };
  };

  it(
    'A ladder attempt rejected because the session ended asks a session-bound screen to sign in instead of shutting it out',
    async () => {
      const { auth, result } = await ladderRejecting('openid', SESSION_ENDED);

      expect(auth.signinRedirect).toHaveBeenCalledTimes(1);
      expect(auth.signinRedirect).toHaveBeenCalledWith({ state: { returnTo: window.location.pathname } });
      expect(result.current.identityFailure).toBeUndefined();
    },
    LADDER_TEST_TIMEOUT,
  );

  it.each([
    { answer: 'a wall whose grant ended', scope: 'openid offline_access', rejection: SESSION_ENDED },
    { answer: 'a disabled account', scope: 'openid', rejection: DISABLED },
  ])(
    'A ladder attempt rejected for $answer still shuts the screen out',
    async ({ scope, rejection }) => {
      const { auth, result } = await ladderRejecting(scope, rejection);

      expect(result.current.identityFailure).toBe('refused');
      expect(auth.signinRedirect).not.toHaveBeenCalled();
    },
    LADDER_TEST_TIMEOUT,
  );

  // Hand-built rejecting double: only a rejecting signinSilent reaches the ladder's catch.
  it(
    'A ladder attempt rejected because the provider is away advances the attempt and sends nobody to sign in',
    async () => {
      window.localStorage.setItem(WAS_AUTHENTICATED_STORAGE_KEY, 'true');
      const auth = authWith({
        settings: { scope: 'openid', silentRequestTimeoutInSeconds: 10 },
        signinSilent: vi.fn(() => Promise.reject(new TypeError('Failed to fetch'))),
      } as unknown as Partial<AuthContextProps>);

      const { result } = renderHook(() => useSessionExpiry(auth));
      await waitFor(() => expect(result.current.attempt).toBe(1));
      await waitFor(() => expect(result.current.attempt).toBe(2));

      expect(result.current.identityFailure).toBe('recoverable');
      expect(auth.signinRedirect).not.toHaveBeenCalled();
    },
    LADDER_TEST_TIMEOUT,
  );
});

describe('Try now while an attempt is out', () => {
  const LADDER_TEST_TIMEOUT = 20_000;

  beforeEach(() => {
    window.localStorage.clear();
    window.sessionStorage.clear();
    vi.spyOn(console, 'info').mockImplementation(() => undefined);
    vi.spyOn(Math, 'random').mockReturnValue(0.5);
  });

  afterEach(() => vi.restoreAllMocks());

  it.each([
    { outcome: 'resolves null', settle: (held: Held[]) => held[0]?.resolve(null) },
    {
      outcome: 'rejects for an absent provider',
      settle: (held: Held[]) => held[0]?.reject(new TypeError('Failed to fetch')),
    },
  ])(
    'Try now while an attempt is out advances the attempt once when that attempt $outcome',
    async ({ settle }) => {
      window.localStorage.setItem(WAS_AUTHENTICATED_STORAGE_KEY, 'true');
      const held: Held[] = [];
      const signinSilent = vi
        .fn()
        .mockImplementationOnce(() => Promise.reject(new TypeError('Failed to fetch')))
        .mockImplementation(() => {
          const attemptHeld = {} as Held;
          const promise = new Promise((resolve, reject) => {
            attemptHeld.resolve = resolve;
            attemptHeld.reject = reject;
          });
          held.push(attemptHeld);
          return promise;
        });
      const auth = authWith({
        settings: { scope: 'openid', silentRequestTimeoutInSeconds: 10 },
        signinSilent,
      } as unknown as Partial<AuthContextProps>);

      const { result } = renderHook(() => useSessionExpiry(auth));
      await waitFor(() => expect(result.current.attempt).toBe(1));
      await waitFor(() => expect(signinSilent).toHaveBeenCalledTimes(2));

      act(() => result.current.retryNow());
      // Queued after the ladder's own 0 ms timer, so it runs after it: the new attempt has started.
      await act(async () => {
        await new Promise<void>((resolve) => window.setTimeout(resolve, 0));
      });
      expect(signinSilent).toHaveBeenCalledTimes(2);

      await act(async () => {
        settle(held);
        await Promise.resolve();
      });
      await waitFor(() => expect(result.current.attempt).not.toBe(0));

      expect(result.current.attempt).toBe(1);
      expect(signinSilent, 'the replacement joined the request in the air').toHaveBeenCalledTimes(2);
    },
    LADDER_TEST_TIMEOUT,
  );

  it(
    'Try now while an attempt is out asks again, and advances once, when that attempt was answered before the replacement ran',
    async () => {
      window.localStorage.setItem(WAS_AUTHENTICATED_STORAGE_KEY, 'true');
      const held: Held[] = [];
      const signinSilent = vi
        .fn()
        .mockImplementationOnce(() => Promise.reject(new TypeError('Failed to fetch')))
        .mockImplementation(() => {
          const attemptHeld = {} as Held;
          const promise = new Promise((resolve, reject) => {
            attemptHeld.resolve = resolve;
            attemptHeld.reject = reject;
          });
          held.push(attemptHeld);
          return promise;
        });
      const auth = authWith({
        settings: { scope: 'openid', silentRequestTimeoutInSeconds: 10 },
        signinSilent,
      } as unknown as Partial<AuthContextProps>);

      const { result } = renderHook(() => useSessionExpiry(auth));
      await waitFor(() => expect(result.current.attempt).toBe(1));
      await waitFor(() => expect(signinSilent).toHaveBeenCalledTimes(2));

      // No await between the two: the answer lands after the replacement is scheduled and before its timer fires.
      act(() => result.current.retryNow());
      held[0]?.resolve(null);
      await act(async () => {
        await new Promise<void>((resolve) => window.setTimeout(resolve, 0));
      });
      expect(signinSilent).toHaveBeenCalledTimes(3);
      expect(result.current.attempt, 'the replaced attempt did not act on its answer').toBe(0);

      await act(async () => {
        held[1]?.resolve(null);
        await Promise.resolve();
      });
      await waitFor(() => expect(result.current.attempt).toBe(1));

      expect(signinSilent).toHaveBeenCalledTimes(3);
    },
    LADDER_TEST_TIMEOUT,
  );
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

  it('shows the sign-in screen when the redirect itself rejects, and does not wait on a redirect that never happened', async () => {
    const auth = authWith({
      error: timeout(),
      signinRedirect: vi.fn(() => Promise.reject(new Error('discovery timed out'))),
    } as unknown as Partial<AuthContextProps>);

    const { result } = renderHook(() => useSessionExpiry(auth));

    await waitFor(() => expect(result.current.sessionExpired).toBe(true));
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
