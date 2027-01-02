import { session } from '../../test/consoleSession';
import { allScopesExcept } from '../../test/scopes';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { act, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { Provider } from 'react-redux';
import { store } from '../../app/store';

const draftRule = {
  ruleIdentifier: '019f-aaaa',
  version: 0,
  fab: 'munich',
  name: 'high-oee',
  triggerSource: 'plc',
  triggerKind: 'PlcCycleStart',
  predicate: '$.payload.cycleTime <= 30',
  action: {
    kind: 'SetVariableValue',
    variableName: 'oeeLine1',
    valueExpression: '100',
    overlay: null,
    durationMs: null,
  },
  state: 'Draft',
  createdAt: '2026-05-28T08:00:00Z',
  createdBy: '019f-bbbb',
  publishedAt: null,
  archivedAt: null,
};

const rules = vi.hoisted(() => ({ current: [] as unknown[] }));

vi.mock('@smart-sentinel-eye/shared/api/rules.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/rules.api')>();
  return {
    ...actual,
    useListRulesQuery: () => ({
      data: rules.current,
      currentData: rules.current,
      isFetching: false,
      error: undefined,
      refetch: vi.fn(),
    }),
  };
});

vi.mock('@smart-sentinel-eye/shared/api/walls.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/walls.api')>();
  return { ...actual, useListWallsQuery: () => ({ data: [], isLoading: false, isFetching: false }) };
});

vi.mock('@smart-sentinel-eye/shared/api/layouts.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/layouts.api')>();
  const data = { chains: [], published: [] };
  return { ...actual, useListLayoutsQuery: () => ({ data, isLoading: false, isFetching: false }) };
});

const { RulesPage } = await import('./RulesPage');

const renderPage = () =>
  render(
    <Provider store={store}>
      <RulesPage />
    </Provider>,
  );

describe('Rule actions follow the scopes of the session', () => {
  beforeEach(() => {
    session.scope = allScopesExcept('sse.rules.write');
    rules.current = [draftRule];
  });

  it('shows a rule and its dry run, and nothing that changes it', () => {
    renderPage();

    expect(screen.getByText('high-oee')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Dry run' })).toBeInTheDocument();
    for (const name of ['New rule', 'Publish', 'Archive']) {
      expect(screen.queryByRole('button', { name })).not.toBeInTheDocument();
    }
  });

  it('does not ask for a rule the session cannot create', () => {
    rules.current = [];
    renderPage();

    expect(screen.getByText(/no rules yet/i)).toBeInTheDocument();
    expect(screen.queryByText(/create one/i)).not.toBeInTheDocument();
  });

  it('offers every action with the write scope', () => {
    session.scope = 'sse.rules.read sse.rules.write';
    renderPage();

    for (const name of ['New rule', 'Publish', 'Archive', 'Dry run']) {
      expect(screen.getByRole('button', { name })).toBeInTheDocument();
    }
  });

  it.each(['New rule', 'Archive'])(
    'leaves focus on the heading when %s closes after its button went with the scope',
    async (name) => {
      const user = userEvent.setup();
      session.scope = 'sse.rules.read sse.rules.write';
      renderPage();
      await user.click(screen.getByRole('button', { name }));

      act(() => {
        session.scope = allScopesExcept('sse.rules.write');
      });
      await user.keyboard('{Escape}');

      expect(screen.getByRole('heading', { level: 1 })).toHaveFocus();
    },
  );
});
