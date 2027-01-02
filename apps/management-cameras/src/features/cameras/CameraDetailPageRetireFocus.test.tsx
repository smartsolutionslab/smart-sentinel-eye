import { describe, it, expect, vi, beforeEach } from 'vitest';
import { useSyncExternalStore } from 'react';
import { act, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { Provider } from 'react-redux';
import { Link, MemoryRouter, Route, Routes } from 'react-router-dom';
import { createApiStore } from '@smart-sentinel-eye/shared/store';

const LIVE_CAMERA = '11111111-1111-1111-1111-111111111111';
const RETIRED_CAMERA = '22222222-2222-2222-2222-222222222222';

// A status of `loading` is a record that has not arrived yet.
const cameras = vi.hoisted(() => ({ status: {} as Record<string, string>, listeners: [] as Array<() => void> }));
const retireCamera = vi.hoisted(() => vi.fn());

vi.mock('@smart-sentinel-eye/shared/api/cameras.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/cameras.api')>();
  const subscribe = (listener: () => void) => {
    cameras.listeners = [...cameras.listeners, listener];
    return () => {
      cameras.listeners = cameras.listeners.filter((entry) => entry !== listener);
    };
  };
  const record = (cameraIdentifier: string, status: string) => ({
    cameraIdentifier,
    version: 7,
    fab: 'munich',
    name: `camera-${cameraIdentifier.slice(0, 1)}`,
    rtspUrl: 'rtsp://10.0.5.12/h264',
    registeredAt: '2026-05-24T10:00:00Z',
    status,
  });
  return {
    ...actual,
    useGetCameraQuery: ({ cameraIdentifier }: { cameraIdentifier: string }) => {
      const status = useSyncExternalStore(subscribe, () => cameras.status[cameraIdentifier] ?? 'loading');
      const loaded = status === 'loading' ? undefined : record(cameraIdentifier, status);
      return {
        data: loaded,
        currentData: loaded,
        isLoading: loaded === undefined,
        isFetching: false,
        error: undefined,
        refetch: vi.fn(),
      };
    },
    useGetCameraAddressQuery: () => ({ currentData: undefined, isError: true, error: undefined }),
    useRetireCameraMutation: () => [retireCamera, { isLoading: false, error: undefined, reset: vi.fn() }],
  };
});

vi.mock('react-oidc-context', () => ({
  useAuth: () => ({ user: { access_token: 'operator-access-token', scope: 'sse.cameras.write' } }),
}));

vi.mock('@smart-sentinel-eye/shared/ui/composites/CameraViewer', () => ({
  CameraViewer: () => <div data-testid="camera-viewer" />,
}));

const { CameraDetailPage } = await import('./CameraDetailPage');
const { camerasApi } = await import('@smart-sentinel-eye/shared/api/cameras.api');
const { streamsApi } = await import('@smart-sentinel-eye/shared/api/streams.api');
const store = createApiStore([camerasApi, streamsApi]);

function land(cameraIdentifier: string, status: string) {
  act(() => {
    cameras.status = { ...cameras.status, [cameraIdentifier]: status };
    for (const listener of cameras.listeners) listener();
  });
}

function renderPage(initial = LIVE_CAMERA) {
  return render(
    <Provider store={store}>
      <MemoryRouter initialEntries={[`/cameras/${initial}`]}>
        <Link to={`/cameras/${RETIRED_CAMERA}`}>Elsewhere</Link>
        <Routes>
          <Route path="/cameras/:cameraIdentifier" element={<CameraDetailPage />} />
        </Routes>
      </MemoryRouter>
    </Provider>,
  );
}

const heading = (cameraIdentifier: string) =>
  screen.getByRole('heading', { level: 1, name: `camera-${cameraIdentifier.slice(0, 1)}` });

async function confirmRetirement(user: ReturnType<typeof userEvent.setup>) {
  await user.click(screen.getByRole('button', { name: 'Retire camera' }));
  await user.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Retire camera' }));
  await waitFor(() => expect(retireCamera).toHaveBeenCalled());
}

describe('CameraDetailPage — focus after Retire camera takes its own control away', () => {
  beforeEach(() => {
    cameras.status = { [LIVE_CAMERA]: 'Registered', [RETIRED_CAMERA]: 'Decommissioned' };
    retireCamera.mockReset();
    retireCamera.mockResolvedValue({ data: undefined });
  });

  it('After a confirmed retirement, focus moves to the camera name once the controls have gone', async () => {
    const user = userEvent.setup();
    renderPage();
    await confirmRetirement(user);

    land(LIVE_CAMERA, 'Decommissioned');

    await waitFor(() => {
      expect(screen.queryByRole('button', { name: 'Retire camera' })).not.toBeInTheDocument();
      expect(heading(LIVE_CAMERA)).toHaveFocus();
    });
  });

  it('Focus the operator moved elsewhere before the camera was retired stays where they put it', async () => {
    const user = userEvent.setup();
    renderPage();
    await confirmRetirement(user);
    const elsewhere = screen.getByRole('link', { name: 'Elsewhere' });
    act(() => elsewhere.focus());

    land(LIVE_CAMERA, 'Decommissioned');

    await waitFor(() => expect(screen.queryByRole('button', { name: 'Retire camera' })).not.toBeInTheDocument());
    expect(elsewhere).toHaveFocus();
  });

  it('A camera another operator retired takes no focus from the page', async () => {
    renderPage();

    land(LIVE_CAMERA, 'Decommissioned');

    await waitFor(() => expect(screen.queryByRole('button', { name: 'Retire camera' })).not.toBeInTheDocument());
    expect(document.body).toHaveFocus();
  });

  it('Opening a camera that is already retired, from a record still loading, takes no focus', async () => {
    cameras.status = {};
    renderPage();

    land(LIVE_CAMERA, 'Decommissioned');

    await waitFor(() => expect(heading(LIVE_CAMERA)).toBeInTheDocument());
    expect(document.body).toHaveFocus();
  });

  it('Navigating from a live camera to a retired one takes no focus', async () => {
    const user = userEvent.setup();
    renderPage();

    await user.click(screen.getByRole('link', { name: 'Elsewhere' }));

    await waitFor(() => expect(heading(RETIRED_CAMERA)).toBeInTheDocument());
    expect(heading(RETIRED_CAMERA)).not.toHaveFocus();
  });
});

describe('CameraDetailPage — a dialog left open on a camera another operator retired', () => {
  beforeEach(() => {
    cameras.status = { [LIVE_CAMERA]: 'Registered' };
  });

  it.each([
    ['Rename', 'Cancel'],
    ['Correct the address', 'Cancel'],
  ])('After %s is cancelled, focus moves to the camera name', async (opener, cancel) => {
    const user = userEvent.setup();
    renderPage();
    await user.click(screen.getByRole('button', { name: opener }));
    land(LIVE_CAMERA, 'Decommissioned');

    await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: cancel }));

    await waitFor(() => expect(heading(LIVE_CAMERA)).toHaveFocus());
  });
});
