import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { cleanup, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { Provider } from 'react-redux';
import { store } from '../../app/store';
import type { LayoutEditTarget } from './LayoutEditorDialog';

const createDraftMock = vi.fn(async () => ({ data: 'noop' }));
const editDraftMock = vi.fn(async (_body: unknown) => ({ data: 2 }));

// Set per test so the error banner can be exercised; the mutation hooks are
// module-level mocks and cannot take arguments.
let createError: unknown = undefined;
let editError: unknown = undefined;
const refetchChainMock = vi.fn();

vi.mock('@smart-sentinel-eye/shared/api/layouts.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/layouts.api')>();
  return {
    ...actual,
    // Real behaviour, not a spy stub: `reset()` clears the module-level error
    // variable it corresponds to, so a test can tell "the wrong mutation's
    // reset ran" from "the right one did" — a `vi.fn()` that does nothing
    // cannot express that distinction (mirrors OverlayEditorDialog.test.tsx).
    useCreateLayoutDraftMutation: () => [
      createDraftMock,
      { isLoading: false, error: createError, reset: vi.fn(() => (createError = undefined)) },
    ],
    useEditDraftRevisionMutation: () => [
      editDraftMock,
      { isLoading: false, error: editError, reset: vi.fn(() => (editError = undefined)) },
    ],
    // The dialog reads the chain back to learn its current version; the page
    // branched a draft just before opening, so the version it held is stale.
    // Both `data` and `currentData` are supplied, set to the SAME object —
    // this mock cannot distinguish the two fields, so it cannot catch a
    // regression back to `data`. That discrimination lives in
    // LayoutEditorDialogChainRetention.test.tsx, which drives the real
    // useGetLayoutQuery instead of mocking it. `currentData` is supplied here
    // only because the component reads it; without it every test in this
    // file would see `currentChain === undefined` and hit FR-002's gate.
    useGetLayoutQuery: () => ({
      data: { layoutIdentifier: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa', version: 7, revisions: [editDraft()] },
      currentData: { layoutIdentifier: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa', version: 7, revisions: [editDraft()] },
      isLoading: false,
      isError: false,
      isFetching: false,
      refetch: refetchChainMock,
    }),
  };
});

const CAMERA_A = '11111111-1111-1111-1111-111111111111';
const CAMERA_B = '22222222-2222-2222-2222-222222222222';
const OVERLAY_X = '55555555-5555-5555-5555-555555555555';

/** The draft the edit tests open on, as the dialog's own read returns it. */
function editDraft() {
  return {
    revisionNumber: 2,
    state: 'Draft',
    gridRows: 1,
    gridCols: 2,
    tiles: [
      { cameraIdentifier: CAMERA_A, overlayIdentifier: OVERLAY_X, row: 0, col: 0, rowSpan: 1, colSpan: 1 },
      { cameraIdentifier: CAMERA_B, overlayIdentifier: null, row: 0, col: 1, rowSpan: 1, colSpan: 1 },
    ],
  };
}

/**
 * Driven per test so the picker's states can be induced rather than waited for.
 * Spec 048's whole subject is what happens when the list is *not* everything,
 * and a fixture that is always complete cannot exercise it.
 */
interface CameraChoicesResult {
  data?: { items: unknown[]; count: number; complete: boolean };
  isLoading: boolean;
  isError: boolean;
}

const COMPLETE_CHOICES: CameraChoicesResult = {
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
};

let cameraChoices: CameraChoicesResult = COMPLETE_CHOICES;

vi.mock('@smart-sentinel-eye/shared/api/cameras.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/cameras.api')>();
  return {
    ...actual,
    useListAllCameraChoicesQuery: () => ({ ...cameraChoices, refetch: vi.fn() }),
  };
});

vi.mock('@smart-sentinel-eye/shared/api/overlays.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/overlays.api')>();
  return {
    ...actual,
    useListOverlaysQuery: () => ({
      data: {
        chains: [],
        published: [
          {
            overlayIdentifier: OVERLAY_X,
            name: 'Line-1 Title',
            revisionNumber: 1,
            elements: [
              {
                kind: 'Text',
                color: '#FFFFFFD9',
                text: 'Production Line 1',
                normalizedX: 0.1,
                normalizedY: 0.1,
                normalizedWidth: 0.3,
                normalizedHeight: 0.08,
                fontSizePx: 32,
              },
            ],
            publishedAt: '2026-05-27T10:00:00Z',
          },
        ],
      },
      isLoading: false,
    }),
  };
});

