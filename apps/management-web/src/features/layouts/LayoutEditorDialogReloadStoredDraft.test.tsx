import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { Provider } from 'react-redux';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { jsonResponse } from '@smart-sentinel-eye/shared/test/responses';
import { createApiStore } from '@smart-sentinel-eye/shared/store';

// The gateway origin is read when the module loads, and Node's `Request` rejects a relative URL.
vi.stubEnv('VITE_API_GATEWAY_URL', 'http://gateway.test');

vi.mock('@smart-sentinel-eye/shared/api/cameras.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/cameras.api')>();
  const camera = (cameraIdentifier: string, name: string) => ({
    cameraIdentifier,
    name,
    rtspUrl: 'rtsp://10.0.5.12/h264',
    registeredAt: '2026-05-25T10:00:00Z',
  });
  const data = {
    items: [camera(MINE, 'Mine'), camera(ORIGINAL, 'Original'), camera(THEIRS, 'Theirs')],
    count: 3,
    complete: true,
  };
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

vi.mock('@smart-sentinel-eye/shared/api/overlays.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/overlays.api')>();
  const data = { chains: [], published: [] };
  return { ...actual, useListOverlaysQuery: () => ({ data, currentData: data, isLoading: false }) };
});

const { MINE, ORIGINAL, THEIRS } = vi.hoisted(() => ({
  MINE: '11111111-1111-1111-1111-111111111111',
  ORIGINAL: '22222222-2222-2222-2222-222222222222',
  THEIRS: '33333333-3333-3333-3333-333333333333',
}));
const LAYOUT = 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa';

const { layoutsApi } = await import('@smart-sentinel-eye/shared/api/layouts.api');
const { LayoutEditorDialog } = await import('./LayoutEditorDialog');

const tile = (cameraIdentifier: string) => ({
  cameraIdentifier,
  overlayIdentifier: null,
  row: 0,
  col: 0,
  rowSpan: 1,
  colSpan: 1,
});

/** Answers like the real endpoint: a PATCH under any version but the stored one is refused. */
function layoutServer() {
  const stored = { version: 0, camera: ORIGINAL };
  const saves: string[] = [];
  const fetchMock = vi.fn(async (request: Request) => {
    if (request.method === 'PATCH') {
      const sent = Number(request.headers.get('if-match')?.replaceAll('"', ''));
      saves.push(`If-Match ${sent}`);
      if (sent !== stored.version) {
        const detail = `Layout 'Hall 1' has changed since version ${sent} (now ${stored.version}).`;
        return jsonResponse({ title: 'LAYOUT_REVISION_STALE', status: 409, detail }, 409);
      }
      const body = (await request.json()) as { tiles: Array<{ cameraIdentifier: string }> };
      stored.camera = body.tiles[0]!.cameraIdentifier;
      stored.version += 1;
      return jsonResponse(1);
    }
    return jsonResponse({
      layoutIdentifier: LAYOUT,
      version: stored.version,
      fab: 'munich',
      name: 'Hall 1',
      createdAt: '2026-05-27T10:00:00Z',
      createdBy: '22222222-2222-2222-2222-222222222222',
      revisions: [
        {
          revisionIdentifier: '00000000-0000-0000-0000-000000000001',
          revisionNumber: 1,
          state: 'Draft',
          gridRows: 1,
          gridCols: 1,
          tiles: [tile(stored.camera)],
          createdAt: '2026-05-27T10:00:00Z',
          createdBy: '22222222-2222-2222-2222-222222222222',
          publishedAt: null,
          archivedAt: null,
        },
      ],
    });
  });
  vi.stubGlobal('fetch', fetchMock);
  return { stored, saves };
}

const cameraSelect = () => screen.getByRole('combobox', { name: /^camera$/i });
const save = () => screen.getByRole('button', { name: /^save draft$/i });
const reload = () => screen.getByRole('button', { name: /^reload$/i });

