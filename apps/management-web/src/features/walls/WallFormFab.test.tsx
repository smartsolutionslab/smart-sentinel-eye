import { describe, it, expect, vi, beforeEach } from 'vitest';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { Provider } from 'react-redux';
import { store } from '../../app/store';

const groups = vi.hoisted(() => ({ current: [] as string[] }));

vi.mock('react-oidc-context', () => ({
  useAuth: () => ({ user: { profile: { groups: groups.current } } }),
}));

const createWallMock = vi.fn(async (_input: unknown) => ({ data: 'wall-1' }));
const listLayoutsMock = vi.fn();

vi.mock('@smart-sentinel-eye/shared/api/walls.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/walls.api')>();
  return {
    ...actual,
    useCreateWallMutation: () => [createWallMock, { isLoading: false, error: undefined, reset: vi.fn() }],
  };
});

vi.mock('@smart-sentinel-eye/shared/api/layouts.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/layouts.api')>();
  return {
    ...actual,
    useListLayoutsQuery: (...args: unknown[]) => listLayoutsMock(...args),
  };
});

const { WallForm } = await import('./WallForm');

function publishedLayout(layoutIdentifier: string, name: string, fab = 'dresden') {
  return {
    layoutIdentifier,
    fab,
    name,
    revisionNumber: 1,
    gridRows: 1,
    gridCols: 1,
    tiles: [],
    publishedAt: '2026-09-26T10:00:00Z',
  };
}

function renderForm() {
  return render(
    <Provider store={store}>
      <WallForm />
    </Provider>,
  );
}

async function fillNameAndScenes(user: ReturnType<typeof userEvent.setup>) {
  await user.type(screen.getByLabelText(/^name$/i), 'Line 3 rotation');
  await user.click(screen.getByRole('checkbox', { name: /layout a/i }));
  await user.click(screen.getByRole('checkbox', { name: /layout b/i }));
}

// A submit settles one of two ways: the wall is created, or the form says why not.
async function submitSettled(user: ReturnType<typeof userEvent.setup>) {
  await user.click(screen.getByRole('button', { name: /save/i }));
  await waitFor(() =>
    expect(createWallMock.mock.calls.length > 0 || screen.queryByText(MISSING_FAB) !== null).toBe(true),
  );
}

const MISSING_FAB = 'Choose which fab this wall belongs to.';

