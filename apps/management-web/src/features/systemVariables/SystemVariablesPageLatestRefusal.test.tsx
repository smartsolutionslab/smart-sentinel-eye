import { describe, it, expect, vi, beforeEach } from 'vitest';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { Provider } from 'react-redux';
import { store } from '../../app/store';

type MutationState = { isLoading: boolean; error?: unknown; startedTimeStamp?: number; fulfilledTimeStamp?: number };

const setValueMock = vi.fn(async () => ({ data: 'noop' }) as unknown);
const archiveMock = vi.fn(async () => ({ data: 'noop' }));
let setValueState: MutationState = { isLoading: false };
let archiveState: MutationState = { isLoading: false };

function refusal(status: number, title: string, detail?: string) {
  return { status, data: { title, status, ...(detail === undefined ? {} : { detail }) } };
}

const stale = (detail: string) => refusal(409, 'VARIABLE_VERSION_STALE', detail);

vi.mock('react-oidc-context', () => ({
  useAuth: () => ({ user: { scope: 'sse.variables.write', profile: { groups: ['/fabs/munich'] } } }),
}));

vi.mock('@smart-sentinel-eye/shared/api/systemVariables.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/systemVariables.api')>();
  return {
    ...actual,
    useListVariablesQuery: () => ({
      data: [
        {
          variableIdentifier: '11111111-1111-1111-1111-111111111111',
          version: 0,
          fab: 'munich',
          name: 'oeeLine1',
          type: 'Number',
          state: 'Defined',
          value: null,
          truthyLabel: null,
          falsyLabel: null,
          createdAt: '2026-05-27T10:00:00Z',
          createdBy: '22222222-2222-2222-2222-222222222222',
        },
      ],
      isLoading: false,
      isFetching: false,
      error: undefined,
      refetch: vi.fn(),
    }),
    useSetVariableValueMutation: () => [setValueMock, setValueState],
    useDefineVariableMutation: () => [vi.fn(), { isLoading: false, error: undefined, reset: vi.fn() }],
    useArchiveVariableMutation: () => [archiveMock, archiveState],
  };
});

const { SystemVariablesPage } = await import('./SystemVariablesPage');

function renderPage() {
  return render(
    <Provider store={store}>
      <SystemVariablesPage />
    </Provider>,
  );
}

describe('SystemVariablesPage — the notice speaks for the latest change', () => {
  beforeEach(() => {
    setValueState = { isLoading: false };
    archiveState = { isLoading: false };
    setValueMock.mockClear();
  });

  it('An archive refused after a refused set value is the refusal the notice shows', () => {
    setValueState = { isLoading: false, error: stale('set refused'), startedTimeStamp: 1000 };
    archiveState = { isLoading: false, error: stale('archive refused'), startedTimeStamp: 2000 };
    renderPage();

    expect(screen.getByRole('alert')).toHaveTextContent('archive refused');
    expect(screen.getByRole('alert')).not.toHaveTextContent('set refused');
  });

  it('A set value refused after a refused archive is the refusal the notice shows', () => {
    archiveState = { isLoading: false, error: stale('archive refused'), startedTimeStamp: 1000 };
    setValueState = { isLoading: false, error: stale('set refused'), startedTimeStamp: 2000 };
    renderPage();

    expect(screen.getByRole('alert')).toHaveTextContent('set refused');
    expect(screen.getByRole('alert')).not.toHaveTextContent('archive refused');
  });

  it('An archive that succeeds after a refused set value clears the notice', () => {
    setValueState = { isLoading: false, error: stale('set refused'), startedTimeStamp: 1000 };
    archiveState = { isLoading: false, startedTimeStamp: 2000, fulfilledTimeStamp: 2100 };
    renderPage();

    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
  });

  it('While an archive started after a refused set value is in flight, the notice is cleared', () => {
    setValueState = { isLoading: false, error: stale('set refused'), startedTimeStamp: 1000 };
    archiveState = { isLoading: true, startedTimeStamp: 2000 };
    renderPage();

    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
  });

  it('Set value submits nothing while an archive is in flight', async () => {
    const user = userEvent.setup();
    archiveState = { isLoading: true, startedTimeStamp: 2000 };
    renderPage();

    await user.type(screen.getByPlaceholderText('New value'), '5');
    const setValue = screen.getByRole('button', { name: 'Set value' });
    await user.click(setValue);

    expect(setValue).toHaveAttribute('aria-disabled', 'true');
    expect(setValueMock).not.toHaveBeenCalled();
  });
});
