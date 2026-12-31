import type { ReactNode } from 'react';
import { act, cleanup, renderHook } from '@testing-library/react';
import { Provider } from 'react-redux';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { LayoutTile } from '@smart-sentinel-eye/shared/api/layouts.api';

// gateway.ts resolves the API origin at module load, and Node's `Request` rejects a relative URL.
vi.stubEnv('VITE_API_GATEWAY_URL', 'http://gateway.test');

const { createApiStore } = await import('@smart-sentinel-eye/shared/store');
const { overlaysApi } = await import('@smart-sentinel-eye/shared/api/overlays.api');
const { systemVariablesApi } = await import('@smart-sentinel-eye/shared/api/systemVariables.api');
const { useOverlayHubHandlers } = await import('./useOverlayHubHandlers');
const { useTileOverlay } = await import('./layoutGrid/useTileOverlay');
const { useTileLiveElements } = await import('./layoutGrid/useTileLiveElements');

const OVERLAY = 'overlay-1';
const FAB = 'munich';
const TEMPLATE = 'OEE {{oee}}';
// RTK batches its notifications on a timer.
const SETTLE_MS = 50;
const HOUR_MS = 3_600_000;

const bound: LayoutTile = {
  cameraIdentifier: 'cam-a',
  overlayIdentifier: OVERLAY,
  row: 0,
  col: 0,
  rowSpan: 1,
  colSpan: 1,
};
const unbound: LayoutTile = { ...bound, overlayIdentifier: null };

