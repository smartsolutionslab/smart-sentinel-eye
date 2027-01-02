import { act, render, screen, waitFor } from '@testing-library/react';
import { Provider } from 'react-redux';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { fireWindowFocus, installFocusListeners } from '@smart-sentinel-eye/shared/test/focusRefetch';
import { jsonResponse, problemResponse } from '@smart-sentinel-eye/shared/test/responses';
import { createApiStore } from '@smart-sentinel-eye/shared/store';

// The gateway origin is read when the module loads.
vi.stubEnv('VITE_API_GATEWAY_URL', 'http://gateway.test');

vi.mock('react-oidc-context', () => ({
  useAuth: () => ({ user: { scope: 'sse.cameras.write', profile: { groups: ['/fabs/munich'] } } }),
}));

const { camerasApi } = await import('@smart-sentinel-eye/shared/api/cameras.api');
const { streamsApi } = await import('@smart-sentinel-eye/shared/api/streams.api');
const { CamerasPage } = await import('./CamerasPage');

const CAMERA = '11111111-1111-1111-1111-111111111111';

const camerasPage = () =>
  jsonResponse({
    items: [
      {
        cameraIdentifier: CAMERA,
        version: 1,
        fab: 'munich',
        name: 'Line-1-Entrance',
        rtspUrl: 'rtsp://10.0.5.12/h264',
        registeredAt: '2026-05-24T10:00:00Z',
        status: 'Registered',
      },
    ],
    count: 1,
    offset: 0,
    limit: 50,
  });

const healthyStream = () =>
  jsonResponse([
    {
      cameraIdentifier: CAMERA,
      state: 'Healthy',
      whepUrl: 'http://sfu.test/whep',
      transcodeMode: 'Passthrough',
      lastSuccessAt: '2026-05-24T10:00:00Z',
      error: null,
    },
  ]);

function openPage(answers: { cameras: () => Promise<Response>; streams: () => Response }) {
  vi.stubGlobal(
    'fetch',
    vi.fn((request: Request) =>
      request.url.includes('stream-distribution/streams') ? Promise.resolve(answers.streams()) : answers.cameras(),
    ),
  );
  const store = createApiStore([camerasApi, streamsApi]);
  installFocusListeners(store);
  render(
    <Provider store={store}>
      <MemoryRouter>
        <CamerasPage />
      </MemoryRouter>
    </Provider>,
  );
}

describe('CamerasPage - what stays on screen while it re-reads', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
    vi.useRealTimers();
  });

  it('Keeps the rows and the focused camera link while returning to the window re-reads the list', async () => {
    const answers: Array<(response: Response) => void> = [];
    const cameras = vi
      .fn<() => Promise<Response>>()
      .mockImplementationOnce(() => Promise.resolve(camerasPage()))
      .mockImplementation(() => new Promise((resolve) => answers.push(resolve)));
    openPage({ cameras, streams: () => jsonResponse([]) });
    const link = await screen.findByRole('link', { name: 'Line-1-Entrance' });
    link.focus();

    fireWindowFocus();
    await waitFor(() => expect(answers).toHaveLength(1));

    expect(link).toBeInTheDocument();
    expect(link).toHaveFocus();

    await act(async () => answers[0]!(camerasPage()));
    expect(link).toHaveFocus();
  });

  it('Says Unknown rather than Healthy for as long as stream health cannot be read', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    let answer = healthyStream;
    let polls = 0;
    openPage({
      cameras: () => Promise.resolve(camerasPage()),
      streams: () => {
        polls += 1;
        return answer();
      },
    });
    await screen.findByRole('button', { name: 'Healthy' });

    answer = () => problemResponse(503);
    await waitFor(() => expect(screen.getByText('Unknown')).toBeInTheDocument(), { timeout: 6000 });
    const pollsAtOutage = polls;
    let claimedHealthy = false;
    const watcher = new window.MutationObserver(() => {
      claimedHealthy ||= screen.queryByRole('button', { name: 'Healthy' }) !== null;
    });
    watcher.observe(document.body, { childList: true, subtree: true, characterData: true });
    await act(async () => vi.advanceTimersByTimeAsync(20_000));
    watcher.disconnect();
    expect(polls).toBeGreaterThan(pollsAtOutage + 1);
    expect(claimedHealthy).toBe(false);

    answer = healthyStream;
    expect(await screen.findByRole('button', { name: 'Healthy' }, { timeout: 6000 })).toBeInTheDocument();
  });
});