const { LayoutEditorDialog } = await import('./LayoutEditorDialog');

function renderDialog(editTarget?: LayoutEditTarget, onOpenChange: (open: boolean) => void = () => {}) {
  return render(
    <Provider store={store}>
      <LayoutEditorDialog open={true} onOpenChange={onOpenChange} editTarget={editTarget} />
    </Provider>,
  );
}

describe('LayoutEditorDialog — create', () => {
  beforeEach(() => {
    createDraftMock.mockClear();
    editDraftMock.mockClear();
    refetchChainMock.mockClear();
    createError = undefined;
  });

  it('Starts on a 1×1 grid with a name input and one camera picker', () => {
    renderDialog();
    expect(screen.getByLabelText(/name/i)).toBeInTheDocument();
    expect(screen.getAllByRole('combobox', { name: /camera/i })).toHaveLength(1);
    expect(screen.getByRole('option', { name: 'Line-1-Entrance' })).toBeInTheDocument();
  });

  it('Submits a single-tile wall with the chosen overlay', async () => {
    const user = userEvent.setup();
    renderDialog();

    await user.type(screen.getByLabelText(/name/i), 'Line-1');
    await user.selectOptions(screen.getByRole('combobox', { name: /camera/i }), CAMERA_A);
    await user.selectOptions(screen.getByRole('combobox', { name: /overlay/i }), OVERLAY_X);
    await user.click(screen.getByRole('button', { name: /save as draft/i }));

    expect(createDraftMock).toHaveBeenCalledWith({
      name: 'Line-1',
      grid: { rows: 1, cols: 1 },
      tiles: [{ cameraIdentifier: CAMERA_A, overlayIdentifier: OVERLAY_X, row: 0, col: 0, rowSpan: 1, colSpan: 1 }],
    });
  });

  it('Submits overlayIdentifier=null when "(none)" is selected', async () => {
    const user = userEvent.setup();
    renderDialog();

    await user.type(screen.getByLabelText(/name/i), 'Line-2');
    await user.selectOptions(screen.getByRole('combobox', { name: /camera/i }), CAMERA_A);
    await user.click(screen.getByRole('button', { name: /save as draft/i }));

    expect(createDraftMock).toHaveBeenCalledWith({
      name: 'Line-2',
      grid: { rows: 1, cols: 1 },
      tiles: [{ cameraIdentifier: CAMERA_A, overlayIdentifier: null, row: 0, col: 0, rowSpan: 1, colSpan: 1 }],
    });
  });

  it('Resizing to 1×2 and filling both cells submits two tiles', async () => {
    const user = userEvent.setup();
    renderDialog();

    await user.type(screen.getByLabelText(/name/i), 'Wall');
    await user.click(screen.getByRole('radio', { name: '1×2' }));

    const cameraSelects = screen.getAllByRole('combobox', { name: /camera/i });
    expect(cameraSelects).toHaveLength(2);
    await user.selectOptions(cameraSelects[0]!, CAMERA_A);
    await user.selectOptions(cameraSelects[1]!, CAMERA_B);
    await user.click(screen.getByRole('button', { name: /save as draft/i }));

    expect(createDraftMock).toHaveBeenCalledWith({
      name: 'Wall',
      grid: { rows: 1, cols: 2 },
      tiles: [
        { cameraIdentifier: CAMERA_A, overlayIdentifier: null, row: 0, col: 0, rowSpan: 1, colSpan: 1 },
        { cameraIdentifier: CAMERA_B, overlayIdentifier: null, row: 0, col: 1, rowSpan: 1, colSpan: 1 },
      ],
    });
  });

  it('Drops an empty cell so a sparse 1×2 submits one tile', async () => {
    const user = userEvent.setup();
    renderDialog();

    await user.type(screen.getByLabelText(/name/i), 'Sparse');
    await user.click(screen.getByRole('radio', { name: '1×2' }));

    const cameraSelects = screen.getAllByRole('combobox', { name: /camera/i });
    await user.selectOptions(cameraSelects[0]!, CAMERA_A);
    // Leave cell 2 empty.
    await user.click(screen.getByRole('button', { name: /save as draft/i }));

    expect(createDraftMock).toHaveBeenCalledWith({
      name: 'Sparse',
      grid: { rows: 1, cols: 2 },
      tiles: [{ cameraIdentifier: CAMERA_A, overlayIdentifier: null, row: 0, col: 0, rowSpan: 1, colSpan: 1 }],
    });
  });

  it('Rejects a wall with no populated cell (at least one tile required)', async () => {
    const user = userEvent.setup();
    renderDialog();

    await user.type(screen.getByLabelText(/name/i), 'Empty');
    await user.click(screen.getByRole('button', { name: /save as draft/i }));

    expect(await screen.findByText(/at least one tile/i)).toBeInTheDocument();
    expect(createDraftMock).not.toHaveBeenCalled();
  });

  it('Takes the missing-tile error back once a tile has a camera', async () => {
    const user = userEvent.setup();
    renderDialog();
    await user.type(screen.getByLabelText(/name/i), 'Empty');
    await user.click(screen.getByRole('button', { name: /save as draft/i }));
    await screen.findByText(/at least one tile/i);

    await user.click(screen.getByRole('radio', { name: '1×2' }));
    expect(screen.getByText(/at least one tile/i)).toBeInTheDocument();
    await user.selectOptions(screen.getAllByRole('combobox', { name: /camera/i })[0]!, CAMERA_A);

    await waitFor(() => expect(screen.queryByText(/at least one tile/i)).not.toBeInTheDocument());
  });

  it('Takes the missing-tile error back once a larger grid brings a tile with a camera back', async () => {
    const user = userEvent.setup();
    renderDialog();
    await user.type(screen.getByLabelText(/name/i), 'Empty');
    await user.click(screen.getByRole('radio', { name: '1×2' }));
    await user.selectOptions(screen.getAllByRole('combobox', { name: /camera/i })[1]!, CAMERA_A);
    await user.click(screen.getByRole('radio', { name: '1×1' }));
    await user.click(screen.getByRole('button', { name: /save as draft/i }));
    await screen.findByText(/at least one tile/i);

    await user.click(screen.getByRole('radio', { name: '1×2' }));

    await waitFor(() => expect(screen.queryByText(/at least one tile/i)).not.toBeInTheDocument());
  });

  it('Surfaces a validation error when the name is blank', async () => {
    const user = userEvent.setup();
    renderDialog();

    await user.selectOptions(screen.getByRole('combobox', { name: /camera/i }), CAMERA_A);
    await user.click(screen.getByRole('button', { name: /save as draft/i }));
    expect(await screen.findByText(/name is required/i)).toBeInTheDocument();
    expect(createDraftMock).not.toHaveBeenCalled();
  });

  /**
   * Issue #2371, phase-6 review. `createState.reset()` in the close effect
   * (`LayoutEditorDialog.tsx:104`) was pinned by nothing — the reviewer
   * deleted it and the whole `management-web` suite stayed green. The split
   * mocks this issue added (`createError`/`editError`, each with a
   * behavioural reset) are what make that half expressible for the first
   * time, so it is closed alongside the edit half rather than filed.
   *
   * This create-mode instance never carries an `editTarget`, so there is no
   * A→B draft to distinguish — the shape is simply "the banner does not
   * outlive a close", proved by deleting `createState.reset()` in isolation
   * (see the phase-4a report for that counterfactual run).
   */
  it('Does not carry a refused layout create banner over to the next open after closing', async () => {
    createError = {
      status: 409,
      data: { title: 'LAYOUT_NAME_TAKEN', detail: "A layout named 'Line-1' already exists." },
    };
    const { rerender } = renderDialog();
    expect(await screen.findByRole('alert')).toBeInTheDocument();

    // Close — LayoutsPage.tsx drives this instance's `open` on its own; it
    // never carries an `editTarget` to fall in step with.
    rerender(
      <Provider store={store}>
        <LayoutEditorDialog open={false} onOpenChange={() => {}} />
      </Provider>,
    );

    // Reopen for a fresh draft.
    rerender(
      <Provider store={store}>
        <LayoutEditorDialog open={true} onOpenChange={() => {}} />
      </Provider>,
    );

    expect(screen.queryByRole('alert')).toBeNull();
  });

  describe.each([
    [
      'Cancel',
      async (user: ReturnType<typeof userEvent.setup>) => user.click(screen.getByRole('button', { name: 'Cancel' })),
    ],
    ['Escape', async (user: ReturnType<typeof userEvent.setup>) => user.keyboard('{Escape}')],
  ])('Closing with %s', (_path, dismiss) => {
    it('Closes at once while nothing was changed', async () => {
      const user = userEvent.setup();
      const onOpenChange = vi.fn();
      renderDialog(undefined, onOpenChange);

      await dismiss(user);

      expect(screen.queryByRole('alertdialog')).toBeNull();
      expect(onOpenChange).toHaveBeenCalledExactlyOnceWith(false);
    });

    it('Asks first when something was changed, and keeps it when the operator stays', async () => {
      const user = userEvent.setup();
      const onOpenChange = vi.fn();
      renderDialog(undefined, onOpenChange);
      await user.type(screen.getByLabelText('Name'), 'Line 3');

      await dismiss(user);
      const question = await screen.findByRole('alertdialog', { name: 'Discard unsaved changes?' });
      expect(onOpenChange).not.toHaveBeenCalled();
      await user.click(within(question).getByRole('button', { name: 'Keep editing' }));

      await waitFor(() => expect(screen.queryByRole('alertdialog')).toBeNull());
      expect(onOpenChange).not.toHaveBeenCalled();
      expect(screen.getByLabelText('Name')).toHaveValue('Line 3');
    });

    it('Starts the next new layout empty after the changes were discarded', async () => {
      const user = userEvent.setup();
      const onOpenChange = vi.fn();
      const { rerender } = renderDialog(undefined, onOpenChange);
      await user.type(screen.getByLabelText('Name'), 'Line 3');

      await dismiss(user);
      await user.click(await screen.findByRole('button', { name: 'Discard changes' }));
      expect(onOpenChange).toHaveBeenCalledExactlyOnceWith(false);
      for (const open of [false, true]) {
        rerender(
          <Provider store={store}>
            <LayoutEditorDialog open={open} onOpenChange={onOpenChange} />
          </Provider>,
        );
      }

      expect(screen.queryByRole('alertdialog')).toBeNull();
      expect(screen.getByLabelText('Name')).toHaveValue('');
    });
  });
});

