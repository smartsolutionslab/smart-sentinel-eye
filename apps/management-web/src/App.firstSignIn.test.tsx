import { beforeEach, describe, it, expect, vi } from 'vitest';
import { fireEvent, render, screen } from '@testing-library/react';
import { Provider } from 'react-redux';
import { type ReactNode } from 'react';

const authState = vi.hoisted(() => ({ error: undefined as Error | undefined }));
const signinRedirect = vi.hoisted(() => vi.fn(() => Promise.resolve()));

vi.mock('react-oidc-context', () => ({
  AuthProvider: ({ children }: { children: ReactNode }) => <>{children}</>,
  useAuth: () => ({
    isLoading: false,
    isAuthenticated: false,
    error: authState.error,
    user: undefined,
    events: {
      addUserLoaded: vi.fn(),
      removeUserLoaded: vi.fn(),
      addAccessTokenExpired: vi.fn(),
      removeAccessTokenExpired: vi.fn(),
    },
    settings: { silentRequestTimeoutInSeconds: 10 },
    signinRedirect,
  }),
}));

const { App } = await import('./App');
const { store } = await import('./app/store');

describe('The first sign-in', () => {
  beforeEach(() => {
    authState.error = undefined;
    signinRedirect.mockClear();
    window.history.pushState({}, '', '/overlays/line-1/edit');
  });

  const press = (name: string) => {
    render(
      <Provider store={store}>
        <App />
      </Provider>,
    );
    fireEvent.click(screen.getByRole('button', { name }));
  };

  it('Returns to the address the console was opened at', () => {
    press('Sign in');

    expect(signinRedirect).toHaveBeenCalledWith({ state: { returnTo: '/overlays/line-1/edit' } });
  });

  it('Still returns there when it has to be tried again', () => {
    authState.error = new Error('Keycloak is unreachable');

    press('Try again');

    expect(signinRedirect).toHaveBeenCalledWith({ state: { returnTo: '/overlays/line-1/edit' } });
  });
});
