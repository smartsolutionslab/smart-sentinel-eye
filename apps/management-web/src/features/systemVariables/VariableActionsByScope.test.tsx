import { session } from '../../test/consoleSession';
import { allScopesExcept } from '../../test/scopes';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { act, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { Provider } from 'react-redux';
import { store } from '../../app/store';

const variable = vi.hoisted(() => ({
  variableIdentifier: '11111111-1111-1111-1111-111111111111',
  version: 0,
  fab: 'munich',
  name: 'oeeLine1',
  type: 'Number',
  state: 'Defined',
  value: '87',
  truthyLabel: null,
  falsyLabel: null,
  createdAt: '2026-05-27T10:00:00Z',
  createdBy: '22222222-2222-2222-2222-222222222222',
}));

vi.mock('@smart-sentinel-eye/shared/api/systemVariables.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/systemVariables.api')>();
  const data = [variable];
  return {
    ...actual,
    useListVariablesQuery: () => ({
      data,
      currentData: data,
      isFetching: false,
      error: undefined,
      refetch: vi.fn(),
    }),
  };
});

const { SystemVariablesPage } = await import('./SystemVariablesPage');

const renderPage = () =>
  render(
    <Provider store={store}>
      <SystemVariablesPage />
    </Provider>,
  );

describe('System variable actions follow the scopes of the session', () => {
  beforeEach(() => {
    session.scope = allScopesExcept('sse.variables.write');
  });

  it('shows the values and nothing that changes them', () => {
    renderPage();

    expect(screen.getByRole('heading', { name: 'oeeLine1' })).toBeInTheDocument();
    expect(screen.getByText('87')).toBeInTheDocument();
    expect(screen.queryByRole('textbox')).not.toBeInTheDocument();
    for (const name of ['New variable', 'Set value', 'Archive']) {
      expect(screen.queryByRole('button', { name })).not.toBeInTheDocument();
    }
  });

  it('offers every action with the write scope', () => {
    session.scope = 'sse.variables.read sse.variables.write';
    renderPage();

    expect(screen.getByRole('textbox', { name: 'New value for oeeLine1' })).toBeInTheDocument();
    for (const name of ['New variable', 'Set value', 'Archive']) {
      expect(screen.getByRole('button', { name })).toBeInTheDocument();
    }
  });

  it.each(['New variable', 'Archive'])(
    'leaves focus on the heading when %s closes after its button went with the scope',
    async (name) => {
      const user = userEvent.setup();
      session.scope = 'sse.variables.read sse.variables.write';
      renderPage();
      await user.click(screen.getByRole('button', { name }));

      act(() => {
        session.scope = allScopesExcept('sse.variables.write');
      });
      await user.keyboard('{Escape}');

      expect(screen.getByRole('heading', { level: 1 })).toHaveFocus();
    },
  );

  it('keeps a value being typed when a renewal takes the scope away, so that the refusal is seen', async () => {
    const user = userEvent.setup();
    session.scope = 'sse.variables.read sse.variables.write';
    renderPage();
    await user.type(screen.getByRole('textbox'), '91');

    act(() => {
      session.scope = allScopesExcept('sse.variables.write');
    });

    expect(screen.getByRole('textbox')).toHaveValue('91');
    expect(screen.getByRole('textbox')).toHaveFocus();
    expect(screen.getByRole('button', { name: 'Set value' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Archive' })).not.toBeInTheDocument();
  });
});