describe('LayoutEditorDialog — edit', () => {
  const editTarget: LayoutEditTarget = {
    layoutIdentifier: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
    revisionNumber: 2,
    name: 'Rolling Mill',
    grid: { rows: 1, cols: 2 },
    tiles: [
      { cameraIdentifier: CAMERA_A, overlayIdentifier: OVERLAY_X, row: 0, col: 0, rowSpan: 1, colSpan: 1 },
      { cameraIdentifier: CAMERA_B, overlayIdentifier: null, row: 0, col: 1, rowSpan: 1, colSpan: 1 },
    ],
  };

  beforeEach(() => {
    createDraftMock.mockClear();
    editDraftMock.mockClear();
    refetchChainMock.mockClear();
    createError = undefined;
    editError = undefined;
  });

  it('Pre-loads the branched draft grid + tiles and PATCHes on save', async () => {
    const user = userEvent.setup();
    renderDialog(editTarget);

    // No name input in edit mode (the chain name is kept).
    expect(screen.queryByLabelText(/name/i)).not.toBeInTheDocument();
    const cameraSelects = screen.getAllByRole('combobox', { name: /camera/i });
    expect(cameraSelects).toHaveLength(2);
    expect(cameraSelects[0]!).toHaveValue(CAMERA_A);
    expect(cameraSelects[1]!).toHaveValue(CAMERA_B);

    await user.click(screen.getByRole('button', { name: /save draft/i }));

    expect(editDraftMock).toHaveBeenCalledWith({
      layoutIdentifier: editTarget.layoutIdentifier,
      revisionNumber: 2,
      version: 7,
      grid: { rows: 1, cols: 2 },
      tiles: [
        { cameraIdentifier: CAMERA_A, overlayIdentifier: OVERLAY_X, row: 0, col: 0, rowSpan: 1, colSpan: 1 },
        { cameraIdentifier: CAMERA_B, overlayIdentifier: null, row: 0, col: 1, rowSpan: 1, colSpan: 1 },
      ],
    });
    expect(createDraftMock).not.toHaveBeenCalled();
  });

  it('Lets the operator swap a tile camera before saving', async () => {
    const user = userEvent.setup();
    renderDialog(editTarget);

    const cameraSelects = screen.getAllByRole('combobox', { name: /camera/i });
    await user.selectOptions(cameraSelects[1]!, CAMERA_A);
    await user.click(screen.getByRole('button', { name: /save draft/i }));

    const body = editDraftMock.mock.calls[0]![0] as { tiles: Array<{ cameraIdentifier: string }> };
    expect(body.tiles[1]!.cameraIdentifier).toBe(CAMERA_A);
  });

  /**
   * Issue #2371. `LayoutsPage.tsx:335` drives this dialog's edit instance as
   * `open={editTarget !== undefined}`, so `isEdit` and `open` fall together on
   * close — not an unmount and a fresh mount, but the same component driven
   * A → undefined → B. `LayoutEditorDialog.tsx:92`'s close effect selects the
   * mutation state to reset by `isEdit`, which by the time the effect runs is
   * already `false`, so it resets `createState` and never `editState`. A
   * refused edit's banner then survives into the next open, on a different
   * draft, where the offered Reload cannot even address it (it refetches the
   * new draft's chain).
   */
  it('Does not carry a refused layout edit banner over to a different draft after closing', async () => {
    editError = {
      status: 409,
      data: { title: 'LAYOUT_REVISION_NOT_DRAFT', detail: 'Revision 2 of Rolling Mill is no longer a draft.' },
    };
    const { rerender } = renderDialog(editTarget);
    expect(await screen.findByRole('alert')).toBeInTheDocument();

    // Close — `open` and `editTarget` fall together, as LayoutsPage.tsx
    // always drives them.
    rerender(
      <Provider store={store}>
        <LayoutEditorDialog open={false} onOpenChange={() => {}} editTarget={undefined} />
      </Provider>,
    );

    const OTHER_TARGET: LayoutEditTarget = {
      layoutIdentifier: 'cccccccc-cccc-cccc-cccc-cccccccccccc',
      revisionNumber: 4,
      name: 'Furnace Hall',
      grid: { rows: 1, cols: 1 },
      tiles: [{ cameraIdentifier: CAMERA_B, overlayIdentifier: null, row: 0, col: 0, rowSpan: 1, colSpan: 1 }],
    };
    // Reopen on an unrelated draft that was never refused.
    rerender(
      <Provider store={store}>
        <LayoutEditorDialog open={true} onOpenChange={() => {}} editTarget={OTHER_TARGET} />
      </Provider>,
    );

    // B's form must actually have seeded before the alert is asked about — a
    // rerender that silently did not take could otherwise pass vacuously.
    expect(await screen.findByRole('combobox', { name: /camera/i })).toHaveValue(CAMERA_B);
    expect(screen.queryByRole('alert')).toBeNull();
  });
});

