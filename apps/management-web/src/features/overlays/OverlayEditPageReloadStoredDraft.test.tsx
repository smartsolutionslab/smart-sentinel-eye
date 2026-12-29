import { act, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { Provider } from 'react-redux';
import { createMemoryRouter, RouterProvider } from 'react-router-dom';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { jsonResponse } from '@smart-sentinel-eye/shared/test/responses';
import { createApiStore } from '@smart-sentinel-eye/shared/store';

// The gateway origin is read when the module loads, and Node's `Request` rejects a relative URL.
vi.stubEnv('VITE_API_GATEWAY_URL', 'http://gateway.test');

vi.mock('@smart-sentinel-eye/shared/api/cameras.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/cameras.api')>();
  const data = { items: [], count: 0, complete: true };
  return {
    ...actual,
    useListAllCameraChoicesQuery: () => ({
      data,
      currentData: data,
      isLoading: false,
      isFetching: false,
      isError: false,
    }),
  };
});

const MINE = 'Mine';
const ORIGINAL = 'Original';
const THEIRS = 'Theirs';
const OVERLAY = 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa';

const { overlaysApi } = await import('@smart-sentinel-eye/shared/api/overlays.api');
const { OverlayEditPage } = await import('./OverlayEditPage');

const label = (text: string) => ({
  kind: 'Text',
  color: '#9F9F9FD9',
  text,
  normalizedX: 0.1,
  normalizedY: 0.1,
  normalizedWidth: 0.3,
  normalizedHeight: 0.08,
  fontSizePx: 32,
});

/** Answers like the real endpoint: a PATCH under any version but the stored one is refused. */
function overlayServer() {
  const stored = { version: 0, text: ORIGINAL };
  let state = 'Draft';
  const saves: string[] = [];
  const fetchMock = vi.fn(async (request: Request) => {
    if (request.method === 'PATCH') {
      const sent = Number(request.headers.get('if-match')?.replaceAll('"', ''));
      saves.push(`If-Match ${sent}`);
      if (sent !== stored.version) {
        const detail = `Overlay 'Hall 1' has changed since version ${sent} (now ${stored.version}).`;
        return jsonResponse({ title: 'OVERLAY_REVISION_STALE', status: 409, detail }, 409);
      }
      if (state !== 'Draft') {
        const detail = `Revision is in state '${state}'; only Draft revisions can be edited in place.`;
        return jsonResponse({ title: 'OVERLAY_REVISION_NOT_DRAFT', status: 409, detail }, 409);
      }
      const body = (await request.json()) as { elements: Array<{ text: string }> };
      stored.text = body.elements[0]!.text;
      stored.version += 1;
      return jsonResponse(1);
    }
    return jsonResponse({
      overlayIdentifier: OVERLAY,
      version: stored.version,
      name: 'Hall 1',
      createdAt: '2026-05-27T10:00:00Z',
      createdBy: '22222222-2222-2222-2222-222222222222',
      revisions: [
        {
          revisionIdentifier: '00000000-0000-0000-0000-000000000001',
          revisionNumber: 1,
          state,
          elements: [label(stored.text)],
          createdAt: '2026-05-27T10:00:00Z',
          createdBy: '22222222-2222-2222-2222-222222222222',
          publishedAt: null,
          archivedAt: null,
        },
      ],
    });
  });
  vi.stubGlobal('fetch', fetchMock);
  const publishElsewhere = () => {
    state = 'Published';
    stored.version += 1;
  };
  return { stored, saves, publishElsewhere };
}

const labelText = () => screen.getByTestId('overlay-editor-text');
const save = () => screen.getByRole('button', { name: /^save draft$/i });
const reload = () => screen.getByRole('button', { name: /^reload$/i });

async function openEditor() {
  const router = createMemoryRouter(
    [
      { path: '/overlays/:overlayIdentifier/revisions/:revisionNumber/edit', element: <OverlayEditPage /> },
      { path: '/overlays', element: <h1>Overlays list (stub)</h1> },
    ],
    { initialEntries: [`/overlays/${OVERLAY}/revisions/1/edit`] },
  );
  render(
    <Provider store={createApiStore([overlaysApi])}>
      <RouterProvider router={router} />
    </Provider>,
  );
  await waitFor(() => expect(labelText()).toHaveValue(ORIGINAL));
  await waitFor(() => expect(save()).toHaveAttribute('aria-disabled', 'false'));
  return router;
}

async function retype(user: ReturnType<typeof userEvent.setup>, text: string) {
  await user.clear(labelText());
  await user.type(labelText(), text);
}

async function refusedSave(user: ReturnType<typeof userEvent.setup>) {
  await user.click(save());
  await screen.findByText(/has changed since version 0/);
  await waitFor(() => expect(save()).toHaveAttribute('aria-disabled', 'false'));
}

