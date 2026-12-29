// @vitest-environment jsdom
import { act, cleanup, render, screen } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { FakePeerConnection, sdpResponse } from '@smart-sentinel-eye/shared/test/whepFakes';

/**
 * Issue #2846 (ADR-0169) safety net, at this call site. `CameraViewer`
 * stopped calling `useGetStreamQuery` itself; `CameraDetailViewer` is the
 * seam that now makes that real call and hands the result down as props.
 * This proves the whole chain — hook result in, the right `whepUrl` reaching
 * the WHEP session, a failed read painting "Viewer error" — survives that
 * split, the same way `CameraTile.test.tsx` does for the kiosk wrapper.
 */

const useGetStreamQueryMock = vi.fn();

vi.mock('@smart-sentinel-eye/shared/api/streams.api', () => ({
  useGetStreamQuery: (...args: unknown[]) => useGetStreamQueryMock(...args),
}));

const { CameraDetailViewer } = await import('./CameraDetailViewer');

async function flushMicrotasks() {
  await act(async () => {
    for (let i = 0; i < 12; i += 1) {
      await Promise.resolve();
    }
  });
}

describe('CameraDetailViewer — the hook/composite seam', () => {
  let fetchMock: ReturnType<typeof vi.fn>;

  beforeEach(() => {
    FakePeerConnection.instances = [];
    (globalThis as unknown as { RTCPeerConnection: typeof FakePeerConnection }).RTCPeerConnection = FakePeerConnection;
    fetchMock = vi.fn().mockResolvedValue(sdpResponse('http://sfu.test/cam-42/whep/session-1'));
    globalThis.fetch = fetchMock as unknown as typeof fetch;
  });

  afterEach(() => {
    cleanup();
    vi.restoreAllMocks();
  });

  it("Opens the WHEP session against the hook's own whepUrl", async () => {
    useGetStreamQueryMock.mockReturnValue({
      data: { state: 'Healthy', whepUrl: 'http://sfu.test/cam-42/whep', error: null },
      currentData: { state: 'Healthy', whepUrl: 'http://sfu.test/cam-42/whep', error: null },
      isLoading: false,
      error: undefined,
    });

    render(<CameraDetailViewer cameraIdentifier="cam-42" getToken={async () => 'token'} />);
    await flushMicrotasks();

    const posts = fetchMock.mock.calls.filter(([url]) => String(url).startsWith('http://sfu.test/cam-42/whep'));
    expect(posts).toHaveLength(1);
  });

  it('Reads Viewer error when the hook itself failed to read the stream', async () => {
    useGetStreamQueryMock.mockReturnValue({
      data: undefined,
      currentData: undefined,
      isLoading: false,
      error: new Error('socket closed'),
    });

    render(<CameraDetailViewer cameraIdentifier="cam-42" getToken={async () => 'token'} />);
    await flushMicrotasks();

    expect(screen.getByText('Viewer error')).toBeVisible();
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it('Re-reads the stream when WHEP answers 401', async () => {
    const refetch = vi.fn();
    useGetStreamQueryMock.mockReturnValue({
      data: { state: 'Healthy', whepUrl: 'http://sfu.test/cam-42/whep', error: null },
      currentData: { state: 'Healthy', whepUrl: 'http://sfu.test/cam-42/whep', error: null },
      isLoading: false,
      error: undefined,
      refetch,
    });
    fetchMock.mockResolvedValue({ ok: false, status: 401, text: async () => 'unauthorized' });

    render(<CameraDetailViewer cameraIdentifier="cam-42" getToken={async () => 'token'} />);
    await flushMicrotasks();

    expect(refetch).toHaveBeenCalledTimes(1);
  });
});