/**
 * Spec 012 T050. The dialog previously rendered "Could not save the layout.
 * Try again." for every failure — including a 409, where retrying resubmits
 * the same stale intent over whoever wrote in between. That is the overwrite
 * ADR-0113 exists to prevent, recommended by the UI itself.
 */
describe('Conflict copy (spec 012 T050)', () => {
  const editTarget: LayoutEditTarget = {
    layoutIdentifier: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
    revisionNumber: 2,
    name: 'Cnc-Hall',
    grid: { rows: 1, cols: 1 },
    tiles: [{ cameraIdentifier: CAMERA_B, overlayIdentifier: null, row: 0, col: 0, rowSpan: 1, colSpan: 1 }],
  };

  beforeEach(() => {
    refetchChainMock.mockClear();
    createError = undefined;
    editError = undefined;
  });

  function staleConflict() {
    return {
      status: 409,
      data: {
        title: 'LAYOUT_REVISION_STALE',
        detail: 'Layout has changed since version 7 (now 8). Re-read it and reapply the change.',
      },
    };
  }

  it('Tells the operator to reload rather than retry when the revision moved', async () => {
    editError = staleConflict();
    renderDialog(editTarget);

    const alert = await screen.findByRole('alert');
    expect(alert.textContent).toContain('Re-read');
    expect(alert.textContent).not.toContain('Try again');
  });

  it('Refetches the chain when the operator reloads, so the resubmitted version is current', async () => {
    editError = staleConflict();
    const user = userEvent.setup();
    renderDialog(editTarget);

    await user.click(screen.getByRole('button', { name: /reload/i }));

    expect(refetchChainMock).toHaveBeenCalledTimes(1);
  });

  // A name collision is the other 409 this dialog can produce, and there
  // retrying *is* the right advice — with a different name. Keying the copy on
  // the status alone would have handed the operator a reload prompt instead.
  it('Keeps retry wording, and offers no reload, for a name collision', async () => {
    createError = {
      status: 409,
      data: { title: 'LAYOUT_NAME_TAKEN', detail: "A layout named 'Cnc-Hall' already exists." },
    };
    renderDialog();

    const alert = await screen.findByRole('alert');
    expect(alert.textContent).toContain('already exists');
    expect(screen.queryByRole('button', { name: /reload/i })).toBeNull();
  });
});

