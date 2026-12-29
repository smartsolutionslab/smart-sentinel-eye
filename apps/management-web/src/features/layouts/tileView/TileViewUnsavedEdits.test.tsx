import { act, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { Provider } from 'react-redux';
import { afterEach, describe, expect, it, vi } from 'vitest';
import {
  fireWindowFocus,
  installFocusListeners,
  settleRunningQueries,
} from '@smart-sentinel-eye/shared/test/focusRefetch';
import { jsonResponse } from '@smart-sentinel-eye/shared/test/responses';
import { createApiStore } from '@smart-sentinel-eye/shared/store';

// The gateway origin is read when the module loads, and Node's `Request` rejects a relative URL.
vi.stubEnv('VITE_API_GATEWAY_URL', 'http://gateway.test');

vi.mock('@smart-sentinel-eye/shared/api/layouts.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/layouts.api')>();
  const data = { chains: [], published: [] };
  return { ...actual, useListLayoutsQuery: () => ({ data, isLoading: false, isError: false }) };
});

vi.mock('@smart-sentinel-eye/shared/api/systemVariables.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/systemVariables.api')>();
  return {
    ...actual,
    useResolveOverlayTextQuery: ({ text }: { text: string }) => ({
      data: { resolvedText: text, placeholders: [] },
      isLoading: false,
      isError: false,
    }),
  };
});

vi.mock('@smart-sentinel-eye/shared/api/streams.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/streams.api')>();
  return { ...actual, useGetStreamQuery: () => ({ currentData: undefined, data: undefined }) };
});

