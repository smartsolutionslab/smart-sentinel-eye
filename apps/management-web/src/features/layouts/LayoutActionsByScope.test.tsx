import { listLayoutsMock, chain, response, renderPage } from '../../test/layoutsPageHarness';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { act, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import type { Layout } from '@smart-sentinel-eye/shared/api/layouts.api';
import { session } from '../../test/consoleSession';
import { allScopesExcept } from '../../test/scopes';

const ROW_ACTIONS = ['Publish', 'Edit draft', 'Edit (new draft)', /^More actions for/];

/** A live revision under an open draft: the row that offers every action. */
function busyChain(): Layout {
  const [draft] = chain().revisions;
  return chain({
    revisions: [
      { ...draft!, state: 'Published', publishedAt: '2026-05-26T11:00:00Z' },
      { ...draft!, revisionIdentifier: '55555555-5555-5555-5555-555555555555', revisionNumber: 2 },
    ],
  });
}

describe('Layout actions follow the scopes of the session', () => {
  beforeEach(() => {
    session.scope = allScopesExcept('sse.layouts.write');
    listLayoutsMock.mockReturnValue({
      data: response([busyChain()]),
      isLoading: false,
      isFetching: false,
      error: undefined,
      refetch: vi.fn(),
    });
  });

  it('shows the layouts without an action or an empty place for one', () => {
    renderPage();

    const row = screen.getByRole('listitem');
    expect(row).toHaveTextContent('Line-1');
    expect(row).toHaveTextContent('1 tile, 1×1');
    expect(row.querySelector('div:empty')).toBeNull();
    for (const name of ['New layout', ...ROW_ACTIONS]) {
      expect(screen.queryByRole('button', { name })).not.toBeInTheDocument();
    }
  });

  it('still lets the session filter by state', () => {
    renderPage();

    expect(screen.getByRole('button', { name: 'Published' })).toBeInTheDocument();
  });

  it('offers every action with the write scope', () => {
    session.scope = 'sse.layouts.read sse.layouts.write';
    renderPage();

    for (const name of ['New layout', ...ROW_ACTIONS]) {
      expect(screen.getByRole('button', { name })).toBeInTheDocument();
    }
  });

  it('leaves focus on the heading when a question closes after its button went with the scope', async () => {
    const user = userEvent.setup();
    session.scope = 'sse.layouts.read sse.layouts.write';
    renderPage();
    await user.click(screen.getByRole('button', { name: /^More actions for/ }));
    await user.click(screen.getByRole('menuitem', { name: 'Discard draft' }));

    act(() => {
      session.scope = allScopesExcept('sse.layouts.write');
    });
    await user.keyboard('{Escape}');

    expect(screen.getByRole('heading', { level: 1 })).toHaveFocus();
  });
});