/**
 * Spec 048 US1 — the picker stops being silent.
 *
 * <p>
 * <b>Every case here induces an incomplete list before asserting anything.</b>
 * A fixture whose list is always complete passes with the notice deleted, and
 * one whose list is always truncated passes with the notice hard-coded. Both
 * directions are asserted for that reason.
 * </p>
 */
describe('The camera picker says what it is not showing (spec 048 US1)', () => {
  afterEach(() => {
    cameraChoices = COMPLETE_CHOICES;
  });

  function truncated(shown: number, total: number): CameraChoicesResult {
    return {
      data: {
        items: Array.from({ length: shown }, (_unused, index) => ({
          cameraIdentifier: `cam-${String(index).padStart(4, '0')}`,
          name: `Camera ${String(index).padStart(4, '0')}`,
          rtspUrl: 'rtsp://10.0.5.1/h264',
          registeredAt: '2026-05-25T10:00:00Z',
        })),
        count: total,
        complete: false,
      },
      isLoading: false,
      isError: false,
    };
  }

  /**
   * **The core claim.** Both numbers, because "some cameras may not be shown"
   * tells an operator nothing they can act on.
   */
  it('States how many cameras are shown and how many exist', async () => {
    cameraChoices = truncated(1_000, 1_200);
    renderDialog();

    const notice = await screen.findByText(/Showing 1000 of 1200 cameras/i);
    expect(notice).toBeInTheDocument();
  });

  /**
   * **The assertion that gives the notice meaning.** One that is always present
   * carries no information, and operators learn to ignore it.
   */
  it('Says nothing at all when every camera is offered', async () => {
    cameraChoices = COMPLETE_CHOICES;
    renderDialog();

    await screen.findByLabelText(/^Camera$/i);
    expect(screen.queryByText(/Showing \d+ of \d+ cameras/i)).not.toBeInTheDocument();
  });

  /**
   * Painted is not announced. Without the association a screen-reader user
   * tabbing into the select hears the label and nothing about the list being
   * incomplete — which is the population most harmed by a silently short list.
   */
  it('Announces the notice on the camera control, not merely beside it', async () => {
    cameraChoices = truncated(1_000, 1_200);
    renderDialog();

    const select = await screen.findByLabelText(/^Camera$/i);
    const describedBy = select.getAttribute('aria-describedby');
    expect(describedBy, 'the select must point at the notice').not.toBeNull();
    expect(document.getElementById(describedBy as string)).toHaveTextContent(/Showing 1000 of 1200/i);
  });

  it('Leaves the camera control undescribed when there is nothing to say', async () => {
    cameraChoices = COMPLETE_CHOICES;
    renderDialog();

    const select = await screen.findByLabelText(/^Camera$/i);
    expect(select.getAttribute('aria-describedby')).toBeNull();
  });
});

