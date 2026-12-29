import { cleanup, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { Provider } from 'react-redux';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import {
  fireWindowFocus,
  installFocusListeners,
  settleRunningQueries,
} from '@smart-sentinel-eye/shared/test/focusRefetch';
import { jsonResponse } from '@smart-sentinel-eye/shared/test/responses';
import { createApiStore } from '@smart-sentinel-eye/shared/store';

// gateway.ts resolves the API origin at module load.
vi.stubEnv('VITE_API_GATEWAY_URL', 'http://gateway.test');

vi.mock('@smart-sentinel-eye/shared/ui/composites/FrameGrabber', () => ({ FrameGrabber: () => null }));
vi.mock('../../overlays/OverlayDraftForm', () => ({ OverlayDraftForm: () => <div data-testid="draft-form" /> }));

const { overlaysApi } = await import('@smart-sentinel-eye/shared/api/overlays.api');
const { layoutsApi } = await import('@smart-sentinel-eye/shared/api/layouts.api');
const { streamsApi } = await import('@smart-sentinel-eye/shared/api/streams.api');
const { systemVariablesApi } = await import('@smart-sentinel-eye/shared/api/systemVariables.api');
const { TileView } = await import('./TileView');

const OVERLAY = '55555555-5555-5555-5555-555555555555';
let state: 'Draft' | 'Published' = 'Draft';
let overlayReads = 0;

function answer(url: string): Response {
  if (url.endsWith(`/${OVERLAY}`)) {
    overlayReads += 1;
    return jsonResponse({
      overlayIdentifier: OVERLAY,
      version: 1,
      name: 'Line speed',
      createdAt: '2026-10-01T00:00:00Z',
      createdBy: 'operator',
      revisions: [
        {
          revisionIdentifier: 'rev-1',
          revisionNumber: 1,
          state,
          elements: [],
          createdAt: '2026-10-01T00:00:00Z',
          createdBy: 'operator',
          publishedAt: null,
          archivedAt: null,
        },
      ],
    });
  }
  return jsonResponse({ chains: [], published: [] });
}

function renderView() {
  const store = createApiStore([overlaysApi, layoutsApi, streamsApi, systemVariablesApi]);
  installFocusListeners(store);
  render(
    <Provider store={store}>
      <TileView
        open
        onOpenChange={vi.fn()}
        grid={{ rows: 1, cols: 1 }}
        cells={[{ cameraIdentifier: '', overlayIdentifier: OVERLAY, row: 0, col: 0, rowSpan: 1, colSpan: 1 }]}
        cellIndex={0}
        layoutIdentifier="aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"
        onAssignOverlay={vi.fn()}
        getToken={() => Promise.resolve('token')}
        canEditOverlays
      />
    </Provider>,
  );
  return store;
}

beforeEach(() => {
  state = 'Draft';
  overlayReads = 0;
  vi.stubGlobal(
    'fetch',
    vi.fn((input: Request | string) => Promise.resolve(answer(typeof input === 'string' ? input : input.url))),
  );
});

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
});

// The view's own link opens the overlay editor in a new tab, and cache tags do not cross tabs.
describe('TileView — returning from the overlay editor in another tab', () => {
  it('Shows what the overlay has become', async () => {
    const store = renderView();
    expect(await screen.findByText(/this overlay is not published/i)).toBeInTheDocument();

    state = 'Published';
    fireWindowFocus();
    await settleRunningQueries(store, overlaysApi);

    await waitFor(() => expect(screen.queryByText(/this overlay is not published/i)).not.toBeInTheDocument());
  });

  it('Reads nothing again while the overlay is edited here', async () => {
    const user = userEvent.setup();
    const store = renderView();
    await screen.findByText(/this overlay is not published/i);
    await user.click(screen.getByRole('button', { name: /edit this overlay/i }));
    await screen.findByTestId('draft-form');
    await settleRunningQueries(store, overlaysApi);
    const before = overlayReads;

    fireWindowFocus();
    await settleRunningQueries(store, overlaysApi);

    expect(overlayReads).toBe(before);
  });
});
