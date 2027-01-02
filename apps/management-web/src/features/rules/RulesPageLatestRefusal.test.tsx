import { describe, it, expect, vi, beforeEach } from 'vitest';
import { render, screen } from '@testing-library/react';
import { Provider } from 'react-redux';
import { store } from '../../app/store';

type MutationState = { isLoading: boolean; error?: unknown; startedTimeStamp?: number; fulfilledTimeStamp?: number };

const publishMock = vi.fn(async () => ({ data: 'ok' }));
const archiveMock = vi.fn(async () => ({ data: 'ok' }));
let publishState: MutationState = { isLoading: false };
let archiveState: MutationState = { isLoading: false };

function refusal(status: number, title: string, detail?: string) {
  return { status, data: { title, status, ...(detail === undefined ? {} : { detail }) } };
}

const stale = (detail: string) => refusal(409, 'RULE_VERSION_STALE', detail);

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
  return {
    ...actual,
    useListRulesQuery: () => ({
      data: [
        {
          ruleIdentifier: '019f-aaaa',
          version: 0,
          fab: 'munich',
          name: 'high-oee',
          triggerSource: 'plc',
          triggerKind: 'PlcCycleStart',
          predicate: '$.payload.cycleTime <= 30',
          action: { kind: 'SetVariableValue', variableName: 'oeeLine1', valueExpression: '1', overlay: null },
          state: 'Draft',
          createdAt: '2026-05-28T08:00:00Z',
          createdBy: '019f-bbbb',
          publishedAt: null,
          archivedAt: null,
        },
      ],
      isLoading: false,
      isError: false,
      refetch: vi.fn(),
    }),
    usePublishRuleMutation: () => [publishMock, publishState],
    useArchiveRuleMutation: () => [archiveMock, archiveState],
    useCreateRuleMutation: () => [vi.fn(), { isLoading: false, error: undefined, reset: vi.fn() }],
    useDryRunRuleMutation: () => [vi.fn(), { isLoading: false, error: undefined, reset: vi.fn() }],
  };
});

const { RulesPage } = await import('./RulesPage');

function renderPage() {
  return render(
    <Provider store={store}>
      <RulesPage />
    </Provider>,
  );
}

describe('RulesPage — the notice speaks for the latest change', () => {
  beforeEach(() => {
    publishState = { isLoading: false };
    archiveState = { isLoading: false };
    publishMock.mockClear();
    archiveMock.mockClear();
  });

  it('An archive refused after a refused publish is the refusal the notice shows', () => {
    publishState = { isLoading: false, error: stale('publish refused'), startedTimeStamp: 1000 };
    archiveState = { isLoading: false, error: stale('archive refused'), startedTimeStamp: 2000 };
    renderPage();

    expect(screen.getByRole('alert')).toHaveTextContent('archive refused');
    expect(screen.getByRole('alert')).not.toHaveTextContent('publish refused');
  });

  it('A publish refused after a refused archive is the refusal the notice shows', () => {
    archiveState = { isLoading: false, error: stale('archive refused'), startedTimeStamp: 1000 };
    publishState = { isLoading: false, error: stale('publish refused'), startedTimeStamp: 2000 };
    renderPage();

    expect(screen.getByRole('alert')).toHaveTextContent('publish refused');
    expect(screen.getByRole('alert')).not.toHaveTextContent('archive refused');
  });

  it('An archive that succeeds after a refused publish clears the notice', () => {
    publishState = { isLoading: false, error: stale('publish refused'), startedTimeStamp: 1000 };
    archiveState = { isLoading: false, startedTimeStamp: 2000, fulfilledTimeStamp: 2100 };
    renderPage();

    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
  });

  it('While an archive started after a refused publish is in flight, the notice is cleared', () => {
    publishState = { isLoading: false, error: stale('publish refused'), startedTimeStamp: 1000 };
    archiveState = { isLoading: true, startedTimeStamp: 2000 };
    renderPage();

    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
  });

  it('Publish and Archive are unavailable while a change is in flight', () => {
    archiveState = { isLoading: true, startedTimeStamp: 2000 };
    renderPage();

    expect(screen.getByRole('button', { name: 'Publish' })).toHaveAttribute('aria-disabled', 'true');
    expect(screen.getByRole('button', { name: 'Archive' })).toHaveAttribute('aria-disabled', 'true');
  });
});