/**
 * Spec 048 FR-003 — three states that used to render identically.
 *
 * <p>
 * An operator who cannot tell "this fab has no cameras" from "the request
 * failed" goes looking for the wrong problem. It is the same class of defect as
 * the silent truncation: a state rendered as a different, more innocent one.
 * </p>
 */
describe('An empty camera picker says why it is empty (spec 048 FR-003)', () => {
  afterEach(() => {
    cameraChoices = COMPLETE_CHOICES;
  });

  it('Distinguishes a fab with no cameras from a list that could not be retrieved', async () => {
    cameraChoices = { data: { items: [], count: 0, complete: true }, isLoading: false, isError: false };
    renderDialog();
    expect(await screen.findByText(/No cameras in this fab/i)).toBeInTheDocument();

    cleanup();
    cameraChoices = { data: undefined, isLoading: false, isError: true };
    renderDialog();
    expect(await screen.findByText(/Camera list unavailable/i)).toBeInTheDocument();
  });

  it('Says it is still loading rather than claiming the fab is empty', async () => {
    cameraChoices = { data: undefined, isLoading: true, isError: false };
    renderDialog();

    expect(await screen.findByText(/Loading cameras/i)).toBeInTheDocument();
    expect(screen.queryByText(/No cameras in this fab/i)).not.toBeInTheDocument();
  });
});

