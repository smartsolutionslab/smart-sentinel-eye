import { configureStore } from '@reduxjs/toolkit';
import { afterEach, describe, expect, it, vi } from 'vitest';

// gateway.ts resolves the origin at module load; stub it before the dynamic import.
vi.stubEnv('VITE_API_GATEWAY_URL', 'http://gateway.test');
const { layoutsApi } = await import('./layouts.api');

const CAMERA = '11111111-1111-1111-1111-111111111111';

const draft = {
  name: 'Line 3 overview',
  grid: { rows: 1, cols: 1 },
  tiles: [{ cameraIdentifier: CAMERA, overlayIdentifier: null, row: 0, col: 0, rowSpan: 1, colSpan: 1 }],
};

function createStore() {
  return configureStore({
    reducer: { [layoutsApi.reducerPath]: layoutsApi.reducer },
    middleware: (getDefault) => getDefault().concat(layoutsApi.middleware),
  });
}

describe('createLayoutDraft without a fab', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('createLayoutDraft with no fab sends no query string and the same body as before', async () => {
    const fetchMock = vi.fn((_request: Request) =>
      Promise.resolve(
        new Response(JSON.stringify('0192f3c1-0000-7000-8000-000000000009'), {
          status: 201,
          headers: { 'Content-Type': 'application/json' },
        }),
      ),
    );
    vi.stubGlobal('fetch', fetchMock);

    await createStore().dispatch(layoutsApi.endpoints.createLayoutDraft.initiate(draft));

    const request = fetchMock.mock.calls[0]?.[0] as Request;
    expect(request.method).toBe('POST');
    expect(new URL(request.url).search).toBe('');
    expect(await request.json()).toEqual({ name: draft.name, grid: draft.grid, tiles: draft.tiles });
  });

  it('createLayoutDraft names a chosen fab on the query string and keeps it out of the body', async () => {
    const fetchMock = vi.fn((_request: Request) =>
      Promise.resolve(
        new Response(JSON.stringify('0192f3c1-0000-7000-8000-000000000009'), {
          status: 201,
          headers: { 'Content-Type': 'application/json' },
        }),
      ),
    );
    vi.stubGlobal('fetch', fetchMock);

    await createStore().dispatch(layoutsApi.endpoints.createLayoutDraft.initiate({ ...draft, fabId: 'dresden' }));

    const request = fetchMock.mock.calls[0]?.[0] as Request;
    expect(request.method).toBe('POST');
    expect(new URL(request.url).searchParams.get('fabId')).toBe('dresden');
    expect(await request.json()).toEqual({ name: draft.name, grid: draft.grid, tiles: draft.tiles });
  });
});
