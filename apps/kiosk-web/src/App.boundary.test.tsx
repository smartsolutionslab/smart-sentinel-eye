import { describe, it, expect, vi, beforeEach, afterEach, type MockInstance } from 'vitest';
import { render, screen } from '@testing-library/react';
import { Provider } from 'react-redux';
import type { ReactNode } from 'react';

const noopUnsubscribe = () => undefined;

vi.mock('react-oidc-context', () => ({
  AuthProvider: ({ children }: { children: ReactNode }) => <>{children}</>,
  useAuth: () => ({
    isAuthenticated: true,
    isLoading: false,
    error: undefined,
    user: { access_token: 'a-grant' },
    activeNavigator: undefined,
    settings: { scope: 'openid', silentRequestTimeoutInSeconds: 10 },
    signinRedirect: vi.fn(() => Promise.resolve()),
    signinSilent: vi.fn(() => Promise.resolve(null)),
    events: {
      addSilentRenewError: vi.fn(() => noopUnsubscribe),
      addUserLoaded: vi.fn(() => noopUnsubscribe),
      addAccessTokenExpired: vi.fn(() => noopUnsubscribe),
    },
  }),
}));

// The router itself failing to render is outside the route tree, so only the
// App-level boundary can catch it.
vi.mock('react-router-dom', async (importOriginal) => ({
  ...(await importOriginal<typeof import('react-router-dom')>()),
  RouterProvider: () => {
    throw new Error('router exploded');
  },
}));

const { App } = await import('./App');
const { store } = await import('./app/store');

describe('Kiosk app-level crash boundary', () => {
  let infoSpy: MockInstance<typeof console.info>;

  beforeEach(() => {
    window.sessionStorage.clear();
    window.history.replaceState({}, '', '/layouts/0192f3a4-7b6c-7d8e-9f01-23456789abcd');
    vi.spyOn(console, 'error').mockImplementation(() => undefined);
    infoSpy = vi.spyOn(console, 'info').mockImplementation(() => undefined);
  });

  afterEach(() => {
    vi.restoreAllMocks();
    window.history.replaceState({}, '', '/');
  });

  it('A render error caught by the app boundary logs the current path with the message', async () => {
    render(
      <Provider store={store}>
        <App />
      </Provider>,
    );
    await screen.findByRole('heading', { name: /recovering/i });

    const events = infoSpy.mock.calls
      .filter(([tag]) => tag === '[resilience]')
      .map(([, event]) => event as { subsystem?: string; transition?: string; message?: string; path?: string })
      .filter((event) => event.subsystem === 'crash' && event.transition === 'render-error');
    expect(events).toHaveLength(1);
    expect(events[0]).toEqual(
      expect.objectContaining({
        message: 'router exploded',
        path: '/layouts/0192f3a4-7b6c-7d8e-9f01-23456789abcd',
      }),
    );
  });
});
