import { listOverlaysMock, chain, response, renderPage } from '../../test/overlaysPageHarness';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { act, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import type { Overlay } from '@smart-sentinel-eye/shared/api/overlays.api';
import { session } from '../../test/consoleSession';
import { allScopesExcept } from '../../test/scopes';

const ACTIONS = ['New overlay', 'Publish', 'Discard draft', 'Edit draft', 'Edit (new draft)', 'Revert', 'Archive'];

/** A live revision under an open draft: the row that offers every action. */
function busyChain(): Overlay {
  const [draft] = chain().revisions;
  return chain({
    revisions: [
      { ...draft!, state: 'Published', publishedAt: '2026-05-27T11:00:00Z' },
      { ...draft!, revisionIdentifier: '55555555-5555-5555-5555-555555555555', revisionNumber: 2 },
    ],
  });
}

describe('Overlay actions follow the scopes of the session', () => {
  beforeEach(() => {
    session.scope = allScopesExcept('sse.overlays.write');
    listOverlaysMock.mockReturnValue({
      data: response([busyChain()]),
      isLoading: false,
      isFetching: false,
      error: undefined,
      refetch: vi.fn(),
    });
  });

  it('shows the overlays without an action or an empty place for one', () => {
    renderPage();

    const row = screen.getByRole('listitem');
    expect(row).toHaveTextContent('Line-1 Title');
    expect(row).toHaveTextContent('Production Line 1');
    expect(row.querySelector('div:empty')).toBeNull();
    for (const name of ACTIONS) expect(screen.queryByRole('button', { name })).not.toBeInTheDocument();
  });

  it('offers every action with the write scope', () => {
    session.scope = 'sse.overlays.read sse.overlays.write';
    renderPage();

    for (const name of ACTIONS) expect(screen.getByRole('button', { name })).toBeInTheDocument();
  });

  it('leaves focus on the heading when a question closes after its button went with the scope', async () => {
    const user = userEvent.setup();
    session.scope = 'sse.overlays.read sse.overlays.write';
    renderPage();
    await user.click(screen.getByRole('button', { name: 'Archive' }));

    act(() => {
      session.scope = allScopesExcept('sse.overlays.write');
    });
    await user.keyboard('{Escape}');

    expect(screen.getByRole('heading', { level: 1 })).toHaveFocus();
  });
});