describe('What a hub frame does to the wall', () => {
  // What the server holds; the queries and their cache are real.
  let label: string;
  let state: string;
  let resolved: string;
  let revision: number;
  let store: ReturnType<typeof createApiStore<[typeof overlaysApi, typeof systemVariablesApi]>>;

  const advance = (milliseconds: number) => act(() => vi.advanceTimersByTimeAsync(milliseconds));

  beforeEach(() => {
    vi.useFakeTimers();
    label = 'Line 3';
    state = 'Published';
    resolved = 'OEE 10';
    revision = 1;
    store = createApiStore([overlaysApi, systemVariablesApi]);
    vi.stubGlobal(
      'fetch',
      vi.fn(async (request: Request) =>
        request.url.includes('snapshot')
          ? Response.json({ overlayIdentifier: OVERLAY, texts: [{ template: TEMPLATE, resolved }], version: 1 })
          : Response.json({
              overlayIdentifier: OVERLAY,
              version: 1,
              name: 'OEE',
              revisions: [
                {
                  revisionIdentifier: 'revision-1',
                  revisionNumber: revision,
                  state,
                  elements: [
                    {
                      kind: 'Text',
                      color: '#FFFFFFD9',
                      text: label,
                      normalizedX: 0.1,
                      normalizedY: 0.1,
                      normalizedWidth: 0.2,
                      normalizedHeight: 0.1,
                      fontSizePx: 24,
                    },
                  ],
                },
              ],
            }),
      ),
    );
  });

  afterEach(() => {
    cleanup();
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
    vi.useRealTimers();
  });

  const renderTile = () => {
    const view = renderHook(
      ({ tile }: { tile: LayoutTile }) => {
        const hub = useOverlayHubHandlers([tile], FAB);
        const overlay = useTileOverlay({
          tile,
          unavailable: hub.unavailableOverlays.has(OVERLAY),
          onLabelVerdict: hub.onLabelVerdict,
        });
        const [first] = useTileLiveElements({ ...overlay, fab: FAB }).liveElements ?? [];
        return {
          handlers: hub.handlers,
          highlighted: hub.highlightedOverlays.has(OVERLAY),
          unavailable: overlay.overlayUnavailable,
          text: first?.kind === 'Text' ? first.text : undefined,
        };
      },
      {
        wrapper: ({ children }: { children: ReactNode }) => <Provider store={store}>{children}</Provider>,
        initialProps: { tile: bound },
      },
    );
    return {
      shown: () => view.result.current,
      show: async (tile: LayoutTile) => {
        view.rerender({ tile });
        await advance(SETTLE_MS);
      },
    };
  };

  it('Ends a highlight whose timer runs a fraction of a millisecond before the clock says so', async () => {
    const { shown } = renderTile();
    await advance(SETTLE_MS);
    act(() => shown().handlers.onOverlayHighlightChanged({ overlay: OVERLAY, fab: FAB, durationMs: 1000 }));
    expect(shown().highlighted).toBe(true);
    const clock = performance.now.bind(performance);
    vi.spyOn(performance, 'now').mockImplementation(() => clock() - 0.1);

    await advance(HOUR_MS);

    expect(shown().highlighted).toBe(false);
  });

  it.each([
    ['later, longer', 1000, 3000],
    ['later, shorter', 3500, 1000],
  ])('Keeps a tile lit until the last of two highlights is over (%s)', async (_, first, second) => {
    const { shown } = renderTile();
    await advance(SETTLE_MS);
    act(() => shown().handlers.onOverlayHighlightChanged({ overlay: OVERLAY, fab: FAB, durationMs: first }));
    await advance(500);
    act(() => shown().handlers.onOverlayHighlightChanged({ overlay: OVERLAY, fab: FAB, durationMs: second }));

    await advance(2990);
    expect(shown().highlighted).toBe(true);
    await advance(10);
    expect(shown().highlighted).toBe(false);
  });

  // RTK keeps the answer of a query nobody uses for a minute, and serves it to a tile that asks again.
  describe('For an overlay that has left the layout and is back within a minute', () => {
    const leaveAndReturn = async (
      whileAway: (handlers: ReturnType<typeof useOverlayHubHandlers>['handlers']) => void,
    ) => {
      const tile = renderTile();
      await advance(SETTLE_MS);
      const before = tile.shown().text;
      await tile.show(unbound);
      act(() => whileAway(tile.shown().handlers));
      await advance(5000);
      await tile.show(bound);
      return { before, after: tile.shown() };
    };

    it('Shows the revision published meanwhile', async () => {
      const { before, after } = await leaveAndReturn((handlers) => {
        label = 'Line 4';
        handlers.onOverlayPublished({
          overlay: OVERLAY,
          revisionNumber: 2,
          name: 'OEE',
          elements: [],
          publishedAt: '',
        });
      });

      expect(before).toBe('Line 3');
      expect(after.text).toBe('Line 4');
    });

    it('Reports it unavailable when it was archived meanwhile', async () => {
      const { after } = await leaveAndReturn((handlers) => {
        state = 'Archived';
        handlers.onOverlayArchived({ overlay: OVERLAY, revisionNumber: 1, archivedAt: '' });
      });

      expect(after.unavailable).toBe(true);
    });

    // The hub leaves out a fab in which no published layout carries the overlay at that moment.
    it('Shows the revision published meanwhile without a frame about it', async () => {
      const { before, after } = await leaveAndReturn(() => {
        label = 'Line 4';
      });

      expect(before).toBe('Line 3');
      expect(after.text).toBe('Line 4');
    });

    it('Reports it unavailable when it was archived meanwhile without a frame about it', async () => {
      const { after } = await leaveAndReturn(() => {
        state = 'Archived';
      });

      expect(after.unavailable).toBe(true);
    });

    it('Shows the value set meanwhile', async () => {
      label = TEMPLATE;
      const { before, after } = await leaveAndReturn((handlers) => {
        resolved = 'OEE 20';
        handlers.onResolvedOverlayTextChanged({
          overlay: OVERLAY,
          fab: FAB,
          texts: [{ template: TEMPLATE, resolved }],
          version: 2,
        });
      });

      expect(before).toBe('OEE 10');
      expect(after.text).toBe('OEE 20');
    });
  });

  // A reverted revision is published again under its number, and the archive frame can arrive after the publish frame.
  describe('For a revision published again under its number', () => {
    const republishThenArchive = async (published: number | null, archived: number | null, stateAfter: string) => {
      const tile = renderTile();
      await advance(SETTLE_MS);
      label = 'Line 4';
      act(() =>
        tile.shown().handlers.onOverlayPublished({
          overlay: OVERLAY,
          revisionNumber: 1,
          name: 'OEE',
          elements: [],
          publishedAt: '',
          publication: published,
        }),
      );
      await advance(SETTLE_MS);
      state = stateAfter;
      act(() =>
        tile.shown().handlers.onOverlayArchived({
          overlay: OVERLAY,
          revisionNumber: 1,
          archivedAt: '',
          publication: archived,
        }),
      );
      return tile;
    };

    it('Keeps the tile when the frame ends the publication before', async () => {
      const tile = await republishThenArchive(2, 1, 'Published');

      expect(tile.shown().unavailable).toBe(false);
      await advance(SETTLE_MS);
      expect(tile.shown().unavailable).toBe(false);
      expect(tile.shown().text).toBe('Line 4');
    });

    it.each([
      ['the publication on show', 2, 2],
      ['no publication, as an older server sends it', null, null],
      ['no publication after a publish frame that did', 2, null],
    ])('Takes the tile down at once when the frame names %s', async (_, published, archived) => {
      const tile = await republishThenArchive(published, archived, 'Archived');

      expect(tile.shown().unavailable).toBe(true);
    });
  });

  // The hub told this fab nothing about revision 3, because no published layout carried the overlay then.
  it('Takes down a revision that was published without a frame about it', async () => {
    const tile = renderTile();
    await advance(SETTLE_MS);
    revision = 2;
    act(() =>
      tile.shown().handlers.onOverlayPublished({
        overlay: OVERLAY,
        revisionNumber: 2,
        name: 'OEE',
        elements: [],
        publishedAt: '',
      }),
    );
    await tile.show(unbound);
    revision = 3;
    await tile.show(bound);
    expect(tile.shown().unavailable).toBe(false);

    state = 'Archived';
    act(() => tile.shown().handlers.onOverlayArchived({ overlay: OVERLAY, revisionNumber: 3, archivedAt: '' }));
    await advance(SETTLE_MS);

    expect(tile.shown().unavailable).toBe(true);
  });

  // A wall that has just loaded has seen no publish frame to judge an archive frame by.
  describe('For an archive frame with no publish frame behind it', () => {
    const archive = async (shownRevision: number, archivedRevision: number) => {
      revision = shownRevision;
      const tile = renderTile();
      await advance(SETTLE_MS);
      act(() =>
        tile.shown().handlers.onOverlayArchived({
          overlay: OVERLAY,
          revisionNumber: archivedRevision,
          archivedAt: '',
        }),
      );
      await advance(SETTLE_MS);
      return tile.shown();
    };

    it('Keeps a tile that shows a newer revision available', async () => {
      expect((await archive(5, 4)).unavailable).toBe(false);
    });

    it.each([
      ['the revision shown', 5, 5],
      ['a revision newer than the one shown', 4, 5],
    ])('Reports the tile unavailable for %s', async (_, shownRevision, archivedRevision) => {
      expect((await archive(shownRevision, archivedRevision)).unavailable).toBe(true);
    });
  });

  it('Drops a pushed value older than the snapshot the tile was read with', async () => {
    label = TEMPLATE;
    const answer = vi.mocked(fetch).getMockImplementation()!;
    vi.stubGlobal(
      'fetch',
      vi.fn(async (request: Request) =>
        request.url.includes('snapshot')
          ? Response.json({
              overlayIdentifier: OVERLAY,
              texts: [{ template: TEMPLATE, resolved: 'OEE 50' }],
              version: 5,
            })
          : answer(request),
      ),
    );
    const { shown } = renderTile();
    await advance(SETTLE_MS);
    expect(shown().text).toBe('OEE 50');

    act(() =>
      shown().handlers.onResolvedOverlayTextChanged({
        overlay: OVERLAY,
        fab: FAB,
        texts: [{ template: TEMPLATE, resolved: 'OEE 30' }],
        version: 3,
      }),
    );
    await advance(SETTLE_MS);

    expect(shown().text).toBe('OEE 50');
  });

  it('Shows a pushed value of the same version as the snapshot, which can have been read before the value was saved', async () => {
    label = TEMPLATE;
    const answer = vi.mocked(fetch).getMockImplementation()!;
    vi.stubGlobal(
      'fetch',
      vi.fn(async (request: Request) =>
        request.url.includes('snapshot')
          ? Response.json({
              overlayIdentifier: OVERLAY,
              texts: [{ template: TEMPLATE, resolved: 'OEE 50' }],
              version: 5,
            })
          : answer(request),
      ),
    );
    const { shown } = renderTile();
    await advance(SETTLE_MS);
    expect(shown().text).toBe('OEE 50');

    act(() =>
      shown().handlers.onResolvedOverlayTextChanged({
        overlay: OVERLAY,
        fab: FAB,
        texts: [{ template: TEMPLATE, resolved: 'OEE 30' }],
        version: 5,
      }),
    );
    await advance(SETTLE_MS);

    expect(shown().text).toBe('OEE 30');
  });
});
