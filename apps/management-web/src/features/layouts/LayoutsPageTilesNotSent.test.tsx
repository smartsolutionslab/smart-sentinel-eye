import { listLayoutsMock, branchMock, chain, response, renderPage } from '../../test/layoutsPageHarness';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import type { ListedLayoutRevision } from '@smart-sentinel-eye/shared/api/layouts.api';

describe('LayoutsPage — a revision whose tiles were not sent', () => {
  function revision(overrides: Partial<ListedLayoutRevision>): ListedLayoutRevision {
    return { ...chain().revisions[0]!, ...overrides };
  }

  function showing(revisions: ListedLayoutRevision[]) {
    listLayoutsMock.mockReturnValue({
      data: response([{ ...chain(), revisions }]),
      isLoading: false,
      isFetching: false,
      refetch: vi.fn(),
    });
  }

  beforeEach(() => {
    branchMock.mockClear();
  });

  it('shows and edits a layout as usual when only a superseded revision has none', async () => {
    showing([
      revision({ revisionNumber: 1, state: 'Archived', tiles: null }),
      revision({ revisionNumber: 2, state: 'Published' }),
    ]);
    renderPage();

    expect(screen.getByText('1 tile, 1×1')).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Archived' }));
    expect(screen.getByText('Line-1')).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Edit (new draft)' }));

    expect(branchMock).toHaveBeenCalledTimes(1);
  });

  it('claims no tile count and opens no empty designer when a current revision has none', async () => {
    showing([
      revision({ revisionNumber: 1, state: 'Published', tiles: null }),
      revision({ revisionNumber: 2, state: 'Draft', tiles: null }),
    ]);
    renderPage();

    expect(screen.getByText('Line-1')).toBeInTheDocument();
    expect(screen.queryByText(/tiles?, 1×1/)).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Edit draft' })).toBeDisabled();
    await userEvent.click(screen.getByRole('button', { name: 'Edit (new draft)' }));

    expect(branchMock).not.toHaveBeenCalled();
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  });
});
