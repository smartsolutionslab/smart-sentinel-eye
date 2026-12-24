import type { ReactNode } from 'react';
import { cleanup, renderHook, waitFor } from '@testing-library/react';
import { Provider } from 'react-redux';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { LayoutTile } from '@smart-sentinel-eye/shared/api/layouts.api';

// gateway.ts resolves the API origin at module load, and Node's `Request` rejects a relative URL.
vi.stubEnv('VITE_API_GATEWAY_URL', 'http://gateway.test');

const { createApiStore } = await import('@smart-sentinel-eye/shared/store');
const { overlaysApi } = await import('@smart-sentinel-eye/shared/api/overlays.api');
const { useTileOverlay } = await import('./useTileOverlay');

// The query hook is real: a double cannot tell RTK's `data` (the last answer for any overlay) from
// `currentData` (the answer for this one).
const FIRST = 'overlay-first';
const SECOND = 'overlay-second';

const overlayNamed = (overlayIdentifier: string) => ({
  overlayIdentifier,
  version: 1,
  name: overlayIdentifier,
  createdAt: '2026-05-27T10:00:00Z',
  createdBy: 'operator',
  revisions: [
    {
      revisionIdentifier: `${overlayIdentifier}-1`,
      revisionNumber: 1,
      state: 'Published',
      elements: [{ kind: 'Text', color: '#FFFFFFD9', text: overlayIdentifier }],
      createdAt: '2026-05-27T10:00:00Z',
      createdBy: 'operator',
      publishedAt: '2026-05-27T10:00:00Z',
      archivedAt: null,
    },
  ],
});

const tileBoundTo = (overlayIdentifier: string | null): LayoutTile => ({
  cameraIdentifier: 'cam-a',
  overlayIdentifier,
  row: 0,
  col: 0,
  rowSpan: 1,
  colSpan: 1,
});

describe('useTileOverlay — the overlay a mounted tile shows after its layout is republished', () => {
  let answers: Record<string, () => Response>;

  beforeEach(() => {
    answers = {
      [FIRST]: () => Response.json(overlayNamed(FIRST)),
      [SECOND]: () => Response.json(overlayNamed(SECOND)),
    };
    vi.stubGlobal(
      'fetch',
      vi.fn(async (request: Request) => answers[request.url.split('/').at(-1) ?? '']!()),
    );
  });

  afterEach(() => {
    cleanup();
    vi.unstubAllGlobals();
  });

  function renderTile(tile: LayoutTile) {
    const store = createApiStore([overlaysApi]);
    const wrapper = ({ children }: { children: ReactNode }) => <Provider store={store}>{children}</Provider>;
    const view = renderHook(
      (props: { tile: LayoutTile }) =>
        useTileOverlay({ tile: props.tile, unavailable: false, onLabelVerdict: () => undefined }),
      { initialProps: { tile }, wrapper },
    );
    const shownText = () => view.result.current.textElements?.[0]?.text;
    return { ...view, shownText };
  }

  it('shows nothing once the tile no longer binds an overlay', async () => {
    const { rerender, shownText } = renderTile(tileBoundTo(FIRST));
    await waitFor(() => expect(shownText()).toBe(FIRST));

    rerender({ tile: tileBoundTo(null) });

    expect(shownText()).toBeUndefined();
  });

  it('does not show the previous overlay while the new one cannot be read', async () => {
    answers[SECOND] = () => new Response(null, { status: 500 });
    const { rerender, shownText } = renderTile(tileBoundTo(FIRST));
    await waitFor(() => expect(shownText()).toBe(FIRST));

    rerender({ tile: tileBoundTo(SECOND) });

    expect(shownText()).toBeUndefined();
  });
});
