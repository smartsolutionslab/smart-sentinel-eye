import {
  listLayoutsMock,
  publishMock,
  mutationState,
  chain,
  response,
  renderPage,
} from '../../test/layoutsPageHarness';
import { useSyncExternalStore } from 'react';
import { describe, it, expect, vi, beforeEach } from 'vitest';
import { act, screen, within, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import type { Layout, LayoutRevisionState } from '@smart-sentinel-eye/shared/api/layouts.api';

// The list the page reads, replaceable mid-test: a bare mock return would not re-render the mounted page.
const listed: { chains: Layout[]; listeners: Array<() => void> } = { chains: [], listeners: [] };

function subscribeToList(listener: () => void) {
  listed.listeners = [...listed.listeners, listener];
  return () => {
    listed.listeners = listed.listeners.filter((entry) => entry !== listener);
  };
}

function useListedLayouts() {
  const chains = useSyncExternalStore(subscribeToList, () => listed.chains);
  return { data: response(chains), isLoading: false, isFetching: false, error: undefined, refetch: vi.fn() };
}

function land(chains: Layout[]) {
  act(() => {
    listed.chains = chains;
    for (const listener of listed.listeners) listener();
  });
}

function onlyRevision(state: LayoutRevisionState): Layout {
  const [first] = chain().revisions;
  return chain({
    revisions: [
      {
        ...first!,
        revisionNumber: 4,
        state,
        publishedAt: state === 'Draft' ? null : '2026-05-28T10:00:00Z',
        archivedAt: state === 'Archived' ? '2026-05-29T10:00:00Z' : null,
      },
    ],
  });
}

const rowName = () => screen.getByRole('heading', { level: 2, name: 'Line-1' });

describe('LayoutsPage — focus after an action that removes its own control', () => {
  beforeEach(() => {
    publishMock.mockClear();
    mutationState.publish = { isLoading: false };
    mutationState.archive = { isLoading: false };
    mutationState.branch = { isLoading: false };
    mutationState.revert = { isLoading: false };
    listLayoutsMock.mockReset();
    listLayoutsMock.mockImplementation(useListedLayouts);
  });

  async function confirmFromMenu(user: ReturnType<typeof userEvent.setup>, item: RegExp, confirm = item) {
    await user.click(screen.getByRole('button', { name: /more actions/i }));
    await user.click(await screen.findByRole('menuitem', { name: item }));
    await user.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: confirm }));
  }

  it("After a confirmed Archive of a chain with no draft, focus moves to the layout's name once More actions has gone", async () => {
    listed.chains = [onlyRevision('Published')];
    const user = userEvent.setup();
    renderPage();
    await confirmFromMenu(user, /^archive$/i);

    land([onlyRevision('Archived')]);

    await waitFor(() => {
      expect(screen.queryByRole('button', { name: /more actions/i })).not.toBeInTheDocument();
      expect(rowName()).toHaveFocus();
    });
  });

  it("After a confirmed Discard draft of a lone draft, focus moves to the layout's name once More actions has gone", async () => {
    listed.chains = [onlyRevision('Draft')];
    const user = userEvent.setup();
    renderPage();
    await confirmFromMenu(user, /^discard draft$/i, /^discard$/i);

    land([onlyRevision('Archived')]);

    await waitFor(() => {
      expect(screen.queryByRole('button', { name: /more actions/i })).not.toBeInTheDocument();
      expect(rowName()).toHaveFocus();
    });
  });

  it("After Publish, focus moves to the layout's name once its Publish button has gone", async () => {
    listed.chains = [onlyRevision('Draft')];
    const user = userEvent.setup();
    renderPage();
    const publish = screen.getByRole('button', { name: /^publish$/i });
    await user.click(publish);
    await waitFor(() => expect(publishMock).toHaveBeenCalled());

    land([onlyRevision('Published')]);

    await waitFor(() => {
      expect(screen.queryByRole('button', { name: /^publish$/i })).not.toBeInTheDocument();
      expect(rowName()).toHaveFocus();
    });
  });

  it('When a confirmed Archive takes the layout out of the filtered list, focus moves to the page heading', async () => {
    listed.chains = [onlyRevision('Published')];
    const user = userEvent.setup();
    renderPage();
    await user.click(screen.getByRole('button', { name: 'Published' }));
    await confirmFromMenu(user, /^archive$/i);

    land([onlyRevision('Archived')]);

    await waitFor(() => {
      expect(screen.queryByRole('heading', { level: 2 })).not.toBeInTheDocument();
      expect(screen.getByRole('heading', { level: 1, name: 'Layouts' })).toHaveFocus();
    });
  });

  it('Focus the operator moved elsewhere before the list re-read stays where they put it', async () => {
    listed.chains = [onlyRevision('Published')];
    const user = userEvent.setup();
    renderPage();
    await confirmFromMenu(user, /^archive$/i);
    const newLayout = screen.getByRole('button', { name: 'New layout' });
    act(() => newLayout.focus());

    land([onlyRevision('Archived')]);

    await waitFor(() => expect(screen.queryByRole('button', { name: /more actions/i })).not.toBeInTheDocument());
    expect(newLayout).toHaveFocus();
  });
});
