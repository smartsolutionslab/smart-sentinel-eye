import '../../test/consoleSession';
import { useSyncExternalStore } from 'react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { act, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { Provider } from 'react-redux';
import type { Layout, LayoutRevision } from '@smart-sentinel-eye/shared/api/layouts.api';

// Not the shared harness: it leaves the dialog with no known camera, so Save could never fire here.
const LAYOUT = '11111111-1111-1111-1111-111111111111';
const LIVE = '44444444-4444-4444-4444-444444444444';
const CAMERA_A = '55555555-5555-5555-5555-555555555555';
const CAMERA_B = '66666666-6666-6666-6666-666666666666';
const LIST_VERSION = 4;
const READ_VERSION = 7;

const listLayoutsMock = vi.fn();
const publishMock = vi.fn(async () => ({ data: 1 }));
const branchMock = vi.fn(async () => ({ data: 2 }));
const editDraftMock = vi.fn(async (_body: unknown) => ({ data: 2 }));
const mutationState: { publish: { isLoading: boolean } } = { publish: { isLoading: false } };

// The dialog's own read, replaceable mid-test: a bare mutable object would not re-render the mounted dialog.
const readState: { read: Layout | undefined; listeners: Array<() => void> } = { read: undefined, listeners: [] };

function subscribeToRead(listener: () => void) {
  readState.listeners = [...readState.listeners, listener];
  return () => {
    readState.listeners = readState.listeners.filter((entry) => entry !== listener);
  };
}

function readNow(revisions: LayoutRevision[], version: number) {
  readState.read = layout(revisions, version);
  for (const listener of readState.listeners) listener();
}

function layout(revisions: LayoutRevision[], version: number): Layout {
  return {
    layoutIdentifier: LAYOUT,
    version,
    fab: 'munich',
    name: 'Line-1',
    createdAt: '2026-05-26T10:00:00Z',
    createdBy: '22222222-2222-2222-2222-222222222222',
    revisions,
  };
}

vi.mock('@smart-sentinel-eye/shared/api/layouts.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/layouts.api')>();
  return {
    ...actual,
    useListLayoutsQuery: (...args: unknown[]) => listLayoutsMock(...args),
    useGetLayoutQuery: () => {
      const read = useSyncExternalStore(subscribeToRead, () => readState.read);
      return { data: read, currentData: read, isLoading: false, isError: false, isFetching: false };
    },
    usePublishRevisionMutation: () => [publishMock, mutationState.publish],
    useArchiveRevisionMutation: () => [vi.fn(), { isLoading: false }],
    useBranchDraftRevisionMutation: () => [branchMock, { isLoading: false }],
    useRevertRevisionMutation: () => [vi.fn(), { isLoading: false }],
    useCreateLayoutDraftMutation: () => [vi.fn(), { isLoading: false, error: undefined, reset: vi.fn() }],
    useEditDraftRevisionMutation: () => [editDraftMock, { isLoading: false, error: undefined, reset: vi.fn() }],
  };
});

vi.mock('@smart-sentinel-eye/shared/api/cameras.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/cameras.api')>();
  const choice = (cameraIdentifier: string, name: string) => ({
    cameraIdentifier,
    name,
    rtspUrl: 'rtsp://10.0.5.12/h264',
    registeredAt: '2026-05-25T10:00:00Z',
  });
  return {
    ...actual,
    useListCamerasQuery: () => ({ data: { items: [], count: 0, offset: 0, limit: 50 }, isLoading: false }),
    useListAllCameraChoicesQuery: () => ({
      data: {
        items: [choice(LIVE, 'Live-Cam'), choice(CAMERA_A, 'Cam-A'), choice(CAMERA_B, 'Cam-B')],
        count: 3,
        complete: true,
      },
      isLoading: false,
      isError: false,
    }),
  };
});

vi.mock('@smart-sentinel-eye/shared/api/overlays.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/overlays.api')>();
  return {
    ...actual,
    useListOverlaysQuery: () => ({ data: { chains: [], published: [] }, isLoading: false }),
  };
});

const { store } = await import('../../app/store');
const { LayoutsPage } = await import('./LayoutsPage');

function revision(
  revisionNumber: number,
  state: LayoutRevision['state'],
  grid: { rows: number; cols: number },
  cameras: string[],
): LayoutRevision {
  return {
    revisionIdentifier: `00000000-0000-0000-0000-00000000000${revisionNumber}`,
    revisionNumber,
    state,
    gridRows: grid.rows,
    gridCols: grid.cols,
    tiles: cameras.map((cameraIdentifier, col) => ({
      cameraIdentifier,
      overlayIdentifier: null,
      row: 0,
      col,
      rowSpan: 1,
      colSpan: 1,
    })),
    createdAt: '2026-05-26T10:00:00Z',
    createdBy: '22222222-2222-2222-2222-222222222222',
    publishedAt: state === 'Published' ? '2026-05-27T10:00:00Z' : null,
    archivedAt: null,
  };
}

