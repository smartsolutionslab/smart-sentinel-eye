import { describe, it, expect, vi } from 'vitest';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { Provider } from 'react-redux';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { createApiStore } from '@smart-sentinel-eye/shared/store';

const refetch = vi.hoisted(() => vi.fn());
const failure = vi.hoisted(() => ({ current: {} as unknown }));

vi.mock('@smart-sentinel-eye/shared/api/cameras.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/cameras.api')>();
  return {
    ...actual,
    useGetCameraQuery: () => ({
      data: undefined,
      currentData: undefined,
      isLoading: false,
      isFetching: false,
      error: failure.current,
      refetch,
    }),
  };
});

vi.mock('react-oidc-context', () => ({
  useAuth: () => ({ user: { access_token: 'token', scope: 'sse.cameras.write' } }),
}));

const { CameraDetailPage } = await import('./CameraDetailPage');
const { camerasApi } = await import('@smart-sentinel-eye/shared/api/cameras.api');
const store = createApiStore([camerasApi]);

function renderPage() {
  return render(
    <Provider store={store}>
      <MemoryRouter initialEntries={['/cameras/11111111-1111-1111-1111-111111111111']}>
        <Routes>
          <Route path="/cameras/:cameraIdentifier" element={<CameraDetailPage />} />
        </Routes>
      </MemoryRouter>
    </Provider>,
  );
}

describe('CameraDetailPage first load', () => {
  it.each([
    ['the network fails', { status: 'FETCH_ERROR', error: 'TypeError' }],
    ['the request times out', { status: 'TIMEOUT_ERROR', error: 'AbortError' }],
    ['the server fails', { status: 503 }],
    ['a proxy fails with a page instead of a problem', { status: 'PARSING_ERROR', originalStatus: 502 }],
  ])('Offers a retry, not "No such camera", when %s', async (_label, error) => {
    failure.current = error;
    refetch.mockClear();
    const user = userEvent.setup();
    renderPage();

    expect(screen.queryByText('No such camera')).not.toBeInTheDocument();
    expect(screen.getByText(/could not load this camera/i)).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Retry' }));
    expect(refetch).toHaveBeenCalledTimes(1);
  });

  it.each([400, 403, 404])('Keeps "No such camera" for a refusal with status %s', (status) => {
    failure.current = { status };
    renderPage();

    expect(screen.getByRole('heading', { name: 'No such camera' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Retry' })).not.toBeInTheDocument();
  });
});
