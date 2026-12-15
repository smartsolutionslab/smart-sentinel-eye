import { configureStore } from '@reduxjs/toolkit';
import { afterEach, describe, expect, it, vi } from 'vitest';

// gateway.ts resolves the origin at module load; stub it before the dynamic import.
vi.stubEnv('VITE_API_GATEWAY_URL', 'http://gateway.test');
const { camerasApi } = await import('./cameras.api');

const CAMERA = '0192f3c1-0000-7000-8000-000000000001';

function createStore() {
  return configureStore({
    reducer: { [camerasApi.reducerPath]: camerasApi.reducer },
    middleware: (getDefault) => getDefault().concat(camerasApi.middleware),
  });
}

type Call = (fabId: string | undefined) => Promise<unknown>;

const calls: [string, Call][] = [
  [
    'changeCameraAddress',
    (fabId) =>
      createStore().dispatch(
        camerasApi.endpoints.changeCameraAddress.initiate({
          cameraIdentifier: CAMERA,
          rtspUrl: 'rtsp://10.0.5.12/h264',
          version: 7,
          ...(fabId === undefined ? {} : { fabId }),
        }),
      ),
  ],
  [
    'renameCamera',
    (fabId) =>
      createStore().dispatch(
        camerasApi.endpoints.renameCamera.initiate({
          cameraIdentifier: CAMERA,
          name: 'line-4-inlet',
          version: 7,
          ...(fabId === undefined ? {} : { fabId }),
        }),
      ),
  ],
  [
    'retireCamera',
    (fabId) =>
      createStore().dispatch(
        camerasApi.endpoints.retireCamera.initiate({
          cameraIdentifier: CAMERA,
          ...(fabId === undefined ? {} : { fabId }),
        }),
      ),
  ],
  [
    'getCameraAddress',
    (fabId) =>
      createStore().dispatch(
        camerasApi.endpoints.getCameraAddress.initiate({
          cameraIdentifier: CAMERA,
          ...(fabId === undefined ? {} : { fabId }),
        }),
      ),
  ],
];

describe('camera calls name a fab on the query string', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  function stubFetch() {
    const fetchMock = vi.fn((_request: Request) =>
      Promise.resolve(
        new Response(JSON.stringify({ rtspUrl: 'rtsp://10.0.5.12/h264', version: 7 }), {
          status: 200,
          headers: { 'Content-Type': 'application/json' },
        }),
      ),
    );
    vi.stubGlobal('fetch', fetchMock);
    return fetchMock;
  }

  it.each(calls)('%s sends a given fab as ?fabId=', async (_name, call) => {
    const fetchMock = stubFetch();

    await call('dresden');

    const request = fetchMock.mock.calls[0]?.[0] as Request;
    expect(new URL(request.url).searchParams.get('fabId')).toBe('dresden');
  });

  it.each(calls)('%s sends no query string when it names no fab', async (_name, call) => {
    const fetchMock = stubFetch();

    await call(undefined);

    const request = fetchMock.mock.calls[0]?.[0] as Request;
    expect(new URL(request.url).search).toBe('');
  });
});
