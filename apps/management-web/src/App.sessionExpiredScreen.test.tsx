import { beforeEach, describe, it, expect, vi } from 'vitest';
import { render, screen, act } from '@testing-library/react';
import { Provider } from 'react-redux';
import { type ReactNode } from 'react';

const authState = vi.hoisted(() => ({
  error: undefined as (Error & { source?: string }) | undefined,
}));

const sessionCallbacks = vi.hoisted(() => ({
  expired: undefined as (() => void) | undefined,
}));

vi.mock('@smart-sentinel-eye/shared/api/gateway', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/gateway')>();
  return {
    ...actual,
    setOnSessionExpired: (handler: () => void) => {
      sessionCallbacks.expired = handler;
    },
  };
});

vi.mock('react-oidc-context', () => ({
  AuthProvider: ({ children }: { children: ReactNode }) => <>{children}</>,
  useAuth: () => ({
    isLoading: false,
    isAuthenticated: true,
    error: authState.error,
    user: { access_token: 'token', profile: { sub: 'operator' } },
    events: {
      addUserLoaded: vi.fn(),
      removeUserLoaded: vi.fn(),
      addAccessTokenExpired: vi.fn(),
      removeAccessTokenExpired: vi.fn(),
    },
    settings: { silentRequestTimeoutInSeconds: 10 },
    signinRedirect: vi.fn(() => Promise.resolve()),
    signinSilent: vi.fn(() => Promise.resolve({ access_token: 'renewed' })),
  }),
}));

const { App } = await import('./App');
const { store } = await import('./app/store');

const renderExpired = async () => {
  render(
    <Provider store={store}>
      <App />
    </Provider>,
  );
  await act(async () => sessionCallbacks.expired?.());
};

describe('Session expired screen', () => {
  beforeEach(() => {
    window.history.pushState({}, '', '/');
    authState.error = undefined;
    sessionCallbacks.expired = undefined;
  });

  it('Moves focus to its heading when it replaces the console', async () => {
    await renderExpired();

    const heading = await screen.findByRole('heading', { name: /session expired/i });
    expect(document.activeElement).toBe(heading);
  });

  it('Shows why a failed Sign in did nothing', async () => {
    authState.error = Object.assign(new Error('Keycloak is unreachable'), { source: 'signinRedirect' });

    await renderExpired();

    const alert = await screen.findByRole('alert');
    expect(alert.textContent).toContain('Keycloak is unreachable');
  });

  it('Shows no error when the recorded error is not from signing in', async () => {
    authState.error = Object.assign(new Error('renewal refused'), { source: 'renewSilent' });

    await renderExpired();

    expect(screen.queryByRole('alert')).toBeNull();
  });
});
