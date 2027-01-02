import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { Provider } from 'react-redux';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { createApiStore } from '@smart-sentinel-eye/shared/store';
import { jsonResponse } from '@smart-sentinel-eye/shared/test/responses';

vi.mock('react-oidc-context', () => ({ useAuth: () => ({ user: { scope: 'sse.layouts.write' } }) }));

// The API origin is read when the module loads.
vi.stubEnv('VITE_API_GATEWAY_URL', 'http://gateway.test');

const { layoutsApi } = await import('@smart-sentinel-eye/shared/api/layouts.api');
const { wallsApi } = await import('@smart-sentinel-eye/shared/api/walls.api');
const { WallDetailPage } = await import('./WallDetailPage');

const wallAt = (version: number) => ({
  wall: 'wall-1',
  version,
  fab: 'munich',
  name: 'Line 3',
  scenes: ['a', 'b', 'c'],
  showing: ['a', 'b', 'c'][version % 3],
  sceneVersion: version,
  showingSince: '2026-01-01T00:00:00Z',
});

let answerRead: (request: number) => Promise<Response>;
let reads = 0;
let sentVersions: (string | null)[] = [];

function renderPage() {
  return render(
    <Provider store={createApiStore([wallsApi, layoutsApi])}>
      <MemoryRouter initialEntries={['/walls/wall-1']}>
        <Routes>
          <Route path="/walls/:wallIdentifier" element={<WallDetailPage />} />
        </Routes>
      </MemoryRouter>
    </Provider>,
  );
}

describe('WallDetailPage against the real wall cache', () => {
  beforeEach(() => {
    reads = 0;
    sentVersions = [];
    vi.stubGlobal(
      'fetch',
      vi.fn(async (request: Request) => {
        if (!request.url.includes('/walls/wall-1')) return jsonResponse({ chains: [], published: [] });
        if (request.method === 'GET') return answerRead(++reads);
        const version = request.headers.get('If-Match');
        sentVersions.push(version);
        return jsonResponse(wallAt(Number(version?.replace(/\D/g, '')) + 1));
      }),
    );
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('Steps on from the version the last switch returned, before the wall is read again', async () => {
    answerRead = (request) => (request === 1 ? Promise.resolve(jsonResponse(wallAt(3))) : new Promise(() => {}));
    renderPage();

    fireEvent.click(await screen.findByRole('button', { name: 'Next' }));
    await waitFor(() => expect(reads).toBe(2));
    await waitFor(() =>
      expect(screen.getByRole('button', { name: 'Next' })).not.toHaveAttribute('aria-disabled', 'true'),
    );
    fireEvent.click(screen.getByRole('button', { name: 'Next' }));

    await waitFor(() => expect(sentVersions).toHaveLength(2));
    expect(sentVersions[1]).toBe(sentVersions[0]!.replace('3', '4'));
  });

  it('Offers to read the wall again when the first read fails', async () => {
    answerRead = (request) =>
      Promise.resolve(request === 1 ? new Response('', { status: 502 }) : jsonResponse(wallAt(3)));
    renderPage();

    fireEvent.click(await screen.findByRole('button', { name: 'Retry' }));

    expect(await screen.findByRole('heading', { name: 'Line 3' })).toBeInTheDocument();
  });
});