/**
 * Spec 048 US2 — every camera is reachable.
 *
 * <p>
 * Complements the paging tests rather than repeating them. Those prove which
 * camera survives a page boundary; these prove the dialog offers what it was
 * handed and does not lose a selection when the list grows underneath.
 * </p>
 */
describe('Every camera in the fab can be put on a tile (spec 048 US2)', () => {
  afterEach(() => {
    cameraChoices = COMPLETE_CHOICES;
  });

  function fullFab(total: number): CameraChoicesResult {
    return {
      data: {
        items: Array.from({ length: total }, (_unused, index) => ({
          cameraIdentifier: `cam-${String(index).padStart(4, '0')}`,
          name: `Camera ${String(index).padStart(4, '0')}`,
          rtspUrl: 'rtsp://10.0.5.1/h264',
          registeredAt: '2026-05-25T10:00:00Z',
        })),
        count: total,
        complete: true,
      },
      isLoading: false,
      isError: false,
    };
  }

  /**
   * 250 is the production target and the number the picker failed at. The
   * alphabetically last camera is the one a single fifty-row request could
   * never reach, so asserting only the option count would pass against the
   * defect.
   */
  it('Offers all 250 cameras of a full fab, including the last', async () => {
    cameraChoices = fullFab(250);
    renderDialog();

    const select = await screen.findByLabelText(/^Camera$/i);
    const options = within(select).getAllByRole('option');
    // 250 cameras plus the '(empty cell)' placeholder.
    expect(options).toHaveLength(251);
    expect(within(select).getByRole('option', { name: 'Camera 0249' })).toBeInTheDocument();
  });

  /**
   * FR-011. The list arriving or growing must not cost an operator a choice
   * they already made — which is why the option list keeps the shape it had
   * rather than being restructured around paging.
   */
  it('Keeps a selection already made when the list grows underneath it', async () => {
    cameraChoices = fullFab(250);
    const view = renderDialog();

    const select = await screen.findByLabelText(/^Camera$/i);
    await userEvent.selectOptions(select, 'cam-0100');
    expect(select).toHaveValue('cam-0100');

    // The list grows under the open dialog, as a concurrent registration does.
    cameraChoices = fullFab(400);
    view.rerender(
      <Provider store={store}>
        <LayoutEditorDialog open={true} onOpenChange={() => {}} />
      </Provider>,
    );

    const grown = await screen.findByLabelText(/^Camera$/i);
    expect(grown, 'the choice survives the list being extended').toHaveValue('cam-0100');
  });
});

/**
 * Spec 048, found in review — the camera list arrives *after* the dialog mounts,
 * which is what happens on every real load.
 *
 * <p>
 * The field is written once at mount, when the only option is the placeholder,
 * and a select cannot carry a value with no matching option. Nothing re-applied
 * it, so the edit dialog showed every populated tile as "(empty cell)". An
 * operator would read that as an unassigned wall — and saving re-sent the
 * cameras it had not shown them, because form state kept what the DOM lost.
 * </p>
 *
 * <p>
 * <b>Every existing test mocked the list as already resolved at first render</b>,
 * which is the one ordering that hides this. The suite was green throughout.
 * </p>
 */