describe('WallForm for an operator holding two fabs', () => {
  beforeEach(() => {
    groups.current = ['/fabs/munich', '/fabs/dresden'];
    createWallMock.mockClear();
    listLayoutsMock.mockReset().mockReturnValue({
      data: {
        chains: [],
        published: [publishedLayout('a', 'Layout A'), publishedLayout('b', 'Layout B')],
      },
      isLoading: false,
    });
  });

  it('Asks an operator holding two fabs which fab the wall belongs to, offering only theirs', () => {
    renderForm();

    const select = screen.getByLabelText(/^fab$/i);
    const options = Array.from(select.querySelectorAll('option'))
      .map((option) => option.value)
      .filter((value) => value !== '');
    expect(options).toEqual(['dresden', 'munich']);
  });

  it('Refuses to save a wall with no fab chosen for an operator holding two', async () => {
    const user = userEvent.setup();
    renderForm();

    await fillNameAndScenes(user);
    await submitSettled(user);

    expect(createWallMock).not.toHaveBeenCalled();
    expect(screen.getByText(MISSING_FAB)).toBeInTheDocument();
  });

  it('Moves focus to the Fab select when a save is refused for a missing fab', async () => {
    const user = userEvent.setup();
    renderForm();

    await fillNameAndScenes(user);
    await submitSettled(user);

    expect(screen.getByLabelText(/^fab$/i)).toHaveFocus();
    expect(screen.getByLabelText(/^fab$/i)).toHaveAccessibleDescription(MISSING_FAB);
  });

  it('Sends the chosen fab with the new wall', async () => {
    const user = userEvent.setup();
    renderForm();

    await fillNameAndScenes(user);
    await user.selectOptions(screen.getByLabelText(/^fab$/i), 'dresden');
    await user.click(screen.getByRole('button', { name: /save/i }));

    expect(createWallMock).toHaveBeenCalledWith({
      name: 'Line 3 rotation',
      scenes: ['a', 'b'],
      fabId: 'dresden',
    });
  });

  it('Clears the missing-fab message as soon as a fab is chosen', async () => {
    const user = userEvent.setup();
    renderForm();

    await fillNameAndScenes(user);
    await submitSettled(user);
    expect(screen.getByText(MISSING_FAB)).toBeInTheDocument();

    await user.selectOptions(screen.getByLabelText(/^fab$/i), 'munich');

    expect(screen.queryByText(MISSING_FAB)).not.toBeInTheDocument();
  });

  describe('with layouts from both fabs', () => {
    beforeEach(() => {
      listLayoutsMock.mockReturnValue({
        data: {
          chains: [],
          published: [
            publishedLayout('a', 'Layout A'),
            publishedLayout('b', 'Layout B'),
            publishedLayout('m', 'Layout M', 'munich'),
          ],
        },
        isLoading: false,
      });
    });

    it('Offers only the layouts of the chosen fab', async () => {
      const user = userEvent.setup();
      renderForm();

      await user.selectOptions(screen.getByLabelText(/^fab$/i), 'dresden');

      expect(screen.getAllByRole('checkbox').map((box) => box.closest('label')?.textContent)).toEqual([
        'Layout A',
        'Layout B',
      ]);
    });

    it('Takes back a scene picked from another fab once the fab is chosen, and keeps the rest in order', async () => {
      const user = userEvent.setup();
      renderForm();

      await user.type(screen.getByLabelText(/^name$/i), 'Line 3 rotation');
      for (const name of [/layout b/i, /layout m/i, /layout a/i]) {
        await user.click(screen.getByRole('checkbox', { name }));
      }
      await user.selectOptions(screen.getByLabelText(/^fab$/i), 'dresden');
      await user.click(screen.getByRole('button', { name: /save/i }));

      await waitFor(() =>
        expect(createWallMock).toHaveBeenCalledWith({
          name: 'Line 3 rotation',
          scenes: ['b', 'a'],
          fabId: 'dresden',
        }),
      );
    });

    it('Asks for more published layouts when the chosen fab has too few', async () => {
      const user = userEvent.setup();
      renderForm();

      await user.selectOptions(screen.getByLabelText(/^fab$/i), 'munich');

      expect(screen.getByText('Publish at least two layouts before creating a wall.')).toBeInTheDocument();
    });
  });

  it.each([
    ['one fab', ['/fabs/munich']],
    ['no fab', [] as string[]],
  ])('Shows no Fab field and sends no fab for an operator holding %s', async (_label, held) => {
    groups.current = held;
    const user = userEvent.setup();
    renderForm();

    await fillNameAndScenes(user);
    expect(screen.queryByLabelText(/^fab$/i)).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: /save/i }));

    expect(createWallMock).toHaveBeenCalledWith({ name: 'Line 3 rotation', scenes: ['a', 'b'] });
  });

  it('Tells two layouts of the same name in two fabs apart, in the choice and in the scene order', async () => {
    const user = userEvent.setup();
    const published = [publishedLayout('a', 'Line 3', 'dresden'), publishedLayout('b', 'Line 3', 'munich')];
    listLayoutsMock.mockReturnValue({ data: { chains: [], published }, isLoading: false });
    renderForm();

    await user.click(screen.getByRole('checkbox', { name: 'Line 3 (munich)' }));

    expect(screen.getByRole('checkbox', { name: 'Line 3 (dresden)' })).not.toBeChecked();
    expect(screen.getByRole('button', { name: 'Move Line 3 (munich) up' })).toBeInTheDocument();
  });
});
