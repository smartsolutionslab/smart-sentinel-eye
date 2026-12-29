import { configureStore } from '@reduxjs/toolkit';
import { cleanup, render, screen, waitFor } from '@testing-library/react';
import { Provider } from 'react-redux';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { StreamHealth } from '@smart-sentinel-eye/shared/api/streams.api';

// gateway.ts resolves the API origin at module load, and Node's `Request` rejects a relative URL.
vi.stubEnv('VITE_API_GATEWAY_URL', 'http://gateway.test');

const handedDown: (string | undefined)[] = [];
vi.mock('@smart-sentinel-eye/shared/ui/composites/FrameGrabber', () => ({
  FrameGrabber: ({ stream }: { stream: StreamHealth | undefined }) => {
    handedDown.push(stream?.state);
    return <p>{stream?.state ?? 'waiting'}</p>;
  },
}));

const { streamsApi } = await import('@smart-sentinel-eye/shared/api/streams.api');
const { CameraFrameGrabber } = await import('./CameraFrameGrabber');

describe('CameraFrameGrabber', () => {
  afterEach(() => {
    cleanup();
    vi.unstubAllGlobals();
  });

  it('Asks again for a camera that was offline at the last capture', async () => {
    let state = 'Offline';
    vi.stubGlobal(
      'fetch',
      vi.fn(async () => Response.json({ cameraIdentifier: 'camera-1', state })),
    );
    const store = configureStore({
      reducer: { [streamsApi.reducerPath]: streamsApi.reducer },
      middleware: (defaults) => defaults().concat(streamsApi.middleware),
    });
    const capture = () =>
      render(
        <Provider store={store}>
          <CameraFrameGrabber
            cameraIdentifier="camera-1"
            getToken={() => Promise.resolve(null)}
            onCaptured={vi.fn()}
            onFailed={vi.fn()}
          />
        </Provider>,
      );
    const first = capture();
    await waitFor(() => expect(screen.getByText('Offline')).toBeInTheDocument());
    first.unmount();

    state = 'Live';
    handedDown.length = 0;
    // The two captures need different milliseconds for the first answer to count as older.
    await new Promise((resolve) => setTimeout(resolve, 5));
    capture();

    await waitFor(() => expect(screen.getByText('Live')).toBeInTheDocument());
    expect(handedDown).not.toContain('Offline');
  });
});
