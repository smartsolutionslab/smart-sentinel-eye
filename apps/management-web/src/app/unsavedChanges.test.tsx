import { act, cleanup, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { useState } from 'react';
import { Provider } from 'react-redux';
import { createMemoryRouter, RouterProvider } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { jsonResponse } from '@smart-sentinel-eye/shared/test/responses';
import { createApiStore } from '@smart-sentinel-eye/shared/store';

vi.stubEnv('VITE_API_GATEWAY_URL', 'http://gateway.test');

const signoutRedirect = vi.hoisted(() => vi.fn(() => Promise.resolve()));

vi.mock('react-oidc-context', () => ({ useAuth: () => ({ signoutRedirect }) }));
vi.mock('./navigation/useVisibleEntries', () => ({
  useVisibleEntries: () => [
    { path: '/overlays', label: 'Overlays' },
    { path: '/layouts', label: 'Layouts' },
  ],
}));
vi.mock('@smart-sentinel-eye/shared/api/cameras.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/cameras.api')>();
  const data = {
    items: [{ cameraIdentifier: '11111111-1111-1111-1111-111111111111', name: 'Furnace', rtspUrl: 'rtsp://x' }],
    count: 1,
    complete: true,
  };
  return {
    ...actual,
    useListAllCameraChoicesQuery: () => ({ data, isLoading: false, isFetching: false, isError: false }),
  };
});
vi.mock('@smart-sentinel-eye/shared/api/streams.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/streams.api')>();
  return { ...actual, useGetStreamQuery: () => ({ data: undefined, isLoading: false, error: undefined }) };
});
vi.mock('@smart-sentinel-eye/shared/api/systemVariables.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/systemVariables.api')>();
  return {
    ...actual,
    useResolveOverlayTextQuery: () => ({ currentData: undefined, isFetching: false, isError: false }),
  };
});

const { overlaysApi } = await import('@smart-sentinel-eye/shared/api/overlays.api');
const { layoutsApi } = await import('@smart-sentinel-eye/shared/api/layouts.api');
const { OverlayCreatePage } = await import('../features/overlays/OverlayCreatePage');
const { OverlayEditPage } = await import('../features/overlays/OverlayEditPage');
const { LayoutEditorDialog } = await import('../features/layouts/LayoutEditorDialog');
const { ShellLayout } = await import('./ShellLayout');

const OVERLAY = 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa';
const CHAIN = {
  overlayIdentifier: OVERLAY,
  version: 3,
  name: 'Banner',
  createdAt: '2026-05-27T10:00:00Z',
  createdBy: '22222222-2222-2222-2222-222222222222',
  revisions: [
    {
      revisionIdentifier: 'rev-1',
      revisionNumber: 1,
      state: 'Draft',
      elements: [
        {
          kind: 'Text',
          color: '#9F9F9FD9',
          text: 'Line A',
          normalizedX: 0.1,
          normalizedY: 0.1,
          normalizedWidth: 0.3,
          normalizedHeight: 0.08,
          fontSizePx: 32,
        },
      ],
      createdAt: '2026-05-27T10:00:00Z',
      createdBy: '22222222-2222-2222-2222-222222222222',
      publishedAt: null,
      archivedAt: null,
    },
  ],
};

function LayoutsHost() {
  const [open, setOpen] = useState(true);
  return (
    <>
      <p>Layout list</p>
      <LayoutEditorDialog open={open} onOpenChange={setOpen} />
    </>
  );
}

function renderConsole(initial: string) {
  const router = createMemoryRouter(
    [
      {
        path: '/',
        element: <ShellLayout />,
        children: [
          { path: 'overlays', element: <p>Overlay list</p> },
          { path: 'overlays/new', element: <OverlayCreatePage /> },
          { path: 'overlays/:overlayIdentifier/revisions/:revisionNumber/edit', element: <OverlayEditPage /> },
          { path: 'layouts', element: <LayoutsHost /> },
        ],
      },
    ],
    { initialEntries: ['/overlays', initial], initialIndex: 1 },
  );
  const view = render(
    <Provider store={createApiStore([overlaysApi, layoutsApi])}>
      <RouterProvider router={router} />
    </Provider>,
  );
  return { router, view, user: userEvent.setup() };
}

