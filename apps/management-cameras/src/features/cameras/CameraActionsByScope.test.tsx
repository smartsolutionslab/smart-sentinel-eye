import { beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { Provider } from 'react-redux';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { createApiStore } from '@smart-sentinel-eye/shared/store';

const session = vi.hoisted(() => ({ scope: '' }));
vi.mock('react-oidc-context', () => ({
  useAuth: () => ({ user: { access_token: 'token', scope: session.scope, profile: { groups: ['/fabs/munich'] } } }),
}));

const camera = vi.hoisted(() => ({
  cameraIdentifier: '11111111-1111-1111-1111-111111111111',
  version: 7,
  fab: 'munich',
  name: 'Line-1-Entrance',
  rtspUrl: 'rtsp://10.0.5.12/h264',
  registeredAt: '2026-05-24T10:00:00Z',
  status: 'Registered',
}));

vi.mock('@smart-sentinel-eye/shared/api/cameras.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/cameras.api')>();
  const answered = { isLoading: false, isFetching: false, error: undefined, refetch: vi.fn() };
  const list = { items: [camera], count: 1, offset: 0, limit: 50 };
  return {
    ...actual,
    useGetCameraQuery: () => ({ ...answered, data: camera, currentData: camera }),
    useListCamerasQuery: () => ({ ...answered, data: list, currentData: list }),
  };
});

vi.mock('@smart-sentinel-eye/shared/api/streams.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/streams.api')>();
  return { ...actual, useListStreamsQuery: () => ({ data: [], isLoading: false, error: undefined }) };
});

vi.mock('@smart-sentinel-eye/shared/ui/composites/CameraViewer', () => ({
  CameraViewer: () => <div data-testid="camera-viewer" />,
}));

const { CamerasPage } = await import('./CamerasPage');
const { CameraDetailPage } = await import('./CameraDetailPage');
const { camerasApi } = await import('@smart-sentinel-eye/shared/api/cameras.api');
const { streamsApi } = await import('@smart-sentinel-eye/shared/api/streams.api');
const store = createApiStore([camerasApi, streamsApi]);

const READS = 'openid sse.cameras.read sse.streams.read';
const CHANGES = `${READS} sse.cameras.write`;
const DETAIL_ACTIONS = ['Rename', 'Correct the address', 'Retire camera'];

const pages = (path: string) => (
  <Provider store={store}>
    <MemoryRouter initialEntries={[path]}>
      <Routes>
        <Route path="/cameras" element={<CamerasPage />} />
        <Route path="/cameras/:cameraIdentifier" element={<CameraDetailPage />} />
      </Routes>
    </MemoryRouter>
  </Provider>
);

const button = (name: string) => screen.queryByRole('button', { name, hidden: true });

describe('Camera actions follow the scopes of the session', () => {
  beforeEach(() => {
    session.scope = READS;
  });

  it('lists the cameras without offering to register one', () => {
    render(pages('/cameras'));

    expect(screen.getByRole('link', { name: camera.name })).toBeInTheDocument();
    expect(button('Register camera')).not.toBeInTheDocument();
  });

  it('offers to register a camera with the write scope', () => {
    session.scope = CHANGES;
    render(pages('/cameras'));

    expect(button('Register camera')).toBeInTheDocument();
  });

  it('shows one camera and its picture without an action', () => {
    render(pages(`/cameras/${camera.cameraIdentifier}`));

    expect(screen.getByRole('heading', { name: camera.name })).toBeInTheDocument();
    expect(screen.getByTestId('camera-viewer')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Back to cameras' })).toBeInTheDocument();
    for (const action of DETAIL_ACTIONS) expect(button(action)).not.toBeInTheDocument();
  });

  it('offers every action on one camera with the write scope', () => {
    session.scope = CHANGES;
    render(pages(`/cameras/${camera.cameraIdentifier}`));

    for (const action of DETAIL_ACTIONS) expect(button(action)).toBeInTheDocument();
  });

  it('keeps an open dialog when a renewal takes the scope away, and drops the actions behind it', async () => {
    session.scope = CHANGES;
    const path = `/cameras/${camera.cameraIdentifier}`;
    const { rerender } = render(pages(path));
    await userEvent.setup().click(screen.getByRole('button', { name: 'Rename' }));

    session.scope = READS;
    rerender(pages(path));

    expect(screen.getByRole('dialog')).toBeInTheDocument();
    expect(button('Retire camera')).not.toBeInTheDocument();
  });

  it.each([
    ['/cameras', 'Register camera'],
    [`/cameras/${camera.cameraIdentifier}`, 'Retire camera'],
  ])('on %s leaves focus on the heading when "%s" closes after its button went with the scope', async (path, name) => {
    const user = userEvent.setup();
    session.scope = CHANGES;
    const { rerender } = render(pages(path));
    await user.click(screen.getByRole('button', { name }));

    session.scope = READS;
    rerender(pages(path));
    await user.keyboard('{Escape}');

    expect(screen.getByRole('heading', { level: 1 })).toHaveFocus();
  });
});
