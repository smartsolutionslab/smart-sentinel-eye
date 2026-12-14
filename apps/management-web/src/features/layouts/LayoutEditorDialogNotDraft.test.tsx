import { act, cleanup, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { useSyncExternalStore } from 'react';
import { Provider } from 'react-redux';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { Layout } from '@smart-sentinel-eye/shared/api/layouts.api';
import { store } from '../../app/store';
import type { LayoutEditTarget } from './LayoutEditorDialog';

const CAMERA_A = '11111111-1111-1111-1111-111111111111';
const CAMERA_B = '22222222-2222-2222-2222-222222222222';
const LAYOUT = 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa';

interface ReadState {
  data: Layout | undefined;
  isError: boolean;
  isFetching: boolean;
}

let readState: ReadState = { data: undefined, isError: false, isFetching: true };
let readListeners: Array<() => void> = [];

function setReadState(next: ReadState) {
  readState = next;
  for (const listener of readListeners) listener();
}

function subscribeReadState(listener: () => void) {
  readListeners = [...readListeners, listener];
  return () => {
    readListeners = readListeners.filter((entry) => entry !== listener);
  };
}

const editDraftMock = vi.fn(async (_body: unknown) => ({ data: 2 }));
const createDraftMock = vi.fn(async () => ({ data: 'noop' }));
const refetchMock = vi.fn();

vi.mock('@smart-sentinel-eye/shared/api/layouts.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/layouts.api')>();
  return {
    ...actual,
    useCreateLayoutDraftMutation: () => [createDraftMock, { isLoading: false, error: undefined, reset: vi.fn() }],
    useEditDraftRevisionMutation: () => [editDraftMock, { isLoading: false, error: undefined, reset: vi.fn() }],
    useGetLayoutQuery: () => {
      const state = useSyncExternalStore(subscribeReadState, () => readState);
      return {
        data: state.data,
        currentData: state.data,
        isLoading: false,
        isError: state.isError,
        isFetching: state.isFetching,
        refetch: refetchMock,
      };
    },
  };
});

vi.mock('@smart-sentinel-eye/shared/api/cameras.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/cameras.api')>();
  return {
    ...actual,
    useListAllCameraChoicesQuery: () => ({
      data: {
        items: [
          {
            cameraIdentifier: CAMERA_A,
            name: 'Line-1-Entrance',
            rtspUrl: 'rtsp://10.0.5.12/h264',
            registeredAt: '2026-05-25T10:00:00Z',
          },
          {
            cameraIdentifier: CAMERA_B,
            name: 'Line-2-Exit',
            rtspUrl: 'rtsp://10.0.5.13/h264',
            registeredAt: '2026-05-25T10:00:00Z',
          },
        ],
        count: 2,
        complete: true,
      },
      isLoading: false,
      isFetching: false,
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

const { LayoutEditorDialog } = await import('./LayoutEditorDialog');

const EDIT_TARGET: LayoutEditTarget = {
  layoutIdentifier: LAYOUT,
  revisionNumber: 2,
  name: 'Rolling Mill',
  grid: { rows: 1, cols: 2 },
  tiles: [
    { cameraIdentifier: CAMERA_A, overlayIdentifier: null, row: 0, col: 0, rowSpan: 1, colSpan: 1 },
    { cameraIdentifier: CAMERA_B, overlayIdentifier: null, row: 0, col: 1, rowSpan: 1, colSpan: 1 },
  ],
};

const tileA = { cameraIdentifier: CAMERA_A, overlayIdentifier: null, row: 0, col: 0, rowSpan: 1, colSpan: 1 };
const tileB = { cameraIdentifier: CAMERA_B, overlayIdentifier: null, row: 0, col: 1, rowSpan: 1, colSpan: 1 };

function layoutRead(version: number, revisions: Layout['revisions']): Layout {
  return {
    layoutIdentifier: LAYOUT,
    version,
    fab: 'fab-1',
    name: 'Rolling Mill',
    createdAt: '2026-05-25T10:00:00Z',
    createdBy: 'operator',
    revisions,
  };
}

const publishedV1 = { revisionNumber: 1, state: 'Published', gridRows: 1, gridCols: 1, tiles: [tileA] };
const draftV2 = { revisionNumber: 2, state: 'Draft', gridRows: 1, gridCols: 2, tiles: [tileA, tileB] };

/** Published v1 and draft v2: the revision the dialog edits is still a draft. */
const draftRead = (version: number) => layoutRead(version, [publishedV1, draftV2] as Layout['revisions']);
/** Published v1 only: the revision the dialog edits is absent. */
const withoutRevision = (version: number) => layoutRead(version, [publishedV1] as Layout['revisions']);

function readSettles(data: Layout) {
  return act(async () => {
    setReadState({ data, isError: false, isFetching: false });
  });
}

const save = () => screen.getByRole('button', { name: /^save draft$/i });

function renderDialog() {
  return render(
    <Provider store={store}>
      <LayoutEditorDialog open={true} onOpenChange={() => {}} editTarget={EDIT_TARGET} />
    </Provider>,
  );
}

describe('LayoutEditorDialog - a revision that has left draft', () => {
  beforeEach(() => {
    editDraftMock.mockClear();
    createDraftMock.mockClear();
    refetchMock.mockClear();
    refetchMock.mockImplementation(() => {
      setReadState({ ...readState, isError: false, isFetching: true });
      return Promise.resolve();
    });
    readState = { data: undefined, isError: false, isFetching: true };
  });

  afterEach(() => {
    cleanup();
  });

  it('Counts a read without the revision as no longer a draft, and keeps Save blocked when a later read shows it as a draft', async () => {
    const user = userEvent.setup();
    renderDialog();

    await readSettles(withoutRevision(7));

    expect(await screen.findByText('This revision is no longer a draft.')).toBeInTheDocument();
    expect(save()).toHaveAttribute('aria-disabled', 'true');
    await user.click(save());
    expect(editDraftMock).not.toHaveBeenCalled();

    await readSettles(draftRead(8));

    expect(screen.getByText('This revision is no longer a draft.')).toBeInTheDocument();
    expect(save()).toHaveAttribute('aria-disabled', 'true');
    await user.click(save());
    expect(editDraftMock).not.toHaveBeenCalled();
  });
});
