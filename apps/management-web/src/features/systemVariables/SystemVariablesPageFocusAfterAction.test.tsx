import { describe, it, expect, vi, beforeEach } from 'vitest';
import { act, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { useSyncExternalStore } from 'react';
import { Provider } from 'react-redux';
import { store } from '../../app/store';
import type { Variable, VariableState } from '@smart-sentinel-eye/shared/api/systemVariables.api';

type Listing = { variables: Variable[]; fetching: boolean };

const listed = vi.hoisted(() => ({
  value: { variables: [], fetching: false } as Listing,
  listeners: [] as Array<() => void>,
}));
const archiveMock = vi.hoisted(() => vi.fn());

vi.mock('react-oidc-context', () => ({
  useAuth: () => ({ user: { scope: 'sse.variables.write', profile: { groups: ['/fabs/munich'] } } }),
}));

vi.mock('@smart-sentinel-eye/shared/api/systemVariables.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/systemVariables.api')>();
  const subscribe = (listener: () => void) => {
    listed.listeners = [...listed.listeners, listener];
    return () => {
      listed.listeners = listed.listeners.filter((entry) => entry !== listener);
    };
  };
  return {
    ...actual,
    useListVariablesQuery: () => {
      const { variables, fetching } = useSyncExternalStore(subscribe, () => listed.value);
      return {
        data: variables,
        currentData: variables,
        isLoading: false,
        isFetching: fetching,
        error: undefined,
        refetch: vi.fn(),
      };
    },
    useSetVariableValueMutation: () => [vi.fn(), { isLoading: false }],
    useDefineVariableMutation: () => [vi.fn(), { isLoading: false, error: undefined, reset: vi.fn() }],
    useArchiveVariableMutation: () => [archiveMock, { isLoading: false }],
  };
});

const { SystemVariablesPage } = await import('./SystemVariablesPage');

function variable(state: VariableState): Variable {
  return {
    variableIdentifier: '11111111-1111-1111-1111-111111111111',
    version: 0,
    fab: 'munich',
    name: 'oeeLine1',
    type: 'Number',
    state,
    value: null,
    truthyLabel: null,
    falsyLabel: null,
    createdAt: '2026-05-27T10:00:00Z',
    createdBy: '22222222-2222-2222-2222-222222222222',
  };
}

function land(variables: Variable[], fetching = false) {
  act(() => {
    listed.value = { variables, fetching };
    for (const listener of listed.listeners) listener();
  });
}

const rowName = () => screen.getByRole('heading', { level: 2, name: 'oeeLine1' });

async function confirmArchive(user: ReturnType<typeof userEvent.setup>) {
  await user.click(screen.getByRole('button', { name: 'Archive' }));
  await user.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Archive' }));
  await waitFor(() => expect(archiveMock).toHaveBeenCalled());
}

describe('SystemVariablesPage — focus after an action that removes its own control', () => {
  beforeEach(() => {
    listed.value = { variables: [variable('Defined')], fetching: false };
    archiveMock.mockReset();
    archiveMock.mockResolvedValue({ data: 'ok' });
  });

  it("After a confirmed Archive under the All filter, focus moves to the variable's name once its controls have gone", async () => {
    const user = userEvent.setup();
    render(
      <Provider store={store}>
        <SystemVariablesPage />
      </Provider>,
    );
    await user.click(screen.getByRole('button', { name: 'All' }));
    await confirmArchive(user);

    land([variable('Archived')]);

    await waitFor(() => {
      expect(screen.queryByRole('button', { name: 'Archive' })).not.toBeInTheDocument();
      expect(rowName()).toHaveFocus();
    });
  });

  it('When a confirmed Archive takes the variable out of the filtered list, focus moves to the page heading', async () => {
    const user = userEvent.setup();
    render(
      <Provider store={store}>
        <SystemVariablesPage />
      </Provider>,
    );
    await confirmArchive(user);

    land([]);

    await waitFor(() => expect(screen.getByRole('heading', { level: 1, name: 'System variables' })).toHaveFocus());
  });

  it('A refused Archive whose refetch shows the variable already archived moves focus to its name', async () => {
    archiveMock.mockResolvedValue({ error: { status: 409 } });
    const user = userEvent.setup();
    render(
      <Provider store={store}>
        <SystemVariablesPage />
      </Provider>,
    );
    await user.click(screen.getByRole('button', { name: 'All' }));
    await confirmArchive(user);

    land([variable('Defined')], true);
    land([variable('Archived')]);

    await waitFor(() => {
      expect(screen.queryByRole('button', { name: 'Archive' })).not.toBeInTheDocument();
      expect(rowName()).toHaveFocus();
    });
  });

  it("An Archive confirmed after another operator already archived the variable still moves focus to the variable's name", async () => {
    const user = userEvent.setup();
    render(
      <Provider store={store}>
        <SystemVariablesPage />
      </Provider>,
    );
    await user.click(screen.getByRole('button', { name: 'All' }));
    await user.click(screen.getByRole('button', { name: 'Archive' }));
    land([variable('Archived')]);
    await user.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Archive' }));
    await waitFor(() => expect(archiveMock).toHaveBeenCalled());

    await waitFor(() => expect(rowName()).toHaveFocus());
  });

  it('Focus the operator moved elsewhere before the list re-read stays where they put it', async () => {
    const user = userEvent.setup();
    render(
      <Provider store={store}>
        <SystemVariablesPage />
      </Provider>,
    );
    await user.click(screen.getByRole('button', { name: 'All' }));
    await confirmArchive(user);
    const newVariable = screen.getByRole('button', { name: 'New variable' });
    act(() => newVariable.focus());

    land([variable('Archived')]);

    await waitFor(() => expect(screen.queryByRole('button', { name: 'Archive' })).not.toBeInTheDocument());
    expect(newVariable).toHaveFocus();
  });
});
