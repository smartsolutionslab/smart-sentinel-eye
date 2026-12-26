import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import type { ReactNode } from 'react';
import { Provider } from 'react-redux';
import { beforeEach, describe, expect, it, vi } from 'vitest';

const signoutRedirect = vi.hoisted(() => vi.fn(() => Promise.resolve()));

const authState = vi.hoisted(() => ({
  isLoading: false,
  activeNavigator: undefined as string | undefined,
  error: undefined as (Error & { source: string }) | undefined,
}));

vi.mock('react-oidc-context', () => ({
  AuthProvider: ({ children }: { children: ReactNode }) => <>{children}</>,
  useAuth: () => ({
    ...authState,
    isAuthenticated: false,
    user: undefined,
    events: {
      addUserLoaded: vi.fn(),
      removeUserLoaded: vi.fn(),
      addAccessTokenExpired: vi.fn(),
      removeAccessTokenExpired: vi.fn(),
    },
    settings: { silentRequestTimeoutInSeconds: 10 },
    signinRedirect: vi.fn(),
    signinSilent: vi.fn(),
    signoutRedirect,
  }),
}));

const { App } = await import('./App');
const { store } = await import('./app/store');

const renderApp = () =>
  render(
    <Provider store={store}>
      <App />
    </Provider>,
  );

describe('Signing out of the console', () => {
  beforeEach(() => {
    authState.isLoading = false;
    authState.activeNavigator = undefined;
    authState.error = undefined;
    signoutRedirect.mockClear();
  });

  it('Says it is signing out while the browser leaves for the identity provider', () => {
    authState.isLoading = true;
    authState.activeNavigator = 'signoutRedirect';

    renderApp();

    expect(screen.getByText('Signing out…')).toBeInTheDocument();
    expect(screen.queryByText('Signing in…')).toBeNull();
  });

  it('Says the session may still be open when the identity provider could not be reached, and offers another try', async () => {
    authState.error = Object.assign(new Error('Failed to fetch'), { source: 'signoutRedirect' });

    renderApp();

    expect(screen.getByRole('heading', { name: 'Sign-out not finished' })).toBeInTheDocument();
    expect(screen.queryByText('Sign-in failed')).toBeNull();

    await userEvent.setup().click(screen.getByRole('button', { name: 'Try again' }));

    expect(signoutRedirect).toHaveBeenCalledOnce();
  });
});