describe("OverlayEditPage - Reload shows the other writer's draft", () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it("Refuses a second Save too, so clicking it again cannot replace the other writer's draft", async () => {
    const user = userEvent.setup();
    const server = overlayServer();
    await openEditor();
    await retype(user, MINE);
    Object.assign(server.stored, { version: 1, text: THEIRS });
    await refusedSave(user);

    await user.click(save());

    await waitFor(() => expect(server.saves).toHaveLength(2));
    expect(server.saves).toEqual(['If-Match 0', 'If-Match 0']);
    expect(server.stored).toEqual({ version: 1, text: THEIRS });
  });

  it("Asks before Reload discards the operator's edits, then shows the stored draft and saves on top of it", async () => {
    const user = userEvent.setup();
    const server = overlayServer();
    await openEditor();
    await retype(user, MINE);
    Object.assign(server.stored, { version: 1, text: THEIRS });
    await refusedSave(user);

    await user.click(reload());
    const question = await screen.findByRole('alertdialog');
    expect(question).toHaveTextContent(/your unsaved changes/i);
    await user.click(within(question).getByRole('button', { name: /^discard and reload$/i }));

    await waitFor(() => expect(labelText()).toHaveValue(THEIRS));
    expect(server.stored).toEqual({ version: 1, text: THEIRS });

    await waitFor(() => expect(save()).toHaveAttribute('aria-disabled', 'false'));
    await retype(user, MINE);
    await user.click(save());
    await waitFor(() => expect(server.stored).toEqual({ version: 2, text: MINE }));
  });

  it("Keeps the operator's edits and the stored draft when the question is cancelled", async () => {
    const user = userEvent.setup();
    const server = overlayServer();
    await openEditor();
    await retype(user, MINE);
    Object.assign(server.stored, { version: 1, text: THEIRS });
    await refusedSave(user);

    await user.click(reload());
    await user.click(await screen.findByRole('button', { name: /^keep editing$/i }));

    await waitFor(() => expect(screen.queryByRole('alertdialog')).toBeNull());
    expect(labelText()).toHaveValue(MINE);
    expect(server.stored).toEqual({ version: 1, text: THEIRS });
    expect(reload()).toHaveFocus();
  });

  it('Shows the stored draft without asking when the operator has changed nothing', async () => {
    const user = userEvent.setup();
    const server = overlayServer();
    await openEditor();
    Object.assign(server.stored, { version: 1, text: THEIRS });
    await refusedSave(user);

    await user.click(reload());

    await waitFor(() => expect(labelText()).toHaveValue(THEIRS));
    expect(screen.queryByRole('alertdialog')).toBeNull();
  });

  it('Keeps the edits and saves them without asking when only the version moved, not the draft', async () => {
    const user = userEvent.setup();
    const server = overlayServer();
    await openEditor();
    await retype(user, MINE);
    server.stored.version = 1;
    await refusedSave(user);

    await user.click(reload());
    expect(screen.queryByRole('alertdialog')).toBeNull();
    await waitFor(() => expect(save()).toHaveAttribute('aria-disabled', 'false'));
    expect(labelText()).toHaveValue(MINE);
    await user.click(save());

    await waitFor(() => expect(server.stored).toEqual({ version: 2, text: MINE }));
  });

  it('Stops offering Save, says why and keeps the edits once the revision was published elsewhere', async () => {
    const user = userEvent.setup();
    const server = overlayServer();
    await openEditor();
    await retype(user, MINE);
    server.publishElsewhere();
    await user.click(save());
    await screen.findByText(/has changed since version 0/);

    await user.click(reload());

    await waitFor(() => expect(save()).toHaveAttribute('aria-disabled', 'true'));
    expect(save()).toHaveAccessibleDescription(
      'This revision has left draft, so these changes can no longer be saved to it.',
    );
    expect(labelText()).toHaveValue(MINE);
    await user.click(save());
    expect(server.saves).toEqual(['If-Match 0']);
  });
});

describe('OverlayEditPage - reopened while the last read is still kept', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('shows the draft as it is stored now, and saves on top of it', async () => {
    const user = userEvent.setup();
    const server = overlayServer();
    const router = await openEditor();
    await act(() => router.navigate('/overlays'));
    Object.assign(server.stored, { version: 1, text: THEIRS });

    await act(() => router.navigate(`/overlays/${OVERLAY}/revisions/1/edit`));

    await waitFor(() => expect(labelText()).toHaveValue(THEIRS));
    await waitFor(() => expect(save()).toHaveAttribute('aria-disabled', 'false'));
    await retype(user, MINE);
    await user.click(save());
    await waitFor(() => expect(server.stored).toEqual({ version: 2, text: MINE }));
    expect(server.saves).toEqual(['If-Match 1']);
  });
});
