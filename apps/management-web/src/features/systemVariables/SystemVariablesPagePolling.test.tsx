import { act, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { Provider } from 'react-redux';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { jsonResponse, problemResponse } from '@smart-sentinel-eye/shared/test/responses';
import { createApiStore } from '@smart-sentinel-eye/shared/store';

// The gateway origin is read when the module loads.
vi.stubEnv('VITE_API_GATEWAY_URL', 'http://gateway.test');
vi.mock('react-oidc-context', () => ({
  useAuth: () => ({ user: { scope: 'sse.variables.write', profile: { groups: ['/fabs/munich'] } } }),
}));

const { systemVariablesApi } = await import('@smart-sentinel-eye/shared/api/systemVariables.api');
const { SystemVariablesPage } = await import('./SystemVariablesPage');

const variable = (version: number) => ({
  variableIdentifier: 'id-1',
  version,
  fab: 'munich',
  name: 'line_speed',
  type: 'Number',
  state: 'Defined',
  value: String(version * 10),
  truthyLabel: null,
  falsyLabel: null,
  createdAt: '2026-05-27T10:00:00Z',
  createdBy: 'someone',
});

describe('SystemVariablesPage - a variable that a rule keeps changing', () => {
  let server: { version: number; failing: boolean; refusing: boolean };
  let reads: number;
  let writes: Request[];

  beforeEach(() => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    server = { version: 1, failing: false, refusing: false };
    reads = 0;
    writes = [];
    vi.stubGlobal(
      'fetch',
      vi.fn(async (request: Request) => {
        if (request.method !== 'GET') {
          writes.push(request);
          return server.refusing ? problemResponse(409) : jsonResponse('id-1');
        }
        reads += 1;
        return server.failing ? problemResponse(400) : jsonResponse([variable(server.version)]);
      }),
    );
    render(
      <Provider store={createApiStore([systemVariablesApi])}>
        <SystemVariablesPage />
      </Provider>,
    );
  });
  afterEach(() => {
    vi.useRealTimers();
    vi.unstubAllGlobals();
  });

  it('Shows the new value by itself, keeps the typing, and writes against the version shown', async () => {
    await screen.findByText('10');
    fireEvent.change(screen.getByLabelText('New value for line_speed'), { target: { value: '99' } });
    server.version = 2;

    await act(() => vi.advanceTimersByTimeAsync(3_500));

    expect(await screen.findByText('20')).toBeInTheDocument();
    expect(screen.getByLabelText('New value for line_speed')).toHaveValue('99');
    fireEvent.click(screen.getByRole('button', { name: 'Set value' }));
    await waitFor(() => expect(writes).toHaveLength(1));
    expect(writes[0]?.headers.get('If-Match')).toBe('"2"');
  });

  it('Stops reading by itself after a failure, and starts again once a retry succeeds', async () => {
    await screen.findByText('10');
    server.failing = true;
    await act(() => vi.advanceTimersByTimeAsync(3_500));
    await screen.findByText('Could not load variables.');
    const readsAtFailure = reads;

    await act(() => vi.advanceTimersByTimeAsync(20_000));
    expect(reads).toBe(readsAtFailure);

    server.failing = false;
    fireEvent.click(screen.getByRole('button', { name: /retry|try again/i }));
    await waitFor(() => expect(screen.queryByText('Could not load variables.')).not.toBeInTheDocument());
    server.version = 3;
    await act(() => vi.advanceTimersByTimeAsync(3_500));
    expect(await screen.findByText('30')).toBeInTheDocument();
  });

  it('Archives against the version on screen, not the one shown when the question was opened', async () => {
    await screen.findByText('10');
    fireEvent.click(screen.getByRole('button', { name: 'Archive' }));
    const confirm = await screen.findByRole('button', { name: /^archive/i });
    server.version = 2;
    await act(() => vi.advanceTimersByTimeAsync(3_500));
    await screen.findByText('20');

    fireEvent.click(confirm);

    await waitFor(() => expect(writes).toHaveLength(1));
    expect(writes[0]?.headers.get('If-Match')).toBe('"2"');
  });

  it('Reload after a conflict removes the notice, keeps the typing and moves the focus to the heading', async () => {
    await screen.findByText('10');
    fireEvent.change(screen.getByLabelText('New value for line_speed'), { target: { value: '99' } });
    server.refusing = true;
    fireEvent.click(screen.getByRole('button', { name: 'Set value' }));
    const reload = await screen.findByRole('button', { name: 'Reload' });
    reload.focus();

    fireEvent.click(reload);

    await waitFor(() => expect(screen.queryByRole('alert')).not.toBeInTheDocument());
    expect(screen.getByRole('heading', { name: 'System variables' })).toHaveFocus();
    expect(screen.getByLabelText('New value for line_speed')).toHaveValue('99');
  });

  it('A Reload that fails keeps the conflict notice', async () => {
    await screen.findByText('10');
    fireEvent.change(screen.getByLabelText('New value for line_speed'), { target: { value: '99' } });
    server.refusing = true;
    fireEvent.click(screen.getByRole('button', { name: 'Set value' }));
    const reload = await screen.findByRole('button', { name: 'Reload' });
    server.failing = true;

    fireEvent.click(reload);

    await screen.findByText('Could not load variables.');
    expect(screen.getByRole('button', { name: 'Reload' })).toBeInTheDocument();
  });
});
