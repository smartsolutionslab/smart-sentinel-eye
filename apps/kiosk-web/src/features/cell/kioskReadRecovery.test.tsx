import type { ReactNode } from 'react';
import { act, cleanup, renderHook } from '@testing-library/react';
import { Provider } from 'react-redux';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { LayoutTile } from '@smart-sentinel-eye/shared/api/layouts.api';
import type { OverlayRevision, OverlayTextElement } from '@smart-sentinel-eye/shared/api/overlays.api';

// gateway.ts resolves the API origin at module load, and Node's `Request` rejects a relative URL.
vi.stubEnv('VITE_API_GATEWAY_URL', 'http://gateway.test');

const { createApiStore } = await import('@smart-sentinel-eye/shared/store');
const { overlaysApi } = await import('@smart-sentinel-eye/shared/api/overlays.api');
const { systemVariablesApi } = await import('@smart-sentinel-eye/shared/api/systemVariables.api');
const { useOverlayHubHandlers } = await import('./useOverlayHubHandlers');
const { useTileOverlay } = await import('./layoutGrid/useTileOverlay');
const { useTileLiveElements } = await import('./layoutGrid/useTileLiveElements');

// The queries are real: what is under test is what RTK's cache holds after reads fail, overlap or arrive late.
const OVERLAY = 'overlay-1';
const FAB = 'munich';
const TEMPLATE = 'OEE {{oee}}';
// RTK batches its notifications on a timer.
const SETTLE_MS = 50;

const tile: LayoutTile = {
  cameraIdentifier: 'cam-a',
  overlayIdentifier: OVERLAY,
  row: 0,
  col: 0,
  rowSpan: 1,
  colSpan: 1,
};

const textElement = {
  kind: 'Text',
  color: '#FFFFFFD9',
  text: TEMPLATE,
  normalizedX: 0.1,
  normalizedY: 0.1,
  normalizedWidth: 0.2,
  normalizedHeight: 0.1,
  fontSizePx: 24,
} as OverlayTextElement;

const revision = (revisionNumber: number, text: string) => ({
  revisionIdentifier: `revision-${revisionNumber}`,
  revisionNumber,
  state: 'Published',
  elements: [{ ...textElement, text }],
});

const overlay = (revisionNumber: number, text: string) =>
  Response.json({ overlayIdentifier: OVERLAY, version: 1, name: 'OEE', revisions: [revision(revisionNumber, text)] });

const snapshot = (resolved: string, version: number) =>
  Response.json({ overlayIdentifier: OVERLAY, texts: [{ template: TEMPLATE, resolved }], version });

const unavailable = () => new Response(null, { status: 502 });

