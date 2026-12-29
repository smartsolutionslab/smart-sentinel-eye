import { cleanup, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { Provider } from 'react-redux';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { jsonResponse } from '@smart-sentinel-eye/shared/test/responses';
import { createApiStore } from '@smart-sentinel-eye/shared/store';

// gateway.ts resolves the API origin at module load.
vi.stubEnv('VITE_API_GATEWAY_URL', 'http://gateway.test');

const { auditApi } = await import('@smart-sentinel-eye/shared/api/audit.api');
const { usersApi } = await import('@smart-sentinel-eye/shared/api/users.api');
const { AuditPage } = await import('./AuditPage');

let trail: string[] = [];

function row(eventKind: string) {
  return {
    auditIdentifier: `id-${eventKind}`,
    occurredAt: '2026-05-30T10:00:00Z',
    receivedAt: '2026-05-30T10:00:00Z',
    fab: 'munich',
    eventKind,
    resourceKind: 'rule',
    resourceIdentifier: '33333333-3333-3333-3333-333333333333',
    actorIdentifier: '22222222-2222-2222-2222-222222222222',
    actorIsSystem: false,
    actorUsername: 'admin@munich.test',
    eventIdentifier: '44444444-4444-4444-4444-444444444444',
    payload: '{}',
    payloadSizeBytes: 2,
    schemaVersion: 1,
  };
}

function open(store: ReturnType<typeof createStore>) {
  return render(
    <Provider store={store}>
      <AuditPage />
    </Provider>,
  );
}

const createStore = () => createApiStore([auditApi, usersApi]);

describe('AuditPage - asking for the trail again', () => {
  beforeEach(() => {
    trail = ['CameraRegisteredV1'];
    vi.stubGlobal(
      'fetch',
      vi.fn(() => Promise.resolve(jsonResponse({ rows: trail.map(row), nextCursor: null }))),
    );
  });

  afterEach(() => {
    cleanup();
    vi.unstubAllGlobals();
  });

  it.each(['Search', 'Clear'])('%s with unchanged filters reads the trail again', async (button) => {
    const user = userEvent.setup();
    open(createStore());
    await screen.findByText('CameraRegisteredV1');

    trail = ['RulePublishedV1', 'CameraRegisteredV1'];
    await user.click(screen.getByRole('button', { name: button }));

    expect(await screen.findByText('RulePublishedV1')).toBeInTheDocument();
  });

  it('Shows what happened meanwhile when the page is opened again', async () => {
    const store = createStore();
    const first = open(store);
    await screen.findByText('CameraRegisteredV1');
    first.unmount();

    trail = ['RulePublishedV1', 'CameraRegisteredV1'];
    open(store);

    expect(await screen.findByText('RulePublishedV1')).toBeInTheDocument();
  });

  it('Sends one request, not two, when the filters did change', async () => {
    const user = userEvent.setup();
    open(createStore());
    await screen.findByText('CameraRegisteredV1');

    await user.type(screen.getByLabelText('Fab'), 'munich');
    await user.click(screen.getByRole('button', { name: 'Search' }));

    await waitFor(() => expect(fetch).toHaveBeenCalledTimes(2));
    await new Promise((resolve) => setTimeout(resolve, 50));
    expect(fetch).toHaveBeenCalledTimes(2);
  });
});
