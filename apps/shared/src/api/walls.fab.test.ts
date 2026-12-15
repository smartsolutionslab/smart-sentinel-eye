import { configureStore } from '@reduxjs/toolkit';
import { afterEach, describe, expect, it, vi } from 'vitest';

// gateway.ts resolves the origin at module load; stub it before the dynamic import.
vi.stubEnv('VITE_API_GATEWAY_URL', 'http://gateway.test');
const { wallsApi } = await import('./walls.api');

const wall = { name: 'Line 3 rotation', scenes: ['layout-a', 'layout-b'] };

function createStore() {
  return configureStore({
    reducer: { [wallsApi.reducerPath]: wallsApi.reducer },
    middleware: (getDefault) => getDefault().concat(wallsApi.middleware),
  });
}

describe('createWall without a fab', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('createWall with no fab sends no query string and the same body as before', async () => {
    const fetchMock = vi.fn((_request: Request) =>
      Promise.resolve(
        new Response(JSON.stringify('0192f3c1-0000-7000-8000-000000000008'), {
          status: 201,
          headers: { 'Content-Type': 'application/json' },
        }),
      ),
    );
    vi.stubGlobal('fetch', fetchMock);

    await createStore().dispatch(wallsApi.endpoints.createWall.initiate(wall));

    const request = fetchMock.mock.calls[0]?.[0] as Request;
    expect(request.method).toBe('POST');
    expect(new URL(request.url).search).toBe('');
    expect(await request.json()).toEqual({ name: wall.name, scenes: wall.scenes });
  });

  it('createWall names a chosen fab on the query string and keeps it out of the body', async () => {
    const fetchMock = vi.fn((_request: Request) =>
      Promise.resolve(
        new Response(JSON.stringify('0192f3c1-0000-7000-8000-000000000008'), {
          status: 201,
          headers: { 'Content-Type': 'application/json' },
        }),
      ),
    );
    vi.stubGlobal('fetch', fetchMock);

    await createStore().dispatch(wallsApi.endpoints.createWall.initiate({ ...wall, fabId: 'dresden' }));

    const request = fetchMock.mock.calls[0]?.[0] as Request;
    expect(request.method).toBe('POST');
    expect(new URL(request.url).searchParams.get('fabId')).toBe('dresden');
    expect(await request.json()).toEqual({ name: wall.name, scenes: wall.scenes });
  });
});
