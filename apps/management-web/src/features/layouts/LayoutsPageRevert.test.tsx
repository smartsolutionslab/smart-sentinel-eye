import {
  listLayoutsMock,
  archiveMock,
  revertMock,
  mutationState,
  chain,
  response,
  renderPage,
} from '../../test/layoutsPageHarness';
import { describe, it, expect, vi, beforeEach } from 'vitest';
import { screen, within, fireEvent, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';

/** Chain {P, D}: revision 4 is live, revision 5 is an open draft, so a swapped target changes the request. */
function liveWithDraft() {
  const revision = {
    gridRows: 1,
    gridCols: 1,
    tiles: [{ cameraIdentifier: 'a', overlayIdentifier: null, row: 0, col: 0, rowSpan: 1, colSpan: 1 }],
    createdAt: '2026-05-26T10:00:00Z',
    createdBy: '22222222-2222-2222-2222-222222222222',
    archivedAt: null,
  };
  return chain({
    revisions: [
      {
        ...revision,
        revisionIdentifier: '33333333-3333-3333-3333-333333333333',
        revisionNumber: 4,
        state: 'Published',
        publishedAt: '2026-05-27T10:00:00Z',
      },
      {
        ...revision,
        revisionIdentifier: '44444444-4444-4444-4444-444444444444',
        revisionNumber: 5,
        state: 'Draft',
        publishedAt: null,
      },
    ],
  });
}

describe('LayoutsPage — revert confirmation', () => {
  beforeEach(() => {
    revertMock.mockClear();
    archiveMock.mockClear();
    mutationState.publish = { isLoading: false };
    listLayoutsMock.mockReset();
    listLayoutsMock.mockReturnValue({
      data: response([liveWithDraft()]),
      isLoading: false,
      isFetching: false,
      error: undefined,
      refetch: vi.fn(),
    });
  });

  async function chooseRevert(user: ReturnType<typeof userEvent.setup>) {
    const trigger = screen.getByRole('button', { name: /more actions/i });
    await user.click(trigger);
    await user.click(await screen.findByRole('menuitem', { name: /^revert$/i }));
    return trigger;
  }

  it('Choosing Revert asks first and sends nothing', async () => {
    const user = userEvent.setup();
    renderPage();

    await chooseRevert(user);

    expect(revertMock).not.toHaveBeenCalled();
    expect(screen.getByRole('alertdialog')).toHaveTextContent('Revert revision 4 of Line-1?');
  });

  it('Cancelling the revert confirmation sends nothing', async () => {
    const user = userEvent.setup();
    renderPage();

    await chooseRevert(user);
    await user.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: /cancel/i }));

    expect(revertMock).not.toHaveBeenCalled();
    expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument();
  });

  it('Confirming sends the revert once, for the live revision, and archives nothing', async () => {
    const user = userEvent.setup();
    renderPage();

    await chooseRevert(user);
    const confirmation = screen.getByRole('alertdialog');
    expect(revertMock).not.toHaveBeenCalled();
    await user.click(within(confirmation).getByRole('button', { name: /^revert$/i }));

    expect(revertMock).toHaveBeenCalledTimes(1);
    expect(revertMock).toHaveBeenCalledWith({
      layoutIdentifier: '11111111-1111-1111-1111-111111111111',
      revisionNumber: 4,
      version: 0,
    });
    expect(archiveMock).not.toHaveBeenCalled();
  });

  it('Confirming closes the confirmation and returns focus to the trigger', async () => {
    const user = userEvent.setup();
    renderPage();

    const trigger = await chooseRevert(user);
    await user.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: /^revert$/i }));

    await waitFor(() => expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument());
    await waitFor(() => expect(trigger).toHaveFocus());
  });

  it('The revert confirmation says the layout leaves the walls and claims nothing that does not apply', async () => {
    const user = userEvent.setup();
    renderPage();

    await chooseRevert(user);
    const confirmation = screen.getByRole('alertdialog');

    expect(confirmation).toHaveTextContent(/out of service/i);
    expect(confirmation).toHaveTextContent(/becomes a draft/i);
    expect(confirmation).toHaveTextContent(/tiles are kept/i);
    expect(confirmation).toHaveTextContent(/kiosks showing this layout will be sent away from it immediately/i);
    expect(confirmation).not.toHaveTextContent(/archive/i);
    expect(confirmation).not.toHaveTextContent(/cannot be undone/i);
    expect(confirmation).not.toHaveTextContent(/by editing it/i);
    expect(confirmation).not.toHaveTextContent('11111111-1111-1111-1111-111111111111');
  });

  it('Escape on the revert confirmation sends nothing and returns focus to More actions', async () => {
    const user = userEvent.setup();
    renderPage();

    const trigger = await chooseRevert(user);
    const confirmation = screen.getByRole('alertdialog');
    await waitFor(() => expect(within(confirmation).getByRole('button', { name: /cancel/i })).toHaveFocus());
    await user.keyboard('{Escape}');

    expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument();
    expect(trigger).toHaveFocus();
    expect(revertMock).not.toHaveBeenCalled();
  });

  it('Choosing Revert while another change is in flight opens no confirmation and sends nothing', async () => {
    const user = userEvent.setup();
    mutationState.publish = { isLoading: true };
    renderPage();

    await user.click(screen.getByRole('button', { name: /more actions/i }));
    fireEvent.click(await screen.findByRole('menuitem', { name: /^revert$/i }));

    expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument();
    expect(revertMock).not.toHaveBeenCalled();
  });

  it('Names the fab in the row and in the question when another fab has a layout of the same name', async () => {
    const user = userEvent.setup();
    const elsewhere = { ...liveWithDraft(), layoutIdentifier: '99999999-9999-9999-9999-999999999999', fab: 'dresden' };
    listLayoutsMock.mockReturnValue({
      data: response([liveWithDraft(), elsewhere]),
      isLoading: false,
      isFetching: false,
      error: undefined,
      refetch: vi.fn(),
    });
    renderPage();

    expect(screen.getByText('Line-1 (munich)')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'More actions for Line-1 (dresden)' }));
    await user.click(await screen.findByRole('menuitem', { name: /^revert$/i }));

    expect(screen.getByRole('alertdialog')).toHaveTextContent('Revert revision 4 of Line-1 (dresden)?');
  });
});
