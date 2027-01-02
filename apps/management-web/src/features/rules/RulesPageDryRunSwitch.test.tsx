import { describe, it, expect, vi, beforeEach } from 'vitest';
import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { useState } from 'react';
import { Provider } from 'react-redux';
import { store } from '../../app/store';

function rule(name: string, fab = 'munich', state = 'Active') {
  return {
    ruleIdentifier: `id-${fab}-${name}`,
    version: 0,
    fab,
    name,
    triggerSource: 'plc',
    triggerKind: 'PlcCycleStart',
    predicate: 'true',
    action: { kind: 'SetVariableValue', variableName: 'v', valueExpression: '1', overlay: null, durationMs: null },
    state,
    createdAt: '2026-05-28T08:00:00Z',
    createdBy: 'operator',
    publishedAt: null,
    archivedAt: null,
  };
}

const rules = vi.hoisted(() => ({ current: [] as unknown[] }));

vi.mock('react-oidc-context', () => ({
  useAuth: () => ({ user: { scope: 'sse.rules.write', profile: { groups: ['/fabs/munich'] } } }),
}));

vi.mock('@smart-sentinel-eye/shared/api/walls.api', async (importOriginal) => ({
  ...(await importOriginal<typeof import('@smart-sentinel-eye/shared/api/walls.api')>()),
  useListWallsQuery: () => ({ data: [], isLoading: false, isError: false, refetch: vi.fn() }),
}));

vi.mock('@smart-sentinel-eye/shared/api/layouts.api', async (importOriginal) => ({
  ...(await importOriginal<typeof import('@smart-sentinel-eye/shared/api/layouts.api')>()),
  useListLayoutsQuery: () => ({
    data: { chains: [], published: [] },
    isLoading: false,
    isError: false,
    refetch: vi.fn(),
  }),
}));

// Holds the result in the hook's own state, as the real mutation does per mounted panel.
vi.mock('@smart-sentinel-eye/shared/api/rules.api', async (importOriginal) => ({
  ...(await importOriginal<typeof import('@smart-sentinel-eye/shared/api/rules.api')>()),
  useListRulesQuery: () => ({
    data: rules.current,
    isLoading: false,
    isError: false,
    refetch: vi.fn(),
  }),
  usePublishRuleMutation: () => [vi.fn(), { isLoading: false }],
  useArchiveRuleMutation: () => [vi.fn(), { isLoading: false }],
  useCreateRuleMutation: () => [vi.fn(), { isLoading: false, error: undefined, reset: vi.fn() }],
  useDryRunRuleMutation: () => {
    const [data, setData] = useState<unknown>(undefined);
    const run = () => {
      setData({ matched: true, evaluatedValue: '1' });
      return Promise.resolve();
    };
    return [run, { data, error: undefined, isLoading: false, reset: () => setData(undefined) }];
  },
}));

const { RulesPage } = await import('./RulesPage');

describe('RulesPage - switching the dry run between rules', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    rules.current = [rule('first-rule'), rule('second-rule'), rule('first-rule', 'berlin')];
  });

  it("Does not show the previous rule's result under the next rule", async () => {
    const user = userEvent.setup();
    render(
      <Provider store={store}>
        <RulesPage />
      </Provider>,
    );

    const rows = screen.getAllByRole('row');
    await user.click(within(rows[1]!).getByRole('button', { name: 'Dry run' }));
    await user.click(screen.getByRole('button', { name: 'Run' }));
    expect(await screen.findByTestId('dry-run-result')).toBeInTheDocument();

    await user.click(within(screen.getAllByRole('row')[2]!).getByRole('button', { name: 'Dry run' }));

    expect(screen.getByTestId('dry-run-panel')).toBeInTheDocument();
    expect(screen.queryByTestId('dry-run-result')).not.toBeInTheDocument();
  });

  it('Treats a rule of the same name in another fab as a different rule', async () => {
    const user = userEvent.setup();
    render(
      <Provider store={store}>
        <RulesPage />
      </Provider>,
    );

    await user.click(within(screen.getAllByRole('row')[1]!).getByRole('button', { name: 'Dry run' }));

    const berlin = screen.getAllByRole('row')[3]!;
    await user.click(within(berlin).getByRole('button', { name: 'Dry run' }));

    expect(screen.getByTestId('dry-run-panel')).toBeInTheDocument();
    expect(within(berlin).getByRole('button', { name: 'Hide dry run' })).toBeInTheDocument();
  });

  // The server finds a rule by name and skips archived ones, so the answer would be about another rule or none.
  it('Moves to the dry run below the table when it opens and when the rule changes', async () => {
    const user = userEvent.setup();
    rules.current = [rule('one'), rule('two')];
    render(
      <Provider store={store}>
        <RulesPage />
      </Provider>,
    );

    for (const row of [1, 2]) {
      await user.click(within(screen.getAllByRole('row')[row]!).getByRole('button', { name: 'Dry run' }));
      expect(screen.getByRole('heading', { name: 'Dry run' })).toHaveFocus();
    }
  });

  it('Offers no dry run on an archived rule', () => {
    rules.current = [rule('first-rule', 'munich', 'Archived'), rule('second-rule')];
    render(
      <Provider store={store}>
        <RulesPage />
      </Provider>,
    );

    const [, archived, active] = screen.getAllByRole('row');
    expect(within(archived as HTMLElement).queryByRole('button', { name: /dry run/i })).not.toBeInTheDocument();
    expect(within(active as HTMLElement).getByRole('button', { name: /dry run/i })).toBeInTheDocument();
  });

  it.each([
    ['is archived', [rule('first-rule', 'munich', 'Archived'), rule('second-rule')]],
    ['leaves the filtered list', [rule('second-rule')]],
  ])('Closes the dry run once its rule %s', async (_, listed) => {
    const user = userEvent.setup();
    const page = () => (
      <Provider store={store}>
        <RulesPage />
      </Provider>
    );
    const { rerender } = render(page());
    await user.click(screen.getAllByRole('button', { name: 'Dry run' })[0] as HTMLElement);
    expect(screen.getByText(/evaluates this rule/i)).toBeInTheDocument();

    rules.current = listed;
    rerender(page());

    expect(screen.queryByText(/evaluates this rule/i)).not.toBeInTheDocument();
  });
});