describe('The reads behind a wall tile', () => {
  let answer: () => Response | Promise<Response>;
  let requests: number;
  let store: ReturnType<typeof createApiStore<[typeof overlaysApi, typeof systemVariablesApi]>>;

  const wrapper = ({ children }: { children: ReactNode }) => <Provider store={store}>{children}</Provider>;
  const advance = (milliseconds: number) => act(() => vi.advanceTimersByTimeAsync(milliseconds));

  beforeEach(() => {
    vi.useFakeTimers();
    vi.spyOn(Math, 'random').mockReturnValue(0.5);
    vi.spyOn(console, 'info').mockImplementation(() => undefined);
    requests = 0;
    store = createApiStore([overlaysApi, systemVariablesApi]);
    vi.stubGlobal(
      'fetch',
      vi.fn(async () => {
        requests += 1;
        return answer();
      }),
    );
  });

  afterEach(() => {
    cleanup();
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
    vi.useRealTimers();
  });

  const renderLiveText = () => {
    const view = renderHook(
      () => {
        const { handlers } = useOverlayHubHandlers([tile], FAB);
        const { liveElements } = useTileLiveElements({
          overlayIdentifier: OVERLAY,
          publishedOverlay: revision(1, TEMPLATE) as unknown as OverlayRevision,
          elements: [textElement],
          textElements: [textElement],
          hasPlaceholder: true,
          fab: FAB,
        });
        return { handlers, liveElements };
      },
      { wrapper },
    );
    return {
      shownText: () => {
        const [first] = view.result.current.liveElements ?? [];
        return first?.kind === 'Text' ? first.text : undefined;
      },
      push: (resolved: string, version: number) =>
        act(async () => {
          view.result.current.handlers.onResolvedOverlayTextChanged?.({
            overlay: OVERLAY,
            fab: FAB,
            texts: [{ template: TEMPLATE, resolved }],
            version,
          });
          await vi.advanceTimersByTimeAsync(SETTLE_MS);
        }),
    };
  };

  const renderOverlay = () => {
    const view = renderHook(() => useTileOverlay({ tile, unavailable: false, onLabelVerdict: () => undefined }), {
      wrapper,
    });
    return { shownText: () => view.result.current.textElements?.[0]?.text };
  };

  const republish = () =>
    act(async () => {
      store.dispatch(overlaysApi.util.invalidateTags([{ type: 'Overlay', id: OVERLAY }]));
      await vi.advanceTimersByTimeAsync(SETTLE_MS);
    });

  it('Keeps a pushed value when a snapshot read that started before the push answers after it', async () => {
    answer = () => snapshot('OEE 10', 10);
    const { shownText, push } = renderLiveText();
    await advance(SETTLE_MS);
    expect(shownText()).toBe('OEE 10');

    let release: (response: Response) => void = () => undefined;
    answer = () => new Promise<Response>((resolve) => (release = resolve));
    await act(async () => {
      store.dispatch(systemVariablesApi.util.invalidateTags([{ type: 'OverlaySnapshot', id: 'ALL' }]));
      await vi.advanceTimersByTimeAsync(SETTLE_MS);
    });
    expect(requests).toBe(2);
    await push('OEE 12', 12);
    expect(shownText()).toBe('OEE 12');

    await act(async () => {
      release(snapshot('OEE 11', 11));
      await vi.advanceTimersByTimeAsync(SETTLE_MS);
    });

    expect(shownText()).toBe('OEE 12');
  });

  it('Still takes the answer of a snapshot read that starts after the push', async () => {
    answer = () => snapshot('OEE 10', 10);
    const { shownText, push } = renderLiveText();
    await advance(SETTLE_MS);
    await push('OEE 12', 12);

    answer = () => snapshot('OEE 13', 13);
    await act(async () => {
      store.dispatch(systemVariablesApi.util.invalidateTags([{ type: 'OverlaySnapshot', id: 'ALL' }]));
      await vi.advanceTimersByTimeAsync(SETTLE_MS);
    });

    expect(shownText()).toBe('OEE 13');
  });

  it('Reads the resolved text again when the first read fails', async () => {
    answer = unavailable;
    const { shownText } = renderLiveText();
    await advance(SETTLE_MS);
    expect(shownText()).toBe(TEMPLATE);

    answer = () => snapshot('OEE 10', 10);
    await advance(60_000);

    expect(shownText()).toBe('OEE 10');
  });

  it('Reads the overlay again when the first read fails', async () => {
    answer = unavailable;
    const { shownText } = renderOverlay();
    await advance(SETTLE_MS);
    expect(shownText()).toBeUndefined();

    answer = () => overlay(1, 'Line 3');
    await advance(60_000);

    expect(shownText()).toBe('Line 3');
  });

  it('Keeps the overlay it has and reads again when the read after a republish fails', async () => {
    answer = () => overlay(1, 'Line 3');
    const { shownText } = renderOverlay();
    await advance(SETTLE_MS);

    answer = unavailable;
    await republish();
    expect(shownText()).toBe('Line 3');

    answer = () => overlay(2, 'Line 4');
    await advance(60_000);

    expect(shownText()).toBe('Line 4');
  });

  it('Spaces the retries out while the overlay service stays away, and stops once it answers', async () => {
    answer = () => overlay(1, 'Line 3');
    renderOverlay();
    await advance(SETTLE_MS);
    answer = unavailable;
    await republish();

    await advance(10 * 60_000);
    // At most one immediate retry, a short ladder, then one attempt per ladder ceiling.
    expect(requests).toBeGreaterThan(10);
    expect(requests).toBeLessThan(40);

    answer = () => overlay(1, 'Line 3');
    await advance(60_000);
    const settled = requests;
    await advance(10 * 60_000);

    expect(requests).toBe(settled);
  });
});
