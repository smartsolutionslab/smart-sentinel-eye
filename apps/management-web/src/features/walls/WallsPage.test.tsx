import '../../test/consoleSession';
import { describe, it, expect, vi, beforeEach } from 'vitest';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { Provider } from 'react-redux';
import { MemoryRouter } from 'react-router-dom';
import { store } from '../../app/store';

/**
 * WallsPage had no covering test for its retry banner. This characterises
 * the current behaviour (role=alert, exact message, Retry calls refetch) so
 * it must keep passing unmodified once the inline banner is swapped for the
 * shared RetryBanner composite.
 */

const listWallsMock = vi.fn();
const listLayoutsMock = vi.fn();

vi.mock('@smart-sentinel-eye/shared/api/walls.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/walls.api')>();
  return {
    ...actual,
    useListWallsQuery: (...args: unknown[]) => listWallsMock(...args),
  };
});

vi.mock('@smart-sentinel-eye/shared/api/layouts.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/layouts.api')>();
  return {
    ...actual,
    useListLayoutsQuery: (...args: unknown[]) => listLayoutsMock(...args),
  };
});

const { WallsPage } = await import('./WallsPage');

function pageElement() {
  return (
    <Provider store={store}>
      <MemoryRouter>
        <WallsPage />
      </MemoryRouter>
    </Provider>
  );
}

function renderPage() {
  return render(pageElement());
}

describe('WallsPage', () => {
  beforeEach(() => {
    listWallsMock.mockReset();
    listLayoutsMock.mockReset();
    listLayoutsMock.mockReturnValue({
      data: { chains: [], published: [] },
      isLoading: false,
    });
  });

  it('Shows a retry control when the list query fails', async () => {
    const user = userEvent.setup();
    const refetch = vi.fn();
    listWallsMock.mockReturnValue({
      data: undefined,
      isLoading: false,
      isFetching: false,
      error: { status: 500 },
      refetch,
    });

    renderPage();

    const alert = screen.getByRole('alert');
    expect(alert).toHaveTextContent('Could not load walls.');

    const retry = screen.getByRole('button', { name: /retry/i });
    await user.click(retry);
    expect(refetch).toHaveBeenCalledOnce();
  });

  // Spec 429 (#3073) C1, characterisation. NOTE: the hook is mocked, so this pins the mock's
  // shape and the page's gate on `error`, not RTK Query itself. RTK Query keeps `error` set while a
  // refetch is in flight, so the `error !== undefined` gate does not unmount the
  // banner on click: the Retry control is the same node afterwards. Pins the
  // premise the fix builds on; must stay green unmodified.
  it('Keeps the same Retry node mounted while the retried read is in flight', async () => {
    const user = userEvent.setup();
    const refetch = vi.fn();
    const failed = { data: undefined, isLoading: false, isFetching: false, error: { status: 500 }, refetch };
    listWallsMock.mockReturnValue(failed);

    const { rerender } = renderPage();
    const retry = screen.getByRole('button', { name: /retry/i });
    await user.click(retry);
    expect(refetch).toHaveBeenCalledOnce();

    listWallsMock.mockReturnValue({ ...failed, isFetching: true });
    rerender(pageElement());

    expect(screen.getByRole('button', { name: /retry/i })).toBe(retry);
    expect(retry).toBeInTheDocument();
  });

  it('Tells two walls of the same name in two fabs apart, and leaves other names alone', () => {
    const wall = (wallIdentifier: string, name: string, fab: string) => ({
      wallIdentifier,
      version: 0,
      fab,
      name,
      scenes: [],
      showing: 'a',
      sceneVersion: 0,
    });
    listWallsMock.mockReturnValue({
      data: [wall('1', 'Hall 3', 'munich'), wall('2', 'Hall 3', 'dresden'), wall('3', 'Lobby', 'munich')],
      isLoading: false,
      isFetching: false,
      error: undefined,
      refetch: vi.fn(),
    });

    renderPage();

    expect(screen.getAllByRole('heading', { level: 2 }).map((heading) => heading.textContent)).toEqual([
      'Hall 3 (munich)',
      'Hall 3 (dresden)',
      'Lobby',
    ]);
  });
});
