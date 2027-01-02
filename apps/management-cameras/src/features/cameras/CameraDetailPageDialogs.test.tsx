import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { Provider } from 'react-redux';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { jsonResponse } from '@smart-sentinel-eye/shared/test/responses';
import { createApiStore } from '@smart-sentinel-eye/shared/store';

// gateway.ts resolves the API origin at module load.
vi.stubEnv('VITE_API_GATEWAY_URL', 'http://gateway.test');

vi.mock('react-oidc-context', () => ({
  useAuth: () => ({ user: { access_token: 'operator-access-token', scope: 'sse.cameras.write' } }),
}));

vi.mock('@smart-sentinel-eye/shared/api/streams.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/streams.api')>();
  return {
    ...actual,
    useGetStreamQuery: () => ({ data: undefined, currentData: undefined, isLoading: false, error: undefined }),
  };
});

vi.mock('@smart-sentinel-eye/shared/ui/composites/CameraViewer', () => ({
  CameraViewer: () => <div data-testid="camera-viewer" />,
}));

const { camerasApi } = await import('@smart-sentinel-eye/shared/api/cameras.api');
const { CameraDetailPage } = await import('./CameraDetailPage');

const CAMERA_IDENTIFIER = '11111111-1111-1111-1111-111111111111';

const camera = {
  cameraIdentifier: CAMERA_IDENTIFIER,
  version: 7,
  fab: 'munich',
  name: 'Line-1-Entrance',
  rtspUrl: 'rtsp://10.0.5.12/h264',
  registeredAt: '2026-05-24T10:00:00Z',
  status: 'Registered',
};

/** Reads answer at once; a save waits for `release`. */
function heldSaves() {
  let release = () => {};
  const held = new Promise<void>((resolve) => (release = resolve));
  const saved = vi.fn();
  vi.stubGlobal(
    'fetch',
    vi.fn(async (request: Request) => {
      if (request.method === 'GET') return jsonResponse(camera);
      await held;
      saved();
      return jsonResponse(1);
    }),
  );
  return { release: () => release(), saved };
}

function renderPage() {
  render(
    <Provider store={createApiStore([camerasApi])}>
      <MemoryRouter initialEntries={[`/cameras/${CAMERA_IDENTIFIER}`]}>
        <Routes>
          <Route path="/cameras/:cameraIdentifier" element={<CameraDetailPage />} />
        </Routes>
      </MemoryRouter>
    </Provider>,
  );
}

describe('CameraDetailPage — a save that answers after its dialog was cancelled', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it.each([
    { saving: 'Rename', field: 'Name', next: 'Correct the address', title: 'Correct the address' },
    { saving: 'Correct the address', field: 'RTSP URL', next: 'Rename', title: 'Rename camera' },
  ])('leaves the $next dialog open after a late $saving answer', async ({ saving, field, next, title }) => {
    const user = userEvent.setup();
    const { release, saved } = heldSaves();
    renderPage();
    await user.click(await screen.findByRole('button', { name: saving }));
    await user.type(await screen.findByLabelText(field), '2');
    await user.click(screen.getByRole('button', { name: 'Save' }));
    await user.click(screen.getByRole('button', { name: 'Cancel' }));
    await user.click(screen.getByRole('button', { name: next }));

    release();
    await waitFor(() => expect(saved).toHaveBeenCalled());
    await new Promise((resolve) => setTimeout(resolve, 50));

    expect(screen.getByRole('dialog', { name: title })).toBeInTheDocument();
  });
});
