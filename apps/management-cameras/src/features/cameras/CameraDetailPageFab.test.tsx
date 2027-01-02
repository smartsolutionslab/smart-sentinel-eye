import { beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { Provider } from 'react-redux';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { createApiStore } from '@smart-sentinel-eye/shared/store';

const CAMERA_IDENTIFIER = '11111111-1111-1111-1111-111111111111';

const camera = {
  cameraIdentifier: CAMERA_IDENTIFIER,
  version: 7,
  fab: 'dresden',
  name: 'Line-1-Entrance',
  rtspUrl: 'rtsp://10.0.5.12/h264',
  registeredAt: '2026-05-24T10:00:00Z',
  status: 'Registered',
};

const groups = vi.hoisted(() => ({ current: [] as string[] }));
const getAddress = vi.hoisted(() => vi.fn());
const changeAddress = vi.hoisted(() => vi.fn());
const renameCamera = vi.hoisted(() => vi.fn());
const retireCamera = vi.hoisted(() => vi.fn());

vi.mock('react-oidc-context', () => ({
  useAuth: () => ({
    user: { access_token: 'operator-access-token', scope: 'sse.cameras.write', profile: { groups: groups.current } },
  }),
}));

vi.mock('@smart-sentinel-eye/shared/api/cameras.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/cameras.api')>();
  const mutationState = { isLoading: false, error: undefined, reset: vi.fn() };
  return {
    ...actual,
    useGetCameraQuery: () => ({
      data: camera,
      currentData: camera,
      isLoading: false,
      isFetching: false,
      error: undefined,
    }),
    useGetCameraAddressQuery: (...args: unknown[]) => getAddress(...args),
    useChangeCameraAddressMutation: () => [changeAddress, mutationState],
    useRenameCameraMutation: () => [renameCamera, mutationState],
    useRetireCameraMutation: () => [retireCamera, mutationState],
  };
});

// The viewer would reach for the stream endpoint; nothing here is about the picture.
vi.mock('./CameraDetailViewer', () => ({
  CameraDetailViewer: () => <div data-testid="camera-viewer" />,
}));

const { CameraDetailPage } = await import('./CameraDetailPage');
const { camerasApi } = await import('@smart-sentinel-eye/shared/api/cameras.api');
const { streamsApi } = await import('@smart-sentinel-eye/shared/api/streams.api');
const store = createApiStore([camerasApi, streamsApi]);

function renderPage() {
  return render(
    <Provider store={store}>
      <MemoryRouter initialEntries={[`/cameras/${CAMERA_IDENTIFIER}`]}>
        <Routes>
          <Route path="/cameras/:cameraIdentifier" element={<CameraDetailPage />} />
        </Routes>
      </MemoryRouter>
    </Provider>,
  );
}

async function retire(user: ReturnType<typeof userEvent.setup>) {
  await user.click(screen.getByRole('button', { name: 'Retire camera' }));
  const dialog = await screen.findByRole('alertdialog');
  await user.click(within(dialog).getByRole('button', { name: 'Retire camera' }));
  await waitFor(() => expect(retireCamera).toHaveBeenCalled());
  await waitFor(() => expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument());
}

async function rename(user: ReturnType<typeof userEvent.setup>) {
  await user.click(screen.getByRole('button', { name: 'Rename' }));
  const dialog = await screen.findByRole('dialog', { name: /rename camera/i });
  const name = within(dialog).getByLabelText('Name');
  await user.clear(name);
  await user.type(name, 'line-4-inlet');
  await user.click(within(dialog).getByRole('button', { name: 'Save' }));
  await waitFor(() => expect(renameCamera).toHaveBeenCalled());
  await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
}

async function correctAddress(user: ReturnType<typeof userEvent.setup>) {
  await user.click(screen.getByRole('button', { name: 'Correct the address' }));
  const dialog = await screen.findByRole('dialog', { name: /correct the address/i });
  const url = within(dialog).getByLabelText('RTSP URL');
  await user.clear(url);
  await user.type(url, 'rtsp://10.0.5.13/h264');
  await user.click(within(dialog).getByRole('button', { name: 'Save' }));
  await waitFor(() => expect(changeAddress).toHaveBeenCalled());
  await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
}

describe('CameraDetailPage writes for an operator holding two fabs', () => {
  beforeEach(() => {
    groups.current = ['/fabs/munich', '/fabs/dresden'];
    getAddress.mockReset().mockReturnValue({
      currentData: { rtspUrl: camera.rtspUrl, version: 7 },
      isError: false,
      error: undefined,
    });
    for (const fn of [changeAddress, renameCamera, retireCamera]) {
      fn.mockReset().mockResolvedValue({ data: undefined });
    }
  });

  it('Retires a camera in its own fab for an operator holding two', async () => {
    renderPage();

    await retire(userEvent.setup());

    expect(retireCamera).toHaveBeenCalledWith({ cameraIdentifier: CAMERA_IDENTIFIER, fabId: 'dresden' });
  });

  it('Renames a camera in its own fab for an operator holding two', async () => {
    renderPage();

    await rename(userEvent.setup());

    expect(renameCamera).toHaveBeenCalledWith({
      cameraIdentifier: CAMERA_IDENTIFIER,
      name: 'line-4-inlet',
      version: 7,
      fabId: 'dresden',
    });
  });

  it("Reads the full address in the camera's own fab for an operator holding two", async () => {
    renderPage();
    const user = userEvent.setup();

    await user.click(screen.getByRole('button', { name: 'Correct the address' }));
    await screen.findByRole('dialog', { name: /correct the address/i });

    const openCalls = getAddress.mock.calls.filter(([, options]) => (options as { skip: boolean }).skip === false);
    expect(openCalls.length).toBeGreaterThan(0);
    expect(openCalls.at(-1)?.[0]).toEqual({ cameraIdentifier: CAMERA_IDENTIFIER, fabId: 'dresden' });
  });

  it("Saves a corrected address in the camera's own fab for an operator holding two", async () => {
    renderPage();

    await correctAddress(userEvent.setup());

    expect(changeAddress).toHaveBeenCalledWith({
      cameraIdentifier: CAMERA_IDENTIFIER,
      rtspUrl: 'rtsp://10.0.5.13/h264',
      version: 7,
      fabId: 'dresden',
    });
  });

  it.each([
    ['one fab', ['/fabs/dresden']],
    ['no fab', [] as string[]],
  ])('Names no fab on any camera write for an operator holding %s', async (_label, held) => {
    groups.current = held;
    const user = userEvent.setup();

    const first = renderPage();
    await retire(user);
    first.unmount();
    const second = renderPage();
    await rename(user);
    second.unmount();
    const third = renderPage();
    await correctAddress(user);
    third.unmount();

    expect(retireCamera).toHaveBeenCalledWith({ cameraIdentifier: CAMERA_IDENTIFIER });
    expect(renameCamera).toHaveBeenCalledWith({
      cameraIdentifier: CAMERA_IDENTIFIER,
      name: 'line-4-inlet',
      version: 7,
    });
    expect(changeAddress).toHaveBeenCalledWith({
      cameraIdentifier: CAMERA_IDENTIFIER,
      rtspUrl: 'rtsp://10.0.5.13/h264',
      version: 7,
    });
    const openReads = getAddress.mock.calls.filter(([, options]) => (options as { skip: boolean }).skip === false);
    expect(openReads.length).toBeGreaterThan(0);
    for (const [args] of openReads) {
      expect(args).toEqual({ cameraIdentifier: CAMERA_IDENTIFIER });
    }
  });
});
