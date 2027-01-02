import '../../test/consoleSession';
import { render, screen, waitFor } from '@testing-library/react';
import { Provider } from 'react-redux';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, describe, expect, it, vi } from 'vitest';
import {
  fireWindowFocus,
  installFocusListeners,
  settleRunningQueries,
} from '@smart-sentinel-eye/shared/test/focusRefetch';
import { jsonResponse, problemResponse } from '@smart-sentinel-eye/shared/test/responses';
import { createApiStore } from '@smart-sentinel-eye/shared/store';

// gateway.ts resolves the API origin at module load; stub it before any
// dynamic import touches overlays.api.
vi.stubEnv('VITE_API_GATEWAY_URL', 'http://gateway.test');

const { overlaysApi } = await import('@smart-sentinel-eye/shared/api/overlays.api');
const { OverlaysPage } = await import('./OverlaysPage');

/**
 * Spec 317 (#2751) T009, plan.md §4 row 8. Real `overlaysApi` against a
 * real store, `fetch` stubbed at the network boundary. RED today —
 * `OverlaysPage.tsx` passes no `refetchOnFocus` and nothing calls
 * `setupListeners`.
 */

function chain() {
  return {
    overlayIdentifier: '11111111-1111-1111-1111-111111111111',
    version: 0,
    name: 'Line-1 Title',
    createdAt: '2026-05-27T10:00:00Z',
    createdBy: '22222222-2222-2222-2222-222222222222',
    revisions: [
      {
        revisionIdentifier: '33333333-3333-3333-3333-333333333333',
        revisionNumber: 1,
        state: 'Draft',
        elements: [
          {
            kind: 'Text',
            color: '#9F9F9FD9',
            text: 'Production Line 1',
            normalizedX: 0.1,
            normalizedY: 0.1,
            normalizedWidth: 0.3,
            normalizedHeight: 0.08,
            fontSizePx: 32,
          },
        ],
        createdAt: '2026-05-27T10:00:00Z',
        createdBy: '22222222-2222-2222-2222-222222222222',
        publishedAt: null,
        archivedAt: null,
      },
    ],
  };
}

function listResponse() {
  return { chains: [chain()], published: [] };
}

function createStore() {
  return createApiStore([overlaysApi]);
}

function renderPage(store: ReturnType<typeof createStore>) {
  return render(
    <Provider store={store}>
      <MemoryRouter>
        <OverlaysPage />
      </MemoryRouter>
    </Provider>,
  );
}

describe('OverlaysPage refetches on window focus (spec 317, #2751)', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('A focus sends exactly one new list request', async () => {
    let callCount = 0;
    const fetchMock = vi.fn(() => {
      callCount += 1;
      return Promise.resolve(jsonResponse(listResponse()));
    });
    vi.stubGlobal('fetch', fetchMock);

    const store = createStore();
    installFocusListeners(store);
    renderPage(store);

    await screen.findByText('Line-1 Title');
    expect(callCount).toBe(1);

    fireWindowFocus();
    await settleRunningQueries(store, overlaysApi);

    expect(callCount).toBe(2);
  });

  it('Keeps the list in place while it is read again', async () => {
    let answerRefresh: () => void = () => {};
    const refreshed = new Promise<void>((resolve) => {
      answerRefresh = resolve;
    });
    let callCount = 0;
    vi.stubGlobal(
      'fetch',
      vi.fn(async () => {
        callCount += 1;
        if (callCount > 1) await refreshed;
        return jsonResponse(listResponse());
      }),
    );

    const store = createStore();
    installFocusListeners(store);
    renderPage(store);

    await screen.findByText('Line-1 Title');
    expect(screen.queryByText('Loading…')).toBeNull();
    fireWindowFocus();
    await waitFor(() => expect(callCount).toBe(2));

    expect(screen.queryByText('Loading…')).toBeNull();

    answerRefresh();
    await settleRunningQueries(store, overlaysApi);
  });

  it('Three consecutive 403 focus refreshes drop the stale rows and show the failure banner', async () => {
    let callCount = 0;
    const fetchMock = vi.fn(() => {
      callCount += 1;
      return Promise.resolve(callCount === 1 ? jsonResponse(listResponse()) : problemResponse(403));
    });
    vi.stubGlobal('fetch', fetchMock);

    const store = createStore();
    installFocusListeners(store);
    renderPage(store);

    await screen.findByText('Line-1 Title');

    for (let strike = 0; strike < 3; strike += 1) {
      fireWindowFocus();
      await settleRunningQueries(store, overlaysApi);
    }

    expect(screen.queryByText('Line-1 Title')).toBeNull();
    expect(screen.getByRole('alert')).toHaveTextContent(/could not load overlays/i);
  });

  it('403, 403, 200, 403, 403 via focus is not refused', async () => {
    const refetchOutcomes: Array<200 | 403> = [403, 403, 200, 403, 403];
    let loaded = false;
    const fetchMock = vi.fn(() => {
      if (!loaded) {
        loaded = true;
        return Promise.resolve(jsonResponse(listResponse()));
      }
      const outcome = refetchOutcomes.shift();
      if (outcome === undefined) {
        throw new Error('OverlaysPageFocusRefetch: scripted outcome queue is empty');
      }
      return Promise.resolve(outcome === 200 ? jsonResponse(listResponse()) : problemResponse(outcome));
    });
    vi.stubGlobal('fetch', fetchMock);

    const store = createStore();
    installFocusListeners(store);
    renderPage(store);

    await screen.findByText('Line-1 Title');

    for (let i = 0; i < 5; i += 1) {
      fireWindowFocus();
      await settleRunningQueries(store, overlaysApi);
    }

    // All 5 scripted outcomes must actually have been consumed -- otherwise
    // this passes vacuously if focus never triggers a refetch at all (no
    // strikes, rows stay, "not refused" trivially holds).
    expect(refetchOutcomes).toHaveLength(0);

    // The strike count resets at the 200 and sits at 2, not 3 -- never refused.
    // RetryBanner is unconditional on the *current* error, independent of the
    // strike count, and the final scripted response here is itself a 403 --
    // so RetryBanner legitimately renders. That's a different, already-correct,
    // unchanged behaviour this test isn't about (see the fence test's own
    // narrower scope for the identical sequence: useRevocationFallbackFocus.test.tsx).
    expect(screen.getByRole('alert')).toBeInTheDocument();
    expect(screen.getByText('Line-1 Title')).toBeInTheDocument();
  });
});
