import {
  listOverlaysMock,
  publishMock,
  mutationState,
  chain,
  response,
  renderPage,
} from '../../test/overlaysPageHarness';
import { useSyncExternalStore } from 'react';
import { describe, it, expect, vi, beforeEach } from 'vitest';
import { act, screen, within, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import type { Overlay, OverlayRevisionState } from '@smart-sentinel-eye/shared/api/overlays.api';

// The list the page reads, replaceable mid-test: a bare mock return would not re-render the mounted page.
const listed: { chains: Overlay[]; listeners: Array<() => void> } = { chains: [], listeners: [] };

function subscribeToList(listener: () => void) {
  listed.listeners = [...listed.listeners, listener];
  return () => {
    listed.listeners = listed.listeners.filter((entry) => entry !== listener);
  };
}

function useListedOverlays() {
  const chains = useSyncExternalStore(subscribeToList, () => listed.chains);
  return { data: response(chains), isLoading: false, isFetching: false, error: undefined, refetch: vi.fn() };
}

function land(chains: Overlay[]) {
  act(() => {
    listed.chains = chains;
    for (const listener of listed.listeners) listener();
  });
}

function onlyRevision(state: OverlayRevisionState): Overlay {
  return chain({
    revisions: [
      {
        ...chain().revisions[0]!,
        revisionNumber: 4,
        state,
        publishedAt: state === 'Draft' ? null : '2026-05-28T10:00:00Z',
        archivedAt: state === 'Archived' ? '2026-05-29T10:00:00Z' : null,
      },
    ],
  });
}

const rowName = () => screen.getByRole('heading', { level: 2, name: 'Line-1 Title' });

describe('OverlaysPage — focus after a draft action that removes its own control', () => {
  beforeEach(() => {
    publishMock.mockClear();
    mutationState.publish = { isLoading: false };
    mutationState.archive = { isLoading: false };
    mutationState.branch = { isLoading: false };
    mutationState.revert = { isLoading: false };
    listed.chains = [onlyRevision('Draft')];
    listOverlaysMock.mockReset();
    listOverlaysMock.mockImplementation(useListedOverlays);
  });

  it("After a confirmed Discard draft, focus moves to the overlay's name once its Discard draft button has gone", async () => {
    const user = userEvent.setup();
    renderPage();
    await user.click(screen.getByRole('button', { name: /^discard draft$/i }));
    await user.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: /^discard$/i }));

    land([onlyRevision('Archived')]);

    await waitFor(() => {
      expect(screen.queryByRole('button', { name: /^discard draft$/i })).not.toBeInTheDocument();
      expect(rowName()).toHaveFocus();
    });
  });

  it("After Publish, focus moves to the overlay's name once its Publish button has gone", async () => {
    const user = userEvent.setup();
    renderPage();
    await user.click(screen.getByRole('button', { name: /^publish$/i }));
    await waitFor(() => expect(publishMock).toHaveBeenCalled());

    land([onlyRevision('Published')]);

    await waitFor(() => {
      expect(screen.queryByRole('button', { name: /^publish$/i })).not.toBeInTheDocument();
      expect(rowName()).toHaveFocus();
    });
  });
});
