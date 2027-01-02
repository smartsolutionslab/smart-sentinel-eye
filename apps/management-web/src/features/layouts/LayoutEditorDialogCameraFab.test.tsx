import { describe, it, expect, vi, beforeEach } from 'vitest';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { Provider } from 'react-redux';
import { store } from '../../app/store';
import type { LayoutEditTarget } from './LayoutEditorDialog';

const groups = vi.hoisted(() => ({ current: [] as string[] }));
const cameraQueryArgs = vi.hoisted(() => [] as unknown[]);
const editState = vi.hoisted(() => ({ current: {} as { error?: unknown; originalArgs?: unknown } }));

vi.mock('react-oidc-context', () => ({
  useAuth: () => ({ user: { profile: { groups: groups.current } } }),
}));

const { LAYOUT, MUNICH_CAMERA, DRESDEN_CAMERA } = vi.hoisted(() => ({
  LAYOUT: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
  MUNICH_CAMERA: '11111111-1111-1111-1111-111111111111',
  DRESDEN_CAMERA: '22222222-2222-2222-2222-222222222222',
}));

vi.mock('@smart-sentinel-eye/shared/api/layouts.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/layouts.api')>();
  const chain = {
    layoutIdentifier: LAYOUT,
    fab: 'dresden',
    version: 7,
    revisions: [{ revisionNumber: 2, state: 'Draft', gridRows: 1, gridCols: 1, tiles: [] }],
  };
  return {
    ...actual,
    useCreateLayoutDraftMutation: () => [vi.fn(), { isLoading: false, reset: vi.fn() }],
    useEditDraftRevisionMutation: () => [vi.fn(), { isLoading: false, reset: vi.fn(), ...editState.current }],
    useGetLayoutQuery: () => ({
      data: chain,
      currentData: chain,
      isLoading: false,
      isError: false,
      isFetching: false,
      refetch: vi.fn(),
    }),
  };
});

// Answers with both fabs whatever it is asked, as the list held for the previous argument does.
vi.mock('@smart-sentinel-eye/shared/api/cameras.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/cameras.api')>();
  const data = {
    items: [
      { cameraIdentifier: MUNICH_CAMERA, fab: 'munich', name: 'Munich-Line' },
      { cameraIdentifier: DRESDEN_CAMERA, fab: 'dresden', name: 'Dresden-Line' },
    ],
    count: 2,
    complete: true,
  };
  return {
    ...actual,
    useListAllCameraChoicesQuery: (arg: unknown) => {
      cameraQueryArgs.push(arg);
      return { data, isLoading: false, isError: false };
    },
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

function renderDialog(editTarget?: LayoutEditTarget) {
  return render(
    <Provider store={store}>
      <LayoutEditorDialog open onOpenChange={() => {}} editTarget={editTarget} />
    </Provider>,
  );
}

const cameraSelect = () => screen.getByRole('combobox', { name: /camera/i });
const offeredCameras = () =>
  Array.from(cameraSelect().querySelectorAll('option'))
    .map((option) => option.value)
    .filter((value) => value !== '');

describe('LayoutEditorDialog cameras of the layout fab', () => {
  beforeEach(() => {
    groups.current = ['/fabs/munich', '/fabs/dresden'];
    cameraQueryArgs.length = 0;
    editState.current = {};
  });

  it('A new layout is offered only the cameras of the chosen fab', async () => {
    const user = userEvent.setup();
    renderDialog();

    await user.selectOptions(screen.getByLabelText(/^fab$/i), 'dresden');

    expect(cameraQueryArgs.at(-1)).toMatchObject({ fabId: 'dresden' });
    expect(offeredCameras()).toEqual([DRESDEN_CAMERA]);
  });

  it('A camera of another fab is taken off its tile when the fab is chosen', async () => {
    const user = userEvent.setup();
    renderDialog();
    await user.selectOptions(cameraSelect(), MUNICH_CAMERA);

    await user.selectOptions(screen.getByLabelText(/^fab$/i), 'dresden');

    expect(cameraSelect()).toHaveValue('');
  });

  it('A camera of another fab does not come back with a larger grid once the fab is chosen', async () => {
    const user = userEvent.setup();
    renderDialog();
    await user.click(screen.getByRole('radio', { name: '1×2' }));
    await user.selectOptions(screen.getAllByRole('combobox', { name: /camera/i })[1]!, MUNICH_CAMERA);
    await user.click(screen.getByRole('radio', { name: '1×1' }));

    await user.selectOptions(screen.getByLabelText(/^fab$/i), 'dresden');
    await user.click(screen.getByRole('radio', { name: '1×2' }));

    expect(screen.getAllByRole('combobox', { name: /camera/i })[1]).toHaveValue('');
  });

  it('A camera of the chosen fab stays on its tile', async () => {
    const user = userEvent.setup();
    renderDialog();
    await user.selectOptions(cameraSelect(), DRESDEN_CAMERA);

    await user.selectOptions(screen.getByLabelText(/^fab$/i), 'dresden');

    expect(cameraSelect()).toHaveValue(DRESDEN_CAMERA);
  });

  it('An edited layout is offered only the cameras of its own fab', () => {
    renderDialog({
      layoutIdentifier: LAYOUT,
      revisionNumber: 2,
      name: 'Rolling Mill',
      grid: { rows: 1, cols: 1 },
      tiles: [],
    });

    expect(cameraQueryArgs.at(-1)).toMatchObject({ fabId: 'dresden' });
    expect(offeredCameras()).toEqual([DRESDEN_CAMERA]);
  });

  it('A save refused for a retired camera names its tile', () => {
    const retired = '33333333-3333-3333-3333-333333333333';
    editState.current = {
      error: {
        status: 400,
        data: {
          title: 'LAYOUT_TILE_CAMERA_OUTSIDE_FAB',
          detail: `These cameras are not available in fab 'dresden': ${retired}.`,
        },
      },
      originalArgs: { tiles: [{ row: 0, col: 0, cameraIdentifier: retired }] },
    };
    renderDialog({
      layoutIdentifier: LAYOUT,
      revisionNumber: 2,
      name: 'Rolling Mill',
      grid: { rows: 1, cols: 1 },
      tiles: [],
    });

    expect(screen.getByText(/camera on tile 1,1 is retired/)).toBeInTheDocument();
  });
});