function showing(revisions: LayoutRevision[]) {
  readNow(revisions, READ_VERSION);
  listLayoutsMock.mockReturnValue({
    data: { chains: [layout(revisions, LIST_VERSION)], published: [] },
    isLoading: false,
    isFetching: false,
    refetch: vi.fn(),
  });
}

function renderPage() {
  return render(
    <Provider store={store}>
      <LayoutsPage />
    </Provider>,
  );
}

const liveWithDraft = () => [
  revision(1, 'Published', { rows: 1, cols: 1 }, [LIVE]),
  revision(2, 'Draft', { rows: 1, cols: 2 }, [CAMERA_A, CAMERA_B]),
];

describe('LayoutsPage — Edit draft', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    mutationState.publish = { isLoading: false };
  });

  it('Offers Edit draft on a layout whose only revision is an open draft', () => {
    showing([revision(1, 'Draft', { rows: 1, cols: 1 }, [CAMERA_A])]);
    renderPage();

    expect(screen.getByRole('button', { name: /^edit draft$/i })).toBeInTheDocument();
  });

  it("Opens the designer on the draft's grid and tiles, not the live revision's", async () => {
    const user = userEvent.setup();
    showing(liveWithDraft());
    renderPage();

    await user.click(screen.getByRole('button', { name: /^edit draft$/i }));

    expect(screen.getAllByRole('dialog')).toHaveLength(1);
    expect(screen.getByRole('heading', { name: 'Edit layout' })).toBeInTheDocument();
    expect(screen.queryByLabelText(/^name$/i)).not.toBeInTheDocument();
    const cameras = screen.getAllByRole('combobox', { name: /camera/i });
    expect(cameras).toHaveLength(2);
    expect(cameras[0]).toHaveValue(CAMERA_A);
    expect(cameras[1]).toHaveValue(CAMERA_B);
  });

  it('Opening the designer from Edit draft sends no branch, edit or publish', async () => {
    const user = userEvent.setup();
    showing(liveWithDraft());
    renderPage();

    await user.click(screen.getByRole('button', { name: /^edit draft$/i }));

    expect(branchMock).not.toHaveBeenCalled();
    expect(editDraftMock).not.toHaveBeenCalled();
    expect(publishMock).not.toHaveBeenCalled();
  });

  it('Saves onto the same draft once, with the version read back from the server, and never branches', async () => {
    const user = userEvent.setup();
    showing(liveWithDraft());
    renderPage();

    await user.click(screen.getByRole('button', { name: /^edit draft$/i }));
    await user.click(screen.getByRole('button', { name: /^save draft$/i }));

    await waitFor(() => {
      expect(editDraftMock).toHaveBeenCalledTimes(1);
    });
    expect(editDraftMock).toHaveBeenCalledWith({
      layoutIdentifier: LAYOUT,
      revisionNumber: 2,
      version: READ_VERSION,
      grid: { rows: 1, cols: 2 },
      tiles: [
        { cameraIdentifier: CAMERA_A, overlayIdentifier: null, row: 0, col: 0, rowSpan: 1, colSpan: 1 },
        { cameraIdentifier: CAMERA_B, overlayIdentifier: null, row: 0, col: 1, rowSpan: 1, colSpan: 1 },
      ],
    });
    expect(branchMock).not.toHaveBeenCalled();
  });

  it('Edits the newest of two open drafts', async () => {
    const user = userEvent.setup();
    showing([
      revision(1, 'Draft', { rows: 1, cols: 1 }, [CAMERA_A]),
      revision(2, 'Draft', { rows: 1, cols: 2 }, [CAMERA_A, CAMERA_B]),
    ]);
    renderPage();

    await user.click(screen.getByRole('button', { name: /^edit draft$/i }));
    await user.click(screen.getByRole('button', { name: /^save draft$/i }));

    await waitFor(() => {
      expect(editDraftMock).toHaveBeenCalledWith(
        expect.objectContaining({ revisionNumber: 2, grid: { rows: 1, cols: 2 } }),
      );
    });
  });

  it('Edit draft is natively disabled, not aria-disabled, while a publish is in flight on the page', () => {
    mutationState.publish = { isLoading: true };
    showing([revision(1, 'Draft', { rows: 1, cols: 1 }, [CAMERA_A])]);
    renderPage();

    const button = screen.getByRole('button', { name: /^edit draft$/i });
    expect(button).toBeDisabled();
    expect(button).not.toHaveAttribute('aria-disabled', 'true');
  });

  it("Keeps the operator's edits when the chain is read again after the designer has seeded, but never saves them over that newer draft", async () => {
    const user = userEvent.setup();
    showing(liveWithDraft());
    renderPage();

    await user.click(screen.getByRole('button', { name: /^edit draft$/i }));
    await user.selectOptions(screen.getAllByRole('combobox', { name: /camera/i })[0]!, CAMERA_A);
    await user.selectOptions(screen.getAllByRole('combobox', { name: /camera/i })[1]!, CAMERA_A);
    act(() => {
      readNow(
        [
          revision(1, 'Published', { rows: 1, cols: 1 }, [LIVE]),
          revision(2, 'Draft', { rows: 1, cols: 2 }, [CAMERA_B, CAMERA_B]),
        ],
        READ_VERSION + 1,
      );
    });

    const cameras = screen.getAllByRole('combobox', { name: /camera/i });
    expect(cameras[0]).toHaveValue(CAMERA_A);
    expect(cameras[1]).toHaveValue(CAMERA_A);
    await user.click(screen.getByRole('button', { name: /^save draft$/i }));
    await waitFor(() => {
      expect(editDraftMock).toHaveBeenCalledTimes(1);
    });
    expect(editDraftMock).toHaveBeenCalledWith({
      layoutIdentifier: LAYOUT,
      revisionNumber: 2,
      version: READ_VERSION,
      grid: { rows: 1, cols: 2 },
      tiles: [
        { cameraIdentifier: CAMERA_A, overlayIdentifier: null, row: 0, col: 0, rowSpan: 1, colSpan: 1 },
        { cameraIdentifier: CAMERA_A, overlayIdentifier: null, row: 0, col: 1, rowSpan: 1, colSpan: 1 },
      ],
    });
  });

  it('Lays out a live layout with a draft as Publish, Edit draft, Edit (new draft), More actions', () => {
    showing(liveWithDraft());
    renderPage();

    const row = screen.getByRole('listitem');
    const labels = within(row)
      .getAllByRole('button')
      .map((button) => button.getAttribute('aria-label') ?? button.textContent);

    expect(labels).toEqual(['Publish', 'Edit draft', 'Edit (new draft)', 'More actions for Line-1']);
  });

  it('Opens the designer on the draft as the dialog reads it, and saves those tiles, when the list is behind', async () => {
    const user = userEvent.setup();
    showing(liveWithDraft());
    act(() => {
      readNow(
        [
          revision(1, 'Published', { rows: 1, cols: 1 }, [LIVE]),
          revision(2, 'Draft', { rows: 1, cols: 2 }, [CAMERA_B, CAMERA_A]),
        ],
        READ_VERSION,
      );
    });
    renderPage();

    await user.click(screen.getByRole('button', { name: /^edit draft$/i }));

    await waitFor(() => {
      expect(screen.getAllByRole('combobox', { name: /camera/i })[0]).toHaveValue(CAMERA_B);
    });
    expect(screen.getAllByRole('combobox', { name: /camera/i })[1]).toHaveValue(CAMERA_A);
    await user.click(screen.getByRole('button', { name: /^save draft$/i }));
    await waitFor(() => {
      expect(editDraftMock).toHaveBeenCalledTimes(1);
    });
    expect(editDraftMock).toHaveBeenCalledWith({
      layoutIdentifier: LAYOUT,
      revisionNumber: 2,
      version: READ_VERSION,
      grid: { rows: 1, cols: 2 },
      tiles: [
        { cameraIdentifier: CAMERA_B, overlayIdentifier: null, row: 0, col: 0, rowSpan: 1, colSpan: 1 },
        { cameraIdentifier: CAMERA_A, overlayIdentifier: null, row: 0, col: 1, rowSpan: 1, colSpan: 1 },
      ],
    });
  });

  it("Blocks Save and says so when the dialog's read shows the draft has already left draft", async () => {
    const user = userEvent.setup();
    showing(liveWithDraft());
    act(() => {
      readNow(
        [
          revision(1, 'Published', { rows: 1, cols: 1 }, [LIVE]),
          revision(2, 'Archived', { rows: 1, cols: 2 }, [CAMERA_A, CAMERA_B]),
        ],
        READ_VERSION,
      );
    });
    renderPage();

    await user.click(screen.getByRole('button', { name: /^edit draft$/i }));

    expect(await screen.findByText('This revision is no longer a draft.')).toBeInTheDocument();
    const save = screen.getByRole('button', { name: /^save draft$/i });
    expect(save).toHaveAttribute('aria-disabled', 'true');
    await user.click(save);
    expect(editDraftMock).not.toHaveBeenCalled();
  });

  it("Blocks Save and says so when a later read shows the draft left draft while the designer was open, keeping the operator's edits", async () => {
    const user = userEvent.setup();
    showing(liveWithDraft());
    renderPage();

    await user.click(screen.getByRole('button', { name: /^edit draft$/i }));
    await user.selectOptions(screen.getAllByRole('combobox', { name: /camera/i })[1]!, CAMERA_A);
    act(() => {
      readNow(
        [
          revision(1, 'Archived', { rows: 1, cols: 1 }, [LIVE]),
          revision(2, 'Published', { rows: 1, cols: 2 }, [CAMERA_A, CAMERA_B]),
        ],
        READ_VERSION + 1,
      );
    });

    expect(await screen.findByText('This revision is no longer a draft.')).toBeInTheDocument();
    expect(screen.getAllByRole('combobox', { name: /camera/i })[1]).toHaveValue(CAMERA_A);
    const save = screen.getByRole('button', { name: /^save draft$/i });
    expect(save).toHaveAttribute('aria-disabled', 'true');
    await user.click(save);
    expect(editDraftMock).not.toHaveBeenCalled();
  });
});