/** What the browser does on reload or close: a cancelled event is what raises its prompt. */
function reloadIsHeld() {
  const event = new window.Event('beforeunload', { cancelable: true });
  window.dispatchEvent(event);
  return event.defaultPrevented;
}

const prompt = () => screen.queryByRole('alertdialog', { name: 'Discard unsaved changes?' });

async function editDraftText(user: ReturnType<typeof userEvent.setup>) {
  const text = await screen.findByTestId('overlay-editor-text');
  await waitFor(() => expect(text).toHaveValue('Line A'));
  await user.type(text, '!');
  return text;
}

const EDIT_URL = `/overlays/${OVERLAY}/revisions/1/edit`;

describe('Unsaved edits are not dropped without a prompt', () => {
  beforeEach(() => {
    signoutRedirect.mockClear();
    vi.stubGlobal(
      'fetch',
      vi.fn((request: Request) => {
        if (request.url.includes('/overlay-composition/') || request.url.includes('/overlays')) {
          if (request.method === 'GET' && request.url.includes(OVERLAY)) return Promise.resolve(jsonResponse(CHAIN));
          if (request.method === 'GET') return Promise.resolve(jsonResponse({ chains: [], published: [] }));
          return Promise.resolve(jsonResponse(4));
        }
        if (request.method === 'GET') return Promise.resolve(jsonResponse({ chains: [], published: [] }));
        return Promise.resolve(jsonResponse('33333333-3333-3333-3333-333333333333'));
      }),
    );
  });

  afterEach(() => {
    cleanup();
    vi.unstubAllGlobals();
  });

  it('Asks before a navigation link leaves a changed new overlay, and keeps the changes on Keep editing', async () => {
    const { router, user } = renderConsole('/overlays/new');
    await user.type(screen.getByLabelText('Name'), 'Dock');

    await user.click(screen.getByRole('link', { name: 'Overlays' }));

    expect(prompt()).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/overlays/new');

    await user.click(within(prompt()!).getByRole('button', { name: 'Keep editing' }));

    expect(prompt()).not.toBeInTheDocument();
    expect(screen.getByLabelText('Name')).toHaveValue('Dock');
  });

  it('Leaves once the operator chooses to discard', async () => {
    const { router, user } = renderConsole('/overlays/new');
    await user.type(screen.getByLabelText('Name'), 'Dock');
    await user.click(screen.getByRole('link', { name: 'Overlays' }));

    await user.click(within(prompt()!).getByRole('button', { name: 'Discard changes' }));

    await waitFor(() => expect(router.state.location.pathname).toBe('/overlays'));
    expect(prompt()).not.toBeInTheDocument();
  });

  it('Asks before Back leaves a changed overlay draft', async () => {
    const { router, user } = renderConsole(EDIT_URL);
    await editDraftText(user);

    await act(() => router.navigate(-1));

    expect(prompt()).toBeInTheDocument();
    expect(router.state.location.pathname).toBe(EDIT_URL);
  });

  it('Holds a reload only while there are changes', async () => {
    const { user } = renderConsole('/overlays/new');
    expect(reloadIsHeld()).toBe(false);

    await user.type(screen.getByLabelText('Name'), 'Dock');

    expect(reloadIsHeld()).toBe(true);
  });

  it('Does not ask when an opened draft was not changed', async () => {
    const { router, user } = renderConsole(EDIT_URL);
    await waitFor(() => expect(screen.getByTestId('overlay-editor-text')).toHaveValue('Line A'));
    expect(reloadIsHeld()).toBe(false);

    await user.click(screen.getByRole('link', { name: 'Overlays' }));

    await waitFor(() => expect(router.state.location.pathname).toBe('/overlays'));
    expect(prompt()).not.toBeInTheDocument();
  });

  it('Does not ask when a change was changed back', async () => {
    const { router, user } = renderConsole(EDIT_URL);
    const text = await editDraftText(user);
    await user.type(text, '{Backspace}');

    expect(reloadIsHeld()).toBe(false);
    await user.click(screen.getByRole('link', { name: 'Overlays' }));

    await waitFor(() => expect(router.state.location.pathname).toBe('/overlays'));
  });

  it('Does not ask when a new overlay is saved', async () => {
    const { router, user } = renderConsole('/overlays/new');
    await user.type(screen.getByLabelText('Name'), 'Dock');
    await user.type(screen.getByTestId('overlay-editor-text'), 'Hello');

    await user.click(screen.getByRole('button', { name: 'Save as draft' }));

    await waitFor(() => expect(router.state.location.pathname).toBe('/overlays'));
    expect(prompt()).not.toBeInTheDocument();
  });

  it('Does not ask when a changed draft is saved', async () => {
    const { router, user } = renderConsole(EDIT_URL);
    await editDraftText(user);
    const save = screen.getByRole('button', { name: 'Save draft' });
    await waitFor(() => expect(save).toHaveAttribute('aria-disabled', 'false'));

    await user.click(save);

    await waitFor(() => expect(router.state.location.pathname).toBe('/overlays'));
    expect(prompt()).not.toBeInTheDocument();
  });

  it('Asks before signing out of a changed overlay, and signs out only on discard', async () => {
    const { user } = renderConsole('/overlays/new');
    await user.type(screen.getByLabelText('Name'), 'Dock');

    await user.click(screen.getByRole('button', { name: 'Sign out' }));
    expect(signoutRedirect).not.toHaveBeenCalled();
    await user.click(within(prompt()!).getByRole('button', { name: 'Keep editing' }));
    expect(signoutRedirect).not.toHaveBeenCalled();

    await user.click(screen.getByRole('button', { name: 'Sign out' }));
    await user.click(within(prompt()!).getByRole('button', { name: 'Discard changes' }));

    expect(signoutRedirect).toHaveBeenCalledOnce();
    // The redirect to the identity provider must not raise the browser's own prompt on top of the answer just given.
    expect(reloadIsHeld()).toBe(false);
  });

  it('Lets the browser leave once the console has been taken down, as an expired session does', async () => {
    const { user, view } = renderConsole('/overlays/new');
    await user.type(screen.getByLabelText('Name'), 'Dock');

    view.rerender(<p>Session expired</p>);

    expect(reloadIsHeld()).toBe(false);
  });

  it('Asks before Back and holds a reload while the layout editor has changes', async () => {
    const { router, user } = renderConsole('/layouts');
    await user.type(screen.getByLabelText('Name'), 'North wall');

    expect(reloadIsHeld()).toBe(true);
    await act(() => router.navigate(-1));

    expect(prompt()).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/layouts');
    await user.click(within(prompt()!).getByRole('button', { name: 'Keep editing' }));
    expect(screen.getByLabelText('Name')).toHaveValue('North wall');
  });

  it('Does not ask when the layout editor was only opened', async () => {
    const { router } = renderConsole('/layouts');
    expect(reloadIsHeld()).toBe(false);

    await act(() => router.navigate(-1));

    expect(router.state.location.pathname).toBe('/overlays');
    expect(prompt()).not.toBeInTheDocument();
  });

  it('Does not ask after a layout was saved', async () => {
    const { router, user } = renderConsole('/layouts');
    await user.type(screen.getByLabelText('Name'), 'North wall');
    await user.selectOptions(screen.getByLabelText('Camera'), '11111111-1111-1111-1111-111111111111');
    await user.click(screen.getByRole('button', { name: 'Save as draft' }));
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());

    expect(reloadIsHeld()).toBe(false);
    await act(() => router.navigate(-1));

    expect(router.state.location.pathname).toBe('/overlays');
  });
});
