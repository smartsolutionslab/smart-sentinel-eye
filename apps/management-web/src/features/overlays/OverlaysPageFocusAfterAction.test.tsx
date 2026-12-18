import {
  listOverlaysMock,
  archiveMock,
  revertMock,
  mutationState,
  chain,
  refusal,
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

function revisionFour(state: OverlayRevisionState): Overlay {
  return chain({
    revisions: [
      {
        ...chain().revisions[0]!,
        revisionIdentifier: '33333333-3333-3333-3333-333333333333',
        revisionNumber: 4,
        state,
        publishedAt: state === 'Draft' ? null : '2026-05-28T10:00:00Z',
        archivedAt: state === 'Archived' ? '2026-05-29T10:00:00Z' : null,
      },
    ],
  });
}

describe('OverlaysPage — focus after a confirmed Revert or Archive', () => {
  beforeEach(() => {
    revertMock.mockClear();
    archiveMock.mockClear();
    mutationState.publish = { isLoading: false };
    mutationState.archive = { isLoading: false };
    mutationState.branch = { isLoading: false };
    mutationState.revert = { isLoading: false };
    listed.chains = [revisionFour('Published')];
    listOverlaysMock.mockReset();
    listOverlaysMock.mockImplementation(useListedOverlays);
  });

  async function confirmFromTheRow(user: ReturnType<typeof userEvent.setup>, name: RegExp) {
    const button = screen.getByRole('button', { name });
    await user.click(button);
    await user.click(within(screen.getByRole('alertdialog')).getByRole('button', { name }));
    await waitFor(() => expect(button).toHaveFocus());
    return button;
  }

  it("After a confirmed Revert, focus moves to the overlay's name once its Revert button has gone", async () => {
    const user = userEvent.setup();
    renderPage();
    await confirmFromTheRow(user, /^revert$/i);

    land([revisionFour('Draft')]);

    await waitFor(() => {
      expect(screen.queryByRole('button', { name: /^revert$/i })).not.toBeInTheDocument();
      expect(screen.getByRole('heading', { level: 2, name: 'Line-1 Title' })).toHaveFocus();
    });
  });

  it("After a confirmed Archive, focus moves to the overlay's name once its Archive button has gone", async () => {
    const user = userEvent.setup();
    renderPage();
    await confirmFromTheRow(user, /^archive$/i);

    land([revisionFour('Archived')]);

    await waitFor(() => {
      expect(screen.queryByRole('button', { name: /^archive$/i })).not.toBeInTheDocument();
      expect(screen.getByRole('heading', { level: 2, name: 'Line-1 Title' })).toHaveFocus();
    });
  });

  it('When a confirmed Revert takes the overlay out of the filtered list, focus moves to the page heading', async () => {
    const user = userEvent.setup();
    renderPage();
    await user.click(screen.getByRole('button', { name: 'Published' }));
    await confirmFromTheRow(user, /^revert$/i);

    land([revisionFour('Draft')]);

    await waitFor(() => {
      expect(screen.queryByRole('heading', { level: 2 })).not.toBeInTheDocument();
      expect(screen.getByRole('heading', { level: 1, name: 'Overlays' })).toHaveFocus();
    });
  });

  it('Focus the operator moved elsewhere before the list re-read stays where they put it', async () => {
    const user = userEvent.setup();
    renderPage();
    await confirmFromTheRow(user, /^revert$/i);
    const newOverlay = screen.getByRole('button', { name: 'New overlay' });
    act(() => newOverlay.focus());

    land([revisionFour('Draft')]);

    await waitFor(() => expect(screen.queryByRole('button', { name: /^revert$/i })).not.toBeInTheDocument());
    expect(newOverlay).toHaveFocus();
  });

  it.each([
    { action: 'Revert', name: /^revert$/i, mock: revertMock, key: 'revert', taken: 'Draft' },
    { action: 'Archive', name: /^archive$/i, mock: archiveMock, key: 'archive', taken: 'Archived' },
  ] as const)(
    'A refused $action does not move focus when the overlay later leaves live service by another hand',
    async ({ name, mock, key, taken }) => {
      const user = userEvent.setup();
      renderPage();
      const refused = refusal(409, 'OVERLAY_REVISION_STALE');
      mock.mockImplementationOnce((async () => ({ error: refused })) as never);
      await confirmFromTheRow(user, name);

      mutationState[key] = { isLoading: false, error: refused };
      land([revisionFour('Published')]);
      act(() => (document.activeElement as HTMLElement).blur());
      land([revisionFour(taken)]);

      await waitFor(() => expect(screen.queryByRole('button', { name })).not.toBeInTheDocument());
      expect(document.body).toHaveFocus();
      expect(screen.getByRole('heading', { level: 2, name: 'Line-1 Title' })).not.toHaveFocus();
    },
  );

  it('Focus already settled on the overlay name is not taken again by a later re-read of the list', async () => {
    const user = userEvent.setup();
    renderPage();
    await confirmFromTheRow(user, /^revert$/i);
    land([revisionFour('Draft')]);
    const heading = await screen.findByRole('heading', { level: 2, name: 'Line-1 Title' });
    await waitFor(() => expect(heading).toHaveFocus());
    act(() => heading.blur());

    land([revisionFour('Draft')]);

    expect(document.body).toHaveFocus();
  });

  it('A second confirmed Revert of the same overlay moves focus to its name again', async () => {
    const user = userEvent.setup();
    renderPage();
    await confirmFromTheRow(user, /^revert$/i);
    land([revisionFour('Draft')]);
    await waitFor(() => expect(screen.getByRole('heading', { level: 2, name: 'Line-1 Title' })).toHaveFocus());
    land([revisionFour('Published')]);
    await confirmFromTheRow(user, /^revert$/i);

    land([revisionFour('Draft')]);

    await waitFor(() => expect(screen.getByRole('heading', { level: 2, name: 'Line-1 Title' })).toHaveFocus());
  });
});
