import { describe, it, expect, vi, beforeEach } from 'vitest';
import { act, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter } from 'react-router-dom';
import { Provider } from 'react-redux';
import type { ListLayoutsResponse } from '@smart-sentinel-eye/shared/api/layouts.api';
import type { LayoutHubCallbacks } from '@smart-sentinel-eye/shared/realtime/layoutHub';
import { store } from '../../app/store';

const listLayoutsMock = vi.fn();
const navigateMock = vi.fn();

// Capture the callbacks the lifecycle hook hands to the hub so a test can
// drive connection-state events (spec 011 FR-007 badge).
let capturedCallbacks: LayoutHubCallbacks | undefined;

vi.mock('@smart-sentinel-eye/shared/api/layouts.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/layouts.api')>();
  return {
    ...actual,
    useListLayoutsQuery: (...args: unknown[]) => listLayoutsMock(...args),
  };
});

vi.mock('@smart-sentinel-eye/shared/api/walls.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/walls.api')>();
  return { ...actual, useListWallsQuery: () => ({ data: [], isLoading: false, error: undefined, refetch: vi.fn() }) };
});

vi.mock('react-oidc-context', () => ({
  useAuth: () => ({
    isAuthenticated: true,
    user: { access_token: 'fake-token' },
  }),
}));

vi.mock('@smart-sentinel-eye/shared/realtime/layoutHub', () => ({
  createLayoutHubClient: (_config: unknown, callbacks: LayoutHubCallbacks) => {
    capturedCallbacks = callbacks;
    return {
      start: () => Promise.resolve(),
      stop: () => Promise.resolve(),
      state: () => 'Disconnected',
    };
  },
}));

vi.mock('react-router-dom', async (importOriginal) => {
  const actual = await importOriginal<typeof import('react-router-dom')>();
  return {
    ...actual,
    useNavigate: () => navigateMock,
  };
});

const { PickerPage } = await import('./PickerPage');

function renderPage() {
  return render(
    <Provider store={store}>
      <MemoryRouter>
        <PickerPage />
      </MemoryRouter>
    </Provider>,
  );
}

function published(overrides: Partial<ListLayoutsResponse['published'][number]> = {}) {
  return {
    layoutIdentifier: '11111111-1111-1111-1111-111111111111',
    name: 'Line-1',
    revisionNumber: 1,
    gridRows: 1,
    gridCols: 1,
    tiles: [
      {
        cameraIdentifier: '22222222-2222-2222-2222-222222222222',
        overlayIdentifier: null,
        row: 0,
        col: 0,
      },
    ],
    publishedAt: '2026-05-26T10:00:00Z',
    ...overrides,
  };
}

describe('PickerPage', () => {
  beforeEach(() => {
    listLayoutsMock.mockReset();
    navigateMock.mockReset();
    capturedCallbacks = undefined;
  });

  it('Shows an empty-state message when no Published layouts exist', () => {
    listLayoutsMock.mockReturnValue({
      data: { chains: [], published: [] },
      isLoading: false,
      error: undefined,
      refetch: vi.fn(),
    });

    renderPage();
    expect(screen.getByText(/no layouts published yet/i)).toBeInTheDocument();
  });

  it('Renders one card per Published layout', () => {
    listLayoutsMock.mockReturnValue({
      data: { chains: [], published: [published(), published({ name: 'Line-2', layoutIdentifier: 'b' })] },
      isLoading: false,
      error: undefined,
      refetch: vi.fn(),
    });

    renderPage();
    expect(screen.getByText('Line-1')).toBeInTheDocument();
    expect(screen.getByText('Line-2')).toBeInTheDocument();
  });

  it('Navigates to the cell view when a card is tapped', async () => {
    const user = userEvent.setup();
    listLayoutsMock.mockReturnValue({
      data: { chains: [], published: [published()] },
      isLoading: false,
      error: undefined,
      refetch: vi.fn(),
    });

    renderPage();
    await user.click(screen.getByRole('button', { name: /line-1/i }));
    expect(navigateMock).toHaveBeenCalledWith('/layouts/11111111-1111-1111-1111-111111111111');
  });

  it('Surfaces a retry control when the list query fails', async () => {
    const user = userEvent.setup();
    const refetch = vi.fn();
    listLayoutsMock.mockReturnValue({
      data: undefined,
      isLoading: false,
      error: { status: 500 },
      refetch,
    });

    renderPage();
    // The page's own first retry.
    await vi.waitFor(() => expect(refetch).toHaveBeenCalled());
    refetch.mockClear();
    await user.click(screen.getByRole('button', { name: /retry/i }));
    expect(refetch).toHaveBeenCalledOnce();
  });

  it('Shows the degraded badge while live updates are down and clears it on recovery', () => {
    listLayoutsMock.mockReturnValue({
      data: { chains: [], published: [published()] },
      isLoading: false,
      error: undefined,
      refetch: vi.fn(),
    });

    renderPage();
    expect(screen.queryByTestId('live-updates-degraded')).not.toBeInTheDocument();

    act(() => {
      capturedCallbacks?.onStateChange?.('degraded');
    });
    expect(screen.getByTestId('live-updates-degraded')).toBeInTheDocument();

    act(() => {
      capturedCallbacks?.onStateChange?.('connected');
    });
    expect(screen.queryByTestId('live-updates-degraded')).not.toBeInTheDocument();
  });

  it('Shows the degraded badge on the empty state too', () => {
    listLayoutsMock.mockReturnValue({
      data: { chains: [], published: [] },
      isLoading: false,
      error: undefined,
      refetch: vi.fn(),
    });

    renderPage();
    act(() => {
      capturedCallbacks?.onStateChange?.('degraded');
    });

    expect(screen.getByText(/no layouts published yet/i)).toBeInTheDocument();
    expect(screen.getByTestId('live-updates-degraded')).toBeInTheDocument();
  });

  it('Keeps the layouts it has when reading them again fails', () => {
    listLayoutsMock.mockReturnValue({
      data: { chains: [], published: [published()] },
      isLoading: false,
      error: { status: 'FETCH_ERROR' },
      refetch: vi.fn(),
    });
    renderPage();

    expect(screen.getByText('Line-1')).toBeInTheDocument();
    expect(screen.queryByText(/could not load layouts/i)).not.toBeInTheDocument();
  });
});
