import '../../test/consoleSession';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { Provider } from 'react-redux';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { jsonResponse } from '@smart-sentinel-eye/shared/test/responses';
import { createApiStore } from '@smart-sentinel-eye/shared/store';

// The gateway origin is read when the module loads.
vi.stubEnv('VITE_API_GATEWAY_URL', 'http://gateway.test');

const { layoutsApi } = await import('@smart-sentinel-eye/shared/api/layouts.api');
const { wallsApi } = await import('@smart-sentinel-eye/shared/api/walls.api');
const { WallsPage } = await import('./WallsPage');

const layout = (name: string) => ({
  layoutIdentifier: `id-${name}`,
  name,
  revisionNumber: 1,
  gridRows: 1,
  gridCols: 1,
  tiles: [],
  publishedAt: '2026-09-26T10:00:00Z',
});

/** Refuses a wall that names a layout which is not published, as the real endpoint does. */
function openWallsPage(...names: string[]) {
  const server = { published: names };
  vi.stubGlobal(
    'fetch',
    vi.fn(async (request: Request) => {
      const { pathname, searchParams } = new URL(request.url);
      if (pathname.endsWith('/layouts')) {
        const layouts = server.published.map(layout);
        // Only a list filtered by state fills `published`; the whole list comes as chains.
        return jsonResponse(
          searchParams.has('state') ? { chains: [], published: layouts } : { chains: layouts, published: [] },
        );
      }
      if (request.method !== 'POST') return jsonResponse([]);
      const { scenes } = (await request.json()) as { scenes: string[] };
      const gone = scenes.find((scene) => !server.published.some((name) => `id-${name}` === scene));
      if (gone === undefined) return jsonResponse('wall-1', 201);
      const detail = `Layout '${gone}' has no Published revision.`;
      return jsonResponse({ title: 'WALL_SCENE_NOT_PUBLISHED', status: 409, detail }, 409);
    }),
  );
  render(
    <Provider store={createApiStore([layoutsApi, wallsApi])}>
      <MemoryRouter>
        <WallsPage />
      </MemoryRouter>
    </Provider>,
  );
  return server;
}

describe('WallsPage - the layouts offered for a new wall', () => {
  afterEach(() => vi.unstubAllGlobals());

  it('Offers a layout that was published while the page was already open', async () => {
    const user = userEvent.setup();
    const server = openWallsPage('A', 'B');
    await screen.findByText('No walls to show.');
    server.published = ['A', 'B', 'C'];

    await user.click(screen.getByRole('button', { name: 'New wall' }));

    expect(await screen.findByRole('checkbox', { name: 'C' })).toBeInTheDocument();
  });

  it('Closes without creating anything when the operator cancels', async () => {
    const user = userEvent.setup();
    openWallsPage('A', 'B');
    await user.click(await screen.findByRole('button', { name: 'New wall' }));
    await user.type(await screen.findByLabelText('Name'), 'hall');

    await user.click(screen.getByRole('button', { name: 'Cancel' }));

    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    expect(vi.mocked(fetch).mock.calls.every(([request]) => (request as Request).method === 'GET')).toBe(true);
  });

  it('Names a layout published while the page was already open in the scene order', async () => {
    const user = userEvent.setup();
    const server = openWallsPage('A', 'B');
    await screen.findByText('No walls to show.');
    server.published = ['A', 'B', 'C'];

    await user.click(screen.getByRole('button', { name: 'New wall' }));
    await user.click(await screen.findByRole('checkbox', { name: 'C' }));

    expect(await screen.findByRole('button', { name: 'Move C up' })).toBeInTheDocument();
  });

  it('Marks the scene a refusal was about, so it can be taken back and the wall saved', async () => {
    const user = userEvent.setup();
    const server = openWallsPage('A', 'B', 'C');
    await user.click(await screen.findByRole('button', { name: 'New wall' }));
    await user.type(await screen.findByLabelText('Name'), 'Hall 3');
    for (const name of ['A', 'B', 'C']) await user.click(await screen.findByRole('checkbox', { name }));
    server.published = ['A', 'B'];

    await user.click(screen.getByRole('button', { name: 'Save' }));
    await screen.findByText(/has no Published revision/);
    await user.click(await screen.findByRole('checkbox', { name: /no longer published/ }));
    await user.click(screen.getByRole('button', { name: 'Save' }));

    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
  });
});