async function openDesigner() {
  const editTarget = {
    layoutIdentifier: LAYOUT,
    revisionNumber: 1,
    name: 'Hall 1',
    grid: { rows: 1, cols: 1 },
    tiles: [tile(ORIGINAL)],
  };
  render(
    <Provider store={createApiStore([layoutsApi])}>
      <LayoutEditorDialog open={true} onOpenChange={() => {}} editTarget={editTarget} />
    </Provider>,
  );
  await waitFor(() => expect(save()).toHaveAttribute('aria-disabled', 'false'));
}

async function refusedSave(user: ReturnType<typeof userEvent.setup>) {
  await user.click(save());
  await screen.findByText(/has changed since version 0/);
  await waitFor(() => expect(save()).toHaveAttribute('aria-disabled', 'false'));
}

describe("LayoutEditorDialog - Reload shows the other writer's draft", () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it("Refuses a second Save too, so clicking it again cannot replace the other writer's draft", async () => {
    const user = userEvent.setup();
    const server = layoutServer();
    await openDesigner();
    await user.selectOptions(cameraSelect(), MINE);
    Object.assign(server.stored, { version: 1, camera: THEIRS });
    await refusedSave(user);

    await user.click(save());

    await waitFor(() => expect(server.saves).toHaveLength(2));
    expect(server.saves).toEqual(['If-Match 0', 'If-Match 0']);
    expect(server.stored).toEqual({ version: 1, camera: THEIRS });
  });

  it("Asks before Reload discards the operator's edits, then shows the stored draft and saves on top of it", async () => {
    const user = userEvent.setup();
    const server = layoutServer();
    await openDesigner();
    await user.selectOptions(cameraSelect(), MINE);
    Object.assign(server.stored, { version: 1, camera: THEIRS });
    await refusedSave(user);

    await user.click(reload());
    const question = await screen.findByRole('alertdialog');
    expect(question).toHaveTextContent(/your unsaved changes/i);
    await user.click(within(question).getByRole('button', { name: /^discard and reload$/i }));

    await waitFor(() => expect(cameraSelect()).toHaveValue(THEIRS));
    expect(server.stored).toEqual({ version: 1, camera: THEIRS });

    await waitFor(() => expect(save()).toHaveAttribute('aria-disabled', 'false'));
    await user.selectOptions(cameraSelect(), MINE);
    await user.click(save());
    await waitFor(() => expect(server.stored).toEqual({ version: 2, camera: MINE }));
  });

  it("Keeps the operator's edits and the stored draft when the question is cancelled", async () => {
    const user = userEvent.setup();
    const server = layoutServer();
    await openDesigner();
    await user.selectOptions(cameraSelect(), MINE);
    Object.assign(server.stored, { version: 1, camera: THEIRS });
    await refusedSave(user);

    await user.click(reload());
    await user.click(await screen.findByRole('button', { name: /^keep editing$/i }));

    await waitFor(() => expect(screen.queryByRole('alertdialog')).toBeNull());
    expect(cameraSelect()).toHaveValue(MINE);
    expect(server.stored).toEqual({ version: 1, camera: THEIRS });
    expect(reload()).toHaveFocus();
  });

  it('Shows the stored draft without asking when the operator has changed nothing', async () => {
    const user = userEvent.setup();
    const server = layoutServer();
    await openDesigner();
    Object.assign(server.stored, { version: 1, camera: THEIRS });
    await refusedSave(user);

    await user.click(reload());

    await waitFor(() => expect(cameraSelect()).toHaveValue(THEIRS));
    expect(screen.queryByRole('alertdialog')).toBeNull();
  });

  it('Keeps the edits and saves them without asking when only the version moved, not the draft', async () => {
    const user = userEvent.setup();
    const server = layoutServer();
    await openDesigner();
    await user.selectOptions(cameraSelect(), MINE);
    server.stored.version = 1;
    await refusedSave(user);

    await user.click(reload());
    expect(screen.queryByRole('alertdialog')).toBeNull();
    await waitFor(() => expect(save()).toHaveAttribute('aria-disabled', 'false'));
    expect(cameraSelect()).toHaveValue(MINE);
    await user.click(save());

    await waitFor(() => expect(server.stored).toEqual({ version: 2, camera: MINE }));
  });
});
