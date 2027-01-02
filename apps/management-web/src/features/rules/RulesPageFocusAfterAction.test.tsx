import { describe, it, expect, vi, beforeEach } from 'vitest';
import { act, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { useSyncExternalStore } from 'react';
import { Provider } from 'react-redux';
import { store } from '../../app/store';
import type { Rule, RuleState } from '@smart-sentinel-eye/shared/api/rules.api';

type Listing = { rules: Rule[]; fetching: boolean };

const listed = vi.hoisted(() => ({
  value: { rules: [], fetching: false } as Listing,
  listeners: [] as Array<() => void>,
}));
const publishMock = vi.hoisted(() => vi.fn());
const archiveMock = vi.hoisted(() => vi.fn());

vi.mock('react-oidc-context', () => ({
  useAuth: () => ({ user: { scope: 'sse.rules.write', profile: { groups: ['/fabs/munich'] } } }),
}));

vi.mock('@smart-sentinel-eye/shared/api/walls.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/walls.api')>();
  return { ...actual, useListWallsQuery: () => ({ data: [], isLoading: false, isError: false, refetch: vi.fn() }) };
});

vi.mock('@smart-sentinel-eye/shared/api/layouts.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/layouts.api')>();
  return {
    ...actual,
    useListLayoutsQuery: () => ({
      data: { chains: [], published: [] },
      isLoading: false,
      isError: false,
      refetch: vi.fn(),
    }),
  };
});

vi.mock('@smart-sentinel-eye/shared/api/rules.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/rules.api')>();
  const subscribe = (listener: () => void) => {
    listed.listeners = [...listed.listeners, listener];
    return () => {
      listed.listeners = listed.listeners.filter((entry) => entry !== listener);
    };
  };
  return {
    ...actual,
    useListRulesQuery: () => {
      const { rules, fetching } = useSyncExternalStore(subscribe, () => listed.value);
      return { data: rules, isLoading: false, isFetching: fetching, error: undefined, refetch: vi.fn() };
    },
    usePublishRuleMutation: () => [publishMock, { isLoading: false }],
    useArchiveRuleMutation: () => [archiveMock, { isLoading: false }],
    useCreateRuleMutation: () => [vi.fn(), { isLoading: false, error: undefined, reset: vi.fn() }],
    useDryRunRuleMutation: () => [vi.fn(), { isLoading: false, error: undefined, reset: vi.fn() }],
  };
});

const { RulesPage } = await import('./RulesPage');

function rule(state: RuleState): Rule {
  return {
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
      valueExpression: '1',
      overlay: null,
      durationMs: null,
      wall: null,
      sceneTarget: null,
      targetLayout: null,
    },
    state,
    createdAt: '2026-05-28T08:00:00Z',
    createdBy: '019f-bbbb',
    publishedAt: null,
    archivedAt: null,
  };
}

function land(rules: Rule[], fetching = false) {
  act(() => {
    listed.value = { rules, fetching };
    for (const listener of listed.listeners) listener();
  });
}

const rowName = () => screen.getByText('high-oee');

function renderPage() {
  return render(
    <Provider store={store}>
      <RulesPage />
    </Provider>,
  );
}

describe('RulesPage — focus after an action that removes its own control', () => {
  beforeEach(() => {
    listed.value = { rules: [rule('Draft')], fetching: false };
    publishMock.mockReset();
    archiveMock.mockReset();
    publishMock.mockResolvedValue({ data: 'ok' });
    archiveMock.mockResolvedValue({ data: 'ok' });
  });

  it("After Publish, focus moves to the rule's name once its Publish button has gone", async () => {
    const user = userEvent.setup();
    renderPage();
    await user.click(screen.getByRole('button', { name: 'Publish' }));
    await waitFor(() => expect(publishMock).toHaveBeenCalled());

    land([rule('Active')]);

    await waitFor(() => {
      expect(screen.queryByRole('button', { name: 'Publish' })).not.toBeInTheDocument();
      expect(rowName()).toHaveFocus();
    });
  });

  it("After a confirmed Archive, focus moves to the rule's name once its Archive button has gone", async () => {
    const user = userEvent.setup();
    renderPage();
    await user.click(screen.getByRole('button', { name: 'Archive' }));
    await user.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Archive' }));
    await waitFor(() => expect(archiveMock).toHaveBeenCalled());

    land([rule('Archived')]);

    await waitFor(() => {
      expect(screen.queryByRole('button', { name: 'Archive' })).not.toBeInTheDocument();
      expect(rowName()).toHaveFocus();
    });
  });

  it('When a confirmed Archive takes the rule out of the filtered list, focus moves to the page heading', async () => {
    const user = userEvent.setup();
    renderPage();
    await user.click(screen.getByRole('button', { name: 'Archive' }));
    await user.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Archive' }));
    await waitFor(() => expect(archiveMock).toHaveBeenCalled());

    land([]);

    await waitFor(() => expect(screen.getByRole('heading', { level: 1, name: 'Rules' })).toHaveFocus());
  });

  it('A refused Publish whose refetch shows the rule already published moves focus to its name', async () => {
    publishMock.mockResolvedValue({ error: { status: 409 } });
    const user = userEvent.setup();
    renderPage();
    await user.click(screen.getByRole('button', { name: 'Publish' }));
    await waitFor(() => expect(publishMock).toHaveBeenCalled());

    land([rule('Draft')], true);
    land([rule('Active')]);

    await waitFor(() => {
      expect(screen.queryByRole('button', { name: 'Publish' })).not.toBeInTheDocument();
      expect(rowName()).toHaveFocus();
    });
  });

  it("An Archive confirmed after another operator already archived the rule still moves focus to the rule's name", async () => {
    const user = userEvent.setup();
    renderPage();
    await user.click(screen.getByRole('button', { name: 'Archive' }));
    land([rule('Archived')]);
    await user.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Archive' }));
    await waitFor(() => expect(archiveMock).toHaveBeenCalled());

    await waitFor(() => expect(rowName()).toHaveFocus());
  });

  it('Focus the operator moved elsewhere before the list re-read stays where they put it', async () => {
    const user = userEvent.setup();
    renderPage();
    await user.click(screen.getByRole('button', { name: 'Publish' }));
    await waitFor(() => expect(publishMock).toHaveBeenCalled());
    const newRule = screen.getByRole('button', { name: 'New rule' });
    act(() => newRule.focus());

    land([rule('Active')]);

    await waitFor(() => expect(screen.queryByRole('button', { name: 'Publish' })).not.toBeInTheDocument());
    expect(newRule).toHaveFocus();
  });
});
