import { session } from '../test/consoleSession';
import { allScopesExcept } from '../test/scopes';
import { act, render, screen } from '@testing-library/react';
import { Provider } from 'react-redux';
import { RouterProvider } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { store } from './store';

// The pages are covered by their own suites; here it only matters whether the route opens them.
vi.mock('../features/overlays/OverlayCreatePage', () => ({ OverlayCreatePage: () => <h1>New overlay form</h1> }));
vi.mock('../features/overlays/OverlayEditPage', () => ({ OverlayEditPage: () => <h1>Edit overlay form</h1> }));
vi.mock('./navigation/NavigationProvider', () => ({
  useNavigation: () => ({ status: 'ready', failedRemotes: new Set() }),
}));
vi.mock('./navigation/useVisibleEntries', () => ({
  useVisibleEntries: () => [{ path: '/overlays', label: 'Overlays', order: 10, requiredScopes: ['sse.overlays.read'] }],
}));

const { createAppRouter } = await import('./router');

const FORMS = [
  ['/overlays/new', 'New overlay form'],
  ['/overlays/11111111-1111-1111-1111-111111111111/revisions/2/edit', 'Edit overlay form'],
] as const;

function renderAt(path: string) {
  window.history.pushState({}, '', path);
  const router = createAppRouter();
  render(
    <Provider store={store}>
      <RouterProvider router={router} />
    </Provider>,
  );
  return router;
}

describe('The overlay editor addresses follow the scopes of the session', () => {
  beforeEach(() => {
    session.scope = allScopesExcept('sse.overlays.write');
  });

  afterEach(() => {
    window.history.pushState({}, '', '/');
  });

  it.each(FORMS)('%s is not available to a session that only reads', (path, form) => {
    renderAt(path);

    expect(screen.getByRole('heading', { name: 'Not available to your account' })).toBeInTheDocument();
    expect(screen.queryByRole('heading', { name: form })).not.toBeInTheDocument();
  });

  it.each(FORMS)('%s opens with the write scope', (path, form) => {
    session.scope = 'sse.overlays.read sse.overlays.write';
    renderAt(path);

    expect(screen.getByRole('heading', { name: form })).toBeInTheDocument();
  });

  it.each(FORMS)('%s keeps an open form when a renewal takes the scope away', (path, form) => {
    session.scope = 'sse.overlays.read sse.overlays.write';
    renderAt(path);

    act(() => {
      session.scope = allScopesExcept('sse.overlays.write');
    });

    expect(screen.getByRole('heading', { name: form })).toBeInTheDocument();
  });

  it('does not carry an open form over to the other address', async () => {
    session.scope = 'sse.overlays.read sse.overlays.write';
    const router = renderAt('/overlays/new');

    act(() => {
      session.scope = allScopesExcept('sse.overlays.write');
    });
    await act(() => router.navigate(FORMS[1][0]));

    expect(screen.getByRole('heading', { name: 'Not available to your account' })).toBeInTheDocument();
  });
});