vi.mock('@smart-sentinel-eye/shared/ui/composites/FrameGrabber', () => ({ FrameGrabber: () => null }));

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
const { TileView } = await import('./TileView');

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
  const fetchMock = vi.fn(async (request: Request) => {
    if (request.method === 'PATCH') {
      const sent = Number(request.headers.get('if-match')?.replaceAll('"', ''));
      if (sent !== stored.version) {
        const detail = `Overlay 'Hall 1' has changed since version ${sent} (now ${stored.version}).`;
        return jsonResponse({ title: 'OVERLAY_REVISION_STALE', status: 409, detail }, 409);
      }
      const body = (await request.json()) as { elements: Array<{ text: string }> };
      stored.text = body.elements[0]!.text;
      stored.version += 1;
      return jsonResponse(1);
    }
    if (!request.url.includes(OVERLAY)) return jsonResponse([]);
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
          state: 'Draft',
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
  return stored;
}

const onOpenChange = vi.fn();
const labelText = () => screen.getByTestId('overlay-editor-text');
const save = () => screen.getByRole('button', { name: /^save draft$/i });
const preview = () => screen.getByTestId('tile-view-display');

/** A published overlay whose first edit makes a draft; its reads can be made to fail. */
function publishedOverlayServer() {
  let failing = false;
  let branches = 0;
  const revision = (revisionNumber: number, state: string) => ({
    revisionIdentifier: `00000000-0000-0000-0000-00000000000${revisionNumber}`,
    revisionNumber,
    state,
    elements: [label(ORIGINAL)],
    createdAt: '2026-05-27T10:00:00Z',
    createdBy: '22222222-2222-2222-2222-222222222222',
    publishedAt: state === 'Published' ? '2026-05-27T10:00:00Z' : null,
    archivedAt: null,
  });
  vi.stubGlobal(
    'fetch',
    vi.fn(async (request: Request) => {
      if (request.method === 'POST') {
        branches += 1;
        return jsonResponse(2);
      }
      if (!request.url.includes(OVERLAY)) return jsonResponse([]);
      if (failing) return jsonResponse({ title: 'Unavailable', status: 503 }, 503);
      return jsonResponse({
        overlayIdentifier: OVERLAY,
        version: branches,
        name: 'Hall 1',
        createdAt: '2026-05-27T10:00:00Z',
        createdBy: '22222222-2222-2222-2222-222222222222',
        revisions: [revision(1, 'Published'), ...(branches > 0 ? [revision(2, 'Draft')] : [])],
      });
    }),
  );
  return { fail: (value: boolean) => (failing = value), branched: () => branches };
}

function renderView() {
  const store = createApiStore([overlaysApi]);
  render(
    <Provider store={store}>
      <TileView
        open
        onOpenChange={onOpenChange}
        grid={{ rows: 1, cols: 1 }}
        cells={[
          {
            cameraIdentifier: '11111111-1111-1111-1111-111111111111',
            overlayIdentifier: OVERLAY,
            row: 0,
            col: 0,
            rowSpan: 1,
            colSpan: 1,
          },
        ]}
        cellIndex={0}
        onAssignOverlay={vi.fn()}
        getToken={() => Promise.resolve('token')}
        canEditOverlays
      />
    </Provider>,
  );
  return store;
}

async function openEditing(user: ReturnType<typeof userEvent.setup>) {
  const store = renderView();
  await user.click(await screen.findByRole('button', { name: /edit this overlay/i }));
  await waitFor(() => expect(save()).toHaveAttribute('aria-disabled', 'false'));
  expect(labelText()).toHaveValue(ORIGINAL);
  return store;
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

describe("TileView - the operator's unsaved overlay edits", () => {
  afterEach(() => {
    onOpenChange.mockClear();
    vi.unstubAllGlobals();
  });

  it("Keeps the operator's edits when a save is refused", async () => {
    const user = userEvent.setup();
    const stored = overlayServer();
    await openEditing(user);
    await retype(user, MINE);
    Object.assign(stored, { version: 1, text: THEIRS });

    await refusedSave(user);

    expect(labelText()).toHaveValue(MINE);
    expect(preview()).toHaveTextContent(MINE);
    expect(stored).toEqual({ version: 1, text: THEIRS });
  });

  it("Keeps the operator's edits when another read brings a changed draft", async () => {
    const user = userEvent.setup();
    const stored = overlayServer();
    const store = await openEditing(user);
    await retype(user, MINE);
    Object.assign(stored, { version: 1, text: THEIRS });

    act(() => {
      store.dispatch(overlaysApi.util.invalidateTags([{ type: 'Overlay', id: OVERLAY }]));
    });
    await waitFor(() =>
      expect(overlaysApi.endpoints.getOverlay.select(OVERLAY)(store.getState()).data?.version).toBe(1),
    );

    expect(labelText()).toHaveValue(MINE);
  });

  it('Asks before Reload discards the edits, then shows the stored draft in the form and on the tile', async () => {
    const user = userEvent.setup();
    const stored = overlayServer();
    await openEditing(user);
    await retype(user, MINE);
    Object.assign(stored, { version: 1, text: THEIRS });
    await refusedSave(user);

    await user.click(screen.getByRole('button', { name: /^reload$/i }));
    const question = await screen.findByRole('alertdialog');
    await user.click(within(question).getByRole('button', { name: /^discard and reload$/i }));

    await waitFor(() => expect(labelText()).toHaveValue(THEIRS));
    await waitFor(() => expect(preview()).toHaveTextContent(THEIRS));
  });

  it('Starts from what was just saved when editing is opened again straight after a save', async () => {
    const user = userEvent.setup();
    const stored = overlayServer();
    await openEditing(user);
    await retype(user, MINE);
    await user.click(save());

    await user.click(await screen.findByRole('button', { name: /edit this overlay/i }));

    await waitFor(() => expect(labelText()).toHaveValue(MINE));
    await waitFor(() => expect(save()).toHaveAttribute('aria-disabled', 'false'));
    await retype(user, 'Again');
    await user.click(save());
    await waitFor(() => expect(stored).toEqual({ version: 2, text: 'Again' }));
  });

  it('Escape in a position field drops what was typed there, not the whole tile view', async () => {
    const user = userEvent.setup();
    overlayServer();
    await openEditing(user);
    await retype(user, MINE);
    const left = screen.getByLabelText(/^left/i);
    const stored = (left as { value?: string }).value;
    await user.clear(left);
    await user.type(left, '999');

    await user.keyboard('{Escape}');

    expect(left).toHaveValue(stored);
    expect(labelText()).toHaveValue(MINE);
    expect(onOpenChange).not.toHaveBeenCalled();
  });

  it('Escape outside a field still closes the tile view', async () => {
    const user = userEvent.setup();
    overlayServer();
    await openEditing(user);
    act(() => save().focus());

    await user.keyboard('{Escape}');

    expect(onOpenChange).toHaveBeenCalledWith(false);
  });

  const ways: [string, (user: ReturnType<typeof userEvent.setup>) => Promise<void>][] = [
    ['Close', (user) => user.click(screen.getByRole('button', { name: 'Close' }))],
    [
      'Escape',
      async (user) => {
        act(() => save().focus());
        await user.keyboard('{Escape}');
      },
    ],
  ];

  it.each(ways)(
    '%s asks before it discards overlay edits, and keeps them when the operator stays',
    async (_way, close) => {
      const user = userEvent.setup();
      overlayServer();
      await openEditing(user);
      await retype(user, MINE);

      await close(user);
      const question = await screen.findByRole('alertdialog', { name: 'Discard unsaved changes?' });
      await user.click(within(question).getByRole('button', { name: 'Keep editing' }));

      await waitFor(() => expect(screen.queryByRole('alertdialog')).toBeNull());
      expect(labelText()).toHaveValue(MINE);
      expect(onOpenChange).not.toHaveBeenCalled();
    },
  );

  it.each(ways)('%s leaves the tile view once discarding is confirmed', async (_way, close) => {
    const user = userEvent.setup();
    overlayServer();
    await openEditing(user);
    await retype(user, MINE);

    await close(user);
    await user.click(await screen.findByRole('button', { name: 'Discard changes' }));

    expect(onOpenChange).toHaveBeenCalledExactlyOnceWith(false);
  });

  it('Cancel asks before it ends the editing of a changed overlay, and stays in the tile view', async () => {
    const user = userEvent.setup();
    overlayServer();
    await openEditing(user);
    await retype(user, MINE);

    await user.click(screen.getByRole('button', { name: 'Cancel' }));
    expect(labelText()).toHaveValue(MINE);
    await user.click(await screen.findByRole('button', { name: 'Discard changes' }));

    await waitFor(() => expect(screen.queryByTestId('overlay-editor-text')).toBeNull());
    expect(preview()).toHaveTextContent(ORIGINAL);
    expect(onOpenChange).not.toHaveBeenCalled();
  });

  it('A save that succeeds behind the question takes the question away', async () => {
    const user = userEvent.setup();
    overlayServer();
    await openEditing(user);
    await retype(user, MINE);
    const answer = vi.mocked(fetch).getMockImplementation()!;
    let release = () => {};
    const held = new Promise<void>((resolve) => (release = resolve));
    vi.mocked(fetch).mockImplementation(async (request) => {
      if ((request as Request).method === 'PATCH') await held;
      return answer(request);
    });
    await user.click(save());

    await user.click(screen.getByRole('button', { name: 'Close' }));
    await screen.findByRole('alertdialog');
    release();

    await waitFor(() => expect(screen.queryByRole('alertdialog')).toBeNull());
    expect(onOpenChange).not.toHaveBeenCalled();
  });

  it('Offers to read the overlay again when that fails after its draft was made', async () => {
    const user = userEvent.setup();
    const { fail, branched } = publishedOverlayServer();
    renderView();
    const edit = await screen.findByRole('button', { name: /edit this overlay/i });
    fail(true);
    await user.click(edit);

    const alert = await screen.findByText(/could not read this overlay/i);
    expect(alert).toBeInTheDocument();
    fail(false);
    await user.click(screen.getByRole('button', { name: /^retry$/i }));

    await waitFor(() => expect(labelText()).toHaveValue(ORIGINAL));
    expect(branched()).toBe(1);
  });

  it('Says so when the overlay could not be read at all', async () => {
    const { fail } = publishedOverlayServer();
    fail(true);
    renderView();

    expect(await screen.findByText(/could not read this overlay/i)).toBeInTheDocument();
  });

  it('Reads nothing again on focus while the draft is being made, and reads again once editing is cancelled', async () => {
    const user = userEvent.setup();
    publishedOverlayServer();
    const answer = vi.mocked(fetch).getMockImplementation()!;
    let reads = 0;
    let release = () => {};
    const held = new Promise<void>((resolve) => (release = resolve));
    vi.mocked(fetch).mockImplementation(async (request) => {
      const { method, url } = request as Request;
      if (method === 'GET' && url.includes(OVERLAY)) reads += 1;
      if (method === 'POST') await held;
      return answer(request);
    });
    const store = renderView();
    installFocusListeners(store);
    await user.click(await screen.findByRole('button', { name: /edit this overlay/i }));
    const whileBranching = reads;

    fireWindowFocus();
    await settleRunningQueries(store, overlaysApi);

    expect(reads).toBe(whileBranching);
    release();
    await waitFor(() => expect(save()).toHaveAttribute('aria-disabled', 'false'));
    await user.click(screen.getByRole('button', { name: 'Cancel' }));
    const afterCancel = reads;

    fireWindowFocus();
    await settleRunningQueries(store, overlaysApi);

    expect(reads).toBe(afterCancel + 1);
  });

  it('Offers no second edit button while the new draft has not been read', async () => {
    const user = userEvent.setup();
    const { fail } = publishedOverlayServer();
    renderView();
    const edit = await screen.findByRole('button', { name: /edit this overlay/i });
    fail(true);

    await user.click(edit);

    await screen.findByText(/could not read this overlay/i);
    expect(screen.queryByRole('button', { name: /edit this overlay/i })).not.toBeInTheDocument();
    expect(screen.queryByTestId('overlay-editor-text')).not.toBeInTheDocument();
  });
});
