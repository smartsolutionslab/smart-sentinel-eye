import { listOverlaysMock, refusal, chain, response, renderPage, mutationState } from '../../test/overlaysPageHarness';
import { describe, it, expect, vi, beforeEach } from 'vitest';
import { screen } from '@testing-library/react';

const stale = (detail?: string) => refusal(409, 'OVERLAY_REVISION_STALE', detail);

describe('OverlaysPage — the notice speaks for the latest change', () => {
  beforeEach(() => {
    mutationState.publish = { isLoading: false };
    mutationState.archive = { isLoading: false };
    mutationState.branch = { isLoading: false };
    mutationState.revert = { isLoading: false };
    listOverlaysMock.mockReset();
    listOverlaysMock.mockReturnValue({
      data: response([chain()]),
      isLoading: false,
      isFetching: false,
      error: undefined,
      refetch: vi.fn(),
    });
  });

  it('A revert refused after a refused publish is the refusal the notice shows', () => {
    mutationState.publish = { isLoading: false, error: stale('publish refused'), startedTimeStamp: 1000 };
    mutationState.revert = { isLoading: false, error: stale('revert refused'), startedTimeStamp: 2000 };
    renderPage();

    expect(screen.getByRole('alert')).toHaveTextContent('revert refused');
    expect(screen.getByRole('alert')).not.toHaveTextContent('publish refused');
  });

  it('A revert refused after a refused archive is the refusal the notice shows', () => {
    mutationState.archive = { isLoading: false, error: stale('archive refused'), startedTimeStamp: 1000 };
    mutationState.revert = { isLoading: false, error: stale('revert refused'), startedTimeStamp: 2000 };
    renderPage();

    expect(screen.getByRole('alert')).toHaveTextContent('revert refused');
    expect(screen.getByRole('alert')).not.toHaveTextContent('archive refused');
  });

  it('A revert that succeeds after a refused publish clears the notice', () => {
    mutationState.publish = { isLoading: false, error: stale('publish refused'), startedTimeStamp: 1000 };
    mutationState.revert = { isLoading: false, startedTimeStamp: 2000, fulfilledTimeStamp: 2100 };
    renderPage();

    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
  });

  it('While a revert started after a refused publish is in flight, the notice is cleared', () => {
    mutationState.publish = { isLoading: false, error: stale('publish refused'), startedTimeStamp: 1000 };
    mutationState.revert = { isLoading: true, startedTimeStamp: 2000 };
    renderPage();

    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
  });

  it('A forbidden revert after a stale publish shows the forbidden reason and offers no reload', () => {
    mutationState.publish = { isLoading: false, error: stale('publish refused'), startedTimeStamp: 1000 };
    mutationState.revert = {
      isLoading: false,
      error: refusal(403, 'FORBIDDEN', 'not allowed'),
      startedTimeStamp: 2000,
    };
    renderPage();

    expect(screen.getByRole('alert')).toHaveTextContent('not allowed');
    expect(screen.getByRole('alert')).not.toHaveTextContent('publish refused');
    expect(screen.queryByRole('button', { name: /reload/i })).toBeNull();
  });

  it('A publish refused after a refused revert is the refusal the notice shows', () => {
    mutationState.revert = { isLoading: false, error: stale('revert refused'), startedTimeStamp: 1000 };
    mutationState.publish = { isLoading: false, error: stale('publish refused'), startedTimeStamp: 2000 };
    renderPage();

    expect(screen.getByRole('alert')).toHaveTextContent('publish refused');
    expect(screen.getByRole('alert')).not.toHaveTextContent('revert refused');
  });
});