describe("The picker shows a tile's camera when the list arrives late (spec 048)", () => {
  const target: LayoutEditTarget = {
    layoutIdentifier: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
    revisionNumber: 2,
    name: 'Rolling Mill',
    grid: { rows: 1, cols: 2 },
    tiles: [
      { cameraIdentifier: CAMERA_A, overlayIdentifier: OVERLAY_X, row: 0, col: 0, rowSpan: 1, colSpan: 1 },
      { cameraIdentifier: CAMERA_B, overlayIdentifier: null, row: 0, col: 1, rowSpan: 1, colSpan: 1 },
    ],
  };

  afterEach(() => {
    cameraChoices = COMPLETE_CHOICES;
  });

  it("Still shows both tiles' cameras once the options resolve", async () => {
    // Induced: the list is *not* there at mount. Starting from a resolved list
    // is the ordering that hid this defect, so a test that does it proves
    // nothing about the case that actually happens.
    cameraChoices = { data: undefined, isLoading: true, isError: false };
    const view = renderDialog(target);

    cameraChoices = COMPLETE_CHOICES;
    view.rerender(
      <Provider store={store}>
        <LayoutEditorDialog open={true} onOpenChange={() => {}} editTarget={target} />
      </Provider>,
    );

    const selects = await screen.findAllByLabelText(/^Camera$/i);
    expect(selects[0], 'the first tile keeps its camera').toHaveValue(CAMERA_A);
    expect(selects[1], 'and so does the second').toHaveValue(CAMERA_B);
  });
});

/**
 * Spec 048, found in review — three ways the picker could still mislead.
 */
describe('The picker does not mislead about what it is showing (spec 048, review)', () => {
  afterEach(() => {
    cameraChoices = COMPLETE_CHOICES;
  });

  /**
   * A failed refetch does not discard the cameras already held, so "camera list
   * unavailable" could sit at the top of a full dropdown.
   */
  it('Does not claim the list is unavailable while showing a full one', async () => {
    cameraChoices = { data: COMPLETE_CHOICES.data, isLoading: false, isError: true };
    renderDialog();

    await screen.findByLabelText(/^Camera$/i);
    expect(screen.queryByText(/Camera list unavailable/i)).not.toBeInTheDocument();
  });

  /**
   * Names are unique only within a fab, and this picker spans every fab the
   * operator holds. Sorting by name puts collisions side by side, so without a
   * qualifier an operator sees two identical options and cannot tell which wall
   * they are building.
   */
  it('Distinguishes two cameras that share a name across fabs', async () => {
    cameraChoices = {
      data: {
        items: [
          {
            cameraIdentifier: 'a',
            name: 'Line-1-Entrance',
            fab: 'Fab-A',
            rtspUrl: 'rtsp://x',
            registeredAt: '2026-01-01T00:00:00Z',
          },
          {
            cameraIdentifier: 'b',
            name: 'Line-1-Entrance',
            fab: 'Fab-B',
            rtspUrl: 'rtsp://y',
            registeredAt: '2026-01-01T00:00:00Z',
          },
          {
            cameraIdentifier: 'c',
            name: 'Line-2-Exit',
            fab: 'Fab-A',
            rtspUrl: 'rtsp://z',
            registeredAt: '2026-01-01T00:00:00Z',
          },
        ],
        count: 3,
        complete: true,
      },
      isLoading: false,
      isError: false,
    };
    renderDialog();

    const select = await screen.findByLabelText(/^Camera$/i);
    expect(within(select).getByRole('option', { name: 'Line-1-Entrance (Fab-A)' })).toBeInTheDocument();
    expect(within(select).getByRole('option', { name: 'Line-1-Entrance (Fab-B)' })).toBeInTheDocument();
    // The unambiguous one is left alone: qualifying all 250 would be noise in
    // the common case of an operator holding a single fab.
    expect(within(select).getByRole('option', { name: 'Line-2-Exit' })).toBeInTheDocument();
  });

  /**
   * The gap between shown and total can come from a camera retired between
   * requests, not only from the page bound. Telling an operator "the rest cannot
   * be chosen" would be wrong in that case, and a notice that overclaims is how
   * a notice stops being believed.
   */
  it('States the two numbers without claiming why they differ', async () => {
    cameraChoices = {
      data: { items: COMPLETE_CHOICES.data?.items ?? [], count: 3, complete: false },
      isLoading: false,
      isError: false,
    };
    renderDialog();

    expect(await screen.findByText(/Showing 2 of 3 cameras\./i)).toBeInTheDocument();
    expect(screen.queryByText(/cannot be chosen/i)).not.toBeInTheDocument();
  });
});
