import { describe, it, expect, vi, beforeEach } from 'vitest';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { Provider } from 'react-redux';
import { store } from '../../app/store';
import type { LayoutEditTarget } from './LayoutEditorDialog';

const groups = vi.hoisted(() => ({ current: [] as string[] }));

vi.mock('react-oidc-context', () => ({
  useAuth: () => ({ user: { profile: { groups: groups.current } } }),
}));

const createDraftMock = vi.fn(async (_input: unknown) => ({ data: 'noop' }));
const editDraftMock = vi.fn(async (_input: unknown) => ({ data: 2 }));

const LAYOUT = 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa';
const CAMERA_A = '11111111-1111-1111-1111-111111111111';
const CAMERA_B = '22222222-2222-2222-2222-222222222222';

function editDraft() {
  return {
    revisionNumber: 2,
    state: 'Draft',
    gridRows: 1,
    gridCols: 2,
    tiles: [
      { cameraIdentifier: CAMERA_A, overlayIdentifier: null, row: 0, col: 0, rowSpan: 1, colSpan: 1 },
      { cameraIdentifier: CAMERA_B, overlayIdentifier: null, row: 0, col: 1, rowSpan: 1, colSpan: 1 },
    ],
  };
}

vi.mock('@smart-sentinel-eye/shared/api/layouts.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/layouts.api')>();
  return {
    ...actual,
    useCreateLayoutDraftMutation: () => [createDraftMock, { isLoading: false, error: undefined, reset: vi.fn() }],
    useEditDraftRevisionMutation: () => [editDraftMock, { isLoading: false, error: undefined, reset: vi.fn() }],
    useGetLayoutQuery: () => {
      const chain = { layoutIdentifier: LAYOUT, version: 7, revisions: [editDraft()] };
      return {
        data: chain,
        currentData: chain,
        isLoading: false,
        isError: false,
        isFetching: false,
        refetch: vi.fn(),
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

const MISSING_FAB = 'Choose which fab this layout belongs to.';

function dialog(open: boolean, editTarget?: LayoutEditTarget) {
  return (
    <Provider store={store}>
      <LayoutEditorDialog open={open} onOpenChange={() => {}} editTarget={editTarget} />
    </Provider>
  );
}

function renderDialog(editTarget?: LayoutEditTarget) {
  return render(dialog(true, editTarget));
}

type User = ReturnType<typeof userEvent.setup>;

async function fillNameAndCamera(user: User) {
  await user.type(screen.getByLabelText(/name/i), 'Line-1');
  await user.selectOptions(screen.getByRole('combobox', { name: /camera/i }), CAMERA_A);
}

// A submit settles one of two ways: the draft is created, or the dialog says why not.
async function submitSettled(user: User) {
  await user.click(screen.getByRole('button', { name: /save as draft/i }));
  await waitFor(() =>
    expect(createDraftMock.mock.calls.length > 0 || screen.queryByText(MISSING_FAB) !== null).toBe(true),
  );
}

const TILES = [{ cameraIdentifier: CAMERA_A, overlayIdentifier: null, row: 0, col: 0, rowSpan: 1, colSpan: 1 }];

describe('LayoutEditorDialog for an operator holding two fabs', () => {
  beforeEach(() => {
    groups.current = ['/fabs/munich', '/fabs/dresden'];
    createDraftMock.mockClear();
    editDraftMock.mockClear();
  });

  it('Asks an operator holding two fabs which fab a new layout belongs to, offering only theirs', () => {
    renderDialog();

    const select = screen.getByLabelText(/^fab$/i);
    const options = Array.from(select.querySelectorAll('option'))
      .map((option) => option.value)
      .filter((value) => value !== '');
    expect(options).toEqual(['dresden', 'munich']);
  });

  it('Refuses to save a new layout with no fab chosen for an operator holding two', async () => {
    const user = userEvent.setup();
    renderDialog();

    await fillNameAndCamera(user);
    await submitSettled(user);

    expect(createDraftMock).not.toHaveBeenCalled();
    expect(screen.getByText(MISSING_FAB)).toBeInTheDocument();
  });

  it('Moves focus to the Fab select when a save is refused for a missing fab', async () => {
    const user = userEvent.setup();
    renderDialog();

    await fillNameAndCamera(user);
    await submitSettled(user);

    expect(screen.getByLabelText(/^fab$/i)).toHaveFocus();
    expect(screen.getByLabelText(/^fab$/i)).toHaveAccessibleDescription(MISSING_FAB);
  });

  it('Sends the chosen fab with the new layout', async () => {
    const user = userEvent.setup();
    renderDialog();

    await fillNameAndCamera(user);
    await user.selectOptions(screen.getByLabelText(/^fab$/i), 'dresden');
    await user.click(screen.getByRole('button', { name: /save as draft/i }));

    expect(createDraftMock).toHaveBeenCalledWith({
      name: 'Line-1',
      grid: { rows: 1, cols: 1 },
      tiles: TILES,
      fabId: 'dresden',
    });
  });

  it('Clears the missing-fab message as soon as a fab is chosen', async () => {
    const user = userEvent.setup();
    renderDialog();

    await fillNameAndCamera(user);
    await submitSettled(user);
    expect(screen.getByText(MISSING_FAB)).toBeInTheDocument();

    await user.selectOptions(screen.getByLabelText(/^fab$/i), 'munich');

    expect(screen.queryByText(MISSING_FAB)).not.toBeInTheDocument();
  });

  it('Forgets the chosen fab when the dialog is closed and opened again', async () => {
    const user = userEvent.setup();
    const { rerender } = renderDialog();
    await user.selectOptions(screen.getByLabelText(/^fab$/i), 'dresden');
    expect(screen.getByLabelText(/^fab$/i)).toHaveValue('dresden');

    rerender(dialog(false));
    rerender(dialog(true));

    expect(screen.getByLabelText(/^fab$/i)).toHaveValue('');
  });

  it.each([
    ['one fab', ['/fabs/munich']],
    ['no fab', [] as string[]],
  ])('Shows no Fab field and sends no fab for an operator holding %s', async (_label, held) => {
    groups.current = held;
    const user = userEvent.setup();
    renderDialog();

    await fillNameAndCamera(user);
    expect(screen.queryByLabelText(/^fab$/i)).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: /save as draft/i }));

    expect(createDraftMock).toHaveBeenCalledWith({ name: 'Line-1', grid: { rows: 1, cols: 1 }, tiles: TILES });
  });

  it('Neither asks for nor sends a fab when an operator holding two edits a draft', async () => {
    const user = userEvent.setup();
    renderDialog({
      layoutIdentifier: LAYOUT,
      revisionNumber: 2,
      name: 'Rolling Mill',
      grid: { rows: 1, cols: 2 },
      tiles: editDraft().tiles,
    });

    expect(screen.queryByLabelText(/^fab$/i)).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: /save draft/i }));

    expect(editDraftMock).toHaveBeenCalledWith({
      layoutIdentifier: LAYOUT,
      revisionNumber: 2,
      version: 7,
      grid: { rows: 1, cols: 2 },
      tiles: editDraft().tiles,
    });
    expect(createDraftMock).not.toHaveBeenCalled();
  });
});
